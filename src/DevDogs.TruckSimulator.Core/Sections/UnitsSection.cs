using System;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Sections;

/// <summary>
/// The units and currency the game shows values in, from the game's Regional settings, so a dashboard can
/// convert metric telemetry the way the game does: multiply by a <c>…Factor</c>, then write the <c>…Unit</c>.
/// </summary>
/// <param name="settings">Supplies the "Units" setting.</param>
/// <param name="fromProfile">
/// Returns the units read from the loaded profile's <c>config.cfg</c>, or <see langword="null"/> when unknown.
/// </param>
public sealed class UnitsSection(
    PluginSettings settings,
    Func<UnitOptions?> fromProfile) : ITelemetrySection
{
    /// <summary>Property: the units come from the loaded profile, not the setting or the metric default.</summary>
    public const string FromGame = "Units.FromGame";

    /// <summary>Property: the speed unit, <c>km/h</c> or <c>mph</c>.</summary>
    public const string SpeedUnit = "Units.SpeedUnit";

    /// <summary>Property: multiply a speed in km/h by this to get <see cref="SpeedUnit"/>.</summary>
    public const string SpeedFactor = "Units.SpeedFactor";

    /// <summary>Property: the distance unit, <c>km</c> or <c>mi</c>.</summary>
    public const string DistanceUnit = "Units.DistanceUnit";

    /// <summary>Property: multiply a distance in km by this to get <see cref="DistanceUnit"/>.</summary>
    public const string DistanceFactor = "Units.DistanceFactor";

    /// <summary>Property: the short distance unit, <c>m</c> or <c>yd</c>.</summary>
    public const string ShortDistanceUnit = "Units.ShortDistanceUnit";

    /// <summary>Property: multiply a distance in metres by this to get <see cref="ShortDistanceUnit"/>.</summary>
    public const string ShortDistanceFactor = "Units.ShortDistanceFactor";

    /// <summary>Property: the cargo weight unit, <c>t</c>, <c>LT</c> (long tons), <c>ST</c> (short tons) or <c>lb</c>.</summary>
    public const string WeightUnit = "Units.WeightUnit";

    /// <summary>Property: multiply a mass in kg by this to get <see cref="WeightUnit"/>.</summary>
    public const string WeightFactor = "Units.WeightFactor";

    /// <summary>Property: the temperature unit, <c>°C</c> or <c>°F</c>.</summary>
    public const string TemperatureUnit = "Units.TemperatureUnit";

    /// <summary>Property: temperatures are shown in °F (°F = °C × 1.8 + 32).</summary>
    public const string Fahrenheit = "Units.Fahrenheit";

    /// <summary>Property: the fuel volume unit, <c>L</c> or <c>gal</c> (US or imperial, per the game).</summary>
    public const string VolumeUnit = "Units.VolumeUnit";

    /// <summary>Property: multiply a volume in litres by this to get <see cref="VolumeUnit"/>.</summary>
    public const string VolumeFactor = "Units.VolumeFactor";

    /// <summary>Property: the pressure unit, <c>bar</c> or <c>psi</c>.</summary>
    public const string PressureUnit = "Units.PressureUnit";

    /// <summary>Property: multiply a pressure in psi (the telemetry's air pressure unit) by this to get <see cref="PressureUnit"/>.</summary>
    public const string PressureFactor = "Units.PressureFactor";

    /// <summary>Property: the average fuel economy in <see cref="FuelEconomyUnit"/>; 0 before the game reports one.</summary>
    public const string FuelEconomy = "Units.FuelEconomy";

    /// <summary>Property: the fuel economy unit, <c>L/100km</c>, <c>mpg</c> or <c>km/L</c>.</summary>
    public const string FuelEconomyUnit = "Units.FuelEconomyUnit";

    /// <summary>Property: the currency's code, for example <c>EUR</c>.</summary>
    public const string CurrencyCode = "Units.CurrencyCode";

    /// <summary>Property: multiply money in the game's native currency (EUR in ETS2, USD in ATS) by this.</summary>
    public const string CurrencyRatio = "Units.CurrencyRatio";

    /// <summary>Property: written before the amount, after any minus sign, for example <c>€</c>.</summary>
    public const string CurrencyPrefix = "Units.CurrencyPrefix";

    /// <summary>Property: written after the amount, for example <c> Kč</c> (with its leading space).</summary>
    public const string CurrencySuffix = "Units.CurrencySuffix";

    private const double KilometresPerMile = 1.609344;
    private const double MetresPerYard = 0.9144;
    private const double KilogramsPerLongTon = 1016.0469088;
    private const double KilogramsPerShortTon = 907.18474;
    private const double KilogramsPerPound = 0.45359237;
    private const double LitresPerUsGallon = 3.785411784;
    private const double LitresPerImperialGallon = 4.54609;
    private const double BarPerPsi = 0.0689475729;

    private float _stableAverageConsumption;

    /// <inheritdoc />
    public void Register(ISectionHost host)
    {
        Publish(new RegisterHost(host), UnitOptions.Europe, false, TruckGame.Ets2, 0f);
    }

    /// <summary>
    /// Publishes the units of the loaded profile (or the setting's preset) and the fuel economy in them.
    /// </summary>
    /// <inheritdoc />
    public void Update(
        TruckTelemetry telemetry,
        DateTime now,
        ISectionOutput output)
    {
        // The game reports 0 for single frames; keep the last real average, as DrivetrainSection does.
        _stableAverageConsumption = telemetry.Truck.FuelAverageConsumption > 0 ? telemetry.Truck.FuelAverageConsumption : _stableAverageConsumption;

        var (units, fromGame) = UnitsSetting.Resolve(settings.Units, fromProfile(), telemetry.Game);
        Publish(new OutputHost(output), units, fromGame, telemetry.Game, _stableAverageConsumption);
    }

    /// <summary>
    /// Works out which unit the fuel economy is shown in. The game's "default" follows the volume unit:
    /// gallons give mpg of that gallon, litres give L/100km.
    /// </summary>
    /// <param name="units">The units.</param>
    /// <returns>The consumption unit, never <see cref="ConsumptionUnit.Default"/>.</returns>
    internal static ConsumptionUnit EconomyUnit(UnitOptions units) => units.Consumption switch
    {
        ConsumptionUnit.Default => units.Volume switch
        {
            GameConfig.VolumeUnit.UsGallons => ConsumptionUnit.MpgUs,
            GameConfig.VolumeUnit.ImperialGallons => ConsumptionUnit.MpgImperial,
            _ => ConsumptionUnit.Default,
        },
        var unit => unit,
    };

    /// <summary>
    /// Converts an average consumption to fuel economy in the given unit.
    /// </summary>
    /// <param name="litresPerKm">The average consumption in litres per km; 0 when unknown.</param>
    /// <param name="unit">The unit, from <see cref="EconomyUnit"/>; <see cref="ConsumptionUnit.Default"/> is L/100km.</param>
    /// <returns>The economy, or 0 when the consumption is unknown.</returns>
    internal static double Economy(
        float litresPerKm,
        ConsumptionUnit unit)
    {
        if (litresPerKm <= 0)
        {
            return 0;
        }

        return unit switch
        {
            ConsumptionUnit.MpgUs => LitresPerUsGallon / KilometresPerMile / litresPerKm,
            ConsumptionUnit.MpgImperial => LitresPerImperialGallon / KilometresPerMile / litresPerKm,
            ConsumptionUnit.KmPerLitre => 1 / litresPerKm,
            _ => litresPerKm * 100,
        };
    }

    private static void Publish(
        IPropertySink sink,
        UnitOptions units,
        bool fromGame,
        TruckGame game,
        float litresPerKm)
    {
        var economyUnit = EconomyUnit(units);
        var currency = Currencies.Find(game, units.Currency);

        sink.Set(FromGame, fromGame);
        sink.Set(SpeedUnit, units.Miles ? "mph" : "km/h");
        sink.Set(SpeedFactor, units.Miles ? 1 / KilometresPerMile : 1.0);
        sink.Set(DistanceUnit, units.Miles ? "mi" : "km");
        sink.Set(DistanceFactor, units.Miles ? 1 / KilometresPerMile : 1.0);
        sink.Set(ShortDistanceUnit, units.Miles ? "yd" : "m");
        sink.Set(ShortDistanceFactor, units.Miles ? 1 / MetresPerYard : 1.0);
        sink.Set(WeightUnit, units.Weight switch
        {
            GameConfig.WeightUnit.LongTons => "LT",
            GameConfig.WeightUnit.ShortTons => "ST",
            GameConfig.WeightUnit.Pounds => "lb",
            _ => "t",
        });
        sink.Set(WeightFactor, units.Weight switch
        {
            GameConfig.WeightUnit.LongTons => 1 / KilogramsPerLongTon,
            GameConfig.WeightUnit.ShortTons => 1 / KilogramsPerShortTon,
            GameConfig.WeightUnit.Pounds => 1 / KilogramsPerPound,
            _ => 0.001,
        });
        sink.Set(TemperatureUnit, units.Fahrenheit ? "°F" : "°C");
        sink.Set(Fahrenheit, units.Fahrenheit);
        sink.Set(VolumeUnit, units.Volume == GameConfig.VolumeUnit.Litres ? "L" : "gal");
        sink.Set(VolumeFactor, units.Volume switch
        {
            GameConfig.VolumeUnit.UsGallons => 1 / LitresPerUsGallon,
            GameConfig.VolumeUnit.ImperialGallons => 1 / LitresPerImperialGallon,
            _ => 1.0,
        });
        sink.Set(PressureUnit, units.Psi ? "psi" : "bar");
        sink.Set(PressureFactor, units.Psi ? 1.0 : BarPerPsi);
        sink.Set(FuelEconomy, Economy(litresPerKm, economyUnit));
        sink.Set(FuelEconomyUnit, economyUnit switch
        {
            ConsumptionUnit.MpgUs or ConsumptionUnit.MpgImperial => "mpg",
            ConsumptionUnit.KmPerLitre => "km/L",
            _ => "L/100km",
        });
        sink.Set(CurrencyCode, currency.Code);
        sink.Set(CurrencyRatio, currency.Ratio);
        sink.Set(CurrencyPrefix, currency.Prefix);
        sink.Set(CurrencySuffix, currency.Suffix);
    }

    /// <summary>Lets <see cref="Publish"/> both declare (at start-up) and set (on update) the same values.</summary>
    private interface IPropertySink
    {
        void Set<T>(
            string name,
            T value)
            where T : notnull;
    }

    private sealed class OutputHost(ISectionOutput output) : IPropertySink
    {
        public void Set<T>(
            string name,
            T value)
            where T : notnull => output.SetProperty(name, value);
    }

    private sealed class RegisterHost(ISectionHost host) : IPropertySink
    {
        public void Set<T>(
            string name,
            T value)
            where T : notnull => host.AddProperty(name, value);
    }
}
