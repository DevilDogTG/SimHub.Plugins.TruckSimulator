using DevDogs.TruckSimulator.Core.Steering;

namespace DevDogs.TruckSimulator.Core.Tests.Steering;

public class VehicleClassifierTests
{
    private static readonly IReadOnlyCollection<string> _defaults = VehicleClassifier.ParseList(VehicleClassifier.DefaultCars);

    [Theory]
    [InlineData("vehicle.dodge.challengr_23")]
    [InlineData("vehicle.dodge.charger_70")]
    [InlineData("vehicle.dodge.vipergts_02")]
    [InlineData("vehicle.ford.bronco_24")]
    [InlineData("vehicle.ford.f150_23")]
    [InlineData("vehicle.ford.mustang_67")]
    [InlineData("vehicle.ford.victoria_06")]
    [InlineData("vehicle.ram.1500_25")]
    public void Classify_RoadTripCars_AreCarsByDefault(string id)
    {
        VehicleClassifier.Classify(id, _defaults).Should().Be(VehicleClass.Car);
    }

    [Theory]
    [InlineData("vehicle.peterbilt.579")]
    [InlineData("vehicle.kenworth.w900")]
    [InlineData("vehicle.freightliner.cascadia2024")]
    [InlineData("vehicle.intnational.lonestar")]
    [InlineData("vehicle.mack.anthem")]
    [InlineData("vehicle.volvo.vnl2024")]
    [InlineData("vehicle.westernstar.57x")]
    [InlineData("vehicle.scania.r_2016")] // ETS2
    [InlineData("vehicle.ford.ltl9000")] // a modded Ford truck: the defaults name cars, not the brand
    public void Classify_Trucks_AreTrucksByDefault(string id)
    {
        VehicleClassifier.Classify(id, _defaults).Should().Be(VehicleClass.Truck);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Classify_NoId_IsUnknown(string? id)
    {
        VehicleClassifier.Classify(id, _defaults).Should().Be(VehicleClass.Unknown);
    }

    [Theory]
    [InlineData("ford", "vehicle.ford.ltl9000", VehicleClass.Car)] // a brand takes every vehicle of it
    [InlineData("ford", "vehicle.fordx.a", VehicleClass.Truck)] // a brand is the whole first part, not its start
    [InlineData("vehicle.ford.victoria_06", "vehicle.ford.victoria_06", VehicleClass.Car)] // with the prefix
    [InlineData("FORD.Victoria_06", "vehicle.ford.victoria_06", VehicleClass.Car)] // case does not matter
    [InlineData("ford.victoria_06", "VEHICLE.FORD.VICTORIA_06", VehicleClass.Car)]
    [InlineData("ford.victoria", "vehicle.ford.victoria_06", VehicleClass.Truck)] // a vehicle entry matches whole
    [InlineData("", "vehicle.ford.victoria_06", VehicleClass.Truck)] // an empty list: everything is a truck
    [InlineData("scania.r_2016", "vehicle.scania.r_2016", VehicleClass.Car)] // any game's vehicle
    public void Classify_Entries(
        string list,
        string id,
        VehicleClass expected)
    {
        VehicleClassifier.Classify(id, VehicleClassifier.ParseList(list)).Should().Be(expected);
    }

    [Fact]
    public void ParseList_SplitsOnCommasSemicolonsSpacesAndLines()
    {
        VehicleClassifier.ParseList(" ford.victoria_06,dodge ;ram\r\nvehicle.ford.f150_23\tFORD , ,")
            .Should().Equal("ford.victoria_06", "dodge", "ram", "ford.f150_23", "ford");
    }

    [Fact]
    public void ParseList_Null_IsEmpty()
    {
        VehicleClassifier.ParseList(null).Should().BeEmpty();
    }

    [Fact]
    public void DefaultCars_NamesTheEightRoadTripCars()
    {
        _defaults.Should().HaveCount(8).And.OnlyContain(entry => entry.Contains('.'));
    }

    [Fact]
    public void Classify_ListChanged_UsesTheNewList()
    {
        var classifier = new VehicleClassifier();
        classifier.Classify("vehicle.ford.ltl9000", VehicleClassifier.DefaultCars).Should().Be(VehicleClass.Truck);

        classifier.Classify("vehicle.ford.ltl9000", "ford").Should().Be(VehicleClass.Car);
        classifier.Classify("vehicle.ford.ltl9000", "").Should().Be(VehicleClass.Truck);
    }
}
