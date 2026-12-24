using DevDogs.TruckSimulator.Core.Drives;
using DevDogs.TruckSimulator.Core.GameConfig;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public sealed class DriveSurroundingsTests : IDisposable
{
    private readonly string _documents = Directory.CreateTempSubdirectory("ddtruck-documents-").FullName;
    private readonly string _profile;

    public DriveSurroundingsTests()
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
             active_mods: 2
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

        var setup = DriveSurroundings.Read(new GameFolders(_documents, null, 227300), _profile);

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

        var setup = DriveSurroundings.Read(new GameFolders(_documents, null, 227300), null);

        setup.Mods.Should().ContainSingle().Which.Should().BeEquivalentTo(new DriveInfoMod { File = "my mod", Name = "My mod", Version = "2" });
    }

    [Fact]
    public void Read_Options_TakesTheProfilesThenTheGamesOwn()
    {
        File.WriteAllText(Path.Combine(_profile, "config.cfg"), "uset g_truck_stability \"0.3\"\nuset g_retarder_auto \"1\"\n");
        File.WriteAllText(Path.Combine(_documents, "config.cfg"), "uset g_abs \"1\"\nuset g_truck_stability \"0.9\"\n");

        var options = DriveSurroundings.Read(new GameFolders(_documents, null, 227300), _profile).Options;

        options.Should().HaveCount(DriveSurroundings.OptionNames.Count);
        options["g_truck_stability"].Should().Be("0.3");
        options["g_retarder_auto"].Should().Be("1");
        options["g_abs"].Should().Be("1");
        options["g_brake_intensity"].Should().BeNull();
    }

    [Fact]
    public void Read_NothingThere_IsNotKnownRatherThanEmpty()
    {
        var setup = DriveSurroundings.Read(null, null);

        setup.GameVersion.Should().BeNull();
        setup.Mods.Should().BeNull();
        setup.Options.Values.Should().OnlyContain(value => value == null);
    }

    [Fact]
    public void Read_ProfileWithoutMods_IsAnEmptyList()
    {
        File.WriteAllText(Path.Combine(_profile, "profile.sii"), "SiiNunit\n{\n active_mods: 0\n}\n");

        DriveSurroundings.Read(new GameFolders(_documents, null, 227300), _profile).Mods.Should().BeEmpty();
    }
}
