using System.IO.Compression;
using System.Text;
using DevDogs.TruckSimulator.Core.GameFiles;

namespace DevDogs.TruckSimulator.Core.Tests.GameData;

public sealed class TextureTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ddts-textures-" + Guid.NewGuid().ToString("N"));

    public TextureTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void Bc1_FullRangeWhite()
    {
        // c0 = white (0xffff), c1 = black, every index 0: white, not 248/252/248.
        var rgba = TextureImage.ToRgba(new Texture(4, 4, DxgiFormat.BC1Unorm, 1, [0xff, 0xff, 0x00, 0x00, 0, 0, 0, 0]));
        rgba.Should().OnlyContain(b => b == 255);
    }

    [Fact]
    public void Bc3_Alpha()
    {
        // alpha a0 = 255, a1 = 0, index 1 for every pixel: alpha 0; colour white.
        byte[] alpha = [255, 0, 0x49, 0x92, 0x24, 0x49, 0x92, 0x24];
        byte[] colour = [0xff, 0xff, 0x00, 0x00, 0, 0, 0, 0];
        var rgba = TextureImage.ToRgba(new Texture(4, 4, DxgiFormat.BC3Unorm, 1, [.. alpha, .. colour]));
        Enumerable.Range(0, 16).Select(p => rgba[(p * 4) + 3]).Should().OnlyContain(a => a == 0);
        rgba[0].Should().Be(255);
    }

    [Fact]
    public void Bc7_Mode6White_ReservedModeTransparent()
    {
        // mode 6 (bits 0-6: 0000001), every endpoint and P-bit 1, every index 0: opaque white.
        var white = new byte[16];
        white[0] = 0xC0;
        for (var i = 1; i < 8; i++)
        {
            white[i] = 0xff;
        }

        white[8] = 0x01;
        TextureImage.ToRgba(new Texture(4, 4, DxgiFormat.BC7UnormSrgb, 1, white)).Should().OnlyContain(b => b == 255);
        TextureImage.ToRgba(new Texture(4, 4, DxgiFormat.BC7Unorm, 1, new byte[16])).Should().OnlyContain(b => b == 0);
    }

    [Fact]
    public void OneAndTwoChannels_Opaque()
    {
        TextureImage.ToRgba(new Texture(2, 1, DxgiFormat.R8Unorm, 1, [10, 200])).Should().Equal(10, 0, 0, 255, 200, 0, 0, 255);
        TextureImage.ToRgba(new Texture(2, 1, DxgiFormat.R8G8Unorm, 1, [10, 20, 30, 40])).Should().Equal(10, 20, 0, 255, 30, 40, 0, 255);
    }

    [Fact]
    public void ShortPixels_InvalidData_UnknownFormat_NotSupported()
    {
        ((Action)(() => TextureImage.ToRgba(new Texture(4, 4, DxgiFormat.BC1Unorm, 1, [1, 2])))).Should().Throw<InvalidDataException>();
        ((Action)(() => TextureImage.ToRgba(new Texture(1, 1, DxgiFormat.BC6HUf16, 1, new byte[16])))).Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void Png_SizeAndPixels()
    {
        var png = TextureImage.ToPng(new Texture(2, 1, DxgiFormat.B8G8R8A8Unorm, 1, [1, 2, 3, 4, 5, 6, 7, 8]));

        png.Take(4).Should().Equal(0x89, 0x50, 0x4e, 0x47);
        ((png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19]).Should().Be(2);
        ((png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23]).Should().Be(1);

        // IDAT starts after the 8-byte signature and the 25-byte IHDR chunk.
        var length = (png[33] << 24) | (png[34] << 16) | (png[35] << 8) | png[36];
        using var z = new ZLibStream(new MemoryStream(png, 41, length), CompressionMode.Decompress);
        var raw = new MemoryStream();
        z.CopyTo(raw);
        raw.ToArray().Should().Equal(0, 3, 2, 1, 4, 7, 6, 5, 8);
    }

    [Fact]
    public void HashFsV2_ImageEntry_ReadAndListed_NotAFile()
    {
        var path = Path.Combine(_root, "base.scs");
        HashFsV2Writer.Write(
            path,
            new Dictionary<string, (byte[] Data, bool Zlib)> { ["material/ui/a.mat"] = ([1], false) },
            textures: new Dictionary<string, (int, int, DxgiFormat, byte[])> { ["material/ui/a.tobj"] = (2, 2, DxgiFormat.R8G8B8A8Unorm, Enumerable.Range(0, 16).Select(i => (byte)i).ToArray()) });
        using var archive = HashFsV2Archive.Open(path);

        archive.TextureExists("material/ui/a.tobj").Should().BeTrue();
        archive.FileExists("material/ui/a.tobj").Should().BeFalse("a HashFS v2 texture is an image entry");
        archive.TextureExists("material/ui/a.mat").Should().BeFalse();
        archive.ListFiles("material/ui").Should().BeEquivalentTo("a.mat", "a.tobj");
        var texture = archive.ReadTexture("material/ui/a.tobj")!;
        (texture.Width, texture.Height, texture.Format).Should().Be((2, 2, DxgiFormat.R8G8B8A8Unorm));
        texture.Mip0.Should().Equal(Enumerable.Range(0, 16).Select(i => (byte)i));
        archive.ReadTexture("material/ui/none.tobj").Should().BeNull();
    }

    [Fact]
    public void TobjNamesADds_ReadFromTheSameArchive_MountStackTopWins()
    {
        var game = Path.Combine(_root, "base.scs");
        HashFsV2Writer.Write(
            game,
            new Dictionary<string, (byte[] Data, bool Zlib)>(),
            textures: new Dictionary<string, (int, int, DxgiFormat, byte[])> { ["material/ui/logo.tobj"] = (1, 1, DxgiFormat.R8G8B8A8Unorm, [1, 1, 1, 1]) });
        var mod = Path.Combine(_root, "mod.zip");
        using (var zip = ZipFile.Open(mod, ZipArchiveMode.Create))
        {
            Add(zip, "material/ui/logo.tobj", Tobj("logo.dds"));
            Add(zip, "material/ui/logo.dds", Dds(1, 1, [10, 20, 30, 40]));
        }

        using var stack = new MountStack();
        stack.Mount(GameArchive.Open(game));
        stack.ReadTexture("material/ui/logo.tobj")!.Mip0.Should().Equal(1, 1, 1, 1);
        var modArchive = GameArchive.Open(mod);
        stack.Mount(modArchive);

        stack.TextureOwner("material/ui/logo.tobj").Should().BeSameAs(modArchive);
        var texture = stack.ReadTexture("material/ui/logo.tobj")!;
        texture.Format.Should().Be(DxgiFormat.B8G8R8A8Unorm);
        TextureImage.ToRgba(texture).Should().Equal(30, 20, 10, 40);
        stack.Unmount().Should().BeSameAs(modArchive);
        stack.ReadTexture("material/ui/logo.tobj")!.Mip0.Should().Equal(1, 1, 1, 1);
        modArchive.Dispose();
        stack.Unmount().Dispose();
        ((Action)(() => stack.Unmount())).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Tobj_TooShort_InvalidData_Dds_Dx10AndDxt()
    {
        ((Action)(() => TobjFile.DdsPath(new byte[10], "x.tobj"))).Should().Throw<InvalidDataException>();
        TobjFile.DdsPath(Tobj("/material/a.dds"), "material/ui/x.tobj").Should().Be("material/a.dds");

        var dxt5 = Dds(4, 4, new byte[16]);
        BitConverter.GetBytes(0x4u).CopyTo(dxt5, 80);
        Encoding.ASCII.GetBytes("DXT5").CopyTo(dxt5, 84);
        DdsFile.Read(dxt5, "a.dds").Format.Should().Be(DxgiFormat.BC3Unorm);

        var dx10 = new byte[148 + 16];
        Dds(4, 4, []).CopyTo(dx10, 0);
        BitConverter.GetBytes(0x4u).CopyTo(dx10, 80);
        Encoding.ASCII.GetBytes("DX10").CopyTo(dx10, 84);
        BitConverter.GetBytes(98u).CopyTo(dx10, 128);
        DdsFile.Read(dx10, "a.dds").Format.Should().Be(DxgiFormat.BC7Unorm);

        ((Action)(() => DdsFile.Read(Dds(4, 4, [1]), "a.dds"))).Should().Throw<InvalidDataException>();
        ((Action)(() => DdsFile.Read(new byte[200], "a.dds"))).Should().Throw<InvalidDataException>();
    }

    private static void Add(
        ZipArchive zip,
        string name,
        byte[] data)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(data, 0, data.Length);
    }

    private static byte[] Tobj(string dds)
    {
        var path = Encoding.UTF8.GetBytes(dds);
        var tobj = new byte[48 + path.Length];
        BitConverter.GetBytes((uint)path.Length).CopyTo(tobj, 40);
        path.CopyTo(tobj, 48);
        return tobj;
    }

    private static byte[] Dds(
        int width,
        int height,
        byte[] bgra)
    {
        var dds = new byte[128 + bgra.Length];
        Encoding.ASCII.GetBytes("DDS ").CopyTo(dds, 0);
        BitConverter.GetBytes((uint)height).CopyTo(dds, 12);
        BitConverter.GetBytes((uint)width).CopyTo(dds, 16);
        BitConverter.GetBytes(1u).CopyTo(dds, 28);
        BitConverter.GetBytes(0x41u).CopyTo(dds, 80);
        BitConverter.GetBytes(32u).CopyTo(dds, 88);
        BitConverter.GetBytes(0x00ff0000u).CopyTo(dds, 92);
        bgra.CopyTo(dds, 128);
        return dds;
    }
}
