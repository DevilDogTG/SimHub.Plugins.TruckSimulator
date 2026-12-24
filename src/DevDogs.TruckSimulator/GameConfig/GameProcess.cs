using System;
using System.ComponentModel;
using System.Diagnostics;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.GameConfig;

/// <summary>
/// Tells whether a game's program runs. SimHub reports "no game" on a loading screen too, so the drive history asks here
/// before it takes the game for closed (docs/adr/ADR-0018).
/// </summary>
internal static class GameProcess
{
    /// <summary>
    /// Whether the game's program runs.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns><see langword="true"/> when it runs, or when Windows does not say.</returns>
    public static bool Runs(TruckGame game)
    {
        var name = game == TruckGame.Ats ? "amtrucks" : "eurotrucks2";
        try
        {
            var processes = Process.GetProcessesByName(name);
            foreach (var process in processes)
            {
                process.Dispose();
            }

            return processes.Length > 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return true;
        }
    }
}
