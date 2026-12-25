using DevDogs.TruckSimulator.Core.Drives;
using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

/// <summary>
/// Times are seconds after <see cref="SimulatedDrive.Start"/>. The truck drives from 100 to 700 with a pause from 400 to 500
/// unless a test says otherwise, so the stretches are 100 to 400 and 500 to 700.
/// </summary>
public class DriveTruckPartsTests
{
    private const string Plate = "AB 123 CD";

    private static readonly DriveTruck Truck = SimulatedDrive.Longhaul with { LicensePlate = Plate };

    private readonly DriveTruckParts _parts = new();
    private double _loadedAt; // the game's own clock starts over when a save is loaded

    [Theory]
    [InlineData(300, Plate, "AB 123 CD|exampleland", "likely", true)] // in the first stretch: nothing proves the second
    [InlineData(600, Plate, "AB 123 CD|exampleland", "likely", true)] // in the second: nothing proves the first
    [InlineData(300, "", "AB 123 CD|exampleland", "likely", null)]
    [InlineData(600, Plate, "", "likely", null)]
    [InlineData(300, "XY 999", "AB 123 CD|exampleland", "likely", false)]
    [InlineData(450, Plate, "AB 123 CD|exampleland", "likely", true)] // in the pause
    [InlineData(450, "", "AB 123 CD|exampleland", "likely", null)]
    [InlineData(450, "XY 999", "AB 123 CD|exampleland", null, null)] // the truck before a quick job
    [InlineData(50, Plate, "AB 123 CD|exampleland", "likely", true)] // before the drive
    [InlineData(50, "", "AB 123 CD|exampleland", null, null)]
    [InlineData(50, "XY 999", "AB 123 CD|exampleland", null, null)]
    [InlineData(705, Plate, "AB 123 CD|exampleland", "likely", true)] // after it
    [InlineData(705, Plate, "", null, null)]
    public void Find_OneSave_CountsByItsTimeAndPlate(
        double time,
        string plate,
        string savedPlate,
        string? certainty,
        bool? plateMatches)
    {
        DriveWithAPause(Truck with { LicensePlate = plate });

        Saw(SimulatedDrive.SavedTruck(time, plate: savedPlate));

        var known = Find(plate: plate).Known;
        (known?.Certainty).Should().Be(certainty);
        (known?.PlateMatches).Should().Be(plateMatches);
        (known?.Save?.Time).Should().Be(certainty is null ? null : time - 100);
    }

    [Theory]
    [InlineData(Plate, "sure")]
    [InlineData("", "sure")]
    [InlineData("XY 999", "likely")]
    public void Find_DrivenWithoutAGap_IsProvenByOneSave(
        string plate,
        string certainty)
    {
        Rows(100, 400, Truck with { LicensePlate = plate });

        Saw(SimulatedDrive.SavedTruck(390));

        Find(plate: plate).Known!.Certainty.Should().Be(certainty); // written while it drove
    }

    [Theory]
    [InlineData(300, 600, Plate, "sure", new[] { 0.0, 300, 400, 600 })]
    [InlineData(300, 600, "", "sure", new[] { 0.0, 300, 400, 600 })]
    [InlineData(300, 600, "XY 999", "likely", new double[0])]
    [InlineData(300, 310, Plate, "likely", new[] { 0.0, 300 })]
    [InlineData(300, 705, Plate, "likely", new[] { 0.0, 300 })] // after the drive: another engine can have come and gone in the pause
    [InlineData(450, 600, Plate, "likely", new[] { 400.0, 600 })]
    [InlineData(50, 705, Plate, "likely", new double[0])]
    public void Find_TwoSavesWithTheSameParts_EachProvesItsOwnStretch(
        double one,
        double other,
        string plate,
        string certainty,
        double[] proven)
    {
        DriveWithAPause(Truck with { LicensePlate = plate });

        Saw(SimulatedDrive.SavedTruck(one));
        Saw(SimulatedDrive.SavedTruck(other));

        var known = Find(plate: plate).Known!; // written while it drove, or the same plate
        known.Certainty.Should().Be(certainty);
        known.Proven.SelectMany(range => range).Should().Equal(proven);
        known.Save!.Time.Should().Be(other - 100); // always written with the parts
    }

    [Fact]
    public void Find_StretchWithoutASaveBetweenTwoWithTheSameParts_IsNotProven()
    {
        DriveWithAPause(Truck);
        Rows(800, 1000);

        Saw(SimulatedDrive.SavedTruck(300));
        Saw(SimulatedDrive.SavedTruck(900));

        Find().Known!.Certainty.Should().Be("likely", "another engine can have been tried in the middle"); // written while it drove
    }

    [Fact]
    public void Find_TwoEnginesSavedInOneStretch_ProveNothing()
    {
        // Parts would then change while rows come, against everything known of the game.
        Rows(100, 400, Truck);
        Saw(SimulatedDrive.SavedTruck(200));

        Saw(SimulatedDrive.SavedTruck(300, engine: "example_730"));

        var known = Find().Known!; // written while it drove
        known.Certainty.Should().Be("likely");
        known.Proven.Should().BeEmpty();
    }

    [Fact]
    public void Find_DriveStartedInTheMiddleOfAStretch_IsProvenByASaveFromBeforeIt()
    {
        Rows(100, 200, Truck);
        Saw(SimulatedDrive.SavedTruck(150));

        Rows(201, 300, Truck); // the button

        var known = Find(plate: "").Known!; // the same stretch
        known.Certainty.Should().Be("sure");
        known.Proven.Should().ContainSingle().Which.Should().Equal(0, 99);
    }

    [Theory]
    [InlineData(2.5, "sure")]
    [InlineData(3.5, "likely")]
    public void Find_GapInTheRows_CountsWhenSomethingCouldBeChangedInIt(
        double gap,
        string certainty)
    {
        Rows(100, 400, Truck);
        Rows(400 + gap, 700);

        Saw(SimulatedDrive.SavedTruck(600));

        Find().Known!.Certainty.Should().Be(certainty); // written while it drove
    }

    [Fact]
    public void Find_SaveLoadedInAMoment_IsAGapToo()
    {
        Rows(100, 400, Truck);
        Rows(401, 700, isLoaded: true);

        Saw(SimulatedDrive.SavedTruck(600));

        Find().Known!.Certainty.Should().Be("likely"); // written while it drove
    }

    [Theory]
    [InlineData("example.city")]
    [InlineData("example.longhaul_2")]
    [InlineData("longhaul")]
    public void Find_AnotherModel_SaysNothing(string model)
    {
        Rows(100, 400, Truck);

        Saw(SimulatedDrive.SavedTruck(300, model: model));

        Find().Known.Should().BeNull();
    }

    [Fact]
    public void Find_SaveThatNamesNoPart_SaysNothing()
    {
        Rows(100, 400, Truck);
        var saved = SimulatedDrive.SavedTruck(300);

        Saw(saved with { Truck = saved.Truck with { Parts = new SaveTruckParts(null, null, null, null, []) } });

        Find().Known.Should().BeNull();
    }

    [Fact]
    public void Find_AnotherEngineAfterThePause_IsNotTheDrives()
    {
        DriveWithAPause(Truck);
        Saw(SimulatedDrive.SavedTruck(300));

        Saw(SimulatedDrive.SavedTruck(600, engine: "example_730"));

        var (known, others) = Find();
        known!.Engine.Should().EndWith("example_500.sii"); // the first save
        known.Certainty.Should().Be("likely", "the second stretch ran with the other one");
        others!.Engine.Should().EndWith("example_730.sii"); // asserted by this test
        others.Certainty.Should().Be("sure", "that is what the drive ended with");
    }

    [Fact]
    public void Find_AnotherEngineSavedInTheGapAfterTheDrive_LeavesTheDriveSure()
    {
        Rows(100, 400, Truck);
        Saw(SimulatedDrive.SavedTruck(300));

        Saw(SimulatedDrive.SavedTruck(450, engine: "example_730"));

        var (known, others) = Find();
        known!.Certainty.Should().Be("sure"); // the first save
        others!.Certainty.Should().Be("likely"); // asserted by this test
    }

    [Fact]
    public void Find_OlderSaveHasAnotherEngine_TheOneThatProvesEveryRowWins()
    {
        Rows(0, 60, Truck);
        Saw(SimulatedDrive.SavedTruck(50));
        Rows(100, 400, Truck);

        Saw(SimulatedDrive.SavedTruck(300, engine: "example_730"));

        var (known, others) = Find();
        known!.Engine.Should().EndWith("example_730.sii"); // asserted by this test
        known.Certainty.Should().Be("sure");
        others.Should().BeNull();
    }

    [Theory]
    [InlineData(true, "likely")]
    [InlineData(false, null)]
    public void Find_OnlyASaveFromBeforeTheDriveAndALaterOneWithAnotherEngine_KeepsItOnlyWhenTheTelemetryShowedTheChange(
        bool isShown,
        string? certainty)
    {
        Saw(SimulatedDrive.SavedTruck(50));
        DriveWithAPause(Truck);

        Saw(SimulatedDrive.SavedTruck(isShown ? 750 : 600, engine: "example_730"));

        var (known, others) = Find(changedAfter: isShown ? 700 : null);
        (known?.Certainty).Should().Be(certainty);
        others!.Engine.Should().EndWith("example_730.sii"); // asserted by this test
    }

    [Theory]
    [InlineData("chassis")]
    [InlineData("cab")]
    [InlineData("engine")]
    [InlineData("transmission")]
    [InlineData("tyres")]
    [InlineData("tyre's place")]
    public void Find_OneOtherPart_AreOtherParts(string part)
    {
        DriveWithAPause(Truck);
        Saw(SimulatedDrive.SavedTruck(300));

        Saw(With(SimulatedDrive.SavedTruck(600), parts => part switch
        {
            "chassis" => parts with { Chassis = "/def/other.sii" },
            "cab" => parts with { Cab = "/def/other.sii" },
            "engine" => parts with { Engine = "/def/other.sii" },
            "transmission" => parts with { Transmission = "/def/other.sii" },
            "tyres" => parts with { Tyres = [parts.Tyres[0], parts.Tyres[1] with { Path = "/def/other.sii" }] },
            _ => parts with { Tyres = [parts.Tyres[0], parts.Tyres[1] with { Offset = 2 }] },
        }));

        Find().Others.Should().NotBeNull();
    }

    [Fact]
    public void Find_PartOneSaveDoesNotName_IsNotAnotherOne()
    {
        DriveWithAPause(Truck);
        Saw(SimulatedDrive.SavedTruck(300));

        Saw(With(SimulatedDrive.SavedTruck(600), parts => parts with { Engine = null }));

        Find().Others.Should().BeNull();
    }

    [Theory]
    [InlineData(600, Plate, "sure")]
    [InlineData(600, "XY 999", "likely")]
    [InlineData(450, Plate, "likely")] // in the pause: the parts can have been changed again
    public void Find_OtherParts_AreSureWhenTheSaveProvesTheEnd(
        double at,
        string plate,
        string certainty)
    {
        DriveWithAPause(Truck);
        Saw(SimulatedDrive.SavedTruck(300));

        Saw(SimulatedDrive.SavedTruck(at, plate: plate, engine: "example_730"));

        Find().Others!.Certainty.Should().Be(certainty); // written in the drive
    }

    [Fact]
    public void Find_OtherPartsAndAnotherPause_AreNotSureAtTheEnd()
    {
        DriveWithAPause(Truck);
        Rows(800, 900);
        Saw(SimulatedDrive.SavedTruck(300));

        Saw(SimulatedDrive.SavedTruck(600, engine: "example_730"));

        Find().Others!.Certainty.Should().Be("likely"); // written while it drove
    }

    [Fact]
    public void Find_NoPlateAndSavedAfterTheTelemetryShowedAnotherTruck_IsTheOtherOnes()
    {
        DriveWithAPause(Truck with { LicensePlate = "" });
        Saw(SimulatedDrive.SavedTruck(300));

        Saw(SimulatedDrive.SavedTruck(600, engine: "example_730"));

        Find(plate: "", changedAfter: 400).Others.Should().BeNull();
    }

    [Fact]
    public void Saw_NewestSaveDeleted_PutsTheOlderOneInItsPlace()
    {
        DriveWithAPause(Truck);
        Saw(SimulatedDrive.SavedTruck(600, engine: "example_730"));

        Saw(SimulatedDrive.SavedTruck(300));

        Find().Others!.Engine.Should().EndWith("example_730.sii"); // the later one
    }

    [Theory]
    [InlineData(-4, "likely")]
    [InlineData(-1, "sure")] // clocks do not agree to the millisecond
    public void Saw_WrittenLaterThanNow_ProvesNothing(
        double age,
        string certainty)
    {
        Rows(100, 200, Truck);

        _parts.Saw(SimulatedDrive.SavedTruck(199), 199, At(199 + age));
        Rows(201, 300);

        Find().Known!.Certainty.Should().Be(certainty); // the same plate
    }

    [Theory]
    [InlineData(500, 0)] // else it would be in the first stretch
    [InlineData(-300, 0)]
    [InlineData(1, 1)] // clocks do not agree to the millisecond
    public void Saw_ClockSetSinceTheLookBefore_ProvesNothing(
        double clockSetBy,
        int proven)
    {
        Rows(100, 290, Truck);
        Rows(500, 700);
        _parts.Saw(null, 690, At(690));

        _parts.Saw(SimulatedDrive.SavedTruck(695), 700, At(700 + clockSetBy));
        Find().Known!.Proven.Should().HaveCount(proven); // the same plate

        Rows(701, 800);
        _parts.Saw(SimulatedDrive.SavedTruck(750 + clockSetBy), 800, At(800 + clockSetBy));
        Find().Known!.Proven.Should().ContainSingle().Which.Should().Equal(400, 700); // the next save is in its place again
    }

    [Fact]
    public void Saw_AgainAfterTheClockWasSetBack_KeepsItsPlace()
    {
        Rows(100, 200, Truck);
        Saw(SimulatedDrive.SavedTruck(150));
        Rows(300, 400);

        _parts.Saw(SimulatedDrive.SavedTruck(150), 400, At(200));
        _parts.Saw(SimulatedDrive.SavedTruck(150), 401, At(201));

        Find().Known!.Proven.Should().ContainSingle().Which.Should().Equal(0, 100); // the same plate
    }

    [Fact]
    public void Start_AnotherTruckOfTheModel_HasItsOwnSavesAndHistory()
    {
        var other = Truck with { LicensePlate = "XY 999", ForwardRatios = [14f, 1f] };
        Saw(SimulatedDrive.SavedTruck(50, plate: "XY 999"));
        Rows(100, 200, Truck);

        Rows(300, 400, other);
        Find(plate: "XY 999").Known.Should().NotBeNull("its gears are not a change");

        Rows(500, 600, other with { ForwardRatios = [15f, 1f] });
        Rows(700, 800, Truck);
        Rows(900, 1000, other with { ForwardRatios = [15f, 1f] });
        Find(plate: "XY 999").Known.Should().BeNull("the save is from before its gears were changed");
    }

    [Fact]
    public void Start_AnotherModel_HasItsOwnHistory()
    {
        var city = Truck with { Id = "vehicle.example.city", LicensePlate = "", ForwardRatios = [14f, 1f] };
        Saw(SimulatedDrive.SavedTruck(50));
        Rows(100, 200, city);

        Rows(300, 400, Truck);

        Find().Known.Should().NotBeNull("its gears are not a change");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Confirm_GearsChangedButKnownLate_OlderSavesDoNotCount(bool isPlateMissing)
    {
        var regeared = Truck with { ForwardRatios = [14f, 1f] };
        Rows(100, 200, Truck);
        Saw(SimulatedDrive.SavedTruck(150));

        // Half filled at first.
        Rows(300, 310, isPlateMissing ? new DriveTruck { Id = Truck.Id } : new DriveTruck { Id = Truck.Id, LicensePlate = Plate });
        _parts.Confirm(regeared);

        Find().Known.Should().BeNull();
        Saw(SimulatedDrive.SavedTruck(305));
        Find().Known.Should().NotBeNull();
    }

    [Fact]
    public void Confirm_SameGearsKnownLate_OlderSavesStillCount()
    {
        Rows(100, 200, Truck);
        Saw(SimulatedDrive.SavedTruck(150));

        Rows(300, 310, new DriveTruck { Id = Truck.Id, LicensePlate = Plate });
        Find().Known.Should().NotBeNull("values that are not filled yet are not a change");
        _parts.Confirm(Truck);

        Find().Known.Should().NotBeNull();
    }

    [Theory]
    [InlineData("at once")]
    [InlineData("before the plate")]
    [InlineData("after the plate")]
    public void Confirm_PlateFirstKnownWithOtherGears_OlderSavesDoNotCount(string gears)
    {
        var regeared = Truck with { ForwardRatios = [14f, 1f] };
        Rows(100, 200, Truck with { LicensePlate = "" });
        Saw(SimulatedDrive.SavedTruck(150));

        Rows(300, 310, gears switch
        {
            "at once" => regeared,
            "before the plate" => regeared with { LicensePlate = "" },
            _ => new DriveTruck { Id = Truck.Id, LicensePlate = Plate },
        });
        _parts.Confirm(regeared);

        Find().Known.Should().BeNull();
    }

    [Fact]
    public void Confirm_PlateMissingAsTheGearsChanged_OlderSavesDoNotCount()
    {
        Rows(100, 200, Truck);
        Saw(SimulatedDrive.SavedTruck(150));

        Rows(300, 310, Truck with { LicensePlate = "", ForwardRatios = [14f, 1f] });
        _parts.Confirm(Truck with { ForwardRatios = [14f, 1f] });

        Find().Known.Should().BeNull();
    }

    [Fact]
    public void Find_GearsChangedInThePause_SavesCountOnTheirOwnSideOnly()
    {
        Rows(100, 400, Truck);
        Saw(SimulatedDrive.SavedTruck(300));
        Saw(SimulatedDrive.SavedTruck(450, engine: "example_730")); // before or after the workshop: nobody knows
        var regeared = Truck with { ForwardRatios = [14f, 1f] };
        var row = Row(500);
        var changedAfter = _parts.LastBefore(row);

        var before = Find(changedAfter: changedAfter);
        _parts.Start(row, regeared);
        Rows(501, 700);

        changedAfter.Should().Be(400);
        before.Known!.Engine.Should().EndWith("example_500.sii"); // saved in it
        before.Known.Certainty.Should().Be("sure");
        Find().Known.Should().BeNull();
        Saw(SimulatedDrive.SavedTruck(600, engine: "example_730"));
        Find().Known!.Certainty.Should().Be("sure"); // saved in it
    }

    [Fact]
    public void LastBefore_ChangeSeenAFewRowsLate_IsBeforeTheGap()
    {
        Rows(100, 400, Truck);
        Rows(500, 502);

        _parts.LastBefore(Row(503)).Should().Be(400);
        _parts.LastBefore(Row(600)).Should().Be(502);
    }

    [Fact]
    public void Of_AnotherProfile_ForgetsTheSaves()
    {
        _parts.Of(TruckGame.Ets2, SimulatedDrive.Profile1);
        Rows(100, 400, Truck);
        Saw(SimulatedDrive.SavedTruck(300));

        _parts.Of(TruckGame.Ets2, null);
        _parts.Of(TruckGame.Ets2, SimulatedDrive.Profile1 with { });
        Find().Known.Should().NotBeNull();

        _parts.Of(TruckGame.Ets2, SimulatedDrive.Profile1 with { Name = "Second Driver" });
        Find().Known.Should().BeNull();
    }

    [Theory]
    [InlineData(TruckGame.Ats, "one")]
    [InlineData(TruckGame.Ets2, "two")]
    public void Of_AnotherGameOrFolder_ForgetsTheSavesAndTheTrucks(
        TruckGame game,
        string folder)
    {
        _parts.Of(TruckGame.Ets2, SimulatedDrive.Profile1 with { Folder = "one" });
        Rows(100, 200, Truck);
        Saw(SimulatedDrive.SavedTruck(150));

        _parts.Of(game, SimulatedDrive.Profile1 with { Folder = folder });
        Rows(300, 400, Truck with { ForwardRatios = [14f, 1f] });

        Find().Known.Should().BeNull();
        Saw(SimulatedDrive.SavedTruck(250));
        Find().Known.Should().NotBeNull("another profile's truck had the other gears");
    }

    [Fact]
    public void Find_ManyPausesInADrive_IsSureOnlyWhenEachStretchHasASave()
    {
        Rows(0, 60, Truck);
        for (var pause = 1; pause <= 100; pause++)
        {
            Saw(SimulatedDrive.SavedTruck((pause * 100) - 50));
            Rows(pause * 100, (pause * 100) + 60);
        }

        Find().Known!.Certainty.Should().Be("likely"); // saved in it
        Saw(SimulatedDrive.SavedTruck((100 * 100) + 30));

        Find().Known!.Certainty.Should().Be("sure"); // as above
        Find().Known!.Proven.Should().HaveCount(101); // as above
    }

    [Fact]
    public void Find_AfterDaysOfDriving_StillKnowsTheLastSaves()
    {
        for (var hour = 0; hour < 100; hour++)
        {
            Rows(hour * 3600, (hour * 3600) + 1800, Truck);
            Find().Known?.Certainty.Should().Be("likely"); // the same plate
            Saw(SimulatedDrive.SavedTruck((hour * 3600) + 1000));
            Find().Known!.Certainty.Should().Be("sure"); // saved in it
        }
    }

    [Theory]
    [InlineData("AB 123 CD", "AB 123 CD|exampleland", true)]
    [InlineData("AB 123 CD", "<offset hshift=5 vshift=0><img src=/material/ui/lp/example.mat>ab123<ret>cd  |exampleland", true)]
    [InlineData("<color value=FF000000>AB 123 CD", "AB-123-CD", true)]
    [InlineData("AB 123 CD", "AB 124 CD|exampleland", false)]
    [InlineData("AB 123 CD", "|exampleland", null)]
    [InlineData(null, "AB 123 CD", null)]
    [InlineData("<img src=/x.mat>", "AB 123 CD", null)]
    public void SamePlate_WhatTheSaveAdds_DoesNotCount(
        string? one,
        string? other,
        bool? expected)
    {
        DriveTruckParts.SamePlate(one, other).Should().Be(expected);
        DriveTruckParts.SamePlate(other, one).Should().Be(expected);
    }

    private static DateTime At(double time) => SimulatedDrive.Start.AddSeconds(time);

    private static DriveSavedTruck With(
        DriveSavedTruck saved,
        Func<SaveTruckParts, SaveTruckParts> change) => saved with { Truck = saved.Truck with { Parts = change(saved.Truck.Parts) } };

    private DriveRow Row(double time) => new() { Clock = time, Utc = At(time), GameTimestamp = (ulong)((time - _loadedAt + 1) * 1000) };

    private void DriveWithAPause(DriveTruck truck)
    {
        Rows(100, 400, truck);
        Rows(500, 700);
    }

    // A row a second, both ends included. With a truck the first one starts a drive.
    private void Rows(
        double from,
        double to,
        DriveTruck? truck = null,
        bool isLoaded = false)
    {
        _loadedAt = isLoaded ? from : _loadedAt;
        for (var time = from; time <= to; time++)
        {
            if (truck is not null && time == from)
            {
                _parts.Start(Row(time), truck);
            }
            else
            {
                _parts.Add(Row(time));
            }
        }
    }

    private (DriveInfoParts? Known, DriveInfoParts? Others) Find(
        string plate = Plate,
        double? changedAfter = null) => _parts.Find(Truck.Id, plate, changedAfter);

    private void Saw(DriveSavedTruck saved) => _parts.Saw(saved, (saved.WrittenAt - SimulatedDrive.Start).TotalSeconds, saved.WrittenAt);
}
