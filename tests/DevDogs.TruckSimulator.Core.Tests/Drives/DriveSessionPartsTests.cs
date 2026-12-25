using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

/// <summary>
/// What a drive learns from the game's saves, the player's marks and the wear, in the information file.
/// </summary>
public class DriveSessionPartsTests
{
    private static readonly DriveTruck WithPlate = SimulatedDrive.Longhaul with { LicensePlate = "AB 123 CD" };

    [Fact]
    public void Tick_FirstSaveOfTheDrive_GivesItsParts()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(300);

        drive.Save();
        drive.Drive(40);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        var truck = drive.Infos().Should().ContainSingle().Subject.Truck!; // a drive always has its truck
        truck.Parts!.Engine.Should().Be("/def/vehicle/truck/example.longhaul/engine/example_500.sii"); // asserted by this test
        truck.Parts.Cab.Should().Be("/def/vehicle/truck/example.longhaul/cabin/high.sii");
        truck.Parts.Certainty.Should().Be("sure");
        truck.Parts.PlateMatches.Should().BeNull("this telemetry has no plate");
        truck.Parts.Tyres.Select(tyre => (tyre.Path, tyre.Offset)).Should().Equal(
            ("/def/vehicle/f_tire/example.sii", 0), ("/def/vehicle/r_tire/example.sii", 0));
        truck.Parts.Save!.Slot.Should().Be("autosave_drive"); // always written with the parts
        truck.Parts.Save.WrittenAt.Should().BeCloseTo(SimulatedDrive.Start.AddSeconds(300), TimeSpan.FromSeconds(1));
        truck.Parts.Save.Time.Should().BeApproximately(299.95, 0.01);
        truck.Parts.Save.GameMinutes.Should().Be(12345);
        truck.PartsAtEnd.Should().BeNull();
    }

    [Theory]
    [InlineData("AB 123 CD", "likely")]
    [InlineData("", null)]
    [InlineData("XY 999", null)]
    public void Add_OnlyASaveFromBeforeTheDrive_CountsWithTheSamePlateOnly(
        string plate,
        string? certainty)
    {
        using var drive = new SimulatedDrive { Truck = SimulatedDrive.Longhaul with { LicensePlate = plate } };
        drive.Save();
        drive.Clock += 60;

        drive.Drive(70);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        (drive.Infos().Single().Truck!.Parts?.Certainty).Should().Be(certainty); // a drive always has its truck
    }

    [Fact]
    public void Tick_SaveFromBeforeAndOneInTheDrive_BecomesSure()
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Save();
        drive.Clock += 60;
        drive.Drive(70);
        drive.Infos().Single().Truck!.Parts!.Certainty.Should().Be("likely"); // the same plate

        drive.Save();
        drive.Drive(40);

        var parts = drive.Infos().Single().Truck!.Parts!; // as above
        parts.Certainty.Should().Be("sure");
        parts.Save!.Time.Should().BeInRange(69, 71); // always written with the parts
    }

    [Fact]
    public void Tick_SaveWithAnotherEngine_StartsANewDriveWithIt()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(100);
        drive.Save();
        drive.Drive(100);

        // The workshop shows nothing in the telemetry; the next save does.
        drive.Pause(60).Drive(100);
        drive.Save("example_730");
        drive.Drive(100);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        var (before, after) = (drive.Infos()[0], drive.Infos()[1]);
        before.EndReason.Should().Be("truck-changed");
        before.Truck!.Parts!.Engine.Should().EndWith("example_500.sii"); // saved in it
        before.Truck.PartsAtEnd!.Engine.Should().EndWith("example_730.sii"); // asserted by this test
        after.Truck!.Parts!.Engine.Should().EndWith("example_730.sii"); // asserted by this test
        after.Truck.Parts.Certainty.Should().Be("sure", "it goes on where the save was made");
        after.Truck.Parts.Save!.Time.Should().BeInRange(-3, 0); // always written with the parts
        after.Truck.PartsAtEnd.Should().BeNull();
        (before.Rows + after.Rows).Should().Be(400 * DriveRecorder.RowsPerSecond, "no row is lost between them");
    }

    [Fact]
    public void Tick_SaveWithAnotherEngineAsTheGameCloses_TheDriveSaysSo()
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(100);
        drive.Save();
        drive.Drive(100);

        drive.GameRuns = false;
        drive.Clock += 3;
        drive.Save("example_730");
        drive.Silence(10);

        var details = drive.Infos().Single();
        details.EndReason.Should().Be("game-closed");
        details.Truck!.Parts!.Engine.Should().EndWith("example_500.sii"); // saved in it
        details.Truck.PartsAtEnd!.Engine.Should().EndWith("example_730.sii"); // asserted by this test
        details.Truck.PartsAtEnd.Certainty.Should().Be("likely");
    }

    [Theory]
    [InlineData(false, "sure")]
    [InlineData(true, "likely")]
    public void Add_NewDriveWithTheSameTruck_KeepsTheParts(
        bool afterPause,
        string certainty)
    {
        using var drive = new SimulatedDrive();
        drive.Drive(100);
        drive.Save();
        drive.Drive(40);

        drive.Pause(afterPause ? 30 : 0);
        drive.AfterPause = afterPause;
        drive.StartsNewDrive = true;
        drive.Drive(70);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        var parts = drive.Infos()[1].Truck!.Parts!; // asserted by this test
        parts.Certainty.Should().Be(certainty);
        parts.Save!.Time.Should().BeNegative(); // always written with the parts
        drive.Infos()[0].Truck!.Parts!.Certainty.Should().Be("sure"); // saved in it
    }

    [Fact]
    public void Add_GearboxChangedInTheWorkshop_DoesNotTakeTheOldSavesParts()
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(100);
        drive.Save();
        drive.Drive(40).Pause(30);

        drive.Truck = WithPlate with { ForwardRatios = [14f, 1f] };
        drive.Drive(70);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos()[0].EndReason.Should().Be("truck-changed");
        drive.Infos()[1].Truck!.Parts.Should().BeNull("the save has the old gearbox"); // a drive always has its truck
    }

    [Fact]
    public void Add_AnotherTruckOfTheSameModel_IsAnotherDrive()
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(70);
        drive.Save();
        drive.Drive(10).Silence(20);

        drive.Truck = WithPlate with { LicensePlate = "AB 124 CD" };
        drive.Drive(70);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos()[0].EndReason.Should().Be("truck-changed");
        drive.Infos()[1].Truck!.Parts.Should().BeNull("the save has the other truck"); // a drive always has its truck
        drive.InfoFiles().Select(File.ReadAllText).Should().NotContain(text => text.Contains("124") || text.Contains("exampleland"));
    }

    [Fact]
    public void Add_PlateKnownAMomentLaterOrGoneForAMoment_StaysOneDrive()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(10);
        drive.Truck = WithPlate with { };
        drive.Drive(60);
        drive.Truck = SimulatedDrive.Longhaul with { };
        drive.Pause(5).Drive(10);
        drive.Truck = WithPlate with { };
        drive.Pause(5).Drive(10);

        drive.InfoFiles().Should().ContainSingle();
        drive.Session.HasDrive.Should().BeTrue();
    }

    [Fact]
    public void Tick_SaveOfAnotherTruck_ChangesNothing()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(100);

        drive.Save(model: "example.city");
        drive.Drive(40);

        drive.Infos().Single().Truck!.Parts.Should().BeNull(); // a drive always has its truck
        drive.Session.HasDrive.Should().BeTrue();
    }

    [Fact]
    public void Mark_WhileDriving_IsInTheFileAtOnceAndAfterACrash()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(30);
        drive.Session.Mark(drive.Clock);
        drive.Drive(40);

        drive.Session.Mark(drive.Clock);

        var onDisk = drive.Infos().Single();
        onDisk.Complete.Should().BeFalse();
        onDisk.Marks.Should().Equal([29.95, 69.95], (mark, expected) => Math.Abs(mark - expected) < 0.01);
        drive.Session.Status(drive.Clock).Marks.Should().Be(2);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);
        drive.Infos().Single().Marks.Should().Equal(onDisk.Marks);
    }

    [Fact]
    public void Mark_WithoutADrive_DoesNothing()
    {
        using var drive = new SimulatedDrive();

        drive.Session.Mark(drive.Clock);
        drive.Drive(70);

        drive.Infos().Single().Marks.Should().BeEmpty();
    }

    [Fact]
    public void Mark_HeldDownForever_KeepsTheListShort()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(1);

        Enumerable.Range(0, 1000).ToList().ForEach(_ => drive.Session.Mark(drive.Clock));
        drive.Drive(70);

        drive.Infos().Single().Marks.Should().HaveCount(500);
    }

    [Fact]
    public void Add_WearRead_HasTheStartAndTheEndOfTruckAndTrailer()
    {
        using var drive = new SimulatedDrive { Trailers = [SimulatedDrive.Box] };
        drive.Wear = Wear(0, 0); // a truck just loaded
        drive.Drive(1);
        drive.Wear = Wear(0.1, 0.2);
        drive.Drive(30);
        drive.Wear = Wear(0.11, 0.21);
        drive.Drive(30);
        drive.Trailers = [];
        drive.Wear = new DriveWear(new DriveTruckWear(0.12, 0.12, 0.12, 0.12, 0.12), []);
        drive.Drive(30);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        var details = drive.Infos().Single();
        details.Truck!.Wear!.Start!.Engine.Should().Be(0.1); // asserted by this test
        details.Truck.Wear.End!.Engine.Should().Be(0.12); // written with the start
        var trailer = details.Trailers.Single();
        trailer.Wear!.Start!.Cargo.Should().Be(0.2); // asserted by this test
        trailer.Wear.End!.Cargo.Should().Be(0.21); // written with the start
    }

    [Fact]
    public void Add_AnotherTrailerCoupled_HasItsOwnWear()
    {
        using var drive = new SimulatedDrive { Trailers = [SimulatedDrive.Box], Wear = Wear(0.1, 0.5) };
        drive.Drive(40);
        drive.Trailers = [SimulatedDrive.Box with { Id = "trailer.example.other" }];
        drive.Wear = Wear(0.1, 0.01);
        drive.Drive(40);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Single().Trailers.Select(trailer => (trailer.Wear!.Start!.Body, trailer.Wear.End!.Body)) // wear was given for both
            .Should().Equal((0.5, 0.5), (0.01, 0.01));
    }

    [Fact]
    public void Add_NoWearGiven_IsNull()
    {
        using var drive = new SimulatedDrive { Trailers = [SimulatedDrive.Box] };
        drive.Drive(70);

        drive.Infos().Single().Truck!.Wear.Should().BeNull(); // a drive always has its truck
        drive.Infos().Single().Trailers.Single().Wear.Should().BeNull();
        File.ReadAllText(drive.InfoFiles().Single()).Should().Contain("\"parts\": null").And.Contain("\"wear\": null").And.Contain("\"marks\": []");
    }

    private static DriveWear Wear(
        double truck,
        double trailer) => new(
        new DriveTruckWear(truck, truck, truck, truck, truck),
        [(1, new DriveTrailerWear(trailer, trailer, trailer, trailer))]);
}
