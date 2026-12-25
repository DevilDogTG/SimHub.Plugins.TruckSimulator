using DevDogs.TruckSimulator.Core.Drives;
using DevDogs.TruckSimulator.Core.Jobs;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public class DriveTruckPartsTests
{
    private const string Id = "vehicle.example.longhaul";
    private const string Plate = "AB 123 CD";
    private const double LastRow = 600;

    [Theory]
    [InlineData(300, Plate, "AB 123 CD|exampleland", "sure", true)]
    [InlineData(0, Plate, "AB 123 CD|exampleland", "sure", true)]
    [InlineData(LastRow, Plate, "AB 123 CD|exampleland", "sure", true)]
    [InlineData(300, "", "AB 123 CD|exampleland", "sure", null)]
    [InlineData(300, Plate, "", "sure", null)]
    [InlineData(300, "XY 999", "AB 123 CD|exampleland", "likely", false)]
    [InlineData(-3600, Plate, "AB 123 CD|exampleland", "likely", true)]
    [InlineData(LastRow + 5, Plate, "AB 123 CD|exampleland", "likely", true)]
    [InlineData(-3600, "", "AB 123 CD|exampleland", null, null)]
    [InlineData(-3600, "XY 999", "AB 123 CD|exampleland", null, null)]
    [InlineData(LastRow + 5, Plate, "", null, null)]
    public void Look_SaveOfTheModel_CountsByItsTimeAndPlate(
        double time,
        string plate,
        string savedPlate,
        string? certainty,
        bool? plateMatches)
    {
        var parts = new DriveTruckParts();

        parts.Look(Saved(time, plate: savedPlate), Id, plate, SimulatedDrive.Start, LastRow);

        (parts.Known?.Certainty).Should().Be(certainty);
        (parts.Known?.PlateMatches).Should().Be(plateMatches);
        (parts.Known?.Save?.Time).Should().Be(certainty is null ? null : time);
    }

    [Theory]
    [InlineData("example.city")]
    [InlineData("example.longhaul_2")]
    [InlineData("longhaul")]
    public void Look_AnotherModel_SaysNothing(string model)
    {
        var parts = new DriveTruckParts();

        parts.Look(Saved(300, model: model), Id, Plate, SimulatedDrive.Start, LastRow);

        parts.Known.Should().BeNull();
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

    [Fact]
    public void Look_TheSameBeforeAndAfterTheDrive_IsSure()
    {
        var parts = new DriveTruckParts();
        parts.Look(Saved(-100), Id, Plate, SimulatedDrive.Start, LastRow);

        parts.Look(Saved(LastRow + 5), Id, Plate, SimulatedDrive.Start, LastRow);

        parts.Known!.Certainty.Should().Be("sure"); // known since the first look
        parts.Known.Save!.Time.Should().Be(LastRow + 5); // always written with the parts
    }

    [Fact]
    public void Look_SaveInAPause_IsSureOnceTheDriveGoesOn()
    {
        var parts = new DriveTruckParts();
        parts.Look(Saved(LastRow + 5), Id, Plate, SimulatedDrive.Start, LastRow);

        parts.Look(Saved(LastRow + 5), Id, Plate, SimulatedDrive.Start, LastRow + 60);

        parts.Known!.Certainty.Should().Be("sure"); // known since the first look
    }

    [Fact]
    public void Look_AnotherEngineLater_KeepsTheFirstAndTellsTheOther()
    {
        var parts = new DriveTruckParts();
        parts.Look(Saved(300), Id, Plate, SimulatedDrive.Start, LastRow);

        parts.Look(Saved(500, engine: "example_730"), Id, Plate, SimulatedDrive.Start, LastRow);

        parts.Known!.Engine.Should().EndWith("example_500.sii"); // known since the first look
        parts.Others!.Engine.Should().EndWith("example_730.sii"); // asserted by this test
    }

    [Fact]
    public void Look_OtherTyresOnly_IsAChangeToo()
    {
        var parts = new DriveTruckParts();
        parts.Look(Saved(300), Id, Plate, SimulatedDrive.Start, LastRow);
        var other = Saved(500);

        parts.Look(
            other with { Truck = other.Truck with { Parts = other.Truck.Parts with { Tyres = [new SaveTyre("/def/vehicle/f_tire/winter.sii", 0)] } } },
            Id,
            Plate,
            SimulatedDrive.Start,
            LastRow);

        parts.Others.Should().NotBeNull();
    }

    [Fact]
    public void Changed_SaveFromBefore_HasTheOldParts()
    {
        var parts = DriveTruckParts.Changed();

        parts.Look(Saved(-100), Id, Plate, SimulatedDrive.Start, LastRow);
        parts.Known.Should().BeNull();

        parts.Look(Saved(100), Id, Plate, SimulatedDrive.Start, LastRow);
        parts.Known.Should().NotBeNull();
    }

    private static DriveSavedTruck Saved(
        double time,
        string model = "example.longhaul",
        string plate = "AB 123 CD|exampleland",
        string engine = "example_500") => SimulatedDrive.SavedTruck(time, model, plate, engine);
}
