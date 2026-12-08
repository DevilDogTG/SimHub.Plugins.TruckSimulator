using System.Buffers.Binary;
using System.Text;
using DevDogs.TruckSimulator.GameData.Cameras;
using DevDogs.TruckSimulator.GameData.Files;
using DevDogs.TruckSimulator.GameData.Scs;

namespace DevDogs.TruckSimulator.Core.Tests.GameData;

/// <summary>
/// The camera scan through <see cref="IGameFiles"/>: reading the start of each model, and one pass over each sector.
/// </summary>
public sealed class CameraScanTests : IDisposable
{
    private readonly DirectoryInfo _game = Directory.CreateTempSubdirectory("ddtruck-scan-");

    public void Dispose() => _game.Delete(recursive: true);

    [Fact]
    public void TryRead_WholeFile_ReadsLikeRead()
    {
        var pmg = Pmg(0, ("speedcam", "speedcam.20", 0f, 1f), ("light", null, 1f, 0f));

        PmgLocators.TryRead(pmg).Should().Equal(PmgLocators.Read(pmg));
    }

    [Fact]
    public void TryRead_LocatorsPastTheBytes_IsNull()
    {
        var pmg = Pmg(0, ("speedcam", "speedcam.20", 0f, 1f));

        PmgLocators.TryRead(pmg.Take(120).ToArray()).Should().BeNull("the locator table is cut");
        PmgLocators.TryRead(pmg.Take(pmg.Length - 3).ToArray()).Should().BeNull("the hookup name is cut");
        PmgLocators.TryRead(Encoding.ASCII.GetBytes(new string('x', 200))).Should().BeNull("not a PMG 0x15 header");
    }

    [Fact]
    public void Find_LocatorsPastTheFirstBytes_ReadsTheWholeModel()
    {
        GameSetup(("sign.far", "model/sign/far"), ("sign.near", "model/sign/near"));
        WriteModel("model/sign/far.pmg", Pmg(20_000, ("speedcam", "speedcam.20", 0f, 1f)));
        WriteModel("model/sign/near.pmg", Pmg(0, ("speedcam", "speedcam.20", 1f, 0f)));
        using var files = new FolderGameFiles(_game.FullName);

        var scan = CameraModels.Find(files);

        scan.ModelsRead.Should().Be(2);
        scan.Cameras.Select(c => (c.Model, c.Direction)).Should().Equal(("model/sign/far", 0.0), ("model/sign/near", 180.0));
    }

    [Fact]
    public void Find_ModelNotPmg15WithoutCameraHookup_IsSkipped()
    {
        GameSetup(("sign.old", "model/sign/old"));
        WriteModel("model/sign/old.pmg", Encoding.ASCII.GetBytes("an older model format without hookups"));
        using var files = new FolderGameFiles(_game.FullName);

        var scan = CameraModels.Find(files);

        scan.ModelsRead.Should().Be(1);
        scan.Cameras.Should().BeEmpty();
    }

    [Fact]
    public void Find_ModelNotPmg15NamingACameraHookup_Throws()
    {
        GameSetup(("sign.odd", "model/sign/odd"));
        WriteModel("model/sign/odd.pmg", Encoding.ASCII.GetBytes("an older model format with speedcam.20 in it"));
        using var files = new FolderGameFiles(_game.FullName);

        var find = () => CameraModels.Find(files);

        find.Should().Throw<InvalidOperationException>().WithMessage("Not a PMG 0x15 file.");
    }

    [Fact]
    public void MapFind_SignInAuxNodeInBase_FindsTheCameraWithItsFacing()
    {
        var model = new CameraModel("model/sign/cam_ch", [new PlacingUnit("sign.cam_1", MapCameras.SignItemType)], 0.0);
        var other = new CameraModel("model/sign/cam_x", [new PlacingUnit("model.cam_1", MapCameras.ModelItemType)], 0.0);
        const ulong node = 0x1111_2222_3333_4444;
        var aux = Concat(new byte[13], SignItem(0xA1, "cam_1", 100, 5, 200, node), new byte[7]);

        // Node heading 90 degrees: yaw -90 about +Y.
        var @base = Concat(new byte[3], NodeRecord(node, 100, 5, 200, MathF.Cos(-MathF.PI / 4), MathF.Sin(-MathF.PI / 4)));
        WriteMap("sec+0000+0000.aux", aux);
        WriteMap("sec+0000+0000.base", @base);
        WriteMap("sec+0000+0000.data", SignItem(0xB2, "cam_1", 1, 1, 1, node));
        using var files = new FolderGameFiles(_game.FullName);

        var cameras = MapCameras.Find(files, "map/europe", [model, other]);

        cameras.Should().Equal(new MapCamera(0xA1, 100, 5, 200, "sign.cam_1", "cam_ch", "sec+0000+0000", 90.0));
    }

    [Fact]
    public void MapFind_ModelItemWithParts_ReadsTheNodeAfterTheParts()
    {
        var trap = new CameraModel("model/sign/police_sc", [new PlacingUnit("model.225", MapCameras.ModelItemType)], null, CameraKind.Trap);
        var camera = new CameraModel("model/sign/pole", [new PlacingUnit("model.nm_474", MapCameras.ModelItemType)], 180.0);
        const ulong node = 0x5555_6666_7777_8888;
        WriteMap("sec-0001+0002.base", Concat(
            ModelItem(0xC3, "225", -10, 0, 20, node, parts: 2),
            ModelItem(0xC4, "nm_474", 300, 0, 400, node, parts: 0),
            NodeRecord(node, 300, 0, 400, 1f, 0f)));
        using var files = new FolderGameFiles(_game.FullName);

        var cameras = MapCameras.Find(files, "map/europe", [trap, camera]);

        cameras.Should().Equal(
            new MapCamera(0xC3, -10, 0, 20, "model.225", "police_sc", "sec-0001+0002", null, CameraKind.Trap),
            new MapCamera(0xC4, 300, 0, 400, "model.nm_474", "pole", "sec-0001+0002", 180.0));
    }

    [Fact]
    public void MapFind_SameUidInAuxAndBase_KeepsTheAuxOne()
    {
        var model = new CameraModel("model/sign/cam", [new PlacingUnit("sign.cam_1", MapCameras.SignItemType)], null);
        WriteMap("sec+0000+0000.aux", SignItem(0xA1, "cam_1", 1, 2, 3, 0));
        WriteMap("sec+0000+0000.base", SignItem(0xA1, "cam_1", 7, 8, 9, 0));
        using var files = new FolderGameFiles(_game.FullName);

        var cameras = MapCameras.Find(files, "map/europe", [model]);

        cameras.Should().ContainSingle().Which.X.Should().Be(1);
    }

    [Fact]
    public void SectorFiles_GroupsAuxAndBaseBySector()
    {
        MapCameras.SectorFiles(["sec+0001+0000.base", "sec+0000+0000.base", "sec+0000+0000.aux", "sec+0000+0000.data", "europe.mbd"])
            .Should().Equal(("sec+0000+0000", true, true), ("sec+0001+0000", false, true));
    }

    [Fact]
    public void MetaJson_LaysOutTheMetadataAsTheEmbeddedListsHaveIt()
    {
        // The ATS list's meta was written by DataTools with System.Text.Json (WriteIndented, relaxed escaping).
        var cameras = Enumerable.Range(0, 5).Select(i => Camera(i, CameraKind.Camera))
            .Concat(Enumerable.Range(5, 16).Select(i => Camera(i, CameraKind.Trap)))
            .ToList();
        var core = typeof(DevDogs.TruckSimulator.Core.Radar.CameraDatabase).Assembly;
        var name = core.GetManifestResourceNames().Single(n => n.Replace('\\', '/') == "DevDogs.TruckSimulator.Radar/ats/camera_db.meta.json");
        using var embedded = core.GetManifestResourceStream(name)!;
        var expected = new StreamReader(embedded).ReadToEnd().Replace("\r\n", "\n");

        CameraDatabaseFile.MetaJson(CameraDatabaseFile.Meta("ats", "1.61.3.1", cameras)).Should().Be(expected);
    }

    [Fact]
    public void MetaJson_EscapesQuotesBackslashesAndControlCharacters()
    {
        var json = CameraDatabaseFile.MetaJson([new("path", "C:\\Games\\\"ETS2\"\n\u0001")]);

        json.Should().Be("{\n  \"path\": \"C:\\\\Games\\\\\\\"ETS2\\\"\\n\\u0001\"\n}\n");
    }

    private static MapCamera Camera(int i, CameraKind kind) => new((ulong)i, 0, 0, 0, "u", "m", "s", null, kind);

    /// <summary>
    /// A sign item (type 36): header, model token, node uid.
    /// </summary>
    private static byte[] SignItem(ulong uid, string token, float x, float y, float z, ulong node) =>
        Concat(ItemHeader(36, uid, x, y, z), Le(ScsToken.Encode(token)), Le(node), new byte[16]);

    /// <summary>
    /// A model item (type 5): header, model token, variant, look, parts, node uid.
    /// </summary>
    private static byte[] ModelItem(ulong uid, string token, float x, float y, float z, ulong node, int parts) =>
        Concat(ItemHeader(5, uid, x, y, z), Le(ScsToken.Encode(token)), new byte[16], BitConverter.GetBytes(parts), new byte[8 * parts], Le(node), new byte[8]);

    /// <summary>
    /// <c>u32 type | u64 uid | f32 kdop_min[5] | f32 kdop_max[5] | u32 flags | u8 view_distance</c>, with the bounding box
    /// centred on the position.
    /// </summary>
    private static byte[] ItemHeader(uint type, ulong uid, float x, float y, float z)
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
    private static byte[] NodeRecord(ulong uid, double x, double y, double z, float w, float qy)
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
    private static byte[] Pmg(int gap, params (string Name, string? Hookup, float W, float Y)[] locators)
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

    private static byte[] Le(ulong value) => BitConverter.GetBytes(value);

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    /// <summary>
    /// The hookup file and a <c>def/world/sign.sii</c> placing the given models.
    /// </summary>
    private void GameSetup(params (string Unit, string Model)[] units)
    {
        Directory.CreateDirectory(Path.Combine(_game.FullName, "unit", "hookup"));
        Directory.CreateDirectory(Path.Combine(_game.FullName, "def", "world"));
        File.WriteAllText(Path.Combine(_game.FullName, "unit", "hookup", "speed_camera.sii"), "SiiNunit\n{\nspeed_camera: speedcam.20\n{\n}\n}\n");
        var sii = new StringBuilder("SiiNunit\n{\n");
        foreach (var (unit, model) in units)
        {
            sii.Append($"sign_model : {unit}\n{{\n\tmodel_desc: \"/{model}.pmd\"\n}}\n");
        }

        File.WriteAllText(Path.Combine(_game.FullName, "def", "world", "sign.sii"), sii.Append("}\n").ToString());
    }

    private void WriteModel(string path, byte[] content)
    {
        var full = Path.Combine(_game.FullName, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, content);
    }

    private void WriteMap(string name, byte[] content) => WriteModel("map/europe/" + name, content);
}
