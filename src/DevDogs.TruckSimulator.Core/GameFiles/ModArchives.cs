using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace DevDogs.TruckSimulator.Core.GameFiles;

/// <summary>
/// Opens a game file source by what it is, not by its extension: a folder, a HashFS v1 or v2 archive (<c>SCS#</c>) or
/// a zip (<c>PK</c>). Mods come in all four (Navigation Dash's <c>GameArchive</c>, docs/adr/ADR-0014).
/// </summary>
internal static class GameArchive
{
    /// <summary>
    /// Opens a mod or a game archive.
    /// </summary>
    /// <param name="path">The file or folder.</param>
    /// <returns>The archive.</returns>
    /// <exception cref="InvalidDataException">The file is neither HashFS nor zip.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static IGameArchive Open(string path)
    {
        if (Directory.Exists(path))
        {
            return new FolderGameArchive(path);
        }

        var head = new byte[6];
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 16))
        {
            var read = 0;
            while (read < head.Length && file.Read(head, read, head.Length - read) is var count and > 0)
            {
                read += count;
            }

            if (read < head.Length)
            {
                throw new InvalidDataException($"{path}: too short for an archive.");
            }
        }

        if (head[0] == 'P' && head[1] == 'K')
        {
            return ZipGameArchive.Open(path);
        }

        if (Encoding.ASCII.GetString(head, 0, 4) != "SCS#")
        {
            throw new InvalidDataException($"{path}: neither HashFS nor zip.");
        }

        return BitConverter.ToUInt16(head, 4) switch
        {
            1 => HashFsV1Archive.Open(path),
            2 => HashFsV2Archive.Open(path),
            var version => throw new InvalidDataException($"{path}: HashFS version {version}."),
        };
    }
}

/// <summary>
/// A HashFS v1 archive (the base game before 1.50, many mods), ported from Navigation Dash's <c>HashFsV1Archive</c>.
/// Header: <c>"SCS#"</c>, version u16 = 1, salt u16, <c>"CITY"</c>, entry count u32, entry table offset u32. Entries,
/// 32 bytes each: CityHash64 of the path u64, data offset u64, flags u32 (bit 0 folder, bit 1 zlib), CRC32 u32, size
/// u32, stored size u32. A folder's data is its names, one per line, sub-folders starting with <c>*</c>. A non-zero salt
/// is written in front of each hashed path.
/// </summary>
internal sealed class HashFsV1Archive : IGameArchive
{
    private readonly FileStream _file;
    private readonly object _gate = new();
    private readonly Dictionary<ulong, Entry> _entries;
    private readonly ushort _salt;

    private HashFsV1Archive(
        string source,
        FileStream file,
        ushort salt,
        Dictionary<ulong, Entry> entries)
    {
        Source = source;
        _file = file;
        _salt = salt;
        _entries = entries;
    }

    /// <inheritdoc />
    public string Source { get; }

    /// <summary>
    /// Opens an archive; reads only its header and entry table.
    /// </summary>
    /// <param name="path">The <c>.scs</c> file.</param>
    /// <returns>The archive.</returns>
    /// <exception cref="InvalidDataException">The file is not a HashFS v1 archive.</exception>
    public static HashFsV1Archive Open(string path)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);
        try
        {
            var header = HashFsV2Archive.ReadExactly(file, 0, 20);
            if (Encoding.ASCII.GetString(header, 0, 4) != "SCS#")
            {
                throw new InvalidDataException($"{path}: not a HashFS archive.");
            }

            var version = BitConverter.ToUInt16(header, 4);
            if (version != 1)
            {
                throw new InvalidDataException($"{path}: HashFS version {version}, expected 1.");
            }

            var salt = BitConverter.ToUInt16(header, 6);
            if (Encoding.ASCII.GetString(header, 8, 4) != "CITY")
            {
                throw new InvalidDataException($"{path}: unknown hash method.");
            }

            var count = (int)BitConverter.ToUInt32(header, 12);
            var tableOffset = BitConverter.ToUInt32(header, 16);
            var table = HashFsV2Archive.ReadExactly(file, tableOffset, count * 32);
            var entries = new Dictionary<ulong, Entry>(count);
            for (var i = 0; i < count; i++)
            {
                var o = i * 32;
                entries[BitConverter.ToUInt64(table, o)] = new Entry(
                    (long)BitConverter.ToUInt64(table, o + 8),
                    BitConverter.ToUInt32(table, o + 16),
                    (int)BitConverter.ToUInt32(table, o + 24),
                    (int)BitConverter.ToUInt32(table, o + 28));
            }

            return new HashFsV1Archive(path, file, salt, entries);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public bool FileExists(string path) => TryFind(path, out var entry) && !entry.IsDirectory;

    /// <inheritdoc />
    public byte[]? ReadFile(string path) => TryFind(path, out var entry) && !entry.IsDirectory ? Read(entry) : null;

    /// <inheritdoc />
    public byte[]? ReadFileStart(
        string path,
        int count) => ReadFile(path) is { } bytes ? Start(bytes, count) : null;

    /// <inheritdoc />
    public IReadOnlyList<string>? ListFiles(string path)
    {
        if (!TryFind(path, out var entry) || !entry.IsDirectory)
        {
            return null;
        }

        return Encoding.UTF8.GetString(Read(entry))
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(name => name.Length > 0 && name[0] != '*')
            .ToList();
    }

    /// <inheritdoc />
    public bool TextureExists(string tobjPath) => FileExists(tobjPath);

    /// <inheritdoc />
    public Texture? ReadTexture(string tobjPath) => TobjFile.Read(this, tobjPath);

    /// <inheritdoc />
    public void Dispose() => _file.Dispose();

    /// <summary>
    /// The first bytes of a file.
    /// </summary>
    /// <param name="bytes">The whole file.</param>
    /// <param name="count">How many bytes are wanted.</param>
    /// <returns>At most <paramref name="count"/> bytes.</returns>
    internal static byte[] Start(
        byte[] bytes,
        int count)
    {
        if (bytes.Length <= count)
        {
            return bytes;
        }

        var start = new byte[count];
        Buffer.BlockCopy(bytes, 0, start, 0, count);
        return start;
    }

    private bool TryFind(
        string path,
        out Entry entry)
    {
        var normalized = GamePath.Normalize(path);
        var hashed = _salt == 0 ? normalized : _salt.ToString(CultureInfo.InvariantCulture) + normalized;
        return _entries.TryGetValue(CityHash.Hash64(hashed), out entry);
    }

    private byte[] Read(Entry entry)
    {
        byte[] raw;
        lock (_gate)
        {
            raw = HashFsV2Archive.ReadExactly(_file, entry.Offset, entry.Stored);
        }

        return entry.IsCompressed ? HashFsV2Archive.Inflate(raw, entry.Size) : raw;
    }

    private readonly struct Entry(
        long offset,
        uint flags,
        int size,
        int stored)
    {
        public long Offset { get; } = offset;

        public int Size { get; } = size;

        public int Stored { get; } = stored;

        public bool IsDirectory => (flags & 1) != 0;

        public bool IsCompressed => (flags & 2) != 0;
    }
}

/// <summary>
/// A zip <c>.scs</c> or <c>.zip</c> (many mods, Workshop items' <c>universal.zip</c>), ported from Navigation Dash's
/// <c>ZipGameArchive</c>. Folders are implied by the file paths.
/// </summary>
internal sealed class ZipGameArchive : IGameArchive
{
    private readonly ZipArchive _zip;
    private readonly object _gate = new();
    private readonly Dictionary<string, ZipArchiveEntry> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SortedSet<string>> _folders = new(StringComparer.Ordinal);

    private ZipGameArchive(
        string source,
        ZipArchive zip)
    {
        Source = source;
        _zip = zip;
        foreach (var entry in zip.Entries)
        {
            var path = GamePath.Normalize(entry.FullName);
            if (path.Length == 0 || entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal))
            {
                continue;
            }

            _files[path] = entry;
            var slash = path.LastIndexOf('/');
            var folder = slash < 0 ? "" : path.Substring(0, slash);
            if (!_folders.TryGetValue(folder, out var names))
            {
                names = new SortedSet<string>(StringComparer.Ordinal);
                _folders[folder] = names;
            }

            names.Add(path.Substring(slash + 1));
        }
    }

    /// <inheritdoc />
    public string Source { get; }

    /// <summary>
    /// Opens a zip; reads only its central directory.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The archive.</returns>
    /// <exception cref="InvalidDataException">The file is not a zip.</exception>
    public static ZipGameArchive Open(string path)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            return new ZipGameArchive(path, new ZipArchive(file, ZipArchiveMode.Read));
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public bool FileExists(string path) => _files.ContainsKey(GamePath.Normalize(path));

    /// <inheritdoc />
    public byte[]? ReadFile(string path)
    {
        if (!_files.TryGetValue(GamePath.Normalize(path), out var entry))
        {
            return null;
        }

        lock (_gate)
        {
            using var stream = entry.Open();
            using var buffer = new MemoryStream((int)entry.Length);
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }

    /// <inheritdoc />
    public byte[]? ReadFileStart(
        string path,
        int count) => ReadFile(path) is { } bytes ? HashFsV1Archive.Start(bytes, count) : null;

    /// <inheritdoc />
    public IReadOnlyList<string>? ListFiles(string path) =>
        _folders.TryGetValue(GamePath.Normalize(path), out var names) ? names.ToList() : null;

    /// <inheritdoc />
    public bool TextureExists(string tobjPath) => FileExists(tobjPath);

    /// <inheritdoc />
    public Texture? ReadTexture(string tobjPath) => TobjFile.Read(this, tobjPath);

    /// <inheritdoc />
    public void Dispose() => _zip.Dispose();
}

/// <summary>
/// A folder of loose game files (a Workshop item's package folder, an unpacked mod), ported from Navigation Dash's
/// <c>FolderGameArchive</c>.
/// </summary>
internal sealed class FolderGameArchive : IGameArchive
{
    private readonly string _root;

    /// <summary>
    /// Initializes a new instance of the <see cref="FolderGameArchive"/> class.
    /// </summary>
    /// <param name="root">The folder.</param>
    public FolderGameArchive(string root)
    {
        _root = Path.GetFullPath(root ?? throw new ArgumentNullException(nameof(root)));
        Source = _root;
    }

    /// <inheritdoc />
    public string Source { get; }

    /// <inheritdoc />
    public bool FileExists(string path) => File.Exists(Full(path));

    /// <inheritdoc />
    public byte[]? ReadFile(string path) => File.Exists(Full(path)) ? SharedFile.ReadAllBytes(Full(path)) : null;

    /// <inheritdoc />
    public byte[]? ReadFileStart(
        string path,
        int count) => ReadFile(path) is { } bytes ? HashFsV1Archive.Start(bytes, count) : null;

    /// <inheritdoc />
    public IReadOnlyList<string>? ListFiles(string path)
    {
        var full = Full(path);
        return Directory.Exists(full)
            ? Directory.GetFiles(full).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToList()
            : null;
    }

    /// <inheritdoc />
    public bool TextureExists(string tobjPath) => FileExists(tobjPath);

    /// <inheritdoc />
    public Texture? ReadTexture(string tobjPath) => TobjFile.Read(this, tobjPath);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    private string Full(string path)
    {
        var normalized = GamePath.Normalize(path);
        if (normalized.Split('/').Any(part => part == ".."))
        {
            throw new ArgumentException($"Path '{path}' leaves the folder.", nameof(path));
        }

        return normalized.Length == 0 ? _root : Path.Combine(_root, normalized.Replace('/', Path.DirectorySeparatorChar));
    }
}
