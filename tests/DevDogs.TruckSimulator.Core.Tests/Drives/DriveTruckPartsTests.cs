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
    [InlineData(300, 600)]
    [InlineData(50, 600)]
    [InlineData(300, 705)]
    [InlineData(50, 705)]
    public void Find_TheSameOnBothSidesOfThePause_IsSure(
        double one,
        double other)
    {
        DriveWithAPause(Truck);

        _parts.Saw(SimulatedDrive.SavedTruck(one));
        _parts.Saw(SimulatedDrive.SavedTruck(other));

        var known = Find().Known!; // the same plate
        known.Certainty.Should().Be("sure");
        known.Save!.Time.Should().Be(other - 100); // always written with the parts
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
        Rows(100, 400, Truck, gameTime: 9_000_000);
        Rows(401, 700, gameTime: 1_000_000);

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
        _parts.Saw(SimulatedDrive.SavedTruck(50));
        Rows(100, 400, Truck);

        _parts.Saw(SimulatedDrive.SavedTruck(300, engine: "example_730"));

        var (known, others) = Find();
        known!.Engine.Should().EndWith("example_730.sii"); // asserted by this test
        known.Certainty.Should().Be("sure");
        others.Should().BeNull();
    }

    [Fact]
    public void Find_OtherTyresOnly_AreOtherPartsToo()
    {
        DriveWithAPause(Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(300));
        var other = SimulatedDrive.SavedTruck(600);

        _parts.Saw(other with { Truck = other.Truck with { Parts = other.Truck.Parts with { Tyres = [new SaveTyre("/def/vehicle/f_tire/winter.sii", 0)] } } });

        Find().Others.Should().NotBeNull();
    }

    [Fact]
    public void Find_GearsChangedInThePause_SavesCountOnTheirOwnSideOnly()
    {
        Rows(100, 400, Truck);
        _parts.Saw(SimulatedDrive.SavedTruck(300));
        _parts.Saw(SimulatedDrive.SavedTruck(450, engine: "example_730")); // before or after the workshop: nobody knows
        var regeared = Truck with { ForwardRatios = [14f, 1f] };
        var row = Row(500);
        var changedAfter = _parts.LastBefore(row, SimulatedDrive.Start.AddSeconds(100));

        var before = Find(changedAfter: changedAfter);
        _parts.Start(row, regeared);
        Rows(501, 700);

        changedAfter.Should().Be(SimulatedDrive.Start.AddSeconds(400));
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

        _parts.LastBefore(Row(503), SimulatedDrive.Start.AddSeconds(100)).Should().Be(SimulatedDrive.Start.AddSeconds(400));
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

    private static DriveRow Row(
        double time,
        double gameTime = 0) => new() { Utc = SimulatedDrive.Start.AddSeconds(time), GameTimestamp = (ulong)gameTime };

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
        double gameTime = 0)
    {
        for (var time = from; time <= to; time++)
        {
            var row = Row(time, gameTime == 0 ? 0 : gameTime + time);
            if (truck is not null && time == from)
            {
                _parts.Start(row, truck);
            }
            else
            {
                _parts.Add(row);
            }
        }
    }

    private (DriveInfoParts? Known, DriveInfoParts? Others) Find(
        double from = 100,
        string plate = Plate,
        DateTime? changedAfter = null) => _parts.Find(Truck.Id, plate, SimulatedDrive.Start.AddSeconds(from), changedAfter);
}
