using System.IO.Compression;
using System.Text;
using DevDogs.TruckSimulator.Core.GameFiles;
using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;
using DevDogs.TruckSimulator.Core.Tests.GameData;

namespace DevDogs.TruckSimulator.Core.Tests.Jobs;

public sealed class ModCompanyNamesTests : IDisposable
{
    private const string RenameTreeEt = "company_permanent: company.permanent.tree_et\n{\n\tname: \"Binderholz\"\n\tsort_name: \"binderholz\"\n}\n";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ddts-mods-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];

    public ModCompanyNamesTests()
    {
        Directory.CreateDirectory(ProfileFolder);
        Directory.CreateDirectory(ModFolder);
        Directory.CreateDirectory(GameFolder);
    }

    private string Documents => Path.Combine(_root, "Documents");

    private string ProfileFolder => Path.Combine(Documents, "Euro Truck Simulator 2", "profiles", "4A6F65");

    private string ModFolder => Path.Combine(Documents, "Euro Truck Simulator 2", "mod");

    private string GameFolder => Path.Combine(_root, "Library", "steamapps", "common", "Euro Truck Simulator 2");

    private string WorkshopFolder => Path.Combine(_root, "Library", "steamapps", "workshop", "content", "227300");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private static string Company(
        string token,
        string name) => $"company_permanent: company.permanent.{token}\n{{\n\tname: \"{name}\"\n}}\n";

    private void Profile(params string[] mods)
    {
        var text = new StringBuilder("SiiNunit\n{\nuser_profile : _nameless.1 {\n");
        text.Append($" active_mods: {mods.Length}\n");
        for (var i = 0; i < mods.Length; i++)
        {
            text.Append($" active_mods[{i}]: \"{mods[i]}\"\n");
        }

        text.Append("}\n}\n");
        File.WriteAllBytes(Path.Combine(ProfileFolder, "profile.sii"), SaveJobFileTests.Encrypt(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static void Zip(
        string path,
        params (string Path, string Text)[] files)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in files)
        {
            using var stream = zip.CreateEntry(name).Open();
            var bytes = Encoding.UTF8.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }
    }

    private ModCompanyNameSource Source(string? version = "1.62.4.2") =>
        new(() => ProfileFolder, _ => GameFolder, _ => version, _log.Add, Documents);

    [Fact]
    public void ActiveMods_Parse_InIndexOrder_PackageAndName()
    {
        var mods = ActiveMods.Parse(
            "SiiNunit\n{\nuser_profile : x {\n active_mods: 3\n active_mods[1]: \"drivedog_world_v2.0.2|DriveDogs: World\"\n" +
            " active_mods[0]: \"mod_workshop_package.00000000C9E00D47|Steam Workshop item 3386903879\"\n active_mods[2]: \"bare\"\n}\n}\n");

        mods.Should().Equal(
            new ActiveMod("mod_workshop_package.00000000C9E00D47", "Steam Workshop item 3386903879"),
            new ActiveMod("drivedog_world_v2.0.2", "DriveDogs: World"),
            new ActiveMod("bare", ""));
        mods[0].WorkshopId.Should().Be(3386903879UL);
        mods[1].WorkshopId.Should().BeNull();
        mods[2].Label.Should().Be("bare");
    }

    [Fact]
    public void ActiveMods_Read_EncryptedProfile()
    {
        Profile("a|A", "b|B");

        ActiveMods.Read(ProfileFolder).Select(m => m.Package).Should().Equal("a", "b");
        ActiveMods.Read(Path.Combine(_root, "none")).Should().BeEmpty();
    }

    [Theory]
    [InlineData("1.62.*", "1.62.4.2", true)]
    [InlineData("1.62", "1.62.0.0", true)]
    [InlineData("1.62", "1.62.4.2", false)]
    [InlineData("1.61.*", "1.62.4.2", false)]
    [InlineData("*", "1.62.4.2", true)]
    public void VersionMatches(
        string pattern,
        string version,
        bool expected) => ModLocator.VersionMatches(pattern, version).Should().Be(expected);

    [Fact]
    public void ChoosePackage_ByVersion_ElseTheOneWithout()
    {
        const string sii = "SiiNunit\n{\npackage_version_info : .old\n{\n\tpackage_name: \"old\"\n\tcompatible_versions[]: \"1.61.*\"\n}\n" +
            "package_version_info : .new\n{\n\tpackage_name: \"new\"\n\tcompatible_versions[]: \"1.62.*\"\n}\n" +
            "package_version_info : .universal\n{\n\tpackage_name: \"universal\"\n}\n}\n";

        ModLocator.ChoosePackage(sii, "1.62.4.2").Should().Be("new");
        ModLocator.ChoosePackage(sii, "1.63.0.1").Should().Be("universal");
        ModLocator.ChoosePackage(sii, null).Should().Be("universal");
        ModLocator.ChoosePackage("SiiNunit\n{\n}\n", "1.62.4.2").Should().BeNull();
    }

    [Fact]
    public void WorkshopFolder_TheGamesLibrary()
    {
        ModLocator.WorkshopFolder(TruckGame.Ets2, GameFolder).Should().Be(WorkshopFolder);
        ModLocator.WorkshopFolder(TruckGame.Ats, Path.Combine(_root, "Games", "ATS")).Should().BeNull("not in a Steam library");
        ModLocator.LocalFolder(TruckGame.Ets2, Documents).Should().Be(ModFolder);
    }

    [Fact]
    public void Locate_LocalScsOrZip_WorkshopPackage()
    {
        File.WriteAllText(Path.Combine(ModFolder, "local.scs"), "x");
        File.WriteAllText(Path.Combine(ModFolder, "zipped.zip"), "x");
        var item = Path.Combine(WorkshopFolder, "3386903879");
        Directory.CreateDirectory(item);
        File.WriteAllText(Path.Combine(item, "versions.sii"), "SiiNunit\n{\npackage_version_info : .universal\n{\n\tpackage_name: \"universal\"\n}\n}\n");
        File.WriteAllText(Path.Combine(item, "universal.zip"), "x");

        ModLocator.Locate(new ActiveMod("local", ""), ModFolder, WorkshopFolder, null).Path.Should().Be(Path.Combine(ModFolder, "local.scs"));
        ModLocator.Locate(new ActiveMod("zipped", ""), ModFolder, WorkshopFolder, null).Path.Should().Be(Path.Combine(ModFolder, "zipped.zip"));
        ModLocator.Locate(new ActiveMod("mod_workshop_package.00000000C9E00D47", ""), ModFolder, WorkshopFolder, "1.62.4.2")
            .Path.Should().Be(Path.Combine(item, "universal.zip"));
        ModLocator.Locate(new ActiveMod("gone", ""), ModFolder, WorkshopFolder, null).Problem.Should().Contain("not in");
        ModLocator.Locate(new ActiveMod("mod_workshop_package.0000000000000001", ""), ModFolder, WorkshopFolder, null)
            .Problem.Should().Contain("not in");
    }

    [Fact]
    public void Refresh_ModRenamesACompany_ItsName()
    {
        Zip(Path.Combine(ModFolder, "world.scs"), ("def/company/tree_et.sui", RenameTreeEt), ("manifest.sii", "SiiNunit\n{\n}\n"));
        Profile("world|World");
        var source = Source();

        source.Names(TruckGame.Ets2).Should().BeEmpty("nothing is read before the first refresh");
        source.Refresh(TruckGame.Ets2);

        source.Names(TruckGame.Ets2).Should().Equal(new Dictionary<string, string> { ["tree_et"] = "Binderholz" });
        source.Names(TruckGame.Ats).Should().BeEmpty();
        _log.Should().ContainSingle().Which.Should().Be("Company names from the profile's mods: 1 active; World 1.");
    }

    [Fact]
    public void Refresh_TwoModsNameOneCompany_TheLastActiveModWins()
    {
        // profile.sii lists the mods in load order: active_mods[0] is the bottom of Mod Manager's list, the last one
        // the top (the owner's profile, game.log.txt's [mods] Active lines and the mounts all agree).
        Zip(Path.Combine(ModFolder, "top.scs"), ("def/company/tree_et.sui", Company("tree_et", "Top")));
        Zip(Path.Combine(ModFolder, "below.zip"), ("def/company.below.sii", Company("tree_et", "Below") + Company("posped", "Posped Below")));
        Profile("below|Below mod", "top|Top mod");
        var source = Source();

        source.Refresh(TruckGame.Ets2);

        source.Names(TruckGame.Ets2).Should().Equal(new Dictionary<string, string> { ["tree_et"] = "Top", ["posped"] = "Posped Below" });
        _log.Should().ContainSingle().Which.Should().Be("Company names from the profile's mods: 2 active; Below mod 2, Top mod 1.");
    }

    [Fact]
    public void Refresh_LocalisedName_FromTheModsTexts_UnknownKeyLeftOut()
    {
        Zip(
            Path.Combine(ModFolder, "real.scs"),
            ("def/company/tree_et.sui", Company("tree_et", "@@cn_tree_et@@")),
            ("def/company/posped.sui", Company("posped", "@@cn_missing@@")),
            ("locale/en_us/local_module.sii", "SiiNunit\n{\nlocalization_db : .localization\n{\n\tkey[]: \"cn_tree_et\"\n\tval[]: \"Binderholz\"\n}\n}\n"));
        Profile("real|Real");
        var source = Source();

        source.Refresh(TruckGame.Ets2);

        source.Names(TruckGame.Ets2).Should().Equal(new Dictionary<string, string> { ["tree_et"] = "Binderholz" });
    }

    [Fact]
    public void Refresh_WorkshopItem_FromItsPackage()
    {
        var item = Path.Combine(WorkshopFolder, "3386903879");
        Directory.CreateDirectory(item);
        File.WriteAllText(Path.Combine(item, "versions.sii"), "SiiNunit\n{\npackage_version_info : .universal\n{\n\tpackage_name: \"universal\"\n}\n}\n");
        Zip(Path.Combine(item, "universal.zip"), ("def/company/tree_et.sui", RenameTreeEt));
        Profile("mod_workshop_package.00000000C9E00D47|Steam Workshop item 3386903879");
        var source = Source();

        source.Refresh(TruckGame.Ets2);

        source.Names(TruckGame.Ets2)["tree_et"].Should().Be("Binderholz");
    }

    [Fact]
    public void Refresh_NothingChanged_NotReadAgain_AModChanged_ReadAgain()
    {
        var mod = Path.Combine(ModFolder, "world.scs");
        Zip(mod, ("def/company/tree_et.sui", RenameTreeEt));
        Profile("world|World", "gone|Gone");
        var source = Source();

        source.Refresh(TruckGame.Ets2);
        source.Refresh(TruckGame.Ets2);
        _log.Should().ContainSingle().Which.Should().EndWith($"; World 1; not read: Gone (not in {ModFolder}).");

        File.Delete(mod);
        Zip(mod, ("def/company/tree_et.sui", Company("tree_et", "Tree renamed")));
        File.SetLastWriteTimeUtc(mod, DateTime.UtcNow.AddMinutes(1));
        source.Refresh(TruckGame.Ets2);

        _log.Should().HaveCount(2);
        source.Names(TruckGame.Ets2)["tree_et"].Should().Be("Tree renamed");
    }

    [Fact]
    public void Refresh_ModNotAnArchive_Said_OthersStillRead()
    {
        File.WriteAllText(Path.Combine(ModFolder, "broken.scs"), "not an archive");
        Zip(Path.Combine(ModFolder, "world.scs"), ("def/company/tree_et.sui", RenameTreeEt));
        Profile("broken|Broken", "world|World");
        var source = Source();

        source.Refresh(TruckGame.Ets2);

        source.Names(TruckGame.Ets2).Should().ContainKey("tree_et");
        _log.Should().ContainSingle().Which.Should().Contain("not read: Broken (").And.Contain("neither HashFS nor zip");
    }

    [Fact]
    public void Refresh_NoProfile_NotRead_NoProfileSii_NoMods()
    {
        new ModCompanyNameSource(() => null, _ => null, _ => null, _log.Add, Documents).Refresh(TruckGame.Ets2).Should().BeFalse();
        _log.Should().BeEmpty();

        var source = Source();
        source.Refresh(TruckGame.Ets2).Should().BeTrue();
        source.Names(TruckGame.Ets2).Should().BeEmpty();
        _log.Should().ContainSingle().Which.Should().Be("Company names from the profile's mods: 0 active, none names a company.");
    }

    [Fact]
    public void Refresh_BinaryProfile_SaidOnceNotThrown_NotCurrent()
    {
        File.WriteAllBytes(Path.Combine(ProfileFolder, "profile.sii"), Encoding.ASCII.GetBytes("BSII\u0002\0\0\0"));
        var source = Source();

        source.Refresh(TruckGame.Ets2).Should().BeFalse();
        source.Refresh(TruckGame.Ets2).Should().BeFalse();

        _log.Should().ContainSingle().Which.Should().Contain("not read (InvalidDataException: profile.sii is binary SII.)");
    }

    [Fact]
    public void Refresh_ProfileSavedAgain_SameMods_NotReadAgain()
    {
        Zip(Path.Combine(ModFolder, "world.scs"), ("def/company/tree_et.sui", RenameTreeEt));
        Profile("world|World");
        var source = Source();
        source.Refresh(TruckGame.Ets2);

        Profile("world|World");
        File.SetLastWriteTimeUtc(Path.Combine(ProfileFolder, "profile.sii"), DateTime.UtcNow.AddMinutes(5));
        source.Refresh(TruckGame.Ets2).Should().BeTrue();

        _log.Should().ContainSingle("the game writes profile.sii with every save; the mods did not change");
    }

    [Fact]
    public void Refresh_ProfileBeingWritten_StillRead()
    {
        Zip(Path.Combine(ModFolder, "world.scs"), ("def/company/tree_et.sui", RenameTreeEt));
        Profile("world|World");
        using var writer = new FileStream(Path.Combine(ProfileFolder, "profile.sii"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        var source = Source();

        source.Refresh(TruckGame.Ets2).Should().BeTrue();

        source.Names(TruckGame.Ets2).Should().ContainKey("tree_et");
    }

    [Fact]
    public void Refresh_DamagedHashFs_OnlyThatModLeftOut()
    {
        var damaged = new byte[20];
        Encoding.ASCII.GetBytes("SCS#").CopyTo(damaged, 0);
        BitConverter.GetBytes((ushort)1).CopyTo(damaged, 4);
        Encoding.ASCII.GetBytes("CITY").CopyTo(damaged, 8);
        BitConverter.GetBytes(0x0FFFFFFFu).CopyTo(damaged, 12); // an entry table larger than any array
        File.WriteAllBytes(Path.Combine(ModFolder, "damaged.scs"), damaged);
        Zip(Path.Combine(ModFolder, "world.scs"), ("def/company/tree_et.sui", RenameTreeEt));
        Profile("damaged|Damaged", "world|World");
        var source = Source();

        source.Refresh(TruckGame.Ets2).Should().BeTrue();

        source.Names(TruckGame.Ets2).Should().ContainKey("tree_et");
        _log.Should().ContainSingle().Which.Should().Contain("not read: Damaged (");
    }

    [Fact]
    public void ActiveMods_EscapedName_Decoded()
    {
        var mods = ActiveMods.Parse("active_mods[0]: \"caf\\xc3\\xa9_mod|Caf\\xc3\\xa9 \\\"best\\\"\"\n");

        mods.Should().Equal(new ActiveMod("caf\u00e9_mod", "Caf\u00e9 \"best\""));
    }

    [Fact]
    public void ChoosePackage_InformationalUnitSkipped()
    {
        const string sii = "SiiNunit\n{\npackage_version_info : .info.upgrade.older.game.versions\n{\n\tpackage_name: \"unsupported_version\"\n" +
            "\tinformational: true\n}\npackage_version_info : .universal\n{\n\tpackage_name: \"universal\"\n}\n}\n";

        ModLocator.ChoosePackage(sii, null).Should().Be("universal");
    }

    [Fact]
    public void GameArchive_Open_EveryKind_ReadsTheCompanyFile()
    {
        var v1 = Path.Combine(_root, "v1.scs");
        HashFsV1Writer.Write(v1, new Dictionary<string, byte[]> { ["def/company/tree_et.sui"] = Encoding.UTF8.GetBytes(RenameTreeEt) }, salt: 7);
        var v2 = Path.Combine(_root, "v2.scs");
        HashFsV2Writer.Write(v2, new Dictionary<string, (byte[] Data, bool Zlib)>
        {
            ["def/company/tree_et.sui"] = (Encoding.UTF8.GetBytes(RenameTreeEt), true),
        });
        var zip = Path.Combine(_root, "mod.zip");
        Zip(zip, ("def/company/tree_et.sui", RenameTreeEt));
        var folder = Path.Combine(_root, "folder");
        Directory.CreateDirectory(Path.Combine(folder, "def", "company"));
        File.WriteAllText(Path.Combine(folder, "def", "company", "tree_et.sui"), RenameTreeEt);

        foreach (var (path, kind) in new[] { (v1, typeof(HashFsV1Archive)), (v2, typeof(HashFsV2Archive)), (zip, typeof(ZipGameArchive)), (folder, typeof(FolderGameArchive)) })
        {
            using var archive = GameArchive.Open(path);
            archive.Should().BeOfType(kind);
            archive.ListFiles("def/company").Should().Equal(new[] { "tree_et.sui" }, path);
            ModCompanyNameSource.FromArchive(archive).Should().Equal(new Dictionary<string, string> { ["tree_et"] = "Binderholz" });
            archive.ReadFileStart("def/company/tree_et.sui", 17).Should().Equal(Encoding.UTF8.GetBytes("company_permanent"));
            archive.FileExists("def/company/none.sui").Should().BeFalse();
        }
    }

    [Fact]
    public void CompanyUnits_Resolve()
    {
        var texts = new Dictionary<string, string> { ["a"] = "Alpha" };

        CompanyUnits.Resolve("@@a@@", texts).Should().Be("Alpha");
        CompanyUnits.Resolve("@@a@@ Logistics", texts).Should().Be("Alpha Logistics");
        CompanyUnits.Resolve("@@b@@", texts).Should().BeNull();
        CompanyUnits.Resolve("Plain", texts).Should().Be("Plain");
        CompanyUnits.Resolve("  ", texts).Should().BeNull();
    }
}

/// <summary>
/// Writes a small HashFS v1 archive: a folder entry for each folder (its names, sub-folders with <c>*</c>), files
/// stored plain.
/// </summary>
internal static class HashFsV1Writer
{
    public static void Write(
        string path,
        IReadOnlyDictionary<string, byte[]> files,
        ushort salt = 0)
    {
        var folders = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal) { [""] = new(StringComparer.Ordinal) };
        foreach (var file in files.Keys)
        {
            var parts = file.Split('/');
            for (var i = 0; i < parts.Length; i++)
            {
                var parent = string.Join("/", parts.Take(i));
                if (!folders.TryGetValue(parent, out var names))
                {
                    names = new SortedSet<string>(StringComparer.Ordinal);
                    folders[parent] = names;
                }

                names.Add(i == parts.Length - 1 ? parts[i] : "*" + parts[i]);
            }
        }

        var entries = files.Select(f => (Path: f.Key, Data: f.Value, Folder: false))
            .Concat(folders.Select(f => (Path: f.Key, Data: Encoding.UTF8.GetBytes(string.Join("\n", f.Value)), Folder: true)))
            .ToList();
        using var output = new MemoryStream();
        output.Write(new byte[20], 0, 20);
        var offsets = new List<long>();
        foreach (var entry in entries)
        {
            offsets.Add(output.Position);
            output.Write(entry.Data, 0, entry.Data.Length);
        }

        var table = output.Position;
        for (var i = 0; i < entries.Count; i++)
        {
            var hashed = salt == 0 ? entries[i].Path : salt.ToString(System.Globalization.CultureInfo.InvariantCulture) + entries[i].Path;
            output.Write(BitConverter.GetBytes(CityHash.Hash64(hashed)), 0, 8);
            output.Write(BitConverter.GetBytes((ulong)offsets[i]), 0, 8);
            output.Write(BitConverter.GetBytes(entries[i].Folder ? 1u : 0u), 0, 4);
            output.Write(BitConverter.GetBytes(0u), 0, 4);
            output.Write(BitConverter.GetBytes((uint)entries[i].Data.Length), 0, 4);
            output.Write(BitConverter.GetBytes((uint)entries[i].Data.Length), 0, 4);
        }

        var bytes = output.ToArray();
        Encoding.ASCII.GetBytes("SCS#").CopyTo(bytes, 0);
        BitConverter.GetBytes((ushort)1).CopyTo(bytes, 4);
        BitConverter.GetBytes(salt).CopyTo(bytes, 6);
        Encoding.ASCII.GetBytes("CITY").CopyTo(bytes, 8);
        BitConverter.GetBytes((uint)entries.Count).CopyTo(bytes, 12);
        BitConverter.GetBytes((uint)table).CopyTo(bytes, 16);
        File.WriteAllBytes(path, bytes);
    }
}
