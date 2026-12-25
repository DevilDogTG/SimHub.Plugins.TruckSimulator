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

        _parts.Saw(SimulatedDrive.SavedTruck(time, plate: savedPlate));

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

        _parts.Saw(SimulatedDrive.SavedTruck(390));

        Find(plate: plate).Known!.Certainty.Should().Be(certainty); // written while it drove
    }

    [Theory]
    [InlineData(300, 600, Plate, "sure")]
    [InlineData(300, 705, Plate, "sure")] // the game saves as it closes
    [InlineData(300, 600, "", "sure")] // one in each stretch
    [InlineData(50, 600, Plate, "likely")] // an older save can have been loaded as the game started
    [InlineData(50, 705, Plate, "likely")]
    [InlineData(450, 600, Plate, "likely")]
    public void Find_TwoSavesWithTheSameParts_ProveTheirStretchesAndWhatIsBetween(
        double one,
        double other,
        string plate,
        string certainty)
    {
        DriveWithAPause(Truck with { LicensePlate = plate });

        _parts.Saw(SimulatedDrive.SavedTruck(one));
        _parts.Saw(SimulatedDrive.SavedTruck(other));

        var known = Find(plate: plate).Known!; // written while it drove, or the same plate
        known.Certainty.Should().Be(certainty);
        known.Save!.Time.Should().Be(other - 100); // always written with the parts
    }

    [Theory]
    [InlineData(Plate, false, "sure")]
    [InlineData(Plate, true, "likely")] // the save that was loaded can have another engine
    [InlineData("", false, "likely")] // a quick job in a truck of the same model
    [InlineData("XY 999", false, "likely")]
    public void Find_StretchWithoutASaveBetweenTwoWithTheSameParts_IsProvenByThePlateOnly(
        string plate,
        bool isLoaded,
        string certainty)
    {
        Rows(100, 400, Truck with { LicensePlate = plate });
        Rows(500, 700, isLoaded: isLoaded);
        Rows(800, 1000, isLoaded: isLoaded);

        _parts.Saw(SimulatedDrive.SavedTruck(300));
        _parts.Saw(SimulatedDrive.SavedTruck(900));

        Find(plate: plate).Known!.Certainty.Should().Be(certainty); // written while it drove
    }

    [Fact]
    public void Find_GameClockNotKnown_AnyGapCanBeALoadedSave()
    {
        _parts.Start(new DriveRow { Utc = At(100) }, Truck);
        _parts.Add(new DriveRow { Utc = At(102) });
        _parts.Add(new DriveRow { Utc = At(200) });
        _parts.Add(new DriveRow { Utc = At(300) });
        _parts.Saw(SimulatedDrive.SavedTruck(101));

        _parts.Saw(SimulatedDrive.SavedTruck(300));

        Find().Known!.Certainty.Should().Be("likely"); // written while it drove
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

        _parts.Saw(SimulatedDrive.SavedTruck(600));

        Find().Known!.Certainty.Should().Be(certainty); // written while it drove
    }

    [Fact]
    public void Find_SaveLoadedInAMoment_IsAGapToo()
    {
        Rows(100, 400, Truck);
        Rows(401, 700, isLoaded: true);

        _parts.Saw(SimulatedDrive.SavedTruck(600));

        Find().Known!.Certainty.Should().Be("likely"); // written while it drove
    }

    [Theory]
    [InlineData("example.city")]
    [InlineData("example.longhaul_2")]
    [InlineData("longhaul")]
    public void Find_AnotherModel_SaysNothing(string model)
    {
        Rows(100, 400, Truck);

        _parts.Saw(SimulatedDrive.SavedTruck(300, model: model));

        Find().Known.Should().BeNull();
    }

    [Fact]
    public void Find_SaveThatNamesNoPart_SaysNothing()
    {
        Rows(100, 400, Truck);
        var saved = SimulatedDrive.SavedTruck(300);

        _parts.Saw(saved with { Truck = saved.Truck with { Parts = new SaveTruckParts(null, null, null, null, []) } });

        Find().Known.Should().BeNull();
    }

    [Fact]
    public void Find_AnotherEngineAfterThePause_IsNotTheDrives()
    {
        DriveWithAPause(Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(300));

        _parts.Saw(SimulatedDrive.SavedTruck(600, engine: "example_730"));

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
        _parts.Saw(SimulatedDrive.SavedTruck(300));

        _parts.Saw(SimulatedDrive.SavedTruck(450, engine: "example_730"));

        var (known, others) = Find();
        known!.Certainty.Should().Be("sure"); // the first save
        others!.Certainty.Should().Be("likely"); // asserted by this test
    }

    [Fact]
    public void Find_OlderSaveHasAnotherEngine_TheOneThatProvesEveryRowWins()
    {
        Rows(0, 60, Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(50));
        Rows(100, 400, Truck);

        _parts.Saw(SimulatedDrive.SavedTruck(300, engine: "example_730"));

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
        _parts.Saw(SimulatedDrive.SavedTruck(50));
        DriveWithAPause(Truck);

        _parts.Saw(SimulatedDrive.SavedTruck(isShown ? 750 : 600, engine: "example_730"));

        var (known, others) = Find(changedAfter: isShown ? At(700) : null);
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
        _parts.Saw(SimulatedDrive.SavedTruck(300));

        _parts.Saw(With(SimulatedDrive.SavedTruck(600), parts => part switch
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
        _parts.Saw(SimulatedDrive.SavedTruck(300));

        _parts.Saw(With(SimulatedDrive.SavedTruck(600), parts => parts with { Engine = null }));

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
        _parts.Saw(SimulatedDrive.SavedTruck(300));

        _parts.Saw(SimulatedDrive.SavedTruck(at, plate: plate, engine: "example_730"));

        Find().Others!.Certainty.Should().Be(certainty); // written in the drive
    }

    [Fact]
    public void Find_OtherPartsAndAnotherPause_AreNotSureAtTheEnd()
    {
        DriveWithAPause(Truck);
        Rows(800, 900);
        _parts.Saw(SimulatedDrive.SavedTruck(300));

        _parts.Saw(SimulatedDrive.SavedTruck(600, engine: "example_730"));

        Find().Others!.Certainty.Should().Be("likely"); // written while it drove
    }

    [Fact]
    public void Find_NoPlateAndSavedAfterTheTelemetryShowedAnotherTruck_IsTheOtherOnes()
    {
        DriveWithAPause(Truck with { LicensePlate = "" });
        _parts.Saw(SimulatedDrive.SavedTruck(300));

        _parts.Saw(SimulatedDrive.SavedTruck(600, engine: "example_730"));

        Find(plate: "", changedAfter: At(400)).Others.Should().BeNull();
    }

    [Fact]
    public void Saw_NewestSaveDeleted_PutsTheOlderOneInItsPlace()
    {
        DriveWithAPause(Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(600, engine: "example_730"));

        _parts.Saw(SimulatedDrive.SavedTruck(300));

        Find().Others!.Engine.Should().EndWith("example_730.sii"); // the later one
    }

    [Fact]
    public void Start_ClockSetBack_TheSaveSeenBeforeIsNotFromAfterIt()
    {
        _parts.Saw(SimulatedDrive.SavedTruck(50));
        Rows(900, 1000, Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(1050, engine: "example_730"));

        Rows(100, 400, Truck);

        var (known, others) = Find();
        known!.Engine.Should().EndWith("example_730.sii"); // the same plate
        known.Certainty.Should().Be("likely");
        others.Should().BeNull("a drive would end at once, and the next one too");
    }

    [Fact]
    public void Start_AnotherTruckOfTheModel_HasItsOwnSavesAndHistory()
    {
        var other = Truck with { LicensePlate = "XY 999", ForwardRatios = [14f, 1f] };
        _parts.Saw(SimulatedDrive.SavedTruck(50, plate: "XY 999"));
        Rows(100, 200, Truck);

        Rows(300, 400, other);
        Find(from: 300, plate: "XY 999").Known.Should().NotBeNull("its gears are not a change");

        Rows(500, 600, other with { ForwardRatios = [15f, 1f] });
        Rows(700, 800, Truck);
        Rows(900, 1000, other with { ForwardRatios = [15f, 1f] });
        Find(from: 900, plate: "XY 999").Known.Should().BeNull("the save is from before its gears were changed");
    }

    [Fact]
    public void Start_AnotherModel_HasItsOwnHistory()
    {
        var city = Truck with { Id = "vehicle.example.city", LicensePlate = "", ForwardRatios = [14f, 1f] };
        _parts.Saw(SimulatedDrive.SavedTruck(50));
        Rows(100, 200, city);

        Rows(300, 400, Truck);

        Find(from: 300).Known.Should().NotBeNull("its gears are not a change");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Confirm_GearsChangedButKnownLate_OlderSavesDoNotCount(bool isPlateMissing)
    {
        var regeared = Truck with { ForwardRatios = [14f, 1f] };
        Rows(100, 200, Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(150));

        // Half filled at first.
        Rows(300, 310, isPlateMissing ? new DriveTruck { Id = Truck.Id } : new DriveTruck { Id = Truck.Id, LicensePlate = Plate });
        _parts.Confirm(regeared, At(300));

        Find(from: 300).Known.Should().BeNull();
        _parts.Saw(SimulatedDrive.SavedTruck(305));
        Find(from: 300).Known.Should().NotBeNull();
    }

    [Fact]
    public void Confirm_SameGearsKnownLate_OlderSavesStillCount()
    {
        Rows(100, 200, Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(150));

        Rows(300, 310, new DriveTruck { Id = Truck.Id, LicensePlate = Plate });
        Find(from: 300).Known.Should().NotBeNull("values that are not filled yet are not a change");
        _parts.Confirm(Truck, At(300));

        Find(from: 300).Known.Should().NotBeNull();
    }

    [Theory]
    [InlineData("at once")]
    [InlineData("before the plate")]
    [InlineData("after the plate")]
    public void Confirm_PlateFirstKnownWithOtherGears_OlderSavesDoNotCount(string gears)
    {
        var regeared = Truck with { ForwardRatios = [14f, 1f] };
        Rows(100, 200, Truck with { LicensePlate = "" });
        _parts.Saw(SimulatedDrive.SavedTruck(150));

        Rows(300, 310, gears switch
        {
            "at once" => regeared,
            "before the plate" => regeared with { LicensePlate = "" },
            _ => new DriveTruck { Id = Truck.Id, LicensePlate = Plate },
        });
        _parts.Confirm(regeared, At(300));

        Find(from: 300).Known.Should().BeNull();
    }

    [Fact]
    public void Confirm_PlateMissingAsTheGearsChanged_OlderSavesDoNotCount()
    {
        Rows(100, 200, Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(150));

        Rows(300, 310, Truck with { LicensePlate = "", ForwardRatios = [14f, 1f] });
        _parts.Confirm(Truck with { ForwardRatios = [14f, 1f] }, At(300));

        Find(from: 300).Known.Should().BeNull();
    }

    [Fact]
    public void Find_GearsChangedInThePause_SavesCountOnTheirOwnSideOnly()
    {
        Rows(100, 400, Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(300));
        _parts.Saw(SimulatedDrive.SavedTruck(450, engine: "example_730")); // before or after the workshop: nobody knows
        var regeared = Truck with { ForwardRatios = [14f, 1f] };
        var row = Row(500);
        var changedAfter = _parts.LastBefore(row, At(100));

        var before = Find(changedAfter: changedAfter);
        _parts.Start(row, regeared);
        Rows(501, 700);

        changedAfter.Should().Be(At(400));
        before.Known!.Engine.Should().EndWith("example_500.sii"); // saved in it
        before.Known.Certainty.Should().Be("sure");
        Find(from: 500).Known.Should().BeNull();
        _parts.Saw(SimulatedDrive.SavedTruck(600, engine: "example_730"));
        Find(from: 500).Known!.Certainty.Should().Be("sure"); // saved in it
    }

    [Fact]
    public void LastBefore_ChangeSeenAFewRowsLate_IsBeforeTheGap()
    {
        Rows(100, 400, Truck);
        Rows(500, 502);

        _parts.LastBefore(Row(503), At(100)).Should().Be(At(400));
    }

    [Fact]
    public void Of_AnotherProfile_ForgetsTheSaves()
    {
        _parts.Of(TruckGame.Ets2, SimulatedDrive.Profile1);
        Rows(100, 400, Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(300));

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
        _parts.Saw(SimulatedDrive.SavedTruck(150));

        _parts.Of(game, SimulatedDrive.Profile1 with { Folder = folder });
        Rows(300, 400, Truck with { ForwardRatios = [14f, 1f] });

        Find(from: 300).Known.Should().BeNull();
        _parts.Saw(SimulatedDrive.SavedTruck(250));
        Find(from: 300).Known.Should().NotBeNull("another profile's truck had the other gears");
    }

    [Fact]
    public void Find_ManyPausesInADrive_KeepsWhatASaveProved()
    {
        Rows(0, 60, Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(30));
        for (var pause = 1; pause <= 100; pause++)
        {
            Rows(pause * 100, (pause * 100) + 60);
        }

        Find(from: 0).Known!.Certainty.Should().Be("likely"); // saved in it
        _parts.Saw(SimulatedDrive.SavedTruck(100 * 100));

        Find(from: 0).Known!.Certainty.Should().Be("sure"); // as above
    }

    [Fact]
    public void Find_AfterDaysOfDriving_StillKnowsTheLastSaves()
    {
        for (var hour = 0; hour < 100; hour++)
        {
            Rows(hour * 3600, (hour * 3600) + 1800, Truck);
            _parts.Saw(SimulatedDrive.SavedTruck((hour * 3600) + 1000));
        }

        Find(from: 99 * 3600).Known!.Certainty.Should().Be("sure"); // saved in the last drive
        Find(from: 95 * 3600).Known!.Certainty.Should().Be("sure"); // saved in each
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

    private DriveRow Row(double time) => new() { Utc = At(time), GameTimestamp = (ulong)((time - _loadedAt + 1) * 1000) };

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
        double from = 100,
        string plate = Plate,
        DateTime? changedAfter = null) => _parts.Find(Truck.Id, plate, At(from), changedAfter);
}
