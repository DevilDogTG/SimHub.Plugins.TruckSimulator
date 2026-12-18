using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DevDogs.TruckSimulator.Core.GameFiles;

/// <summary>
/// A HashFS v2 archive: every <c>*.scs</c> of the base game and its DLC (ETS2 1.62, ATS 1.62). Moved from Navigation
/// Dash's <c>GameFiles</c> (b3dac79, docs/adr/ADR-0012) without its texture reading; <see cref="ReadFileStart"/> added;
/// the texture reading copied in later for company logos (docs/adr/ADR-0015).
/// Layout as read from the game's own archives (format notes: ts-map, build/THIRD-PARTY-NOTICES.txt):
/// <list type="bullet">
/// <item>Header: <c>"SCS#"</c>, version u16 = 2, salt u16, <c>"CITY"</c>, entry count u32, entry table size u32,
/// metadata word count u32, metadata table size u32, entry table offset u64, metadata table offset u64.</item>
/// <item>Entry table (zlib): 16 bytes per entry: CityHash64 of the path u64, first metadata item u32, item count u16,
/// flags u16.</item>
/// <item>Metadata table (zlib): u32 words. An item word is <c>type &lt;&lt; 24 | index</c> of its data words. Chunk
/// data (plain file 128, folder 129, texture mips 130-132): <c>compression &lt;&lt; 28 | stored size</c>, size, a
/// reserved word, offset / 16. Texture image (1): two words, size and format.</item>
/// </list>
/// Compression 0 = stored, 1 = zlib, 3 = GDeflate tile stream.
/// </summary>
internal sealed class HashFsV2Archive : IGameArchive
{
    /// <summary>The item type of a plain file's data.</summary>
    internal const int TypePlain = 128;

    /// <summary>The item type of a folder listing.</summary>
    internal const int TypeDirectory = 129;

    /// <summary>The item type of a texture's image description (two words: size, format).</summary>
    internal const int TypeImage = 1;

    /// <summary>The item type of a texture's mip 0 chunk (large textures).</summary>
    internal const int TypeMip0 = 130;

    /// <summary>The item type of a texture's mip tail chunk (mip 0 first on small textures).</summary>
    internal const int TypeMipTail = 132;

    private readonly FileStream _file;
    private readonly object _gate = new();
    private readonly Dictionary<ulong, Entry> _entries;
    private readonly uint[] _metadata;
    private readonly ushort _salt;

    private HashFsV2Archive(
        string source,
        FileStream file,
        ushort salt,
        Dictionary<ulong, Entry> entries,
        uint[] metadata)
    {
        Source = source;
        _file = file;
        _salt = salt;
        _entries = entries;
        _metadata = metadata;
    }

    /// <inheritdoc />
    public string Source { get; }

    /// <summary>
    /// Whether a file is a HashFS v2 archive, by its first bytes (<c>SCS#</c> and version 2). A zip or a HashFS v1
    /// archive is not.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns><see langword="true"/> for HashFS v2.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static bool IsHashFsV2(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16);
        var header = new byte[6];
        var read = 0;
        while (read < header.Length && file.Read(header, read, header.Length - read) is var count and > 0)
        {
            read += count;
        }

        return read == header.Length && Encoding.ASCII.GetString(header, 0, 4) == "SCS#" && BitConverter.ToUInt16(header, 4) == 2;
    }

    /// <summary>
    /// Opens an archive; reads only its header and tables.
    /// </summary>
    /// <param name="path">The <c>.scs</c> file.</param>
    /// <returns>The archive.</returns>
    /// <exception cref="InvalidDataException">The file is not a HashFS v2 archive.</exception>
    public static HashFsV2Archive Open(string path)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);
        try
        {
            var header = ReadExactly(file, 0, 48);
            if (Encoding.ASCII.GetString(header, 0, 4) != "SCS#")
            {
                throw new InvalidDataException($"{path}: not a HashFS archive.");
            }

            var version = BitConverter.ToUInt16(header, 4);
            if (version != 2)
            {
                throw new InvalidDataException($"{path}: HashFS version {version}, expected 2.");
            }

            var salt = BitConverter.ToUInt16(header, 6);
            if (Encoding.ASCII.GetString(header, 8, 4) != "CITY")
            {
                throw new InvalidDataException($"{path}: unknown hash method.");
            }

            var entryCount = (int)BitConverter.ToUInt32(header, 12);
            var entryTableSize = (int)BitConverter.ToUInt32(header, 16);
            var metadataCount = (int)BitConverter.ToUInt32(header, 20);
            var metadataTableSize = (int)BitConverter.ToUInt32(header, 24);
            var entryTableOffset = (long)BitConverter.ToUInt64(header, 28);
            var metadataTableOffset = (long)BitConverter.ToUInt64(header, 36);

            var entryTable = Inflate(ReadExactly(file, entryTableOffset, entryTableSize), entryCount * 16);
            var entries = new Dictionary<ulong, Entry>(entryCount);
            for (var i = 0; i < entryCount; i++)
            {
                var o = i * 16;
                entries[BitConverter.ToUInt64(entryTable, o)] = new Entry(BitConverter.ToUInt32(entryTable, o + 8), BitConverter.ToUInt16(entryTable, o + 12));
            }

            var metadataBytes = Inflate(ReadExactly(file, metadataTableOffset, metadataTableSize), metadataCount * 4);
            var metadata = new uint[metadataCount];
            Buffer.BlockCopy(metadataBytes, 0, metadata, 0, metadataCount * 4);
            return new HashFsV2Archive(path, file, salt, entries, metadata);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public bool FileExists(string path) => Find(path, TypePlain) is not null;

    /// <inheritdoc />
    public byte[]? ReadFile(string path) => Find(path, TypePlain) is { } data ? ReadChunk(data) : null;

    /// <inheritdoc />
    public byte[]? ReadFileStart(
        string path,
        int count)
    {
        if (Find(path, TypePlain) is not { } index)
        {
            return null;
        }

        var (compression, stored, size, offset) = Chunk(index);
        if (size <= count || compression is not (0 or 1))
        {
            return ReadChunk(index);
        }

        if (compression == 0)
        {
            lock (_gate)
            {
                return ReadExactly(_file, offset, count);
            }
        }

        // zlib: read the compressed bytes a block at a time, doubling, until count bytes come out.
        var take = Math.Min(stored, Math.Max(4096, count / 2));
        while (true)
        {
            byte[] raw;
            lock (_gate)
            {
                raw = ReadExactly(_file, offset, take);
            }

            var output = InflateStart(raw, count, complete: take == stored);
            if (output is not null)
            {
                return output;
            }

            take = Math.Min(stored, take * 2);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string>? ListFiles(string path)
    {
        if (Find(path, TypeDirectory) is not { } data)
        {
            return null;
        }

        var bytes = ReadChunk(data);

        // u32 count, a length byte per name, then the names; a sub-folder's name starts with '/'.
        var count = (int)BitConverter.ToUInt32(bytes, 0);
        var files = new List<string>();
        var at = 4 + count;
        for (var i = 0; i < count; i++)
        {
            int length = bytes[4 + i];
            var name = Encoding.UTF8.GetString(bytes, at, length);
            at += length;
            if (!name.StartsWith("/", StringComparison.Ordinal))
            {
                files.Add(name);
            }
        }

        return files;
    }

    /// <inheritdoc />
    public bool TextureExists(string tobjPath) => Find(tobjPath, TypeImage) is not null;

    /// <inheritdoc />
    public Texture? ReadTexture(string tobjPath)
    {
        if (Find(tobjPath, TypeImage) is not { } image)
        {
            return null;
        }

        // Image words: (height - 1) << 16 | (width - 1); then the mip count - 1 (bits 0-3), the DXGI format (4-11), the
        // row pitch alignment as a power of two (20-23) and the image alignment (24-27). Mip 0 is in its own chunk on
        // large textures, else first in the mip tail.
        var size = _metadata[image];
        var info = _metadata[image + 1];
        var width = (int)(size & 0xffff) + 1;
        var height = (int)(size >> 16) + 1;
        var mipCount = (int)(info & 0xf) + 1;
        var format = (DxgiFormat)((info >> 4) & 0xff);
        var pitchAlign = 1 << (int)((info >> 20) & 0xf);
        var chunk = Find(tobjPath, TypeMip0) ?? Find(tobjPath, TypeMipTail)
            ?? throw new InvalidDataException($"{Source}: {tobjPath}: texture without pixel data.");
        var data = ReadChunk(chunk);
        var rowBytes = TextureLayout.RowBytes(format, width);
        var rows = TextureLayout.Rows(format, height);
        var pitch = ((rowBytes + pitchAlign - 1) / pitchAlign) * pitchAlign;
        if (((long)pitch * (rows - 1)) + rowBytes > data.Length)
        {
            throw new InvalidDataException($"{Source}: {tobjPath}: {data.Length} bytes of pixels, {width}x{height} {format} needs more.");
        }

        var pixels = new byte[rowBytes * rows];
        for (var r = 0; r < rows; r++)
        {
            Buffer.BlockCopy(data, r * pitch, pixels, r * rowBytes, rowBytes);
        }

        return new Texture(width, height, format, mipCount, pixels);
    }

    /// <inheritdoc />
    public void Dispose() => _file.Dispose();

    /// <summary>
    /// Reads bytes at an offset.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="offset">Where to start.</param>
    /// <param name="count">How many bytes.</param>
    /// <returns>The bytes.</returns>
    /// <exception cref="EndOfStreamException">The stream ends first.</exception>
    internal static byte[] ReadExactly(
        Stream stream,
        long offset,
        int count)
    {
        var buffer = new byte[count];
        stream.Position = offset;
        var read = 0;
        while (read < count)
        {
            var n = stream.Read(buffer, read, count - read);
            if (n == 0)
            {
                throw new EndOfStreamException($"Archive ends before byte {offset + count}.");
            }

            read += n;
        }

        return buffer;
    }

    /// <summary>
    /// Inflates zlib data (2-byte header, deflate, Adler-32).
    /// </summary>
    /// <param name="zlib">The zlib data.</param>
    /// <param name="size">The inflated size.</param>
    /// <returns><paramref name="size"/> bytes.</returns>
    /// <exception cref="InvalidDataException">The data ends early.</exception>
    internal static byte[] Inflate(
        byte[] zlib,
        int size)
    {
        var output = new byte[size];
        using var input = new MemoryStream(zlib, 2, zlib.Length - 2);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        var read = 0;
        while (read < size)
        {
            var n = deflate.Read(output, read, size - read);
            if (n == 0)
            {
                throw new InvalidDataException($"zlib data ends after {read} of {size} bytes.");
            }

            read += n;
        }

        return output;
    }

    /// <summary>
    /// Inflates the start of zlib data whose compressed bytes may be cut short.
    /// </summary>
    /// <param name="zlib">The compressed bytes read so far.</param>
    /// <param name="count">How many inflated bytes are wanted.</param>
    /// <param name="complete">Whether <paramref name="zlib"/> is the whole compressed chunk.</param>
    /// <returns><paramref name="count"/> bytes, or <see langword="null"/> when more compressed bytes are needed.</returns>
    /// <exception cref="InvalidDataException">The whole chunk inflates to fewer than <paramref name="count"/> bytes, or is damaged.</exception>
    internal static byte[]? InflateStart(
        byte[] zlib,
        int count,
        bool complete)
    {
        var output = new byte[count];
        var read = 0;
        try
        {
            using var input = new MemoryStream(zlib, 2, zlib.Length - 2);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            while (read < count)
            {
                var n = deflate.Read(output, read, count - read);
                if (n == 0)
                {
                    break;
                }

                read += n;
            }
        }
        catch (InvalidDataException) when (!complete)
        {
            // The cut-off input ended inside a block: read more.
            return null;
        }

        if (read == count)
        {
            return output;
        }

        return complete ? throw new InvalidDataException($"zlib data ends after {read} of {count} bytes.") : null;
    }

    /// <summary>
    /// A chunk's data words.
    /// </summary>
    /// <param name="index">The chunk's first data word.</param>
    /// <returns>Its compression, stored size, size and offset.</returns>
    private (int Compression, int Stored, int Size, long Offset) Chunk(int index)
    {
        var word0 = _metadata[index];
        return ((int)(word0 >> 28), (int)(word0 & 0x0fffffff), (int)(_metadata[index + 1] & 0x0fffffff), (long)_metadata[index + 3] * 16);
    }

    /// <summary>
    /// The path's hash as this archive stores it (the salt, when set, is written in front of the path).
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The hash.</returns>
    private ulong Hash(string path)
    {
        var p = GamePath.Normalize(path);
        return CityHash.Hash64(_salt == 0 ? p : _salt.ToString(CultureInfo.InvariantCulture) + p);
    }

    /// <summary>
    /// Finds an entry's item of one type.
    /// </summary>
    /// <param name="path">The entry's path.</param>
    /// <param name="type">The item type.</param>
    /// <returns>The item's first data word, or <see langword="null"/>.</returns>
    private int? Find(
        string path,
        int type)
    {
        if (!_entries.TryGetValue(Hash(path), out var entry))
        {
            return null;
        }

        for (var k = 0; k < entry.Count; k++)
        {
            var word = _metadata[entry.Metadata + k];
            if ((int)(word >> 24) == type)
            {
                return (int)(word & 0xffffff);
            }
        }

        return null;
    }

    /// <summary>
    /// Reads and decompresses a chunk.
    /// </summary>
    /// <param name="index">The chunk's first data word.</param>
    /// <returns>Its bytes.</returns>
    /// <exception cref="InvalidDataException">An unknown compression.</exception>
    private byte[] ReadChunk(int index)
    {
        var (compression, stored, size, offset) = Chunk(index);
        byte[] raw;
        lock (_gate)
        {
            raw = ReadExactly(_file, offset, stored);
        }

        return compression switch
        {
            0 => raw,
            1 => Inflate(raw, size),
            3 => GDeflate.DecompressTileStream(raw, 0, raw.Length),
            _ => throw new InvalidDataException($"{Source}: compression {compression} at metadata {index}."),
        };
    }

    /// <summary>
    /// An entry of the entry table.
    /// </summary>
    private readonly struct Entry
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="Entry"/> struct.
        /// </summary>
        /// <param name="metadata">The entry's first metadata item.</param>
        /// <param name="count">How many items it has.</param>
        public Entry(
            uint metadata,
            ushort count)
        {
            Metadata = metadata;
            Count = count;
        }

        /// <summary>Gets the entry's first metadata item.</summary>
        public uint Metadata { get; }

        /// <summary>Gets how many items it has.</summary>
        public ushort Count { get; }
    }
}
