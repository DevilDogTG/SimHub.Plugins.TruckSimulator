using System.Buffers.Binary;
using System.Text;
using DevDogs.TruckSimulator.GameData.Scs;

namespace DevDogs.TruckSimulator.Core.Tests.GameData;

/// <summary>
/// Pieces of game files for tests: map items, node records, PMG 0x15 models.
/// </summary>
internal static class GameFixtures
{
    /// <summary>
    /// A sign item (type 36): header, model token, node uid.
    /// </summary>
    public static byte[] SignItem(ulong uid, string token, float x, float y, float z, ulong node) =>
        Concat(ItemHeader(36, uid, x, y, z), Le(ScsToken.Encode(token)), Le(node), new byte[16]);

    /// <summary>
    /// A model item (type 5): header, model token, variant, look, parts, node uid.
    /// </summary>
    public static byte[] ModelItem(ulong uid, string token, float x, float y, float z, ulong node, int parts) =>
        Concat(ItemHeader(5, uid, x, y, z), Le(ScsToken.Encode(token)), new byte[16], BitConverter.GetBytes(parts), new byte[8 * parts], Le(node), new byte[8]);

    /// <summary>
    /// <c>u32 type | u64 uid | f32 kdop_min[5] | f32 kdop_max[5] | u32 flags | u8 view_distance</c>, with the bounding box
    /// centred on the position.
    /// </summary>
    public static byte[] ItemHeader(uint type, ulong uid, float x, float y, float z)
    {
        var header = new byte[57];
        BinaryPrimitives.WriteUInt32LittleEndian(header, type);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(4), uid);
        float[] min = [x - 1, y - 1, z - 1, 0, 0];
        float[] max = [x + 1, y + 1, z + 1, 0, 0];
        for (var i = 0; i < 5; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(header.AsSpan(12 + i * 4), min[i]);
            BinaryPrimitives.WriteSingleLittleEndian(header.AsSpan(32 + i * 4), max[i]);
        }

        return header;
    }

    /// <summary>
    /// A node record: <c>u64 uid | i32 position×256 [3] | f32 quaternion w,x,y,z</c>.
    /// </summary>
    public static byte[] NodeRecord(ulong uid, double x, double y, double z, float w, float qy)
    {
        var record = new byte[36];
        BinaryPrimitives.WriteUInt64LittleEndian(record, uid);
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(8), (int)Math.Round(x * 256));
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(12), (int)Math.Round(y * 256));
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(16), (int)Math.Round(z * 256));
        BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(20), w);
        BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(28), qy);
        return record;
    }

    /// <summary>
    /// A PMG 0x15 with its locator table <paramref name="gap"/> bytes after the header.
    /// </summary>
    public static byte[] Pmg(int gap, params (string Name, string? Hookup, float W, float Y)[] locators)
    {
        const int header = 112;
        var strings = new MemoryStream();
        var table = new byte[locators.Length * 44];
        for (var i = 0; i < locators.Length; i++)
        {
            var entry = table.AsSpan(i * 44);
            BinaryPrimitives.WriteUInt64LittleEndian(entry, ScsToken.Encode(locators[i].Name));
            BinaryPrimitives.WriteSingleLittleEndian(entry[20..], 1f);
            BinaryPrimitives.WriteSingleLittleEndian(entry[24..], locators[i].W);
            BinaryPrimitives.WriteSingleLittleEndian(entry[32..], locators[i].Y);
            var hookupAt = -1;
            if (locators[i].Hookup is { } hookup)
            {
                hookupAt = (int)strings.Length;
                strings.Write(Encoding.ASCII.GetBytes(hookup + "\0"));
            }

            BinaryPrimitives.WriteInt32LittleEndian(entry[40..], hookupAt);
        }

        var pmg = new byte[header + gap + table.Length + strings.Length];
        pmg[0] = 0x15;
        "gmP"u8.CopyTo(pmg.AsSpan(1));
        BinaryPrimitives.WriteInt32LittleEndian(pmg.AsSpan(20), locators.Length);
        BinaryPrimitives.WriteInt32LittleEndian(pmg.AsSpan(80), header + gap);
        BinaryPrimitives.WriteInt32LittleEndian(pmg.AsSpan(88), header + gap + table.Length);
        table.CopyTo(pmg.AsSpan(header + gap));
        strings.ToArray().CopyTo(pmg.AsSpan(header + gap + table.Length));
        return pmg;
    }

    public static byte[] Le(ulong value) => BitConverter.GetBytes(value);

    public static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}
