using System;
using System.Globalization;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Radar;

/// <summary>
/// The lines of the plugin page's Radar data card (docs/adr/ADR-0012).
/// </summary>
public static class RadarDataText
{
    /// <summary>
    /// The game's name as the card shows it.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The name.</returns>
    public static string GameName(TruckGame game) => game switch
    {
        TruckGame.Ets2 => "Euro Truck Simulator 2",
        TruckGame.Ats => "American Truck Simulator",
        _ => game.ToString(),
    };

    /// <summary>
    /// Which list the radar uses.
    /// </summary>
    /// <param name="info">The list in use.</param>
    /// <returns>The line.</returns>
    public static string ListLine(CameraListInfo info)
    {
        var counts = $"{info.Cameras:N0} cameras" + (info.Traps > 0 ? $", {info.Traps:N0} speed traps" : "");
        return info.Source switch
        {
            CameraListSource.Built => $"Using the list built from your game {info.GameVersion}{BuiltOn(info.BuiltAt)}: {counts}.",
            CameraListSource.BuiltIn => $"Using the built-in list for game {info.GameVersion}: {counts}.",
            _ => "No camera list for this game.",
        };
    }

    /// <summary>
    /// A notice about the list in use, when there is one: the built list cannot be used, or the list is for an older
    /// game version than the one last run.
    /// </summary>
    /// <param name="info">The list in use.</param>
    /// <param name="gameVersion">The game version from the game's log, or <see langword="null"/> when unknown.</param>
    /// <returns>The notice, or <see langword="null"/>.</returns>
    public static string? Notice(
        CameraListInfo info,
        string? gameVersion)
    {
        if (info.Problem is { } problem)
        {
            return problem + " Build it again.";
        }

        if (!IsOlder(info.GameVersion, gameVersion))
        {
            return null;
        }

        return info.Source == CameraListSource.Built
            ? $"Your game is {gameVersion}, the list was built from {info.GameVersion}. Build it again for the cameras of this version."
            : $"Your game is {gameVersion}, the built-in list is for {info.GameVersion}. Build the list from your game for the cameras of this version, its DLC included.";
    }

    /// <summary>
    /// Whether a list's game version is older than the game's.
    /// </summary>
    /// <param name="listVersion">The list's game version.</param>
    /// <param name="gameVersion">The game's version, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when both are versions and the list's is lower.</returns>
    public static bool IsOlder(
        string? listVersion,
        string? gameVersion) =>
        Version.TryParse(listVersion, out var list) && Version.TryParse(gameVersion, out var game) && list < game;

    /// <summary>
    /// " on 8 Dec 2026" from a build time, in the PC's local time.
    /// </summary>
    /// <param name="builtAt">The build time, UTC, <c>yyyy-MM-ddTHH:mm:ssZ</c>.</param>
    /// <returns>The text, or empty when there is none.</returns>
    private static string BuiltOn(string? builtAt) =>
        DateTime.TryParseExact(builtAt, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc)
            ? " on " + utc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture)
            : "";
}
