using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core;

/// <summary>
/// Picks the over-speed margin for the speed unit of the "Units" setting (the game's own on Auto-detect) and gives it
/// in mph, the unit of the speed and speed-limit telemetry.
/// </summary>
public static class SpeedMargin
{
    private const double KilometresPerMile = 1.609344;

    /// <summary>
    /// Works out the over-speed margin in mph.
    /// </summary>
    /// <param name="settings">Supplies the "Units" setting and both margins.</param>
    /// <param name="fromProfile">
    /// The units read from the loaded profile's <c>config.cfg</c>; <see langword="null"/> when unknown (km/h).
    /// </param>
    /// <param name="game">The running game.</param>
    /// <returns>
    /// <see cref="PluginSettings.OverSpeedMarginMph"/> when the units are miles, else
    /// <see cref="PluginSettings.OverSpeedMarginKmh"/> converted to mph.
    /// </returns>
    public static double Mph(
        PluginSettings settings,
        UnitOptions? fromProfile,
        TruckGame game) =>
        UnitsSetting.Resolve(settings.Units, fromProfile, game).Units.Miles
            ? settings.OverSpeedMarginMph
            : settings.OverSpeedMarginKmh / KilometresPerMile;
}
