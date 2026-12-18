using System;
using System.IO;
using System.Text;

namespace DevDogs.TruckSimulator.Core.GameFiles;

/// <summary>
/// A texture's largest image (mip 0), its rows packed tightly, in its DXGI format. Copied from Navigation Dash's
/// <c>GameFiles/Textures</c> (1.30.4) for company logos (docs/adr/ADR-0015).
/// </summary>
internal sealed class Texture
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Texture"/> class.
    /// </summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <param name="format">The pixel format.</param>
    /// <param name="mipCount">How many mip levels the texture has.</param>
    /// <param name="mip0">Mip 0's pixels.</param>
    public Texture(
        int width,
        int height,
        DxgiFormat format,
        int mipCount,
        byte[] mip0)
    {
        Width = width;
        Height = height;
        Format = format;
        MipCount = mipCount;
        Mip0 = mip0 ?? throw new ArgumentNullException(nameof(mip0));
    }

    /// <summary>Gets the width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the height in pixels.</summary>
    public int Height { get; }

    /// <summary>Gets the pixel format.</summary>
    public DxgiFormat Format { get; }

    /// <summary>Gets how many mip levels the texture has (only mip 0 is kept).</summary>
    public int MipCount { get; }

    /// <summary>Gets mip 0's pixels: rows of <see cref="TextureLayout.RowBytes"/>, no padding.</summary>
    public byte[] Mip0 { get; }
}

/// <summary>
/// The DXGI formats game textures use (values as in <c>DXGI_FORMAT</c>).
/// </summary>
internal enum DxgiFormat
{
    /// <summary>Not known.</summary>
    Unknown = 0,

    /// <summary>8-bit RGBA.</summary>
    R8G8B8A8Unorm = 28,

    /// <summary>8-bit RGBA, sRGB.</summary>
    R8G8B8A8UnormSrgb = 29,

    /// <summary>8-bit red and green.</summary>
    R8G8Unorm = 49,

    /// <summary>8-bit red.</summary>
    R8Unorm = 61,

    /// <summary>BC1.</summary>
    BC1Unorm = 71,

    /// <summary>BC1, sRGB.</summary>
    BC1UnormSrgb = 72,

    /// <summary>BC2.</summary>
    BC2Unorm = 74,

    /// <summary>BC2, sRGB.</summary>
    BC2UnormSrgb = 75,

    /// <summary>BC3.</summary>
    BC3Unorm = 77,

    /// <summary>BC3, sRGB.</summary>
    BC3UnormSrgb = 78,

    /// <summary>BC4.</summary>
    BC4Unorm = 80,

    /// <summary>BC5.</summary>
    BC5Unorm = 83,

    /// <summary>8-bit BGRA.</summary>
    B8G8R8A8Unorm = 87,

    /// <summary>8-bit BGR, no alpha.</summary>
    B8G8R8X8Unorm = 88,

    /// <summary>8-bit BGRA, sRGB.</summary>
    B8G8R8A8UnormSrgb = 91,

    /// <summary>8-bit BGR, no alpha, sRGB.</summary>
    B8G8R8X8UnormSrgb = 93,

    /// <summary>BC6H.</summary>
    BC6HUf16 = 95,

    /// <summary>BC7.</summary>
    BC7Unorm = 98,

    /// <summary>BC7, sRGB.</summary>
    BC7UnormSrgb = 99,
}

/// <summary>
/// Bytes per row and per block of a texture format.
/// </summary>
internal static class TextureLayout
{
    /// <summary>
    /// Whether a format is block-compressed (4x4 pixel blocks).
    /// </summary>
    /// <param name="format">The format.</param>
    /// <returns><see langword="true"/> for BC formats.</returns>
    public static bool IsBlockCompressed(DxgiFormat format) => BlockBytes(format) > 0;

    /// <summary>
    /// Bytes per 4x4 block.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <returns>The bytes, or 0 for a format that is not block-compressed.</returns>
    public static int BlockBytes(DxgiFormat format) => format switch
    {
        DxgiFormat.BC1Unorm or DxgiFormat.BC1UnormSrgb or DxgiFormat.BC4Unorm => 8,
        DxgiFormat.BC2Unorm or DxgiFormat.BC2UnormSrgb or DxgiFormat.BC3Unorm or DxgiFormat.BC3UnormSrgb
            or DxgiFormat.BC5Unorm or DxgiFormat.BC6HUf16 or DxgiFormat.BC7Unorm or DxgiFormat.BC7UnormSrgb => 16,
        _ => 0,
    };

    /// <summary>
    /// Bytes per pixel of an uncompressed format.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <returns>The bytes.</returns>
    /// <exception cref="NotSupportedException">Another format.</exception>
    public static int PixelBytes(DxgiFormat format) => format switch
    {
        DxgiFormat.R8Unorm => 1,
        DxgiFormat.R8G8Unorm => 2,
        DxgiFormat.R8G8B8A8Unorm or DxgiFormat.R8G8B8A8UnormSrgb or DxgiFormat.B8G8R8A8Unorm or DxgiFormat.B8G8R8X8Unorm
            or DxgiFormat.B8G8R8A8UnormSrgb or DxgiFormat.B8G8R8X8UnormSrgb => 4,
        _ => throw new NotSupportedException($"Texture format {format} ({(int)format}) is not supported."),
    };

    /// <summary>
    /// Bytes in one row of pixels (or of 4x4 blocks), without padding.
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="width">The width in pixels.</param>
    /// <returns>The bytes.</returns>
    public static int RowBytes(
        DxgiFormat format,
        int width) => IsBlockCompressed(format) ? Math.Max(1, (width + 3) / 4) * BlockBytes(format) : width * PixelBytes(format);

    /// <summary>
    /// Rows of pixels (or of 4x4 blocks).
    /// </summary>
    /// <param name="format">The format.</param>
    /// <param name="height">The height in pixels.</param>
    /// <returns>The rows.</returns>
    public static int Rows(
        DxgiFormat format,
        int height) => IsBlockCompressed(format) ? Math.Max(1, (height + 3) / 4) : height;
}

/// <summary>
/// The <c>.tobj</c> file of archives other than HashFS v2: it names the <c>.dds</c> that holds the pixels.
/// </summary>
internal static class TobjFile
{
    /// <summary>
    /// The <c>.dds</c> path a <c>.tobj</c> names (no leading slash). Layout: 40 bytes of texture settings, the path's
    /// length u32 at byte 40, 4 bytes, then the path (usually absolute, <c>/material/...</c>).
    /// </summary>
    /// <param name="tobj">The <c>.tobj</c> file's bytes.</param>
    /// <param name="tobjPath">Its path, for a relative <c>.dds</c> path and messages.</param>
    /// <returns>The <c>.dds</c> path.</returns>
    /// <exception cref="InvalidDataException">The file is too short.</exception>
    public static string DdsPath(
        byte[] tobj,
        string tobjPath)
    {
        if (tobj is null)
        {
            throw new ArgumentNullException(nameof(tobj));
        }

        if (tobj.Length < 48)
        {
            throw new InvalidDataException($"{tobjPath}: .tobj too short.");
        }

        var length = (int)BitConverter.ToUInt32(tobj, 40);
        if (length < 0 || 48 + length > tobj.Length)
        {
            throw new InvalidDataException($"{tobjPath}: .tobj path past the end.");
        }

        var path = Encoding.UTF8.GetString(tobj, 48, length);
        if (path.StartsWith("/", StringComparison.Ordinal))
        {
            return path.Substring(1);
        }

        var slash = tobjPath.Replace('\\', '/').LastIndexOf('/');
        return slash < 0 ? path : tobjPath.Substring(0, slash + 1) + path;
    }

    /// <summary>
    /// Reads the texture a <c>.tobj</c> names from the same archive (HashFS v1, zip, folder).
    /// </summary>
    /// <param name="archive">The archive.</param>
    /// <param name="tobjPath">The <c>.tobj</c>'s path.</param>
    /// <returns>The texture, or <see langword="null"/> when the archive has no such <c>.tobj</c> or <c>.dds</c>.</returns>
    public static Texture? Read(
        IGameArchive archive,
        string tobjPath)
    {
        if (archive.ReadFile(tobjPath) is not { } tobj)
        {
            return null;
        }

        var dds = DdsPath(tobj, GamePath.Normalize(tobjPath));
        return archive.ReadFile(dds) is { } bytes ? DdsFile.Read(bytes, dds) : null;
    }
}

/// <summary>
/// Reads mip 0 of a <c>.dds</c> file (the DX10 header or the older DXT / BGRA ones).
/// </summary>
internal static class DdsFile
{
    /// <summary>
    /// Reads a <c>.dds</c> file's mip 0.
    /// </summary>
    /// <param name="dds">The file's bytes.</param>
    /// <param name="path">Its path, for messages.</param>
    /// <returns>The texture.</returns>
    /// <exception cref="InvalidDataException">Not a DDS file, or shorter than its mip 0.</exception>
    /// <exception cref="NotSupportedException">A pixel format this reader does not know.</exception>
    public static Texture Read(
        byte[] dds,
        string path)
    {
        if (dds is null)
        {
            throw new ArgumentNullException(nameof(dds));
        }

        if (dds.Length < 128 || Encoding.ASCII.GetString(dds, 0, 4) != "DDS ")
        {
            throw new InvalidDataException($"{path}: not a DDS file.");
        }

        var height = (int)BitConverter.ToUInt32(dds, 12);
        var width = (int)BitConverter.ToUInt32(dds, 16);
        var mipCount = Math.Max(1, (int)BitConverter.ToUInt32(dds, 28));
        var pixelFlags = BitConverter.ToUInt32(dds, 80);
        var fourCc = Encoding.ASCII.GetString(dds, 84, 4);
        var bitCount = BitConverter.ToUInt32(dds, 88);
        var redMask = BitConverter.ToUInt32(dds, 92);
        var dataStart = 128;
        DxgiFormat format;
        if ((pixelFlags & 0x4) != 0)
        {
            switch (fourCc)
            {
                case "DX10":
                    if (dds.Length < 148)
                    {
                        throw new InvalidDataException($"{path}: DDS DX10 header cut short.");
                    }

                    format = (DxgiFormat)BitConverter.ToUInt32(dds, 128);
                    dataStart = 148;
                    break;
                case "DXT1":
                    format = DxgiFormat.BC1Unorm;
                    break;
                case "DXT3":
                    format = DxgiFormat.BC2Unorm;
                    break;
                case "DXT5":
                    format = DxgiFormat.BC3Unorm;
                    break;
                case "ATI1":
                case "BC4U":
                    format = DxgiFormat.BC4Unorm;
                    break;
                case "ATI2":
                case "BC5U":
                    format = DxgiFormat.BC5Unorm;
                    break;
                default:
                    throw new NotSupportedException($"{path}: DDS FourCC '{fourCc}'.");
            }
        }
        else if (bitCount == 32)
        {
            format = redMask == 0x00ff0000 ? DxgiFormat.B8G8R8A8Unorm : DxgiFormat.R8G8B8A8Unorm;
        }
        else
        {
            throw new NotSupportedException($"{path}: DDS with {bitCount} bits per pixel.");
        }

        var bytes = (long)TextureLayout.RowBytes(format, width) * TextureLayout.Rows(format, height);
        if (dataStart + bytes > dds.Length)
        {
            throw new InvalidDataException($"{path}: DDS shorter than its mip 0.");
        }

        var pixels = new byte[bytes];
        Buffer.BlockCopy(dds, dataStart, pixels, 0, (int)bytes);
        return new Texture(width, height, format, mipCount, pixels);
    }
}
