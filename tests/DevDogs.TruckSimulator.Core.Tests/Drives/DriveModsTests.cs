using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveModsTests
{
    private static readonly DriveInfoMod Map = Mod("example_map", "Example map", "3.1");
    private static readonly DriveInfoMod Physics = Mod("example_physics_v1.4", "Example physics", "1.4");
    private static readonly DriveInfoMod NewPhysics = Mod("example_physics_v1.5", "Example physics", "1.5");
    private static readonly string Date = DriveList.Date(Drive(0));

    [Fact]
    public void Before_SeveralDrives_IsTheTrucksNewestEarlierOneWithKnownMods()
    {
        var drive = Drive(10, Map);
        var expected = Drive(3, Map);
        var drives = new[]
        {
            Drive(12, Map),
            drive,
            Drive(9, Map, profile: "Second Driver"),
            Drive(8, Map, truck: "vehicle.example.city"),
            Drive(7, Map, game: "ATS"),
            new DriveEntry("rebuilt.json", Details(6, null), 1),
            expected,
            Drive(1, Map),
        };

        DriveMods.Before(drives, drive).Should().BeSameAs(expected);
        DriveMods.Before([drive], drive).Should().BeNull();
    }

    [Fact]
    public void Compare_AnotherVersion_IsMarkedWithTheOldOne()
    {
        var mods = DriveMods.Compare(Details(1, [Map, NewPhysics]), Drive(0, Map, Physics));

        mods.Rows.Should().Equal(new DriveModRow("Example physics", "1.5", "was 1.4"), new DriveModRow("Example map", "3.1", null));
        mods.Summary.Should().Be($"Since this truck's previous drive ({Date}): 1 version changed.");
    }

    [Fact]
    public void Compare_AddedAndRemoved_NamesBoth()
    {
        var mods = DriveMods.Compare(Details(1, [NewPhysics, Mod("example_sound", "Example sound", null)]), Drive(0, Physics, Map));

        mods.Rows.Should().Equal(new DriveModRow("Example sound", "", "added"), new DriveModRow("Example physics", "1.5", "was 1.4"));
        mods.Summary.Should().Be($"Since this truck's previous drive ({Date}): 1 version changed, 1 added, 1 removed: Example map 3.1.");
    }

    [Fact]
    public void Compare_NothingChanged_SaysSo()
    {
        DriveMods.Compare(Details(1, [Map, Physics]), Drive(0, Map, Physics)).Summary
            .Should().Be($"The same as in this truck's previous drive ({Date}).");
        DriveMods.Compare(Details(1, [Physics, Map]), Drive(0, Map, Physics)).Summary
            .Should().Be($"The same as in this truck's previous drive ({Date}), in another load order.");
    }

    [Theory]
    [InlineData(null, "1.5")]
    [InlineData("1.4", null)]
    public void Compare_AVersionNotKnown_IsNoChange(
        string? before,
        string? now)
    {
        var mods = DriveMods.Compare(
            Details(1, [Mod("example_physics", "Example physics", now)]),
            Drive(0, Mod("example_physics", "Example physics", before)));

        mods.Rows.Should().ContainSingle().Which.Change.Should().BeNull();
    }

    [Fact]
    public void Compare_ModsWithoutAName_AreFoundByTheirFileWithoutTheVersion()
    {
        var mods = DriveMods.Compare(Details(1, [Mod("thing_v2.1", null, "2.1")]), Drive(0, Mod("thing_v2.0", "", "2.0")));

        mods.Rows.Should().Equal(new DriveModRow("thing_v2.1", "2.1", "was 2.0"));
    }

    [Fact]
    public void Compare_TwoModsOfOneName_AreToldApartByTheirFiles()
    {
        var one = Mod("pack_part_1", "Example pack", "1.0");
        var two = Mod("pack_part_2", "Example pack", "2.0");

        DriveMods.Compare(Details(1, [two, one]), Drive(0, one, two)).Rows.Should().OnlyContain(row => row.Change == null);
    }

    [Fact]
    public void Compare_NothingToCompareWith_ListsTheMods()
    {
        var alone = DriveMods.Compare(Details(1, [Map, Physics]), null);

        alone.Rows.Select(row => (row.Name, row.Change)).Should().Equal(("Example physics", null), ("Example map", null));
        alone.Summary.Should().Be("No earlier drive of this truck to compare with.");
        DriveMods.Compare(Details(1, null), Drive(0, Map)).Should().BeEquivalentTo(new DriveMods([], "Not known."));
        DriveMods.Compare(Details(1, []), Drive(0)).Summary.Should().Be("No mods.");
        DriveMods.Compare(Details(1, []), Drive(0, Map)).Summary.Should().Be($"Since this truck's previous drive ({Date}): 1 removed: Example map 3.1.");
    }

    private static DriveInfoMod Mod(
        string file,
        string? name,
        string? version) => new() { File = file, Name = name, Version = version };

    private static DriveDetails Details(
        int day,
        List<DriveInfoMod>? mods,
        string game = "ETS2",
        string profile = "Test Driver",
        string truck = "vehicle.example.longhaul") => new()
    {
        Game = game,
        StartedAt = SimulatedDrive.Start.AddDays(day),
        Profile = new DriveInfoProfile { Name = profile },
        Truck = new DriveInfoTruck { Id = truck },
        Mods = mods,
    };

    private static DriveEntry Drive(
        int day,
        params DriveInfoMod[] mods) => new($"{day}.json", Details(day, [.. mods]), 1);

    private static DriveEntry Drive(
        int day,
        DriveInfoMod mod,
        string game = "ETS2",
        string profile = "Test Driver",
        string truck = "vehicle.example.longhaul") => new($"{day}.json", Details(day, [mod], game, profile, truck), 1);
}
