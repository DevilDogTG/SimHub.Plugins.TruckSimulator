using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveListTests
{
    private static readonly DriveEntry Newest = Drive("c", "ETS2", "Test Driver", "vehicle.example.city", 3_000_000);
    private static readonly DriveEntry Middle = Drive("b", "ETS2", "Test Driver", "vehicle.example.longhaul", 2_000_000);
    private static readonly DriveEntry Oldest = Drive("a", "ETS2", "Test Driver", "vehicle.example.city", 1_000_000);
    private static readonly DriveEntry Other = Drive("d", "ATS", null, "vehicle.example.city", 500);

    [Fact]
    public void Groups_Drives_AreByGameProfileAndTruck()
    {
        var groups = DriveList.Groups([Newest, Middle, Oldest, Other], "");

        groups.Select(group => (group.Title, group.Drives.Count, group.SizeBytes)).Should().Equal(
            ("ETS2, Test Driver, vehicle.example.city", 2, 4_000_000),
            ("ETS2, Test Driver, vehicle.example.longhaul", 1, 2_000_000),
            ("ATS, unknown profile, vehicle.example.city", 1, 500));
    }

    [Theory]
    [InlineData("", 4)]
    [InlineData("  ", 4)]
    [InlineData("LONGHAUL", 1)]
    [InlineData("test city", 2)]
    [InlineData("goods 2026-12", 4)]
    [InlineData("1.2", 4)]
    [InlineData("nothing-like-it", 0)]
    public void Groups_Filter_NeedsEveryWordSomewhere(
        string filter,
        int expected)
    {
        DriveList.Groups([Newest, Middle, Oldest, Other], filter).Sum(group => group.Drives.Count).Should().Be(expected);
    }

    [Fact]
    public void Load_TrailersAndCargo_NamesEachOnce()
    {
        var details = new DriveDetails
        {
            Trailers = [Trailer("curtainside"), Trailer("curtainside"), new DriveInfoTrailer { Id = "trailer.example" }],
            Cargo =
            [
                new DriveInfoCargo { Name = "Example goods", MassKg = 18000, Loaded = false },
                new DriveInfoCargo { Name = "Example goods", MassKg = 18000, Loaded = true },
                new DriveInfoCargo { Name = null, MassKg = 0 },
            ],
        };

        DriveList.Load(details).Should().Be("curtainside, trailer.example, Example goods 18.0 t");
        DriveList.Load(new DriveDetails()).Should().Be("No trailer");
    }

    [Fact]
    public void Mods_WithVersions_StartsWithTheOneThatWins()
    {
        var details = new DriveDetails
        {
            Mods =
            [
                new DriveInfoMod { File = "first", Name = "First mod", Version = "1.0" },
                new DriveInfoMod { File = "second_v2.1", Name = "", Version = "2.1" },
                new DriveInfoMod { File = "third", Name = "Third mod" },
            ],
        };

        DriveList.Mods(details).Should().Be("Third mod, second_v2.1, First mod 1.0");
        DriveList.Mods(new DriveDetails { Mods = [] }).Should().Be("No mods");
        DriveList.Mods(new DriveDetails()).Should().Be("Not known");
    }

    [Fact]
    public void Deletion_SomeLockedAndOneRunning_NamesTheCountTheSizeAndWhatIsKept()
    {
        var locked = Drive("l", "ETS2", "Test Driver", "vehicle.example.city", 9_000_000);
        locked.Info.Locked = true;

        var (drives, question) = DriveList.Deletion([Newest, Middle, Oldest, locked], Newest.InfoPath.ToUpperInvariant());

        drives.Should().Equal(Middle, Oldest);
        question.Should().Be("Move 2 drives (2.9 MB) to the Recycle Bin? 1 drive kept: locked. 1 drive kept: still being recorded.");
    }

    [Fact]
    public void Deletion_OnlyADriveNotClosed_OffersNothing()
    {
        var open = Drive("o", "ETS2", "Test Driver", "vehicle.example.city", 100);
        open.Info.Complete = false;

        var (drives, question) = DriveList.Deletion([open], null);

        drives.Should().BeEmpty();
        question.Should().Be("Nothing to delete. 1 drive kept: still being recorded.");
    }

    [Fact]
    public void Deleted_SomeKept_SaysWhy()
    {
        DriveList.Deleted(new DriveDeletion(["a", "b"], 2048, [])).Should().Be("2 drives (2 KB) moved to the Recycle Bin.");
        DriveList.Deleted(new DriveDeletion(["a"], 2048, [("b", "locked"), ("c", "locked")]))
            .Should().Be("1 drive (2 KB) moved to the Recycle Bin. 2 drives kept: locked.");
    }

    private static DriveInfoTrailer Trailer(string body) => new() { Id = "trailer.example", BodyType = body };

    private static DriveEntry Drive(
        string name,
        string game,
        string? profile,
        string truck,
        long size) => new(
        name + ".json",
        new DriveDetails
        {
            Game = game,
            Complete = true,
            StartedAt = SimulatedDrive.Start,
            Profile = new DriveInfoProfile { Name = profile },
            Truck = new DriveInfoTruck { Id = truck },
            Cargo = [new DriveInfoCargo { Name = "Example goods" }],
            Mods = [new DriveInfoMod { Name = "Example mod", Version = "1.2" }],
        },
        size);
}
