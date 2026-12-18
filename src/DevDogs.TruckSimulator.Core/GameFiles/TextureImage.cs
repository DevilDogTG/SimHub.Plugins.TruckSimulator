using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DevDogs.TruckSimulator.Core.GameFiles;

/// <summary>
/// Texture pixels as 8-bit RGBA, and as PNG files. Copied from Navigation Dash's <c>GameFiles/Textures</c> (1.30.4) for
/// company logos (docs/adr/ADR-0015). 5- and 6-bit BC colours are widened by repeating their high bits, as Direct3D
/// does (white stays 255).
/// </summary>
internal static class TextureImage
{
    private delegate void BlockDecoder(byte[] source, int offset, byte[] block);

    /// <summary>
    /// Mip 0 as RGBA bytes (4 per pixel, rows top to bottom). Colour values are kept as stored (sRGB stays sRGB).
    /// </summary>
    /// <param name="texture">The texture.</param>
    /// <returns>The pixels.</returns>
    /// <exception cref="NotSupportedException">A format this decoder does not know.</exception>
    /// <exception cref="InvalidDataException">The pixel data is shorter than the size needs.</exception>
    public static byte[] ToRgba(Texture texture)
    {
        if (texture is null)
        {
            throw new ArgumentNullException(nameof(texture));
        }

        int w = texture.Width, h = texture.Height;
        var rgba = new byte[w * h * 4];
        var src = texture.Mip0;
        switch (texture.Format)
        {
            case DxgiFormat.B8G8R8A8Unorm:
            case DxgiFormat.B8G8R8A8UnormSrgb:
            case DxgiFormat.B8G8R8X8Unorm:
            case DxgiFormat.B8G8R8X8UnormSrgb:
                {
                    Need(texture, w * h * 4);
                    var opaque = texture.Format is DxgiFormat.B8G8R8X8Unorm or DxgiFormat.B8G8R8X8UnormSrgb;
                    for (var p = 0; p < w * h; p++)
                    {
                        rgba[p * 4] = src[(p * 4) + 2];
                        rgba[(p * 4) + 1] = src[(p * 4) + 1];
                        rgba[(p * 4) + 2] = src[p * 4];
                        rgba[(p * 4) + 3] = opaque ? (byte)255 : src[(p * 4) + 3];
                    }

                    break;
                }

            case DxgiFormat.R8G8B8A8Unorm:
            case DxgiFormat.R8G8B8A8UnormSrgb:
                Need(texture, rgba.Length);
                Buffer.BlockCopy(src, 0, rgba, 0, rgba.Length);
                break;

            // One or two channels: red (and green), blue 0, opaque.
            case DxgiFormat.R8Unorm:
            case DxgiFormat.R8G8Unorm:
                {
                    var channels = texture.Format == DxgiFormat.R8Unorm ? 1 : 2;
                    Need(texture, w * h * channels);
                    for (var p = 0; p < w * h; p++)
                    {
                        rgba[p * 4] = src[p * channels];
                        if (channels == 2)
                        {
                            rgba[(p * 4) + 1] = src[(p * 2) + 1];
                        }

                        rgba[(p * 4) + 3] = 255;
                    }

                    break;
                }

            case DxgiFormat.BC1Unorm:
            case DxgiFormat.BC1UnormSrgb:
                Blocks(texture, rgba, 8, (s, o, block) => Color(s, o, block, threeColour: true));
                break;
            case DxgiFormat.BC2Unorm:
            case DxgiFormat.BC2UnormSrgb:
                Blocks(texture, rgba, 16, (s, o, block) =>
                {
                    Color(s, o + 8, block, threeColour: false);
                    for (var i = 0; i < 16; i++)
                    {
                        var nibble = (s[o + (i / 2)] >> (4 * (i & 1))) & 0xf;
                        block[(i * 4) + 3] = (byte)(nibble * 17);
                    }
                });
                break;
            case DxgiFormat.BC3Unorm:
            case DxgiFormat.BC3UnormSrgb:
                Blocks(texture, rgba, 16, (s, o, block) =>
                {
                    Color(s, o + 8, block, threeColour: false);
                    Alpha(s, o, block);
                });
                break;
            case DxgiFormat.BC7Unorm:
            case DxgiFormat.BC7UnormSrgb:
                Blocks(texture, rgba, 16, Bc7.DecodeBlock);
                break;
            default:
                throw new NotSupportedException($"Texture format {texture.Format} ({(int)texture.Format}) cannot be decoded.");
        }

        return rgba;
    }

    /// <summary>
    /// Mip 0 as a PNG file (8-bit RGBA).
    /// </summary>
    /// <param name="texture">The texture.</param>
    /// <returns>The PNG file's bytes.</returns>
    public static byte[] ToPng(Texture texture) => Png(ToRgba(texture), texture.Width, texture.Height);

    /// <summary>
    /// A PNG file of RGBA pixels: no filtering, zlib-compressed.
    /// </summary>
    /// <param name="rgba">The pixels, 4 bytes each, rows top to bottom.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <returns>The PNG file's bytes.</returns>
    public static byte[] Png(
        byte[] rgba,
        int width,
        int height)
    {
        if (rgba is null)
        {
            throw new ArgumentNullException(nameof(rgba));
        }

        var raw = new byte[((width * 4) + 1) * height];
        for (var y = 0; y < height; y++)
        {
            Buffer.BlockCopy(rgba, y * width * 4, raw, (y * ((width * 4) + 1)) + 1, width * 4);
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a], 0, 8);
        var header = new byte[13];
        BigEndian(header, 0, (uint)width);
        BigEndian(header, 4, (uint)height);
        header[8] = 8; // bit depth
        header[9] = 6; // RGBA
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", Zlib(raw));
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Need(
        Texture texture,
        int bytes)
    {
        if (texture.Mip0.Length < bytes)
        {
            throw new InvalidDataException($"Texture {texture.Format} mip 0 is {texture.Mip0.Length} bytes, {texture.Width} x {texture.Height} needs {bytes}.");
        }
    }

    private static void Blocks(
        Texture t,
        byte[] rgba,
        int blockBytes,
        BlockDecoder decode)
    {
        var block = new byte[64];
        int blocksWide = Math.Max(1, (t.Width + 3) / 4), blocksHigh = Math.Max(1, (t.Height + 3) / 4);
        Need(t, blocksWide * blocksHigh * blockBytes);
        for (var by = 0; by < blocksHigh; by++)
        {
            for (var bx = 0; bx < blocksWide; bx++)
            {
                decode(t.Mip0, ((by * blocksWide) + bx) * blockBytes, block);
                for (var py = 0; py < 4; py++)
                {
                    var y = (by * 4) + py;
                    if (y >= t.Height)
                    {
                        break;
                    }

                    for (var px = 0; px < 4; px++)
                    {
                        var x = (bx * 4) + px;
                        if (x >= t.Width)
                        {
                            break;
                        }

                        Buffer.BlockCopy(block, ((py * 4) + px) * 4, rgba, ((y * t.Width) + x) * 4, 4);
                    }
                }
            }
        }
    }

    /// <summary>
    /// A BC1 colour block (also the colour half of BC2 / BC3, always four colours there).
    /// </summary>
    private static void Color(
        byte[] s,
        int o,
        byte[] block,
        bool threeColour)
    {
        int c0 = s[o] | (s[o + 1] << 8), c1 = s[o + 2] | (s[o + 3] << 8);
        var palette = new byte[16];
        Expand565(c0, palette, 0);
        Expand565(c1, palette, 4);
        palette[3] = palette[7] = 255;
        if (!threeColour || c0 > c1)
        {
            for (var k = 0; k < 3; k++)
            {
                palette[8 + k] = (byte)(((2 * palette[k]) + palette[4 + k] + 1) / 3);
                palette[12 + k] = (byte)((palette[k] + (2 * palette[4 + k]) + 1) / 3);
            }

            palette[11] = palette[15] = 255;
        }
        else
        {
            for (var k = 0; k < 3; k++)
            {
                palette[8 + k] = (byte)((palette[k] + palette[4 + k]) / 2);
            }

            palette[11] = 255;
            palette[12] = palette[13] = palette[14] = palette[15] = 0;
        }

        var indices = (uint)(s[o + 4] | (s[o + 5] << 8) | (s[o + 6] << 16) | (s[o + 7] << 24));
        for (var i = 0; i < 16; i++)
        {
            Buffer.BlockCopy(palette, (int)((indices >> (2 * i)) & 3) * 4, block, i * 4, 4);
        }
    }

    /// <summary>
    /// A BC3 interpolated alpha block into the alpha channel.
    /// </summary>
    private static void Alpha(
        byte[] s,
        int o,
        byte[] block)
    {
        int a0 = s[o], a1 = s[o + 1];
        var values = new int[8];
        values[0] = a0;
        values[1] = a1;
        if (a0 > a1)
        {
            for (var i = 1; i < 7; i++)
            {
                values[i + 1] = (((7 - i) * a0) + (i * a1) + 3) / 7;
            }
        }
        else
        {
            for (var i = 1; i < 5; i++)
            {
                values[i + 1] = (((5 - i) * a0) + (i * a1) + 2) / 5;
            }

            values[6] = 0;
            values[7] = 255;
        }

        ulong bits = 0;
        for (var i = 0; i < 6; i++)
        {
            bits |= (ulong)s[o + 2 + i] << (8 * i);
        }

        for (var i = 0; i < 16; i++)
        {
            block[(i * 4) + 3] = (byte)values[(int)((bits >> (3 * i)) & 7)];
        }
    }

    private static void Expand565(
        int c,
        byte[] p,
        int at)
    {
        int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
        p[at] = (byte)((r << 3) | (r >> 2));
        p[at + 1] = (byte)((g << 2) | (g >> 4));
        p[at + 2] = (byte)((b << 3) | (b >> 2));
    }

    private static byte[] Zlib(byte[] data)
    {
        using var output = new MemoryStream();
        output.WriteByte(0x78);
        output.WriteByte(0x9c);
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(data, 0, data.Length);
        }

        uint a = 1, b = 0;
        foreach (var x in data)
        {
            a = (a + x) % 65521;
            b = (b + a) % 65521;
        }

        var adler = new byte[4];
        BigEndian(adler, 0, (b << 16) | a);
        output.Write(adler, 0, 4);
        return output.ToArray();
    }

    private static void Chunk(
        Stream png,
        string type,
        byte[] data)
    {
        var length = new byte[4];
        BigEndian(length, 0, (uint)data.Length);
        png.Write(length, 0, 4);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        png.Write(typeBytes, 0, 4);
        png.Write(data, 0, data.Length);
        var crc = Crc32.Update(Crc32.Update(0xffffffff, typeBytes), data) ^ 0xffffffff;
        var crcBytes = new byte[4];
        BigEndian(crcBytes, 0, crc);
        png.Write(crcBytes, 0, 4);
    }

    private static void BigEndian(
        byte[] b,
        int at,
        uint v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    /// <summary>
    /// CRC-32 (PNG chunks).
    /// </summary>
    private static class Crc32
    {
        private static readonly uint[] Table = Build();

        /// <summary>
        /// Adds bytes to a running CRC.
        /// </summary>
        /// <param name="crc">The CRC so far.</param>
        /// <param name="data">The bytes.</param>
        /// <returns>The CRC.</returns>
        public static uint Update(
            uint crc,
            byte[] data)
        {
            foreach (var x in data)
            {
                crc = Table[(crc ^ x) & 0xff] ^ (crc >> 8);
            }

            return crc;
        }

        private static uint[] Build()
        {
            var table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                var c = n;
                for (var k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1;
                }

                table[n] = c;
            }

            return table;
        }
    }
}
