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
        before.Truck.Parts.Certainty.Should().Be("likely", "its last rows ran with the other one");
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
    [InlineData(0, 0, "sure")] // on the road, after the save
    [InlineData(30, 0, "likely")] // in a pause: the workshop
    [InlineData(30, 20, "likely")] // on the road, but with a pause since the save
    public void Add_NewDriveWithTheSameTruck_KnowsThePartsAsFarAsTheSaveProvesThem(
        double pause,
        double drivenAfter,
        string certainty)
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(100);
        drive.Save();
        drive.Drive(40);
        if (pause > 0)
        {
            drive.Pause(pause).Drive(drivenAfter);
        }

        drive.StartsNewDrive = true;
        drive.Drive(70);
        drive.Session.End(DriveEnds.SwitchedOff, drive.Clock);

        var parts = drive.Infos()[1].Truck!.Parts!; // the same plate
        parts.Certainty.Should().Be(certainty);
        parts.Save!.Time.Should().BeNegative(); // always written with the parts
        drive.Infos()[0].Truck!.Parts!.Certainty.Should().Be(drivenAfter > 0 ? "likely" : "sure"); // saved in it
    }

    [Fact]
    public void Add_NewDriveAfterAPauseWithoutAPlate_KnowsNothing()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(100);
        drive.Save();
        drive.Drive(40).Pause(30);

        drive.StartsNewDrive = true;
        drive.Drive(70);

        drive.Infos()[1].Truck!.Parts.Should().BeNull("it can be another truck of the model"); // a drive always has its truck
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Add_EngineChangedAndTheButtonPressedOnTheRoad_ItsOwnSaveSaysIt(bool isSaved)
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(100);
        drive.Save();
        drive.Drive(40).Pause(60).Drive(20); // the workshop: the game does not save

        drive.StartsNewDrive = true;
        drive.Drive(120);
        if (isSaved)
        {
            drive.Save("example_730");
            drive.Drive(70);
        }

        drive.Session.End(DriveEnds.SimHubClosed, drive.Clock);

        drive.Infos().Should().HaveCount(2, "one engine from the button on is one drive");
        var truck = drive.Infos()[1].Truck!; // a drive always has its truck
        (truck.Parts!.Engine!.Contains("730"), truck.Parts.Certainty).Should().Be((isSaved, isSaved ? "sure" : "likely")); // the same plate
        truck.PartsAtEnd.Should().BeNull();
    }

    [Fact]
    public void Tick_OlderSaveLoadedBetweenTwoWithTheSameEngine_IsNotSure()
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(100);
        drive.Save("example_730");
        drive.Drive(20).Pause(20);
        drive.GameTimestamp = 1000; // an older save, with the 500
        drive.Drive(240).Pause(20);
        drive.GameTimestamp = 2000; // and back
        drive.Drive(100);
        drive.Save("example_730");
        drive.Drive(10);
        drive.Session.End(DriveEnds.SwitchedOff, drive.Clock);

        drive.Infos().Single().Truck!.Parts!.Certainty.Should().Be("likely"); // saved in it
    }

    [Fact]
    public void Add_EngineChangedAndAPauseBeforeTheFirstSave_DoesNotNameTheOldOne()
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(100);
        drive.Save();
        drive.Drive(40).Pause(60); // the workshop
        drive.StartsNewDrive = true;
        drive.Drive(200).Pause(10).Drive(20);
        drive.Save("example_730");
        drive.Drive(100);
        drive.Session.End(DriveEnds.SwitchedOff, drive.Clock);

        // Nobody can tell the workshop's pause from the other one.
        drive.Infos().Should().HaveCount(3);
        drive.Infos()[1].Truck!.Parts.Should().BeNull(); // a drive always has its truck
        drive.Infos()[1].Truck!.PartsAtEnd!.Engine.Should().EndWith("example_730.sii"); // asserted by this test
        drive.Infos()[2].Truck!.Parts!.Certainty.Should().Be("sure"); // saved in it
    }

    [Fact]
    public void Add_ClockSetBackAfterAnotherEngine_KeepsTheRows()
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Save();
        drive.Clock += 60;
        drive.Drive(70).Pause(60);
        drive.Save("example_730");
        drive.Pause(5);
        drive.ClockSetBy = -300;
        drive.Drive(200);
        drive.Session.End(DriveEnds.SwitchedOff, drive.Clock);

        drive.Infos().Sum(details => details.Rows).Should().BeGreaterThan(265 * DriveRecorder.RowsPerSecond);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public void Add_RowsWaitedForTheDisk_AnotherEngineSplitsTheDriveOnce(int secondsBehind)
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(100);
        drive.Save();
        drive.Drive(100).Pause(6); // the workshop
        var waiting = new Queue<DriveRow>();
        var saved = drive.Clock + 0.5;
        for (var i = 0; i < 120 * DriveRecorder.RowsPerSecond; i++)
        {
            waiting.Enqueue(drive.NextRow());
            if (drive.Clock > saved)
            {
                drive.Save("example_730");
                saved = double.PositiveInfinity;
            }

            if (waiting.Count > secondsBehind * DriveRecorder.RowsPerSecond)
            {
                drive.Session.Add(waiting.Dequeue());
            }

            drive.Session.Tick(drive.Clock, drive.Clock);
        }

        while (waiting.Count > 0)
        {
            drive.Session.Add(waiting.Dequeue());
        }

        drive.Session.End(DriveEnds.SwitchedOff, drive.Clock);

        drive.Infos().Should().HaveCount(2);
        drive.Infos().Sum(details => details.Rows).Should().Be(320 * DriveRecorder.RowsPerSecond);
        drive.Infos()[1].Truck!.Parts!.Certainty.Should().Be("sure"); // saved in it
    }

    [Fact]
    public void Add_CopyOfTheProfile_DoesNotTakeTheOthersSave()
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(70);
        drive.Save();
        drive.Drive(10);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);
        drive.Clock += 60;

        drive.Profile = SimulatedDrive.Profile1 with { Name = "Copy" };
        drive.Setup = drive.Setup with { SavedTruck = null }; // not saved yet
        drive.Drive(70);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Single(details => details.Profile!.Name == "Copy").Truck!.Parts.Should().BeNull(); // every drive has both
    }

    [Fact]
    public void End_SavedAMomentBefore_IsStillRead()
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(70);
        drive.Save();

        drive.Session.End(DriveEnds.NewDrive, drive.Clock);

        drive.Infos().Single().Truck!.Parts!.Engine.Should().EndWith("example_500.sii"); // saved in it
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_ValuesHalfFilledAtFirst_IsOneDriveAndSeesOtherGears(bool isGearboxChanged)
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(70);
        drive.Save();
        drive.Drive(10);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);
        drive.Clock += 60;

        drive.Truck = new DriveTruck { Id = WithPlate.Id };
        drive.Drive(1);
        drive.Truck = isGearboxChanged ? WithPlate with { ForwardRatios = [14f, 1f] } : WithPlate with { };
        drive.Drive(70);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Should().HaveCount(2);
        drive.Infos()[1].Rows.Should().Be(71 * DriveRecorder.RowsPerSecond);
        (drive.Infos()[1].Truck!.Parts?.Certainty).Should().Be(isGearboxChanged ? null : "likely"); // a drive always has its truck
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_SecondProfileNamedAMomentLater_ItsTruckIsFollowedToo(bool isGearboxChanged)
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(70);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);
        drive.Clock += 60;
        drive.Profile = null; // the game's log names it a moment later
        drive.Truck = WithPlate with { LicensePlate = "ZZ 9" };
        drive.Drive(5);
        drive.Profile = SimulatedDrive.Profile1 with { Name = "Second Driver" };
        drive.Drive(70);
        drive.Save(plate: "ZZ 9|exampleland");
        drive.Drive(20);

        if (isGearboxChanged)
        {
            drive.Pause(30);
            drive.Truck = drive.Truck with { ForwardRatios = [14f, 1f] };
        }
        else
        {
            drive.StartsNewDrive = true;
        }

        drive.Drive(70);
        drive.Session.End(DriveEnds.SwitchedOff, drive.Clock);

        var last = drive.Infos().Where(details => details.Profile!.Name == "Second Driver").Last(); // every drive has its profile
        (last.Truck!.Parts?.Certainty).Should().Be(isGearboxChanged ? null : "sure"); // a drive always has its truck
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Add_GearboxAndEngineChangedAndAJobTakenInOnePause_TheOldDriveDoesNotGetThem(bool isButtonPressed)
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Save(model: "example.city", plate: "ZZ 1"); // the truck driven before
        drive.Clock += 60;
        drive.Drive(180).Pause(20);
        drive.Save("example_730"); // as the job is taken
        drive.Pause(5);

        drive.Truck = WithPlate with { ForwardRatios = [14f, 1f] };
        drive.StartsNewDrive = isButtonPressed;
        drive.Drive(70);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos()[0].Truck!.Parts.Should().BeNull(); // a drive always has its truck
        drive.Infos()[0].Truck!.PartsAtEnd.Should().BeNull(); // as above
        drive.Infos()[1].Truck!.Parts.Should().BeNull("the save can be from before the workshop"); // as above
    }

    [Theory]
    [InlineData("")]
    [InlineData("button")]
    [InlineData("option")]
    public void Add_ValuesHalfFilledAfterTheWorkshop_TheOldDriveDoesNotGetTheNewParts(string alsoInThePause)
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(180).Pause(20);
        drive.Save("example_730");
        drive.Pause(5);

        drive.Truck = new DriveTruck { Id = WithPlate.Id };
        drive.StartsNewDrive = alsoInThePause == "button";
        if (alsoInThePause == "option")
        {
            drive.SetOption("g_brake_intensity", "0.5");
        }

        drive.Drive(1);
        drive.Truck = WithPlate with { ForwardRatios = [14f, 1f] };
        drive.Drive(70);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Should().HaveCount(2);
        drive.Infos()[0].Truck!.Parts.Should().BeNull(); // a drive always has its truck
    }

    [Theory]
    [InlineData("button")]
    [InlineData("option")]
    [InlineData("off and on")]
    [InlineData("another truck")]
    public void Add_GearboxChangedAndThenAnotherDrive_TheOldSaveStillDoesNotCount(string how)
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(100);
        drive.Save();
        drive.Drive(40).Pause(30);
        drive.Truck = WithPlate with { ForwardRatios = [14f, 1f] };
        drive.Drive(70);
        switch (how)
        {
            case "button":
                drive.StartsNewDrive = true;
                break;
            case "option":
                drive.Pause(10);
                drive.SetOption("g_brake_intensity", "0.5");
                break;
            case "off and on":
                drive.Session.End(DriveEnds.SwitchedOff, drive.Clock);
                break;
            default:
                drive.Pause(10);
                drive.Truck = SimulatedDrive.Longhaul with { Id = "vehicle.example.city", LicensePlate = "ZZ 1" };
                drive.Drive(70).Pause(10);
                drive.Truck = WithPlate with { ForwardRatios = [14f, 1f] };
                break;
        }

        drive.Drive(70);
        drive.Session.End(DriveEnds.GameClosed, drive.Clock);

        drive.Infos().Should().HaveCountGreaterThan(2);
        drive.Infos()[^1].Truck!.Parts.Should().BeNull("the only save has the old gearbox"); // a drive always has its truck
    }

    [Fact]
    public void Tick_FirstSaveAfterTheWorkshop_IsNotSureForTheRowsBefore()
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(240).Pause(60);
        drive.Save("example_730");
        drive.Pause(5).Drive(20);

        drive.Session.End(DriveEnds.SwitchedOff, drive.Clock);

        drive.Infos().Single().Truck!.Parts!.Certainty.Should().Be("likely"); // the same plate
    }

    [Fact]
    public void Add_AnotherProfileWithTheSameTruck_StartsWithoutTheFirstOnesSaves()
    {
        using var drive = new SimulatedDrive { Truck = WithPlate };
        drive.Drive(100);
        drive.Save();
        drive.Drive(40);
        drive.Session.End(DriveEnds.NoData, drive.Clock);

        drive.Setup = drive.Setup with { SavedTruck = null };
        drive.Clock += 60;
        drive.Profile = null; // the game's log names it a moment later
        drive.Drive(5);
        drive.Profile = SimulatedDrive.Profile1 with { Name = "Second Driver" };
        drive.Drive(70);

        var second = drive.Infos().Single(details => details.Profile!.Name == "Second Driver"); // every drive has its profile
        second.Truck!.Parts.Should().BeNull(); // a drive always has its truck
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
    public void Mark_InAPauseWithTheFileInUse_IsWrittenOnceItIsFree()
    {
        using var drive = new SimulatedDrive();
        drive.Drive(70);
        using (new FileStream(drive.InfoFiles().Single(), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            drive.Session.Mark(drive.Clock);
            drive.Pause(10);
        }

        drive.Infos().Single().Marks.Should().BeEmpty();
        drive.Pause(6);

        drive.Infos().Single().Marks.Should().ContainSingle();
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
