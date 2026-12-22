using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Air;

public class AirTankTextTests
{
    [Fact]
    public void Summary_Empty_SaysNoneYet() => AirTankText.Summary(new AirTankMemory()).Should().Be("None learned yet");

    [Fact]
    public void Summary_CountsEachGame()
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ets2, "man.tgx", 166.8);
        memory.Set(TruckGame.Ets2, "volvo.fh16", 145.04);
        memory.Set(TruckGame.Ats, "peterbilt.579", 123.28);

        AirTankText.Summary(memory).Should().Be("ETS2: 2 trucks · ATS: 1 truck");
    }

    [Fact]
    public void Hint_ExplainsTheGamesTanks() => AirTankText.Hint.Should().Contain("ETS2 10 bar").And.Contain("ATS 8.5 bar");

    [Theory]
    [InlineData(TruckGame.Ets2, "ETS2")]
    [InlineData(TruckGame.Ats, "ATS")]
    public void Game_NamesIt(
        TruckGame game,
        string expected) =>
        AirTankText.Game(game).Should().Be(expected);

    [Theory]
    [InlineData(166.79, false, "11.5 bar (166.8 psi)")]
    [InlineData(145.04, false, "10.0 bar (145.0 psi)")]
    [InlineData(123.28, true, "123.3 psi (8.5 bar)")]
    [InlineData(130, true, "130.0 psi (8.96 bar)")]
    public void Pressure_RowsUnitFirstTheOtherInBrackets(
        double psi,
        bool inPsi,
        string expected) =>
        AirTankText.Pressure(psi, inPsi).Should().Be(expected);

    [Theory]
    [InlineData(166.79, false, "11.5")]
    [InlineData(145.04, false, "10")]
    [InlineData(166.79, true, "166.79")]
    [InlineData(123.28, true, "123.28")]
    public void EditText_IsTheRowsUnit(
        double psi,
        bool inPsi,
        string expected) =>
        AirTankText.EditText(psi, inPsi).Should().Be(expected);

    [Theory]
    [InlineData(166.79, false)]
    [InlineData(145.04, false)]
    [InlineData(123.28, true)]
    [InlineData(131.55, false)]
    public void EditText_SavedUnchanged_KeepsTheValue(
        double psi,
        bool inPsi)
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ets2, "man.tgx", psi);

        AirTankText.TryParse(AirTankText.EditText(psi, inPsi), inPsi, out var typed).Should().BeTrue();

        memory.Set(TruckGame.Ets2, "man.tgx", typed).Should().BeFalse();
    }

    [Theory]
    [InlineData("11.5", false, 166.79)]
    [InlineData(" 11,5 ", false, 166.79)]
    [InlineData("10", false, 145.04)]
    [InlineData("123.28", true, 123.28)]
    [InlineData("130", true, 130)]
    public void TryParse_ANumberInTheRowsUnit_IsThePressureInPsi(
        string text,
        bool inPsi,
        double expected)
    {
        AirTankText.TryParse(text, inPsi, out var psi).Should().BeTrue();

        Math.Round(psi, 2).Should().Be(expected);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(null, true)]
    [InlineData("abc", false)]
    [InlineData("11.5 bar", false)]
    [InlineData("0", false)]
    [InlineData("-5", true)]
    [InlineData("250", true)]
    [InlineData("17.3", false)]
    [InlineData("NaN", true)]
    [InlineData("Infinity", true)]
    public void TryParse_NotATankPressure_IsRefused(
        string? text,
        bool inPsi) =>
        AirTankText.TryParse(text, inPsi, out _).Should().BeFalse();

    [Theory]
    [InlineData(false, "Type the full pressure as a number above 0 and below 17.2 bar.")]
    [InlineData(true, "Type the full pressure as a number above 0 and below 250 psi.")]
    public void Range_SaysWhatTheBoxTakes(
        bool inPsi,
        string expected) =>
        AirTankText.Range(inPsi).Should().Be(expected);
}
