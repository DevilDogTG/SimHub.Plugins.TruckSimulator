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

        groups.Select(group => (group.Place, group.Truck, group.Drives.Count, group.SizeBytes)).Should().Equal(
            ("ETS2, Test Driver", "vehicle.example.city", 2, 4_000_000),
            ("ETS2, Test Driver", "vehicle.example.longhaul", 1, 2_000_000),
            ("ATS, unknown profile", "vehicle.example.city", 1, 500));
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
        DriveList.Trailers(details).Should().Equal("curtainside", "trailer.example");
        DriveList.Cargo(details).Should().Equal("Example goods 18.0 t");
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
    public void PartRows_FromASave_NamesTheFiles()
    {
        var details = WithParts("example_500", "sure", true);

        DriveList.PartRows(details.Truck!.Parts).Should().Equal(("Engine", "example_500"), ("Gearbox", "example_12"), ("Cab", "high")); // made with a truck
        DriveList.PartRows(null).Should().BeEmpty();
    }

    [Theory]
    [InlineData("sure", true, "")]
    [InlineData("likely", true, "Likely: no save was made while it drove.")]
    [InlineData("likely", false, "Likely: the save has another licence plate.")]
    public void PartsDoubt_FromASave_SaysHowSureItIs(
        string certainty,
        bool plateMatches,
        string expected)
    {
        DriveList.PartsDoubt(WithParts("example_500", certainty, plateMatches)).Should().Be(expected);
        DriveList.PartsDoubt(new DriveDetails()).Should().Be("Not known.");
    }

    [Fact]
    public void PartsDoubt_ProvenForSomeOfTheDrive_SaysForHowLong()
    {
        var details = WithParts("example_500", "likely", true);
        details.DrivingSeconds = 1800;
        details.Truck!.Parts!.Proven = [[0, 300.5], [700, 1000]]; // made with both

        DriveList.PartsDoubt(details).Should().Be("Saves prove it for 10:00 of 30:00.");
        details.DrivingSeconds = 598;
        DriveList.PartsDoubt(details).Should().Be("Saves prove it for almost the whole drive.");
    }

    [Fact]
    public void PartsDoubt_OthersLater_NamesThem()
    {
        var details = WithParts("example_500", "sure", true);
        details.Truck!.PartsAtEnd = WithParts("example_730", "sure", true).Truck!.Parts; // made with both

        DriveList.PartsDoubt(details).Should().Be("Changed during or after the drive to: engine example_730, gearbox example_12, cab high.");
        details.Truck.Parts = null;
        DriveList.PartsDoubt(details).Should().Be("Not known. A save during or after the drive has: engine example_730, gearbox example_12, cab high.");
    }

    [Theory]
    [InlineData("example_500", 1)]
    [InlineData("example_730", 1)]
    [InlineData("example_900", 0)]
    public void Groups_FilterForAPart_LooksAtTheStartAndTheEnd(
        string filter,
        int expected)
    {
        var details = WithParts("example_500", "sure", true);
        details.Truck!.PartsAtEnd = WithParts("example_730", "sure", true).Truck!.Parts; // made with both

        DriveList.Groups([new DriveEntry("x.json", details, 1)], filter).Should().HaveCount(expected);
    }

    [Fact]
    public void Marks_Moments_AreInTheDrivesOwnTime()
    {
        DriveList.Marks(new DriveDetails { Marks = [42.5, 3909] }).Should().Be("0:42, 1:05:09");
        DriveList.Marks(new DriveDetails { Marks = [.. Enumerable.Range(0, 12).Select(i => (double)i)] }).Should().EndWith("0:09, ...");
        DriveList.Marks(new DriveDetails()).Should().BeEmpty();
        DriveText.Marks(1).Should().Be("1 mark");
        DriveText.Marks(3).Should().Be("3 marks");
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

    private static DriveDetails WithParts(
        string engine,
        string certainty,
        bool plateMatches) => new()
    {
        Truck = new DriveInfoTruck
        {
            Parts = new DriveInfoParts
            {
                Engine = $"/def/vehicle/truck/example.longhaul/engine/{engine}.sii",
                Transmission = "/def/vehicle/truck/example.longhaul/transmission/example_12.sii",
                Cab = "/def/vehicle/truck/example.longhaul/cabin/high.sii",
                Certainty = certainty,
                PlateMatches = plateMatches,
            },
        },
    };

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
