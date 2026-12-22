using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Air;

/// <summary>
/// The pressure unit the plugin page's air tank table shows and edits a game's rows in (docs/adr/ADR-0017, table): the
/// game's own, as the "Units" setting gives it.
/// </summary>
public static class AirTankUnits
{
    /// <summary>
    /// Tells whether a game's rows are in psi rather than bar.
    /// </summary>
    /// <param name="mode">The "Units" setting.</param>
    /// <param name="game">The rows' game.</param>
    /// <param name="running">The game running now; <see cref="TruckGame.Unknown"/> when none.</param>
    /// <param name="runningProfile">The units read from the running game's profile; <see langword="null"/> when unknown.</param>
    /// <returns>
    /// Europe: bar; UK and USA: psi. Auto-detect: the running game's profile for its own rows, else the game's own default
    /// region (ETS2 Continental Europe, bar; ATS USA, psi), so a game not running still shows its usual unit.
    /// </returns>
    public static bool InPsi(
        UnitsMode mode,
        TruckGame game,
        TruckGame running,
        UnitOptions? runningProfile) => mode switch
        {
            UnitsMode.Europe => false,
            UnitsMode.Uk or UnitsMode.Usa => true,
            _ => game == running && runningProfile is { } profile ? profile.Psi : game == TruckGame.Ats,
        };
}
