using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Air;

public class AirTankUnitsTests
{
    [Theory]
    [InlineData(UnitsMode.Europe, TruckGame.Ats, false)]
    [InlineData(UnitsMode.Uk, TruckGame.Ets2, true)]
    [InlineData(UnitsMode.Usa, TruckGame.Ets2, true)]
    public void InPsi_Preset_IsThePresetsUnitForBothGames(
        UnitsMode mode,
        TruckGame game,
        bool expected) =>
        AirTankUnits.InPsi(mode, game, game, UnitOptions.Usa with { Psi = !expected }).Should().Be(expected);

    [Theory]
    [InlineData(TruckGame.Ets2, true)]
    [InlineData(TruckGame.Ats, false)]
    public void InPsi_AutoDetect_RunningGameFollowsItsProfile(
        TruckGame game,
        bool profilePsi) =>
        AirTankUnits.InPsi(UnitsMode.AutoDetect, game, game, UnitOptions.Europe with { Psi = profilePsi }).Should().Be(profilePsi);

    [Theory]
    [InlineData(TruckGame.Ets2, TruckGame.Unknown, false)]
    [InlineData(TruckGame.Ats, TruckGame.Unknown, true)]
    [InlineData(TruckGame.Ats, TruckGame.Ets2, true)]
    [InlineData(TruckGame.Ets2, TruckGame.Ats, false)]
    public void InPsi_AutoDetect_GameNotRunning_IsItsDefaultRegion(
        TruckGame game,
        TruckGame running,
        bool expected) =>
        AirTankUnits.InPsi(UnitsMode.AutoDetect, game, running, UnitOptions.Uk(TruckGame.Ets2) with { Psi = !expected }).Should().Be(expected);

    [Theory]
    [InlineData(TruckGame.Ets2, false)]
    [InlineData(TruckGame.Ats, true)]
    public void InPsi_AutoDetect_ProfileNotRead_IsTheGamesDefaultRegion(
        TruckGame game,
        bool expected) =>
        AirTankUnits.InPsi(UnitsMode.AutoDetect, game, game, null).Should().Be(expected);
}
