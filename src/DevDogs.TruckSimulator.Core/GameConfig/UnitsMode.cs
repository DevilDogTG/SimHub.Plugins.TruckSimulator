using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.GameConfig;

/// <summary>
/// The "Units" plugin setting: where <c>Units.*</c> comes from.
/// </summary>
public enum UnitsMode
{
    /// <summary>Read the game's options from the loaded profile's <c>config.cfg</c>.</summary>
    AutoDetect = 0,

    /// <summary>Always use the game's "Continental Europe" preset (metric).</summary>
    Europe = 1,

    /// <summary>Always use the game's "UK" preset.</summary>
    Uk = 2,

    /// <summary>Always use the game's "USA" preset.</summary>
    Usa = 3,
}

/// <summary>
/// Applies the "Units" setting.
/// </summary>
public static class UnitsSetting
{
    /// <summary>
    /// Works out the units to publish.
    /// </summary>
    /// <param name="mode">The setting.</param>
    /// <param name="fromProfile">
    /// The options read from the profile's <c>config.cfg</c>; <see langword="null"/> when unknown (no profile
    /// found, no file, the game not running).
    /// </param>
    /// <param name="game">The running game, for the UK preset's currency.</param>
    /// <returns>The units, and whether they came from the profile; unknown counts as the Europe preset.</returns>
    public static (UnitOptions Units, bool FromGame) Resolve(
        UnitsMode mode,
        UnitOptions? fromProfile,
        TruckGame game) => mode switch
        {
            UnitsMode.Europe => (UnitOptions.Europe, false),
            UnitsMode.Uk => (UnitOptions.Uk(game), false),
            UnitsMode.Usa => (UnitOptions.Usa, false),
            _ => fromProfile is null ? (UnitOptions.Europe, false) : (fromProfile, true),
        };
}
