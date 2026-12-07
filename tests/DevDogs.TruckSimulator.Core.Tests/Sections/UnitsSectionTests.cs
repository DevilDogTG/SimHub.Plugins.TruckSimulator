using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Sections;

public class UnitsSectionTests
{
    private static readonly DateTime _now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static TruckTelemetry Telemetry(
        TruckGame game = TruckGame.Ets2,
        float litresPerKm = 0.3f) => new() { Game = game, Truck = new TruckState { FuelAverageConsumption = litresPerKm } };

    private static FakeSectionHost Run(
        UnitOptions? fromProfile,
        UnitsMode mode = UnitsMode.AutoDetect,
        TruckTelemetry? telemetry = null)
    {
        var host = new FakeSectionHost();
        new UnitsSection(new PluginSettings { Units = mode }, () => fromProfile).Update(telemetry ?? Telemetry(), _now, host);
        return host;
    }

    [Fact]
    public void Register_DeclaresMetricDefaultsWithTheirTypes()
    {
        var host = new FakeSectionHost();

        new UnitsSection(new PluginSettings(), () => null).Register(host);

        host.Defaults.Should().Contain(UnitsSection.SpeedUnit, "km/h");
        host.Defaults.Should().Contain(UnitsSection.SpeedFactor, 1.0);
        host.Defaults.Should().Contain(UnitsSection.WeightFactor, 0.001);
        host.Defaults.Should().Contain(UnitsSection.Fahrenheit, false);
        host.Defaults.Should().Contain(UnitsSection.FuelEconomy, 0.0);
        host.Defaults.Should().Contain(UnitsSection.CurrencyPrefix, "€");
        host.Defaults.Should().Contain(UnitsSection.FromGame, false);
    }

    [Fact]
    public void Update_UnknownProfile_PublishesMetric()
    {
        var host = Run(null);

        host.Properties.Should().Contain(UnitsSection.FromGame, false);
        host.Properties.Should().Contain(UnitsSection.DistanceUnit, "km");
        host.Properties.Should().Contain(UnitsSection.PressureUnit, "bar");
        host.Properties.Should().Contain(UnitsSection.FuelEconomyUnit, "L/100km");
        ((double)host.Properties[UnitsSection.FuelEconomy]).Should().BeApproximately(30, 0.001);
    }

    [Fact]
    public void Update_UsaProfile_PublishesImperial()
    {
        var host = Run(UnitOptions.Usa, telemetry: Telemetry(TruckGame.Ats));

        host.Properties.Should().Contain(UnitsSection.FromGame, true);
        host.Properties.Should().Contain(UnitsSection.SpeedUnit, "mph");
        ((double)host.Properties[UnitsSection.SpeedFactor]).Should().BeApproximately(0.621371, 1e-6);
        host.Properties.Should().Contain(UnitsSection.ShortDistanceUnit, "yd");
        ((double)host.Properties[UnitsSection.ShortDistanceFactor]).Should().BeApproximately(1.093613, 1e-6);
        host.Properties.Should().Contain(UnitsSection.WeightUnit, "lb");
        ((double)host.Properties[UnitsSection.WeightFactor]).Should().BeApproximately(2.204623, 1e-6);
        host.Properties.Should().Contain(UnitsSection.TemperatureUnit, "°F");
        host.Properties.Should().Contain(UnitsSection.Fahrenheit, true);
        host.Properties.Should().Contain(UnitsSection.VolumeUnit, "gal");
        ((double)host.Properties[UnitsSection.VolumeFactor]).Should().BeApproximately(0.264172, 1e-6);
        host.Properties.Should().Contain(UnitsSection.PressureFactor, 1.0);
        host.Properties.Should().Contain(UnitsSection.FuelEconomyUnit, "mpg");
        host.Properties.Should().Contain(UnitsSection.CurrencyCode, "USD");
        host.Properties.Should().Contain(UnitsSection.CurrencyPrefix, "$");
    }

    [Theory]
    [InlineData(WeightUnit.LongTons, "LT", 1 / 1016.0469088)]
    [InlineData(WeightUnit.ShortTons, "ST", 1 / 907.18474)]
    public void Update_Tons_PublishesTonFactor(
        WeightUnit weight,
        string unit,
        double factor)
    {
        var host = Run(UnitOptions.Europe with { Weight = weight });

        host.Properties.Should().Contain(UnitsSection.WeightUnit, unit);
        ((double)host.Properties[UnitsSection.WeightFactor]).Should().BeApproximately(factor, 1e-12);
    }

    [Fact]
    public void Update_Bar_ConvertsFromPsi() =>
        ((double)Run(UnitOptions.Europe).Properties[UnitsSection.PressureFactor]).Should().BeApproximately(0.0689476, 1e-6);

    [Fact]
    public void Update_Currency_PublishesFormatAndRatio()
    {
        var host = Run(UnitOptions.Europe with { Currency = 2 });

        host.Properties.Should().Contain(UnitsSection.CurrencyCode, "CZK");
        host.Properties.Should().Contain(UnitsSection.CurrencyRatio, 24.4);
        host.Properties.Should().Contain(UnitsSection.CurrencyPrefix, "");
        host.Properties.Should().Contain(UnitsSection.CurrencySuffix, " Kč");
    }

    [Fact]
    public void Update_PresetSetting_OverridesProfile()
    {
        var host = Run(UnitOptions.Usa, UnitsMode.Uk, Telemetry(TruckGame.Ets2));

        host.Properties.Should().Contain(UnitsSection.FromGame, false);
        host.Properties.Should().Contain(UnitsSection.TemperatureUnit, "°C");
        host.Properties.Should().Contain(UnitsSection.CurrencyCode, "GBP");
    }

    [Theory]
    [InlineData(ConsumptionUnit.Default, VolumeUnit.Litres, "L/100km", 30.0)]
    [InlineData(ConsumptionUnit.Default, VolumeUnit.UsGallons, "mpg", 7.840486)]
    [InlineData(ConsumptionUnit.Default, VolumeUnit.ImperialGallons, "mpg", 9.416031)]
    [InlineData(ConsumptionUnit.MpgUs, VolumeUnit.Litres, "mpg", 7.840486)]
    [InlineData(ConsumptionUnit.MpgImperial, VolumeUnit.Litres, "mpg", 9.416031)]
    [InlineData(ConsumptionUnit.KmPerLitre, VolumeUnit.UsGallons, "km/L", 3.333333)]
    public void Update_FuelEconomy_InChosenUnit(
        ConsumptionUnit consumption,
        VolumeUnit volume,
        string unit,
        double economy)
    {
        var host = Run(UnitOptions.Europe with { Consumption = consumption, Volume = volume });

        host.Properties.Should().Contain(UnitsSection.FuelEconomyUnit, unit);
        ((double)host.Properties[UnitsSection.FuelEconomy]).Should().BeApproximately(economy, 1e-5);
    }

    [Fact]
    public void Update_ZeroConsumptionFrame_KeepsLastEconomy()
    {
        var host = new FakeSectionHost();
        var section = new UnitsSection(new PluginSettings(), () => null);
        section.Update(Telemetry(litresPerKm: 0.3f), _now, host);

        section.Update(Telemetry(litresPerKm: 0), _now, host);

        ((double)host.Properties[UnitsSection.FuelEconomy]).Should().BeApproximately(30, 0.001);
    }

    [Fact]
    public void Update_NoConsumptionYet_EconomyIsZero() =>
        Run(null, telemetry: Telemetry(litresPerKm: 0)).Properties.Should().Contain(UnitsSection.FuelEconomy, 0.0);
}
