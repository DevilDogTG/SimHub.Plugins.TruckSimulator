using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.GameConfig;

/// <summary>The game's "Weight units" option (<c>g_pounds</c>).</summary>
public enum WeightUnit
{
    /// <summary><c>kg</c>: kg and tonnes.</summary>
    Tonnes = 0,

    /// <summary><c>lb</c>: lb and long tons (UK).</summary>
    LongTons = 1,

    /// <summary><c>lb_short</c>: lb and short tons (US).</summary>
    ShortTons = 2,

    /// <summary><c>lb_only</c>: lb only.</summary>
    Pounds = 3,
}

/// <summary>The game's "Volume units" option (<c>g_gallon</c>).</summary>
public enum VolumeUnit
{
    /// <summary><c>0</c>: litres.</summary>
    Litres = 0,

    /// <summary><c>1</c>: US gallons.</summary>
    UsGallons = 1,

    /// <summary><c>2</c>: imperial gallons.</summary>
    ImperialGallons = 2,
}

/// <summary>The game's "Consumption units" option (<c>g_mpg</c>).</summary>
public enum ConsumptionUnit
{
    /// <summary><c>0</c>: follows the selected volume and distance units.</summary>
    Default = 0,

    /// <summary><c>1</c>: miles per US gallon.</summary>
    MpgUs = 1,

    /// <summary><c>2</c>: miles per imperial gallon.</summary>
    MpgImperial = 2,

    /// <summary><c>3</c>: km per litre.</summary>
    KmPerLitre = 3,
}

/// <summary>
/// The display units a game profile is set to (Options, Regional settings). Telemetry is always metric
/// (air pressure in psi) and in the game's native currency; these say how the game itself shows values.
/// </summary>
/// <param name="Miles">Length units are miles (and yards) instead of kilometres (and metres).</param>
/// <param name="Weight">The weight units.</param>
/// <param name="Fahrenheit">Temperatures are in °F instead of °C.</param>
/// <param name="Psi">Pressure is in psi instead of bar.</param>
/// <param name="Volume">The volume units.</param>
/// <param name="Consumption">The fuel consumption units.</param>
/// <param name="Currency">
/// The index of the currency in the running game's currency list (<c>def/economy_data.sii</c>); 0 is the native one.
/// </param>
public sealed record UnitOptions(
    bool Miles,
    WeightUnit Weight,
    bool Fahrenheit,
    bool Psi,
    VolumeUnit Volume,
    ConsumptionUnit Consumption,
    int Currency)
{
    /// <summary>The game's "Continental Europe" preset: metric, bar, the native currency.</summary>
    public static UnitOptions Europe { get; } = new(false, WeightUnit.Tonnes, false, false, VolumeUnit.Litres, ConsumptionUnit.Default, 0);

    /// <summary>The game's "USA" preset: miles, lb only, °F, psi, US gallons, the native currency.</summary>
    public static UnitOptions Usa { get; } = new(true, WeightUnit.Pounds, true, true, VolumeUnit.UsGallons, ConsumptionUnit.Default, 0);

    /// <summary>
    /// The game's "UK" preset: miles, lb and long tons, °C, psi, litres, mpg (imperial), pounds sterling in ETS2.
    /// </summary>
    /// <param name="game">The running game; ATS has no GBP, so its UK preset keeps dollars.</param>
    /// <returns>The preset.</returns>
    public static UnitOptions Uk(TruckGame game) =>
        new(true, WeightUnit.LongTons, false, true, VolumeUnit.Litres, ConsumptionUnit.MpgImperial, game == TruckGame.Ets2 ? 3 : 0);
}
