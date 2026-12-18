using System.IO.Compression;
using System.Text;
using DevDogs.TruckSimulator.Core.Companies;
using DevDogs.TruckSimulator.Core.GameFiles;
using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;
using DevDogs.TruckSimulator.Core.Tests.GameData;
using DevDogs.TruckSimulator.Core.Tests.Jobs;

namespace DevDogs.TruckSimulator.Core.Tests.Companies;

public sealed class CompanyDataTests : IDisposable
{
    private const string Version = "1.62.4.2";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ddts-companies-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];

    public CompanyDataTests()
    {
        Directory.CreateDirectory(ProfileFolder);
        Directory.CreateDirectory(ModFolder);
        Directory.CreateDirectory(GameFolder);

        // The game: tree_et and posped, tree_et with a logo; aport's logo .mat names a texture of another name.
        HashFsV2Writer.Write(
            Path.Combine(GameFolder, "base.scs"),
            new Dictionary<string, (byte[] Data, bool Zlib)>
            {
                ["def/company.sii"] = (Bytes("SiiNunit\n{\n@include \"company/tree_et.sui\"\n@include \"company/posped.sui\"\n}\n"), true),
                ["def/company.dlc_it.sii"] = (Bytes("SiiNunit\n{\n@include \"/def/company/aport.sui\"\n}\n"), true),
                ["def/company/tree_et.sui"] = (Bytes(Company("tree_et", "Tree-ET")), true),
                ["def/company/posped.sui"] = (Bytes(Company("posped", "Posped")), true),
                ["def/company/aport.sui"] = (Bytes(Company("aport", "Airport")), true),
                ["material/ui/company/small/tree_et.mat"] = (Bytes(Material("tree_et.tobj")), false),
                ["material/ui/company/small/aport.mat"] = (Bytes(Material("/material/ui/company/small/chicagoairport.tobj")), false),
            },
            textures: new Dictionary<string, (int, int, DxgiFormat, byte[])>
            {
                ["material/ui/company/small/tree_et.tobj"] = (2, 1, DxgiFormat.R8G8B8A8Unorm, [1, 2, 3, 255, 4, 5, 6, 255]),
                ["material/ui/company/small/chicagoairport.tobj"] = (1, 1, DxgiFormat.R8G8B8A8Unorm, [9, 9, 9, 255]),
            });
    }

    private string Documents => Path.Combine(_root, "Documents");

    private string ProfileFolder => Path.Combine(Documents, "Euro Truck Simulator 2", "profiles", "4A6F65");

    private string ModFolder => Path.Combine(Documents, "Euro Truck Simulator 2", "mod");

    private string GameFolder => Path.Combine(_root, "Library", "steamapps", "common", "Euro Truck Simulator 2");

    private string WorkshopFolder => Path.Combine(_root, "Library", "steamapps", "workshop", "content", "227300");

    private string StoreRoot => Path.Combine(_root, "Store");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void Refresh_ModRenamesACompany_SetBuiltStoredAndMerged()
    {
        Zip(Mod("world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")), ("manifest.sii", Manifest("DriveDogs: World", "2.0.2")));
        Profile("world|World");
        var data = Data();

        data.View(TruckGame.Ets2).State.Should().Be(CompanyDataState.None);
        Refresh(data).Should().BeTrue();

        var view = data.View(TruckGame.Ets2);
        view.State.Should().Be(CompanyDataState.Ready);
        view.Names.Should().Equal(new Dictionary<string, string> { ["tree_et"] = "Binderholz" });
        view.Mods.Should().Equal("DriveDogs: World 2.0.2");
        view.Packages.Should().Equal("world");
        view.Stamp.Should().NotBe("game");
        view.Problem.Should().BeNull();
        File.Exists(Path.Combine(StoreRoot, "ets2", "world", CompanyStore.SetFile)).Should().BeTrue();
        var entry = data.List(TruckGame.Ets2).Should().ContainSingle().Subject;
        entry.Should().BeEquivalentTo(new { Package = "world", DisplayName = "DriveDogs: World", Version = "2.0.2", Renamed = 1, Added = 0, Logos = 0, Status = CompanySetStatus.InUse });
        _log.Should().ContainSingle().Which.Should().StartWith("Company data (ets2): 1 active mods; DriveDogs: World 2.0.2 1; built DriveDogs: World 2.0.2 in ");
    }

    [Fact]
    public void Refresh_TwoModsChangeOneCompany_TheLastActiveModWins_ALowerModsLogoStays()
    {
        Zip(Mod("top"), ("def/company/tree_et.sui", Company("tree_et", "Top")));
        Zip(
            Mod("below"),
            ("def/company.below.sii", Company("tree_et", "Below") + Company("posped", "Posped Below")),
            ("material/ui/company/small/posped.mat", Material("posped.tobj")));
        ZipBytes(Mod("below"), ("material/ui/company/small/posped.tobj", Tobj("/material/ui/company/small/posped.dds")), ("material/ui/company/small/posped.dds", Dds(1, 1, [10, 20, 30, 255])));

        // profile.sii lists the mods in load order: active_mods[0] is the bottom of Mod Manager, the last one the top.
        Profile("below|Below mod", "top|Top mod");
        var data = Data();
        Refresh(data);

        data.View(TruckGame.Ets2).Names.Should().Equal(new Dictionary<string, string> { ["tree_et"] = "Top", ["posped"] = "Posped Below" });
        data.View(TruckGame.Ets2).Mods.Should().Equal("Below mod", "Top mod");
        Pixels(data.Logo(TruckGame.Ets2, "posped")!).Should().Equal(30, 20, 10, 255);

        Profile("top|Top mod", "below|Below mod");
        Refresh(data);
        data.View(TruckGame.Ets2).Names["tree_et"].Should().Be("Below");
        _log.Count(l => l.Contains("built")).Should().Be(1, "both sets were stored the first time");
    }

    [Fact]
    public void Refresh_LogoFromTheModsMat_AndFromATextureTheGamesMatNames()
    {
        // The mod's own .mat and texture for tree_et; for aport only the texture the game's .mat names.
        Zip(Mod("logos"), ("material/ui/company/small/tree_et.mat", Material("tree_et_real.tobj")));
        ZipBytes(
            Mod("logos"),
            ("material/ui/company/small/tree_et_real.tobj", Tobj("tree_et_real.dds")),
            ("material/ui/company/small/tree_et_real.dds", Dds(1, 1, [1, 1, 200, 255])),
            ("material/ui/company/small/chicagoairport.tobj", Tobj("/material/ui/company/small/chicagoairport.dds")),
            ("material/ui/company/small/chicagoairport.dds", Dds(1, 1, [50, 60, 70, 128])));
        Profile("logos|Logos");
        var data = Data();
        Refresh(data);

        var view = data.View(TruckGame.Ets2);
        view.Companies.Should().BeEquivalentTo(new[] { new MergedCompany("aport", null, false, true), new MergedCompany("tree_et", null, false, true) });
        view.Names.Should().BeEmpty("the mod renames nothing");
        Pixels(data.Logo(TruckGame.Ets2, "tree_et")!).Should().Equal(200, 1, 1, 255);
        Pixels(data.Logo(TruckGame.Ets2, "aport")!).Should().Equal(70, 60, 50, 128);
        data.Logo(TruckGame.Ets2, "posped").Should().BeNull("the game's own logos are not in the data");
    }

    [Fact]
    public void Refresh_OnlyIncludedFilesCount_AsTheGameLoadsThem()
    {
        // A .sui no definition file includes is not loaded by the game (a mod's file for a DLC file name the game no
        // longer uses); a mod's own definition file brings its includes.
        Zip(
            Mod("real"),
            ("def/company/posped.dlc_north.sui", Company("posped", "Not loaded")),
            ("def/company/gone_ru.sui", Company("gone_ru", "Not loaded either")),
            ("def/company.real.sii", "SiiNunit\n{\n@include \"company/real_new.sui\"\n}\n"),
            ("def/company/real_new.sui", Company("real_new", "Real New")),
            ("def/company/aport.sui", Company("aport", "Chicago Airport")));
        Profile("real|Real");
        var data = Data();
        Refresh(data);

        data.View(TruckGame.Ets2).Names.Should().Equal(new Dictionary<string, string> { ["aport"] = "Chicago Airport", ["real_new"] = "Real New" });
        data.View(TruckGame.Ets2).Companies.Single(c => c.Token == "real_new").Added.Should().BeTrue();
    }

    [Fact]
    public void Refresh_ModAddsACompany_Added()
    {
        Zip(Mod("sisl"), ("def/company.sisl.sii", Company("sislcustom", "SiSL Custom") + Company("posped", "Posped")));
        Profile("sisl|SiSL");
        var data = Data();
        Refresh(data);

        // posped is defined by the mod's own file with the game's name: kept (a higher mod's definition wins in the
        // game), not counted as renamed.
        data.View(TruckGame.Ets2).Companies.Should().Equal(
            new MergedCompany("posped", "Posped", false, false),
            new MergedCompany("sislcustom", "SiSL Custom", true, false));
        data.List(TruckGame.Ets2).Single().Should().BeEquivalentTo(new { Renamed = 0, Added = 1 });
    }

    [Fact]
    public void Refresh_AHigherModKeepsTheGamesName_ItHidesALowerModsRename()
    {
        Zip(Mod("world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")));
        Zip(Mod("trailers"), ("def/company/tree_et.sui", Company("tree_et", "Tree-ET")));
        Profile("world|World", "trailers|Trailers");
        var data = Data();
        Refresh(data);

        data.View(TruckGame.Ets2).Names["tree_et"].Should().Be("Tree-ET", "the top mod's file hides World's, as in the game");
        data.List(TruckGame.Ets2).Single(e => e.Package == "trailers").Renamed.Should().Be(0);

        Profile("trailers|Trailers", "world|World");
        Refresh(data);
        data.View(TruckGame.Ets2).Names["tree_et"].Should().Be("Binderholz");
    }

    [Fact]
    public void Refresh_TwoModsBuiltInOneCheck_OneModsTextsDoNotNameTheOthers()
    {
        // The lower mod's texts must not become the game's: the higher mod's key stays unknown and names nothing.
        Zip(
            Mod("a"),
            ("def/company/tree_et.sui", Company("tree_et", "@@company_a@@")),
            ("locale/en_us/local.a.sii", "SiiNunit\n{\nlocalization_db : .localization {\n key[]: \"company_a\"\n val[]: \"From A\"\n key[]: \"company_b\"\n val[]: \"From A for B\"\n}\n}\n"));
        Zip(Mod("b"), ("def/company/posped.sui", Company("posped", "@@company_b@@")));
        Profile("a|A", "b|B");
        var data = Data();
        Refresh(data);

        data.View(TruckGame.Ets2).Names.Should().Equal(new Dictionary<string, string> { ["tree_et"] = "From A" });
    }

    [Fact]
    public void Refresh_DamagedHashFs_OnlyThatModLeftOut()
    {
        // An entry table larger than any array: not an IOException, still only that mod's problem.
        var damaged = new byte[20];
        Encoding.ASCII.GetBytes("SCS#").CopyTo(damaged, 0);
        BitConverter.GetBytes((ushort)1).CopyTo(damaged, 4);
        Encoding.ASCII.GetBytes("CITY").CopyTo(damaged, 8);
        BitConverter.GetBytes(0x0FFFFFFFu).CopyTo(damaged, 12);
        File.WriteAllBytes(Mod("damaged"), damaged);
        Zip(Mod("world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")));
        Profile("damaged|Damaged", "world|World");
        var data = Data();

        Refresh(data).Should().BeTrue();

        data.View(TruckGame.Ets2).State.Should().Be(CompanyDataState.Ready);
        data.View(TruckGame.Ets2).Names.Should().ContainKey("tree_et");
        data.View(TruckGame.Ets2).Problem.Should().Contain("Damaged (not readable:");
    }

    [Fact]
    public void Refresh_AFailedModIsTriedAgainAfterAMinute_OrWhenItsFileChanges()
    {
        var now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
        var data = new CompanyData(new CompanyStore(StoreRoot), "tests", _log.Add, Documents, () => now);
        var good = Path.Combine(_root, "good.zip");
        Zip(good, ("def/company/posped.sui", Company("posped", "Posped Fixed")));
        var size = new FileInfo(good).Length;
        var time = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        File.WriteAllBytes(Mod("broken"), Enumerable.Repeat((byte)'x', (int)size).ToArray());
        File.SetLastWriteTimeUtc(Mod("broken"), time);
        Profile("broken|Broken");

        Refresh(data);
        data.View(TruckGame.Ets2).Problem.Should().Contain("Broken (not readable:");

        // Mended with the same size and time: not opened again before the minute is up.
        File.Copy(good, Mod("broken"), overwrite: true);
        File.SetLastWriteTimeUtc(Mod("broken"), time);
        now = now.AddSeconds(10);
        Refresh(data);
        data.View(TruckGame.Ets2).Names.Should().BeEmpty();

        now = now.AddSeconds(51);
        Refresh(data);
        data.View(TruckGame.Ets2).Names.Should().ContainKey("posped");
        data.View(TruckGame.Ets2).Problem.Should().BeNull();
    }

    [Fact]
    public void Refresh_GameUpdatedWhileSimHubRuns_SetBuiltAgain()
    {
        Zip(Mod("world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")));
        Profile("world|World");
        var data = Data();
        Refresh(data, "1.62.4.2");
        Refresh(data, "1.63.0.1");

        _log.Count(l => l.Contains("built World")).Should().Be(2);
        new CompanyStore(StoreRoot).Read(TruckGame.Ets2, "world")!.GameVersion.Should().Be("1.63.0.1");
    }

    [Fact]
    public void Refresh_LocalisedName_FromTheModsTexts_UnknownKeyLeftOut()
    {
        Zip(
            Mod("real"),
            ("def/company/tree_et.sui", Company("tree_et", "@@company_binderholz@@")),
            ("def/company/posped.sui", Company("posped", "@@company_unknown@@")),
            ("locale/en_us/local.real.sii", "SiiNunit\n{\nlocalization_db : .localization {\n key[]: \"company_binderholz\"\n val[]: \"Binderholz\"\n}\n}\n"));
        Profile("real|Real");
        var data = Data();
        Refresh(data);

        data.View(TruckGame.Ets2).Names.Should().Equal(new Dictionary<string, string> { ["tree_et"] = "Binderholz" });
    }

    [Fact]
    public void Refresh_WorkshopItem_FromItsPackage()
    {
        var item = Path.Combine(WorkshopFolder, "3386903879");
        Directory.CreateDirectory(item);
        File.WriteAllText(Path.Combine(item, "versions.sii"), "SiiNunit\n{\npackage_version_info : .universal\n{\n\tpackage_name: \"universal\"\n}\n}\n");
        Zip(Path.Combine(item, "universal.zip"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")));
        Profile("mod_workshop_package.00000000C9E00D47|Steam Workshop item 3386903879");
        var data = Data();
        Refresh(data);

        data.View(TruckGame.Ets2).Names.Should().ContainKey("tree_et");
        data.List(TruckGame.Ets2).Single().Should().BeEquivalentTo(new
        {
            Package = "mod_workshop_package.00000000C9E00D47",
            DisplayName = "Steam Workshop item 3386903879",
            Workshop = true,
        });
    }

    [Fact]
    public void Refresh_NothingChanged_NotReadAgain_AModChanged_BuiltAgain()
    {
        var mod = Mod("world");
        Zip(mod, ("def/company/tree_et.sui", Company("tree_et", "Binderholz")));
        Profile("world|World");
        var data = Data();
        Refresh(data);
        var stamp = data.View(TruckGame.Ets2).Stamp;

        Refresh(data).Should().BeTrue();
        File.SetLastWriteTimeUtc(Path.Combine(ProfileFolder, "profile.sii"), DateTime.UtcNow.AddMinutes(5)); // a save
        Refresh(data).Should().BeTrue();
        _log.Should().ContainSingle();

        File.Delete(mod);
        Zip(mod, ("def/company/tree_et.sui", Company("tree_et", "Tree renamed")));
        File.SetLastWriteTimeUtc(mod, DateTime.UtcNow.AddMinutes(1));
        Refresh(data);

        data.View(TruckGame.Ets2).Names["tree_et"].Should().Be("Tree renamed");
        data.View(TruckGame.Ets2).Stamp.Should().NotBe(stamp);
        _log.Should().HaveCount(2).And.Contain(l => l.Contains("built World"));
    }

    [Fact]
    public void Refresh_StoredSet_UsedWithoutBuilding_GameMinorVersionChanged_BuiltAgain()
    {
        Zip(Mod("world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")));
        Profile("world|World");
        Refresh(Data());
        _log.Clear();

        var again = Data();
        Refresh(again, "1.62.9.9");
        again.View(TruckGame.Ets2).Names.Should().ContainKey("tree_et");
        _log.Should().ContainSingle().Which.Should().NotContain("built", "a patch of the same game version uses the stored set");

        var newer = Data();
        Refresh(newer, "1.63.0.1");
        _log.Last().Should().Contain("built World");
        new CompanyStore(StoreRoot).Read(TruckGame.Ets2, "world")!.GameVersion.Should().Be("1.63.0.1");
    }

    [Fact]
    public void Refresh_ModWithoutCompanyFiles_NoSet_GameStamp()
    {
        Zip(Mod("sounds"), ("sound/truck/engine.bank", "x"), ("def/company/tree_et/in/logs.sii", "cargo"));
        Profile("sounds|Sounds");
        var data = Data();
        Refresh(data).Should().BeTrue();

        data.View(TruckGame.Ets2).Stamp.Should().Be("game");
        data.View(TruckGame.Ets2).Packages.Should().BeEmpty();
        data.List(TruckGame.Ets2).Should().BeEmpty();
        _log.Should().ContainSingle().Which.Should().Be("Company data (ets2): 1 active mods; none changes companies.");
    }

    [Fact]
    public void Refresh_ModNotReadable_Said_OthersStillUsed()
    {
        File.WriteAllText(Mod("broken"), "not an archive");
        Zip(Mod("world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")));
        Profile("broken|Broken", "world|World");
        var data = Data();

        Refresh(data).Should().BeTrue();

        data.View(TruckGame.Ets2).Names.Should().ContainKey("tree_et");
        data.View(TruckGame.Ets2).Problem.Should().Contain("Broken (not readable:");
        File.Delete(Mod("broken"));
        Zip(Mod("broken"), ("def/company/posped.sui", Company("posped", "Posped Fixed")));
        Refresh(data);
        data.View(TruckGame.Ets2).Names.Should().ContainKey("posped", "the mended mod is read");
        data.View(TruckGame.Ets2).Problem.Should().BeNull();
    }

    [Fact]
    public void Refresh_NoProfile_False_BinaryProfile_SaidOnce()
    {
        var data = Data();
        data.Refresh(TruckGame.Ets2, null, () => GameFolder, () => Version).Should().BeFalse();
        data.Refresh(TruckGame.Unknown, ProfileFolder, () => GameFolder, () => Version).Should().BeFalse();
        _log.Should().BeEmpty();

        File.WriteAllBytes(Path.Combine(ProfileFolder, "profile.sii"), Encoding.ASCII.GetBytes("BSII\u0002\0\0\0"));
        Refresh(data).Should().BeFalse();
        Refresh(data).Should().BeFalse();
        _log.Should().ContainSingle().Which.Should().Contain("not read (InvalidDataException");
        data.View(TruckGame.Ets2).State.Should().Be(CompanyDataState.None);
    }

    [Fact]
    public void Delete_InUse_BuiltAgainOnTheNextCheck()
    {
        Zip(Mod("world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")));
        Profile("world|World");
        var data = Data();
        Refresh(data);
        var changed = new List<TruckGame>();
        data.Changed += (_, game) => changed.Add(game);

        data.Delete(TruckGame.Ets2, "world").Should().BeTrue();
        data.List(TruckGame.Ets2).Should().BeEmpty();
        changed.Should().Equal(TruckGame.Ets2);
        data.Delete(TruckGame.Ets2, "world").Should().BeFalse();
        data.Delete(TruckGame.Ets2, "..").Should().BeFalse();

        Refresh(data);
        data.List(TruckGame.Ets2).Should().ContainSingle().Which.Status.Should().Be(CompanySetStatus.InUse);
        _log.Count(l => l.Contains("built World")).Should().Be(2);
    }

    [Fact]
    public void DeleteUnused_KeepsInUse_DeletesNotInUseAndModNotFound()
    {
        Zip(Mod("world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")));
        Zip(Mod("old_world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz Old")));
        Zip(Mod("gone"), ("def/company/posped.sui", Company("posped", "Gone")));
        Profile("old_world|Old", "gone|Gone", "world|World");
        var data = Data();
        Refresh(data);
        File.Delete(Mod("gone"));
        Profile("world|World");

        // Before the profile is read again (as after a SimHub restart), a set whose mod is gone may go, nothing else.
        var restarted = Data();
        restarted.List(TruckGame.Ets2).Select(e => (e.Package, e.Status)).Should().BeEquivalentTo(new[]
        {
            ("gone", CompanySetStatus.ModNotFound),
            ("old_world", CompanySetStatus.Unknown),
            ("world", CompanySetStatus.Unknown),
        });
        restarted.DeleteUnused(TruckGame.Ets2).Should().Be(1);

        Refresh(restarted);
        restarted.List(TruckGame.Ets2).Select(e => (e.Package, e.Status)).Should().BeEquivalentTo(new[]
        {
            ("old_world", CompanySetStatus.NotInUse),
            ("world", CompanySetStatus.InUse),
        });
        restarted.DeleteUnused(TruckGame.Ets2).Should().Be(1);
        restarted.List(TruckGame.Ets2).Should().ContainSingle().Which.Package.Should().Be("world");
        restarted.View(TruckGame.Ets2).Names["tree_et"].Should().Be("Binderholz");
    }

    [Fact]
    public void Slot_AsNavigationDashCallsIt()
    {
        Zip(Mod("world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")), ("manifest.sii", Manifest("DriveDogs: World", "2.0.2")));
        Zip(Mod("logos"), ("material/ui/company/small/tree_et.mat", Material("tree_et_real.tobj")));
        ZipBytes(Mod("logos"), ("material/ui/company/small/tree_et_real.tobj", Tobj("tree_et_real.dds")), ("material/ui/company/small/tree_et_real.dds", Dds(1, 1, [1, 2, 3, 255])));
        Profile("logos|Logos", "world|World");
        var data = Data();
        var entry = CompanySlot.Create("1.16.0-dev.1", data);
        var describe = (Func<string, IDictionary<string, object>>)entry["describe"];
        var companies = (Func<string, IReadOnlyList<IDictionary<string, object>>>)entry["companies"];
        var logo = (Func<string, string, byte[]?>)entry["logo"];

        entry["version"].Should().Be("1.16.0-dev.1");
        describe("ETS2").Should().BeEquivalentTo(new Dictionary<string, object> { ["state"] = "none", ["stamp"] = "game", ["mods"] = Array.Empty<string>() });
        Refresh(data);

        var described = describe("ets2");
        described["state"].Should().Be("ready");
        described["stamp"].Should().Be(data.View(TruckGame.Ets2).Stamp);
        described["mods"].Should().BeEquivalentTo(new[] { "Logos", "DriveDogs: World 2.0.2" });
        described.Should().NotContainKey("problem");
        var tree = companies("ets2").Should().ContainSingle().Subject;
        tree.Should().BeEquivalentTo(new Dictionary<string, object> { ["token"] = "tree_et", ["name"] = "Binderholz", ["added"] = false, ["logo"] = true });
        Pixels(logo("ets2", "tree_et")!).Should().Equal(3, 2, 1, 255);
        logo("ets2", "tree_et")![0] = 0;
        logo("ets2", "tree_et")![0].Should().Be(0x89, "each call hands out a copy");
        logo("ets2", "posped").Should().BeNull();
        describe("other")["state"].Should().Be("none");
        companies("other").Should().BeEmpty();
        logo("ats", "tree_et").Should().BeNull();
        ((Action)(() => describe(null!))).Should().Throw<ArgumentNullException>();

        CompanySlot.Register(entry);
        AppDomain.CurrentDomain.GetData(CompanySlot.SlotName).Should().BeSameAs(entry);
        CompanySlot.Unregister(CompanySlot.Create("other", data));
        AppDomain.CurrentDomain.GetData(CompanySlot.SlotName).Should().BeSameAs(entry, "another instance's entry is not removed");
        CompanySlot.Unregister(entry);
        AppDomain.CurrentDomain.GetData(CompanySlot.SlotName).Should().BeNull();
    }

    [Fact]
    public void RefreshMods_AModNeverUsedInAProfile_BuiltFromItsFile_LastGivenWins()
    {
        // No profile.sii at all: the mods are given one by one, lowest priority first.
        var elsewhere = Path.Combine(_root, "Downloads");
        Zip(Path.Combine(elsewhere, "world.scs"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")), ("manifest.sii", Manifest("DriveDogs: World", "2.0.2")));
        Zip(Path.Combine(elsewhere, "real.zip"), ("def/company/tree_et.sui", Company("tree_et", "Stora Enso")), ("def/company/posped.sui", Company("posped", "UPS")));
        var data = Data();

        data.RefreshMods(TruckGame.Ets2, [Path.Combine(elsewhere, "real.zip"), Path.Combine(elsewhere, "world.scs")], () => GameFolder, () => Version).Should().BeTrue();

        var view = data.View(TruckGame.Ets2);
        view.Names.Should().Equal(new Dictionary<string, string> { ["tree_et"] = "Binderholz", ["posped"] = "UPS" });
        view.Mods.Should().Equal("real", "DriveDogs: World 2.0.2");
        data.List(TruckGame.Ets2).Select(e => (e.Package, e.Status)).Should().BeEquivalentTo(new[] { ("real", CompanySetStatus.InUse), ("world", CompanySetStatus.InUse) });

        data.RefreshMods(TruckGame.Ets2, [Path.Combine(elsewhere, "world.scs"), Path.Combine(elsewhere, "real.zip")], () => GameFolder, () => Version);
        data.View(TruckGame.Ets2).Names["tree_et"].Should().Be("Stora Enso");
        _log.Count(l => l.Contains("built")).Should().Be(1, "both were built once");
        ((Action)(() => data.RefreshMods(TruckGame.Ets2, null!, () => GameFolder, () => Version))).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void RefreshMods_EveryWayToNameAMod()
    {
        Zip(Mod("local_world"), ("def/company/tree_et.sui", Company("tree_et", "Local")));
        var item = Path.Combine(WorkshopFolder, "2111056511");
        Directory.CreateDirectory(item);
        File.WriteAllText(Path.Combine(item, "versions.sii"), "SiiNunit\n{\npackage_version_info : .universal\n{\n\tpackage_name: \"universal\"\n}\n}\n");
        Zip(Path.Combine(item, "universal.zip"), ("def/company/posped.sui", Company("posped", "From Workshop")));
        var resolve = (string mod) => ModFiles.Resolve(TruckGame.Ets2, mod, Documents, () => GameFolder, () => Version);

        resolve("local_world").Should().Be((new ActiveMod("local_world", ""), Mod("local_world"), (string?)null));
        resolve(Mod("local_world")).Path.Should().Be(Mod("local_world"));
        var workshop = new ActiveMod("mod_workshop_package.000000007DD42A7F", "Workshop item 2111056511");
        resolve("2111056511").Should().Be((workshop, Path.Combine(item, "universal.zip"), (string?)null));
        resolve(item).Should().Be((workshop, Path.Combine(item, "universal.zip"), (string?)null));
        resolve(Path.Combine(item, "universal.zip")).Mod.Should().Be(workshop, "a file in a Workshop item is that item, not a package named universal");
        resolve("mod_workshop_package.000000007DD42A7F").Path.Should().Be(Path.Combine(item, "universal.zip"));
        resolve(Path.Combine(_root, "none", "x.scs")).Problem.Should().EndWith("no such file or folder");
        resolve("gone.scs").Problem.Should().EndWith("no such file or folder");
        resolve("gone").Problem.Should().StartWith("not in ");
        resolve("  ").Problem.Should().Be("no mod given");

        var data = Data();
        data.RefreshMods(TruckGame.Ets2, ["local_world", "2111056511", "gone"], () => GameFolder, () => Version);
        data.View(TruckGame.Ets2).Names.Should().Equal(new Dictionary<string, string> { ["tree_et"] = "Local", ["posped"] = "From Workshop" });
        data.View(TruckGame.Ets2).Problem.Should().Contain("gone (not in ");
    }

    [Fact]
    public void RefreshMods_TwoWorkshopItemsBothUniversalZip_StoredApart()
    {
        foreach (var (id, name) in new[] { ("111", "First"), ("222", "Second") })
        {
            var item = Path.Combine(WorkshopFolder, id);
            Directory.CreateDirectory(item);
            File.WriteAllText(Path.Combine(item, "versions.sii"), "SiiNunit\n{\n}\n");
            Zip(Path.Combine(item, "universal.zip"), ("def/company/tree_et.sui", Company("tree_et", name)));
        }

        var data = Data();
        data.RefreshMods(TruckGame.Ets2, [Path.Combine(WorkshopFolder, "111", "universal.zip"), Path.Combine(WorkshopFolder, "222", "universal.zip")], () => GameFolder, () => Version);

        data.View(TruckGame.Ets2).Names["tree_et"].Should().Be("Second");
        data.List(TruckGame.Ets2).Select(e => e.Package).Should().BeEquivalentTo("mod_workshop_package.000000000000006F", "mod_workshop_package.00000000000000DE");
    }

    [Fact]
    public void InstalledMods_OnlyCompanyMods_NamedByManifestOrGameLog()
    {
        Zip(Mod("drivedog_world_v2.0.2"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")), ("manifest.sii", Manifest("DriveDogs: World", "2.0.2")));
        Zip(Mod("sounds"), ("sound/engine.bank", "x"));
        Zip(Path.Combine(ModFolder, "logos_only.zip"), ("material/ui/company/small/tree_et.mat", Material("x.tobj")));
        File.WriteAllText(Mod("broken"), "not an archive");
        var item = Path.Combine(WorkshopFolder, "2111056511");
        Directory.CreateDirectory(item);
        File.WriteAllText(Path.Combine(item, "versions.sii"), "SiiNunit\n{\npackage_version_info : .universal\n{\n\tpackage_name: \"universal\"\n}\n}\n");
        Zip(Path.Combine(item, "universal.zip"), ("def/company/posped.sui", Company("posped", "UPS")));
        File.WriteAllText(
            Path.Combine(Documents, "Euro Truck Simulator 2", "game.log.txt"),
            "00:01:13.662 : [mods] Active workshop mod ID 2111056511 (name: Real European Companies Reloaded, version: 1.50, author: Someone)\n");
        var data = Data();

        var mods = data.InstalledMods(TruckGame.Ets2, () => GameFolder, () => Version);

        mods.Should().Equal(
            new InstalledMod(Mod("drivedog_world_v2.0.2"), "drivedog_world_v2.0.2", "DriveDogs: World", "2.0.2", false),
            new InstalledMod(Path.Combine(ModFolder, "logos_only.zip"), "logos_only", "logos_only", null, false),
            new InstalledMod(item, "mod_workshop_package.000000007DD42A7F", "Real European Companies Reloaded", "1.50", true));
        data.InstalledMods(TruckGame.Unknown, () => GameFolder, () => Version).Should().BeEmpty();
        data.List(TruckGame.Ets2).Should().BeEmpty("listing builds nothing");
    }

    [Fact]
    public void Slot_Simulate_BuildsTheSimulatorsDataOnly_FromThePickedMods()
    {
        Zip(Mod("world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")), ("manifest.sii", Manifest("DriveDogs: World", "2.0.2")));
        Zip(Mod("real"), ("def/company/tree_et.sui", Company("tree_et", "Stora Enso")), ("def/company/posped.sui", Company("posped", "UPS")));
        var profile = Data();
        var simulator = Data();
        var entry = CompanySlot.Create("1.16.0-dev.3", profile, simulator, _ => GameFolder, _ => Version);
        var modsOf = (Func<string, IReadOnlyList<IDictionary<string, object>>>)entry["mods"];
        var simulate = (Func<string, IReadOnlyList<string>, IDictionary<string, object>>)entry["simulate"];

        var offered = modsOf("ETS2");
        offered.Select(m => m["name"]).Should().Equal("DriveDogs: World", "real");
        offered[0]["version"].Should().Be("2.0.2");
        offered[1].Should().NotContainKey("version");
        offered[0]["workshop"].Should().Be(false);

        // Mod Manager shows the top mod first; simulate takes the lowest first.
        var simulated = simulate("ets2", [(string)offered[1]["mod"], (string)offered[0]["mod"]]);
        var describe = (Func<string, IDictionary<string, object>>)simulated["describe"];
        var companies = (Func<string, IReadOnlyList<IDictionary<string, object>>>)simulated["companies"];
        describe("ets2")["state"].Should().Be("ready");
        companies("ets2").Single(c => (string)c["token"] == "tree_et")["name"].Should().Be("Binderholz");
        companies("ets2").Single(c => (string)c["token"] == "posped")["name"].Should().Be("UPS");
        simulated.Should().NotContainKey("simulate").And.NotContainKey("version");

        ((Func<string, IDictionary<string, object>>)entry["describe"])("ets2")["state"].Should().Be("none", "the profile's data does not change");
        profile.List(TruckGame.Ets2).Select(e => (e.Package, e.Status)).Should().BeEquivalentTo(new[]
        {
            ("real", CompanySetStatus.Unknown),
            ("world", CompanySetStatus.Unknown),
        }, "the simulator's sets are kept in the same store");

        simulate("ets2", []).Should().BeSameAs(simulated);
        describe("ets2")["stamp"].Should().Be("game", "no mods picked: the game's own companies");
        simulate("other", ["world"]).Should().BeSameAs(simulated);
        ((Action)(() => simulate("ets2", null!))).Should().Throw<ArgumentNullException>();
        ((Action)(() => CompanySlot.Create("x", profile, null!, _ => null, _ => null))).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void ProfileCompanyNames_ReadsTheProfileItIsGiven()
    {
        Zip(Mod("world"), ("def/company/tree_et.sui", Company("tree_et", "Binderholz")));
        Profile("world|World");
        var data = Data();
        string? profile = null;
        IModCompanyNames names = new ProfileCompanyNames(data, () => profile, _ => GameFolder, _ => Version);

        names.Refresh(TruckGame.Ets2).Should().BeFalse("no profile is known yet");
        profile = ProfileFolder;
        names.Refresh(TruckGame.Ets2).Should().BeTrue();
        names.Names(TruckGame.Ets2).Should().Equal(new Dictionary<string, string> { ["tree_et"] = "Binderholz" });
    }

    [Fact]
    public void CompanyLogos_And_CompanySet_RoundTrip()
    {
        var logos = new Dictionary<string, byte[]> { ["a"] = [1, 2], ["b\u00e9"] = [] };
        CompanyLogos.Read(CompanyLogos.Write(logos)).Should().BeEquivalentTo(logos);
        ((Action)(() => CompanyLogos.Read([1, 2, 3]))).Should().Throw<InvalidDataException>();
        ((Action)(() => CompanyLogos.Read(CompanyLogos.Write(logos).Take(20).ToArray()))).Should().Throw<InvalidDataException>();
        var huge = CompanyLogos.Write(new Dictionary<string, byte[]> { ["a"] = [1] });
        BitConverter.GetBytes(0xFFFFFFFFu).CopyTo(huge, 15); // the PNG's length
        ((Action)(() => CompanyLogos.Read(huge))).Should().Throw<InvalidDataException>();

        var set = new CompanySet { Game = "ets2", BuiltAt = "2026-12-18T10:00:00Z", Mod = new() { Package = "p", Path = "x", FileStamp = "1:2" } };
        set.Companies.Add(new CompanySetCompany { Token = "t", Logo = true });
        var json = set.ToJson();
        json.Should().NotContain("\"name\"", "a logo-only company has no name");
        CompanySet.Parse(json).Should().BeEquivalentTo(set);
        ((Action)(() => CompanySet.Parse("{ not json"))).Should().Throw<InvalidDataException>();
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Company(
        string token,
        string name) => $"company_permanent: company.permanent.{token}\n{{\n\tname: \"{name}\"\n\tsort_name: \"{token}\"\n}}\n";

    private static string Material(string tobj) => $"effect : \"ui.rfx\" {{\n\ttexture : \"texture\" {{\n\t\tsource : \"{tobj}\"\n\t}}\n}}\n";

    private static string Manifest(
        string name,
        string version) => $"SiiNunit\n{{\nmod_package : .package_name\n{{\n\tpackage_version: \"{version}\"\n\tdisplay_name: \"{name}\"\n\tauthor: \"Someone\"\n}}\n}}\n";

    /// <summary>A <c>.tobj</c> naming a <c>.dds</c>: 40 bytes of settings, the path's length at 40, the path at 48.</summary>
    private static byte[] Tobj(string dds)
    {
        var path = Encoding.UTF8.GetBytes(dds);
        var tobj = new byte[48 + path.Length];
        BitConverter.GetBytes((uint)path.Length).CopyTo(tobj, 40);
        path.CopyTo(tobj, 48);
        return tobj;
    }

    /// <summary>A 32-bit BGRA <c>.dds</c>.</summary>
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
        BitConverter.GetBytes(0x41u).CopyTo(dds, 80); // RGB | alpha
        BitConverter.GetBytes(32u).CopyTo(dds, 88);
        BitConverter.GetBytes(0x00ff0000u).CopyTo(dds, 92);
        bgra.CopyTo(dds, 128);
        return dds;
    }

    /// <summary>A PNG's RGBA pixels (the writer's: no filter).</summary>
    private static byte[] Pixels(byte[] png)
    {
        png.Take(4).Should().Equal(0x89, 0x50, 0x4e, 0x47);
        var width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        var length = (png[33] << 24) | (png[34] << 16) | (png[35] << 8) | png[36];
        using var z = new ZLibStream(new MemoryStream(png, 41, length), CompressionMode.Decompress);
        var raw = new MemoryStream();
        z.CopyTo(raw);
        var bytes = raw.ToArray();
        var rows = bytes.Length / ((width * 4) + 1);
        return Enumerable.Range(0, rows).SelectMany(r => bytes.Skip((r * ((width * 4) + 1)) + 1).Take(width * 4)).ToArray();
    }

    private static void Zip(
        string path,
        params (string Path, string Text)[] files) => ZipBytes(path, files.Select(f => (f.Path, Bytes(f.Text))).ToArray());

    /// <summary>Adds files to a zip mod, creating it when it does not exist.</summary>
    private static void ZipBytes(
        string path,
        params (string Path, byte[] Data)[] files)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, File.Exists(path) ? ZipArchiveMode.Update : ZipArchiveMode.Create);
        foreach (var (name, data) in files)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(data, 0, data.Length);
        }
    }

    private string Mod(string package) => Path.Combine(ModFolder, package + ".scs");

    private CompanyData Data() => new(new CompanyStore(StoreRoot), "tests", _log.Add, Documents);

    private bool Refresh(
        CompanyData data,
        string version = Version) => data.Refresh(TruckGame.Ets2, ProfileFolder, () => GameFolder, () => version);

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
}
