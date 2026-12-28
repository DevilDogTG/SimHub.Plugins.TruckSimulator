using System;
using System.IO;
using System.IO.Compression;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// The blocks a drive's data file is made of (docs/adr/ADR-0018): each is a whole gzip member, which any gzip reader joins to
/// one file. <see cref="GZipStream.Flush"/> writes nothing on .NET Framework, so one long gzip stream would lose up to
/// everything in a crash; here a crash costs at most the block being filled. The member's size is in its header (an extra
/// field, as BGZF has), so a file that was cut can be walked and repaired without guessing where a block starts.
/// </summary>
public static class DriveBlocks
{
    /// <summary>The bytes before a block's compressed data.</summary>
    internal const int HeaderLength = 20;

    /// <summary>The bytes after a block's compressed data: checksum and length.</summary>
    internal const int TrailerLength = 8;

    /// <summary>
    /// The most data a block may hold, far above what fifteen seconds of driving are: a damaged length must not ask for memory
    /// a 32-bit process does not have.
    /// </summary>
    internal const int MaxLength = 16 * 1024 * 1024;

    private const int SizeOffset = 16;

    // ID1 ID2, deflate, FEXTRA; no time, no flags, NTFS; 8 bytes of extra field: "DD", 4 bytes, the member's size.
    private static readonly byte[] Header =
        [0x1F, 0x8B, 8, 4, 0, 0, 0, 0, 0, 11, 8, 0, (byte)'D', (byte)'D', 4, 0, 0, 0, 0, 0];

    private static readonly uint[] CrcTable = CreateCrcTable();

    /// <summary>
    /// Writes one block, in a single write so a crash leaves it whole or cut, never mixed with the next.
    /// </summary>
    /// <param name="destination">The stream to write to.</param>
    /// <param name="data">The memory the data is in.</param>
    /// <param name="count">How many bytes of it to write; nothing is written for 0.</param>
    public static void Write(
        Stream destination,
        byte[] data,
        int count)
    {
        if (count == 0)
        {
            return;
        }

        using var block = new MemoryStream((count / 4) + 256);
        block.Write(Header, 0, Header.Length);
        using (var deflate = new DeflateStream(block, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(data, 0, count);
        }

        WriteNumber(block, Crc(data, count));
        WriteNumber(block, (uint)count);
        block.Position = SizeOffset;
        WriteNumber(block, (uint)block.Length);
        destination.Write(block.GetBuffer(), 0, (int)block.Length);
    }

    /// <summary>
    /// Reads the block at the stream's position.
    /// </summary>
    /// <param name="source">The stream; left after the block when one was read.</param>
    /// <returns>The block's data, or <see langword="null"/> when no whole and undamaged block starts here.</returns>
    public static byte[]? Read(Stream source)
    {
        if (ReadHeader(source) is not { } rest)
        {
            return null;
        }

        var body = new byte[rest];
        if (!TryRead(source, body, body.Length))
        {
            return null;
        }

        // No block is empty; a length of 0 with its checksum of 0 is an end that never reached the disk.
        var length = Number(body, body.Length - 4);
        if (length is 0 or > MaxLength)
        {
            return null;
        }

        // The bits that say where the compressed data ends are in no checksum. With one of them wrong other readers go on into
        // the trailer. Nothing can go on with these bytes: they are no block of deflate, and in a block they give more data.
        var crc = Number(body, body.Length - TrailerLength);
        for (var i = body.Length - TrailerLength; i < body.Length; i++)
        {
            body[i] = 0xFF;
        }

        try
        {
            var data = new byte[length];
            using var compressed = new MemoryStream(body);
            using var deflate = new DeflateStream(compressed, CompressionMode.Decompress);
            return TryRead(deflate, data, data.Length)
                && Crc(data, data.Length) == crc
                && deflate.ReadByte() < 0 // the data ends here for other readers too
                    ? data
                    : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Goes past the block at the stream's position without reading its data, which is therefore not checked.
    /// </summary>
    /// <param name="source">The stream; left after the block when there is one.</param>
    /// <returns><see langword="false"/> when no block of a possible size starts here.</returns>
    internal static bool Skip(Stream source)
    {
        if (ReadHeader(source) is not { } rest)
        {
            return false;
        }

        source.Position += rest;
        return true;
    }

    /// <summary>
    /// Looks for the next whole block, past whatever is damaged before it.
    /// </summary>
    /// <param name="source">The stream; its position is not kept.</param>
    /// <param name="from">Where to start looking.</param>
    /// <returns>Where the block starts, or -1 when there is none.</returns>
    public static long Find(
        Stream source,
        long from)
    {
        var bytes = new byte[64 * 1024];
        while (true)
        {
            source.Position = from;
            var count = ReadUpTo(source, bytes, bytes.Length);
            for (var i = 0; i + HeaderLength <= count; i++)
            {
                if (!IsHeader(bytes, i))
                {
                    continue;
                }

                source.Position = from + i;
                if (Read(source) is not null)
                {
                    return from + i;
                }
            }

            if (count < bytes.Length)
            {
                return -1;
            }

            // The last bytes again: a header may lie across the two parts.
            from += count - HeaderLength + 1;
        }
    }

    /// <summary>
    /// Whether a block's header is in bytes, whatever the block's size.
    /// </summary>
    /// <param name="bytes">The bytes.</param>
    /// <param name="start">Where it starts; at least <see cref="HeaderLength"/> bytes follow.</param>
    /// <returns><see langword="true"/> for a block of this format.</returns>
    internal static bool IsHeader(
        byte[] bytes,
        int start = 0)
    {
        for (var i = 0; i < SizeOffset; i++)
        {
            if (bytes[start + i] != Header[i])
            {
                return false;
            }
        }

        return true;
    }

    // How many bytes of the block at the stream's position follow its header; null when no block of a possible size starts here.
    private static long? ReadHeader(Stream source)
    {
        var header = new byte[HeaderLength];
        if (!TryRead(source, header, HeaderLength) || !IsHeader(header))
        {
            return null;
        }

        var rest = Number(header, SizeOffset) - (long)HeaderLength;
        return rest <= TrailerLength || rest > MaxLength || rest > source.Length - source.Position ? null : rest;
    }

    private static bool TryRead(
        Stream source,
        byte[] bytes,
        int count) => ReadUpTo(source, bytes, count) == count;

    private static int ReadUpTo(
        Stream source,
        byte[] bytes,
        int count)
    {
        var read = 0;
        while (read < count)
        {
            var now = source.Read(bytes, read, count - read);
            if (now == 0)
            {
                break;
            }

            read += now;
        }

        return read;
    }

    private static void WriteNumber(
        Stream destination,
        uint value)
    {
        destination.WriteByte((byte)value);
        destination.WriteByte((byte)(value >> 8));
        destination.WriteByte((byte)(value >> 16));
        destination.WriteByte((byte)(value >> 24));
    }

    private static uint Number(
        byte[] bytes,
        int offset) =>
        bytes[offset] | ((uint)bytes[offset + 1] << 8) | ((uint)bytes[offset + 2] << 16) | ((uint)bytes[offset + 3] << 24);

    private static uint Crc(
        byte[] data,
        int count)
    {
        var crc = 0xFFFFFFFFu;
        for (var i = 0; i < count; i++)
        {
            crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        }

        return ~crc;
    }

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (var i = 0u; i < 256; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            }

            table[i] = value;
        }

        return table;
    }
}
