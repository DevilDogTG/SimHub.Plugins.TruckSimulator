using DevDogs.TruckSimulator.Core.Steering;
using DevDogs.TruckSimulator.Core.Telemetry;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Tests.Steering;

public class WheelSettingsTests
{
    [Fact]
    public void NewSettings_HaveTheDefaultSetsAndAFoldedSection()
    {
        var settings = new PluginSettings();

        settings.WheelEts2Trucks.LockDegrees.Should().Be(1800);
        settings.WheelEts2Trucks.ForceFeedback.Should().Be(ForceFeedbackValues.TruckDefaults());
        settings.WheelAtsTrucks.LockDegrees.Should().Be(1800);
        settings.WheelAtsTrucks.ForceFeedback.Should().Be(ForceFeedbackValues.TruckDefaults());
        settings.WheelAtsCars.LockDegrees.Should().Be(1080);
        settings.WheelAtsCars.ForceFeedback.Should().Be(ForceFeedbackValues.CarDefaults());
        settings.WheelAtsCarList.Should().Be(VehicleClassifier.DefaultCars);
        settings.WheelBaseSectionExpanded.Should().BeFalse();
        settings.WheelEts2Trucks.Should().NotBeSameAs(settings.WheelAtsTrucks);
    }

    [Fact]
    public void Sets_KeepTheirValuesThroughJson()
    {
        var settings = new PluginSettings { ForceFeedbackEnabled = true, WheelAtsCarList = "ford" };
        settings.WheelEts2Trucks.LockDegrees = 900;
        settings.WheelAtsCars.ForceFeedback.Damper = 60;

        var json = JsonConvert.SerializeObject(settings);
        var read = JsonConvert.DeserializeObject<PluginSettings>(json)!;

        read.ForceFeedbackEnabled.Should().BeTrue();
        read.WheelEts2Trucks.LockDegrees.Should().Be(900);
        read.WheelAtsTrucks.LockDegrees.Should().Be(1800);
        read.WheelAtsCars.ForceFeedback.Should().Be(ForceFeedbackValues.CarDefaults() with { Damper = 60 });
        read.WheelAtsCarList.Should().Be("ford");
        json.Should().Contain("\"SteeringLockCars\":\"ford\"")
            .And.NotContain("EqualityContract")
            .And.NotContain("SteeringLockTruckDegrees")
            .And.NotContain("SteeringLockCarDegrees")
            .And.NotContain("TruckForceFeedback")
            .And.NotContain("CarForceFeedback");
    }

    [Fact]
    public void Dev3Settings_MoveIntoTheGameSets()
    {
        // 1.17.0-dev.1 to dev.3: one set for both games.
        const string dev3 = """
            {
              "SteeringLockEnabled": true,
              "SteeringLockTruckDegrees": 1700,
              "SteeringLockCarDegrees": 900,
              "SteeringLockCars": "dodge, ford",
              "ForceFeedbackEnabled": true,
              "TruckForceFeedback": { "FfbStrength": 100, "Damper": 40, "Friction": 15, "Spring": 0, "NaturalInertia": 1500, "GameEffects": 100 },
              "CarForceFeedback": { "FfbStrength": 150, "Damper": 60, "Friction": 20, "Spring": 45, "NaturalInertia": 1500, "GameEffects": 100 }
            }
            """;

        var read = JsonConvert.DeserializeObject<PluginSettings>(dev3)!;

        var trucks = ForceFeedbackValues.TruckDefaults() with { Damper = 40 };
        read.WheelEts2Trucks.LockDegrees.Should().Be(1700);
        read.WheelEts2Trucks.ForceFeedback.Should().Be(trucks);
        read.WheelAtsTrucks.LockDegrees.Should().Be(1700);
        read.WheelAtsTrucks.ForceFeedback.Should().Be(trucks);
        read.WheelAtsTrucks.ForceFeedback.Should().NotBeSameAs(read.WheelEts2Trucks.ForceFeedback);
        read.WheelAtsCars.LockDegrees.Should().Be(900);
        read.WheelAtsCars.ForceFeedback.Should().Be(new ForceFeedbackValues { FfbStrength = 150, Damper = 60, Friction = 20, Spring = 45 });
        read.WheelAtsCarList.Should().Be("dodge, ford");

        var again = JsonConvert.DeserializeObject<PluginSettings>(JsonConvert.SerializeObject(read))!;
        again.WheelAtsTrucks.LockDegrees.Should().Be(1700);
        again.WheelAtsCars.LockDegrees.Should().Be(900);
    }

    [Fact]
    public void OlderFileOrNull_GetTheDefaults()
    {
        var older = JsonConvert.DeserializeObject<PluginSettings>("{\"WearWarningLevel\":7}")!;
        var damaged = JsonConvert.DeserializeObject<PluginSettings>(
            "{\"WheelEts2Trucks\":null,\"WheelAtsTrucks\":{\"LockDegrees\":1600,\"ForceFeedback\":null},\"WheelAtsCars\":null,"
            + "\"TruckForceFeedback\":null,\"CarForceFeedback\":null}")!;

        older.WheelAtsCars.ForceFeedback.Should().Be(ForceFeedbackValues.CarDefaults());
        older.WheelAtsTrucks.ForceFeedback.Should().Be(ForceFeedbackValues.TruckDefaults());
        damaged.WheelEts2Trucks.LockDegrees.Should().Be(1800);
        damaged.WheelAtsTrucks.LockDegrees.Should().Be(1600);
        damaged.WheelAtsTrucks.ForceFeedback.Should().Be(ForceFeedbackValues.TruckDefaults());
        damaged.WheelAtsCars.LockDegrees.Should().Be(1080);
        damaged.WheelAtsCars.ForceFeedback.Should().Be(ForceFeedbackValues.CarDefaults());
    }

    [Theory]
    [InlineData(null, null, "not found: the force feedback needs the AZOM plugin in SimHub", false)]
    [InlineData(false, 1800, "found; the wheel base is not connected", false)]
    [InlineData(true, null, "connected", true)]
    [InlineData(true, 1080, "connected, the base is at 1080°", true)]
    public void Status_Text(
        bool? connected,
        int? baseLock,
        string text,
        bool ok)
    {
        var status = new WheelBaseStatus(connected, baseLock, VehicleSetupState.None);

        status.Text.Should().Be(text);
        status.Connected.Should().Be(ok);
    }

    [Theory]
    [InlineData(TruckGame.Ets2, VehicleClass.Truck, WheelBaseStatus.Ets2TrucksColumn)]
    [InlineData(TruckGame.Ats, VehicleClass.Truck, WheelBaseStatus.AtsTrucksColumn)]
    [InlineData(TruckGame.Ats, VehicleClass.Car, WheelBaseStatus.AtsCarsColumn)]
    [InlineData(TruckGame.Ets2, VehicleClass.Car, -1)]
    [InlineData(TruckGame.Unknown, VehicleClass.Unknown, -1)]
    public void Status_ColumnInUse(
        TruckGame game,
        VehicleClass vehicleClass,
        int column)
    {
        var state = new VehicleSetupState("vehicle.x.y", vehicleClass, 0, VehicleClass.Unknown, game);

        new WheelBaseStatus(true, null, state).Column.Should().Be(column);
    }

    [Theory]
    [InlineData(VehicleClassifier.DefaultCars, "8 vehicles, the Road Trip cars")]
    [InlineData("ford", "1 vehicle")]
    [InlineData("ford, dodge.charger_70 ,, ford", "2 vehicles")]
    [InlineData(" , ", "none: every ATS vehicle is a truck")]
    [InlineData(null, "none: every ATS vehicle is a truck")]
    public void AtsCarListSummary(
        string? list,
        string summary) =>
        WheelBaseStatus.AtsCarListSummary(list).Should().Be(summary);
}
