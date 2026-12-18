using System;

namespace DevDogs.TruckSimulator.Core.GameFiles;

/// <summary>
/// BC7 block decoding, as Direct3D 11 specifies it ("BC7 Format", "BC7 Format Mode Reference", Microsoft Learn). The
/// partition and anchor tables are the format's fixed data (as in Microsoft's DirectXTex, MIT). Copied from Navigation
/// Dash's <c>GameFiles/Textures</c> (1.30.4) for company logos (docs/adr/ADR-0015).
/// </summary>
internal static class Bc7
{
    // Per mode: subsets, partition bits, rotation bits, index selector bits, colour bits, alpha bits,
    // P-bit per endpoint, P-bit per subset, index bits, second index bits.
    private static readonly int[,] Modes =
    {
        { 3, 4, 0, 0, 4, 0, 1, 0, 3, 0 },
        { 2, 6, 0, 0, 6, 0, 0, 1, 3, 0 },
        { 3, 6, 0, 0, 5, 0, 0, 0, 2, 0 },
        { 2, 6, 0, 0, 7, 0, 1, 0, 2, 0 },
        { 1, 0, 2, 1, 5, 6, 0, 0, 2, 3 },
        { 1, 0, 2, 0, 7, 8, 0, 0, 2, 2 },
        { 1, 0, 0, 0, 7, 7, 1, 0, 4, 0 },
        { 2, 6, 0, 0, 5, 5, 1, 0, 2, 0 },
    };

    private static readonly int[] Weights2 = [0, 21, 43, 64];
    private static readonly int[] Weights3 = [0, 9, 18, 27, 37, 46, 55, 64];
    private static readonly int[] Weights4 = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];

    // Subset of texels 0..15 (row by row) for each 2-subset partition.
    private static readonly string[] Partition2 =
    [
        "0011001100110011",
        "0001000100010001",
        "0111011101110111",
        "0001001100110111",
        "0000000100010011",
        "0011011101111111",
        "0001001101111111",
        "0000000100110111",
        "0000000000010011",
        "0011011111111111",
        "0000000101111111",
        "0000000000010111",
        "0001011111111111",
        "0000000011111111",
        "0000111111111111",
        "0000000000001111",
        "0000100011101111",
        "0111000100000000",
        "0000000010001110",
        "0111001100010000",
        "0011000100000000",
        "0000100011001110",
        "0000000010001100",
        "0111001100110001",
        "0011000100010000",
        "0000100010001100",
        "0110011001100110",
        "0011011001101100",
        "0001011111101000",
        "0000111111110000",
        "0111000110001110",
        "0011100110011100",
        "0101010101010101",
        "0000111100001111",
        "0101101001011010",
        "0011001111001100",
        "0011110000111100",
        "0101010110101010",
        "0110100101101001",
        "0101101010100101",
        "0111001111001110",
        "0001001111001000",
        "0011001001001100",
        "0011101111011100",
        "0110100110010110",
        "0011110011000011",
        "0110011010011001",
        "0000011001100000",
        "0100111001000000",
        "0010011100100000",
        "0000001001110010",
        "0000010011100100",
        "0110110010010011",
        "0011011011001001",
        "0110001110011100",
        "0011100111000110",
        "0110110011001001",
        "0110001100111001",
        "0111111010000001",
        "0001100011100111",
        "0000111100110011",
        "0011001111110000",
        "0010001011101110",
        "0100010001110111",
    ];

    // Subset of texels 0..15 for each 3-subset partition.
    private static readonly string[] Partition3 =
    [
        "0011001102212222",
        "0001001122112221",
        "0000200122112211",
        "0222002200110111",
        "0000000011221122",
        "0011001100220022",
        "0022002211111111",
        "0011001122112211",
        "0000000011112222",
        "0000111111112222",
        "0000111122222222",
        "0012001200120012",
        "0112011201120112",
        "0122012201220122",
        "0011011211221222",
        "0011200122002220",
        "0001001101121122",
        "0111001120012200",
        "0000112211221122",
        "0022002200221111",
        "0111011102220222",
        "0001000122212221",
        "0000001101220122",
        "0000110022102210",
        "0122012200110000",
        "0012001211222222",
        "0110122112210110",
        "0000011012211221",
        "0022110211020022",
        "0110011020022222",
        "0011012201220011",
        "0000200022112221",
        "0000000211221222",
        "0222002200120011",
        "0011001200220222",
        "0120012001200120",
        "0000111122220000",
        "0120120120120120",
        "0120201212010120",
        "0011220011220011",
        "0011112222000011",
        "0101010122222222",
        "0000000021212121",
        "0022112200221122",
        "0022001100220011",
        "0220122102201221",
        "0101222222220101",
        "0000212121212121",
        "0101010101012222",
        "0222011102220111",
        "0002111200021112",
        "0000211221122112",
        "0222011101110222",
        "0002111211120002",
        "0110011001102222",
        "0000000021122112",
        "0110011022222222",
        "0022001100110022",
        "0022112211220022",
        "0000000000002112",
        "0002000100020001",
        "0222122202221222",
        "0101222222222222",
        "0111201122012220",
    ];

    // Anchor texel of subset 1 (2 subsets), of subsets 1 and 2 (3 subsets); subset 0's is texel 0.
    private static readonly int[] Anchor2 = [15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2, 15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6, 6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15];
    private static readonly int[] Anchor3First = [3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3, 3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15, 8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15, 3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3];
    private static readonly int[] Anchor3Second = [15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8, 15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8, 15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8, 15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8];

    /// <summary>
    /// Decodes one 16-byte block into 16 RGBA pixels (row by row).
    /// </summary>
    /// <param name="source">The texture's bytes.</param>
    /// <param name="offset">Where the block starts.</param>
    /// <param name="rgba">64 bytes for the pixels.</param>
    public static void DecodeBlock(
        byte[] source,
        int offset,
        byte[] rgba)
    {
        var bits = new Bits(source, offset);
        var mode = 0;
        while (mode < 8 && bits.Read(1) == 0)
        {
            mode++;
        }

        if (mode == 8)
        {
            Array.Clear(rgba, 0, 64); // reserved mode: transparent black, as the hardware returns
            return;
        }

        int subsets = Modes[mode, 0], colorBits = Modes[mode, 4], alphaBits = Modes[mode, 5];
        int endpointP = Modes[mode, 6], subsetP = Modes[mode, 7], indexBits = Modes[mode, 8], index2Bits = Modes[mode, 9];
        var partition = bits.Read(Modes[mode, 1]);
        var rotation = bits.Read(Modes[mode, 2]);
        var selector = bits.Read(Modes[mode, 3]);

        var endpoints = new int[subsets * 2, 4];
        for (var c = 0; c < 3; c++)
        {
            for (var e = 0; e < subsets * 2; e++)
            {
                endpoints[e, c] = bits.Read(colorBits);
            }
        }

        if (alphaBits > 0)
        {
            for (var e = 0; e < subsets * 2; e++)
            {
                endpoints[e, 3] = bits.Read(alphaBits);
            }
        }

        if (endpointP != 0)
        {
            for (var e = 0; e < subsets * 2; e++)
            {
                var p = bits.Read(1);
                for (var c = 0; c < 4; c++)
                {
                    endpoints[e, c] = (endpoints[e, c] << 1) | p;
                }
            }
        }

        if (subsetP != 0)
        {
            for (var s = 0; s < subsets; s++)
            {
                var p = bits.Read(1);
                for (var e = 2 * s; e < (2 * s) + 2; e++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        endpoints[e, c] = (endpoints[e, c] << 1) | p;
                    }
                }
            }
        }

        var colorPrecision = colorBits + endpointP + subsetP;
        var alphaPrecision = alphaBits == 0 ? 0 : alphaBits + endpointP;
        for (var e = 0; e < subsets * 2; e++)
        {
            for (var c = 0; c < 3; c++)
            {
                endpoints[e, c] = Expand(endpoints[e, c], colorPrecision);
            }

            endpoints[e, 3] = alphaBits == 0 ? 255 : Expand(endpoints[e, 3], alphaPrecision);
        }

        var subsetOf = new int[16];
        var anchor = new int[3];
        if (subsets == 2)
        {
            var row = Partition2[partition];
            for (var t = 0; t < 16; t++)
            {
                subsetOf[t] = row[t] - '0';
            }

            anchor[1] = Anchor2[partition];
        }
        else if (subsets == 3)
        {
            var row = Partition3[partition];
            for (var t = 0; t < 16; t++)
            {
                subsetOf[t] = row[t] - '0';
            }

            anchor[1] = Anchor3First[partition];
            anchor[2] = Anchor3Second[partition];
        }

        var index = new int[16];
        for (var t = 0; t < 16; t++)
        {
            index[t] = bits.Read(indexBits - (t == anchor[subsetOf[t]] ? 1 : 0));
        }

        var index2 = new int[16];
        if (index2Bits > 0)
        {
            for (var t = 0; t < 16; t++)
            {
                index2[t] = bits.Read(index2Bits - (t == 0 ? 1 : 0));
            }
        }

        for (var t = 0; t < 16; t++)
        {
            var e0 = 2 * subsetOf[t];
            int colorIndex = index[t], colorIndexBits = indexBits, alphaIndex = index[t], alphaIndexBits = indexBits;
            if (index2Bits > 0)
            {
                if (selector == 0)
                {
                    alphaIndex = index2[t];
                    alphaIndexBits = index2Bits;
                }
                else
                {
                    colorIndex = index2[t];
                    colorIndexBits = index2Bits;
                }
            }

            var o = t * 4;
            for (var c = 0; c < 3; c++)
            {
                rgba[o + c] = Interpolate(endpoints[e0, c], endpoints[e0 + 1, c], colorIndex, colorIndexBits);
            }

            rgba[o + 3] = Interpolate(endpoints[e0, 3], endpoints[e0 + 1, 3], alphaIndex, alphaIndexBits);
            if (rotation != 0)
            {
                var swap = o + rotation - 1; // 1: red, 2: green, 3: blue swaps with alpha
                (rgba[swap], rgba[o + 3]) = (rgba[o + 3], rgba[swap]);
            }
        }
    }

    private static int Expand(
        int value,
        int precision)
    {
        value <<= 8 - precision;
        return value | (value >> precision);
    }

    private static byte Interpolate(
        int e0,
        int e1,
        int index,
        int bits)
    {
        var w = bits switch { 2 => Weights2[index], 3 => Weights3[index], _ => Weights4[index] };
        return (byte)((((64 - w) * e0) + (w * e1) + 32) >> 6);
    }

    /// <summary>
    /// The block's 128 bits, read least significant first.
    /// </summary>
    /// <param name="source">The texture's bytes.</param>
    /// <param name="offset">Where the block starts.</param>
    private sealed class Bits(
        byte[] source,
        int offset)
    {
        private readonly ulong _low = BitConverter.ToUInt64(source, offset);
        private readonly ulong _high = BitConverter.ToUInt64(source, offset + 8);
        private int _at;

        /// <summary>
        /// Reads the next bits.
        /// </summary>
        /// <param name="count">How many.</param>
        /// <returns>Their value, the first bit lowest.</returns>
        public int Read(int count)
        {
            var value = 0;
            for (var i = 0; i < count; i++, _at++)
            {
                var bit = _at < 64 ? (_low >> _at) & 1 : (_high >> (_at - 64)) & 1;
                value |= (int)bit << i;
            }

            return value;
        }
    }
}
