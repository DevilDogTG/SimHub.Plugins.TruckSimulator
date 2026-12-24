using DevDogs.TruckSimulator.Core.Drives;
using DevDogs.TruckSimulator.Core.GameConfig;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public sealed class DriveSetupReaderTests : IDisposable
{
    private readonly string _documents = Directory.CreateTempSubdirectory("ddtruck-documents-").FullName;
    private readonly string _profile;

    public DriveSetupReaderTests()
    {
        _profile = Directory.CreateDirectory(Path.Combine(_documents, "profiles", "54657374")).FullName;
    }

    public void Dispose() => Directory.Delete(_documents, recursive: true);

    [Fact]
    public void Read_ProfileAndLog_GivesTheModsWithTheirVersions()
    {
        File.WriteAllText(Path.Combine(_profile, "profile.sii"), """
            SiiNunit
            {
             active_mods: 3
             active_mods[0]: "example_physics_v1|Example physics"
             active_mods[1]: "mod_workshop_package.0000000026A8C2A4|Example sounds"
             active_mods[2]: "example_missing|Example missing"
            }
            """);
        File.WriteAllLines(Path.Combine(_documents, "game.log.txt"),
        [
            "00:00:01.000 : [ufs] Loaded pack set version 1.62.4.2 abcdef",
            "00:00:09.000 : [mods] Active 1 mods (local: 1, workshop: 0)",
            "00:00:09.000 : [mods] Active local mod example_physics_v1 (name: Example physics, version: 0.9, author: Nobody)",
            "00:01:09.000 : [mods] Active 2 mods (local: 1, workshop: 1)",
            "00:01:09.000 : [mods] Active local mod example_physics_v1 (name: Example physics, version: 1.0.1, author: Nobody)",
            "00:01:09.000 : [mods] Active workshop mod ID 648594084 (name: Example, sounds (new), version: 26.80, author: A, B)",
        ]);

        var setup = new DriveSetupReader().Read(new GameFolders(_documents, null, 227300), _profile, logToo: true);

        setup.GameVersion.Should().Be("1.62.4.2");
        setup.Mods.Should().BeEquivalentTo(
        [
            new DriveInfoMod { File = "example_physics_v1", Name = "Example physics", Version = "1.0.1" },
            new DriveInfoMod { File = "mod_workshop_package.0000000026A8C2A4", Name = "Example sounds", Version = "26.80" },
            new DriveInfoMod { File = "example_missing", Name = "Example missing", Version = null },
        ], options => options.WithStrictOrdering());
    }

    [Fact]
    public void Read_ProfileNotKnown_TakesTheModsTheGameLogged()
    {
        File.WriteAllLines(Path.Combine(_documents, "game.log.txt"),
            ["00:01:09.000 : [mods] Active local mod my mod (name: My mod, version: 2, author: Nobody)"]);

        var setup = new DriveSetupReader().Read(new GameFolders(_documents, null, 227300), null, logToo: true);

        setup.Mods.Should().ContainSingle().Which.Should().BeEquivalentTo(new DriveInfoMod { File = "my mod", Name = "My mod", Version = "2" });
    }

    [Fact]
    public void Read_Options_TakesTheProfilesThenTheGamesOwn()
    {
        File.WriteAllText(Path.Combine(_profile, "config.cfg"), "uset g_truck_stability \"0.3\"\nuset g_retarder_auto \"1\"\n");
        File.WriteAllText(Path.Combine(_documents, "config.cfg"), "uset g_abs \"1\"\nuset g_truck_stability \"0.9\"\n");

        var options = new DriveSetupReader().Read(new GameFolders(_documents, null, 227300), _profile, logToo: true).Options;

        options.Should().HaveCount(DriveSurroundings.OptionNames.Count);
        options["g_truck_stability"].Should().Be("0.3");
        options["g_retarder_auto"].Should().Be("1");
        options["g_abs"].Should().Be("1");
        options["g_brake_intensity"].Should().BeNull();
    }

    [Fact]
    public void Read_NothingThere_IsNotKnownRatherThanEmpty()
    {
        var setup = new DriveSetupReader().Read(null, null, logToo: true);

        setup.GameVersion.Should().BeNull();
        setup.Mods.Should().BeNull();
        setup.Options.Values.Should().OnlyContain(value => value == null);
    }

    [Fact]
    public void Read_ProfileWithoutMods_IsAnEmptyList()
    {
        File.WriteAllText(Path.Combine(_profile, "profile.sii"), "SiiNunit\n{\n active_mods: 0\n}\n");

        new DriveSetupReader().Read(new GameFolders(_documents, null, 227300), _profile, logToo: true).Mods.Should().BeEmpty();
    }

    [Fact]
    public void Read_ProfileWithoutMods_DoesNotTakeTheOnesLoggedBefore()
    {
        File.WriteAllText(Path.Combine(_profile, "profile.sii"), "SiiNunit\n{\n active_mods: 0\n}\n");
        File.WriteAllLines(Path.Combine(_documents, "game.log.txt"),
            ["00:01:09.000 : [mods] Active local mod other (name: Other, version: 2, author: Nobody)"]);

        new DriveSetupReader().Read(new GameFolders(_documents, null, 227300), _profile, logToo: true).Mods.Should().BeEmpty();
    }

    [Fact]
    public void Read_ModListCaughtHalfWritten_IsNoChange()
    {
        var file = Path.Combine(_profile, "profile.sii");
        var whole = "SiiNunit\n{\n active_mods: 2\n active_mods[0]: \"one|One\"\n active_mods[1]: \"two|Two\"\n}\n";
        File.WriteAllText(file, whole);
        var folders = new GameFolders(_documents, null, 227300);
        var reader = new DriveSetupReader();
        var before = reader.Read(folders, _profile, logToo: true);

        File.WriteAllText(file, whole.Substring(0, whole.IndexOf("two", StringComparison.Ordinal)));
        reader.Read(folders, _profile, logToo: false);

        before.EndedBy(reader.Read(folders, _profile, logToo: false)).Should().BeNull();
    }

    [Fact]
    public void Session_OptionWrittenJustBeforeDrivingOn_NoRowOfItIsInTheOldDrive()
    {
        var folders = new GameFolders(_documents, null, 227300);
        var file = Path.Combine(_profile, "config_local.cfg");
        Put(file, Local("0.70"));
        var reader = new DriveSetupReader();
        using var drive = new SimulatedDrive(options => options with { Setup = (_, _, logToo) => reader.Read(folders, _profile, logToo) });
        drive.Drive(65).Pause(20);

        Put(file, Local("0.80") + "\n");
        drive.Drive(65);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Select(details => details.Rows).Should().Equal(65 * DriveRecorder.RowsPerSecond, 65 * DriveRecorder.RowsPerSecond);
        drive.Infos().Select(details => details.GameOptions!["g_brake_intensity"]).Should().Equal("0.70", "0.80"); // always written
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Read_OptionsKeptOnThisPcOnly_AreTheSameProfiles(bool steam)
    {
        // Made-up folders and values, laid out as the game does.
        var folders = new GameFolders(Path.Combine(_documents, "Game"), Path.Combine(_documents, "Steam"), 227300);
        var profile = steam
            ? Path.Combine(_documents, "Steam", "userdata", "1", "227300", "remote", "profiles", "54657374")
            : Path.Combine(folders.DocumentsFolder, "profiles", "54657374");
        Put(Path.Combine(profile, "config.cfg"), "uset g_retarder_auto \"1\"\n");
        Put(Path.Combine(folders.DocumentsFolder, "steam_profiles", "54657374", "config_local.cfg"), Local(steam ? "0.70" : "0.11"));
        Put(Path.Combine(folders.DocumentsFolder, "profiles", "54657374", "config_local.cfg"), Local(steam ? "0.12" : "0.70"));
        Put(Path.Combine(folders.DocumentsFolder, "steam_profiles", "4F74686572", "config_local.cfg"), Local("0.13"));
        Put(Path.Combine(folders.DocumentsFolder, "steam_profiles(1.61).bak", "54657374", "config_local.cfg"), Local("0.14"));

        var options = new DriveSetupReader().Read(folders, profile, logToo: true).Options;

        options["g_brake_intensity"].Should().Be("0.70");
        options["g_steer_anim_range"].Should().Be("900");
        options["g_retarder_auto"].Should().Be("1");
    }

    [Fact]
    public void Read_ProfileWithoutItsOwnLocalOptions_TakesNobodyElses()
    {
        var folders = new GameFolders(Path.Combine(_documents, "Game"), null, 227300);
        var profile = Path.Combine(_documents, "Steam", "profiles", "54657374");
        Put(Path.Combine(profile, "config.cfg"), "uset g_retarder_auto \"1\"\n");
        Put(Path.Combine(folders.DocumentsFolder, "steam_profiles", "4F74686572", "config_local.cfg"), Local("0.13"));
        Put(Path.Combine(folders.DocumentsFolder, "steam_profiles(1.61).bak", "54657374", "config_local.cfg"), Local("0.14"));

        new DriveSetupReader().Read(folders, profile, logToo: true).Option("g_brake_intensity").Should().BeNull();
        new DriveSetupReader().Read(folders, null, logToo: true).Option("g_brake_intensity").Should().BeNull();
    }

    [Fact]
    public void Read_FileBeingWritten_CountsOnceItStaysTheSame()
    {
        var folders = new GameFolders(_documents, null, 227300);
        var file = Path.Combine(_profile, "config_local.cfg");
        Put(file, Local("0.70"));
        var reader = new DriveSetupReader();
        string? Now() => reader.Read(folders, _profile, logToo: false).Option("g_brake_intensity");
        Now().Should().Be("0.70");

        Put(file, "uset g_bra");
        Now().Should().Be("0.70");
        Put(file, Local("0.80") + "\n");
        Now().Should().Be("0.70");
        Now().Should().Be("0.80");
        Now().Should().Be("0.80");
    }

    [Fact]
    public void Read_FileInUseOrGone_KeepsWhatWasKnown()
    {
        var folders = new GameFolders(_documents, null, 227300);
        var file = Path.Combine(_profile, "config_local.cfg");
        Put(file, Local("0.70"));
        var reader = new DriveSetupReader();
        string? Now() => reader.Read(folders, _profile, logToo: false).Option("g_brake_intensity");
        Now();
        Put(file, Local("0.80") + "\n");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Now();
            Now().Should().Be("0.70");
        }

        Now().Should().Be("0.80", "it is tried again");
        File.Delete(file);
        Now();
        Now().Should().Be("0.80");
    }

    [Fact]
    public void Read_OtherModsActive_AreSeenWithTheirVersions()
    {
        var folders = new GameFolders(_documents, null, 227300);
        var log = Path.Combine(_documents, "game.log.txt");
        Put(Path.Combine(_profile, "profile.sii"), "SiiNunit\n{\n active_mods: 1\n active_mods[0]: \"example_one|One\"\n}\n");
        Put(log, "00:01:09.000 : [mods] Active 1 mods (local: 1, workshop: 0)\n00:01:09.000 : [mods] Active local mod example_one (name: One, version: 1, author: Nobody)\n");
        var reader = new DriveSetupReader();
        var before = reader.Read(folders, _profile, logToo: true);

        Put(Path.Combine(_profile, "profile.sii"), "SiiNunit\n{\n active_mods: 1\n active_mods[0]: \"example_two|Two\"\n}\n ");
        File.AppendAllText(log, "00:09:09.000 : [mods] Active 1 mods (local: 1, workshop: 0)\n00:09:09.000 : [mods] Active local mod example_two (name: Two, version: 7, author: Nobody)\n");
        reader.Read(folders, _profile, logToo: false);
        var after = reader.Read(folders, _profile, logToo: true);

        before.EndedBy(before).Should().BeNull();
        before.EndedBy(after).Should().Be("mods-changed");
        after.Mods.Should().ContainSingle().Which.Should().BeEquivalentTo(new DriveInfoMod { File = "example_two", Name = "Two", Version = "7" });
    }

    [Fact]
    public void EndedBy_OnlyOrderOfTheModsChanged_IsAChange()
    {
        DriveInfoMod[] mods = [new() { File = "one" }, new() { File = "two" }];
        var before = new DriveSetup(null, mods, new Dictionary<string, string?>());

        before.EndedBy(before with { Mods = [mods[1], mods[0]] }).Should().Be("mods-changed");
        before.EndedBy(before with { Mods = null }).Should().BeNull();
        before.EndedBy(before with { Mods = [] }).Should().Be("mods-changed");
    }

    [Theory]
    [InlineData("1", "1.0", false)]
    [InlineData("0.7", "0.70", false)]
    [InlineData("0.7", "0.71", true)]
    [InlineData(null, "1", true)]
    [InlineData("1", null, false)]
    [InlineData("on", "off", true)]
    public void EndedBy_OptionWrittenAnotherWay_IsTheSameNumber(
        string? before,
        string? now,
        bool changed)
    {
        static DriveSetup With(string? value) => new(null, null, new Dictionary<string, string?> { ["g_brake_intensity"] = value });

        With(before).EndedBy(With(now)).Should().Be(changed ? "options-changed" : null);
    }

    private static string Local(string brakes) => $"uset g_brake_intensity \"{brakes}\"\nuset g_steer_anim_range \"900\"\n";

    private static void Put(
        string path,
        string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); // a file always has a folder
        File.WriteAllText(path, text);
    }
}
