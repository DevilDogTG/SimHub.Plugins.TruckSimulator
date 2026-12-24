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
        var header = new byte[HeaderLength];
        if (!TryRead(source, header, HeaderLength) || !IsHeader(header))
        {
            return null;
        }

        var size = Number(header, SizeOffset);
        var rest = size - (long)HeaderLength;
        if (rest <= TrailerLength || rest > source.Length - source.Position)
        {
            return null;
        }

        var body = new byte[rest];
        if (!TryRead(source, body, body.Length))
        {
            return null;
        }

        var length = Number(body, body.Length - 4);
        if (length > int.MaxValue / 4)
        {
            return null;
        }

        try
        {
            var data = new byte[length];
            using var compressed = new MemoryStream(body, 0, body.Length - TrailerLength);
            using var deflate = new DeflateStream(compressed, CompressionMode.Decompress);
            return TryRead(deflate, data, data.Length) && Crc(data, data.Length) == Number(body, body.Length - TrailerLength)
                ? data
                : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether bytes start with a block's header, whatever its size.
    /// </summary>
    /// <param name="bytes">The bytes, at least <see cref="HeaderLength"/>.</param>
    /// <returns><see langword="true"/> for a block of this format.</returns>
    internal static bool IsHeader(byte[] bytes)
    {
        for (var i = 0; i < SizeOffset; i++)
        {
            if (bytes[i] != Header[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryRead(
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
                return false;
            }

            read += now;
        }

        return true;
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
