using System;
using System.Globalization;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Air;

/// <summary>
/// What the plugin page says about the learned air tanks, and how it reads a value typed in its table (docs/adr/ADR-0017).
/// </summary>
public static class AirTankText
{
    /// <summary>What the row says about learning, as its tooltip.</summary>
    public const string Hint = "Each truck model's full air pressure is learned as its tank fills. Until then it has the game's tank: ETS2 10 bar (145 psi), ATS 8.5 bar (123 psi).";

    private const double PsiPerBar = 14.503773773;

    /// <summary>
    /// Counts the learned models per game, for the page's row.
    /// </summary>
    /// <param name="memory">The learned values.</param>
    /// <returns>For example <c>ETS2: 3 trucks · ATS: 1 truck</c>; <c>None learned yet</c> when empty.</returns>
    public static string Summary(AirTankMemory memory)
    {
        var ets2 = memory.Count(TruckGame.Ets2);
        var ats = memory.Count(TruckGame.Ats);
        return ets2 + ats == 0 ? "None learned yet" : $"ETS2: {Trucks(ets2)} · ATS: {Trucks(ats)}";
    }

    /// <summary>
    /// Names a game in the table.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns><c>ATS</c> or <c>ETS2</c>.</returns>
    public static string Game(TruckGame game) => game == TruckGame.Ats ? "ATS" : "ETS2";

    /// <summary>
    /// Writes a full pressure for the table: in the row's unit, the other in brackets.
    /// </summary>
    /// <param name="psi">The pressure, in psi.</param>
    /// <param name="inPsi">The row is in psi rather than bar.</param>
    /// <returns>For example <c>11.5 bar (166.8 psi)</c> or <c>123.3 psi (8.5 bar)</c>.</returns>
    public static string Pressure(
        double psi,
        bool inPsi) => inPsi ? $"{Psi(psi)} psi ({Bar(psi)} bar)" : $"{Bar(psi)} bar ({Psi(psi)} psi)";

    /// <summary>
    /// Writes a full pressure for the edit box, in the row's unit and as precise as it is kept.
    /// </summary>
    /// <param name="psi">The pressure, in psi.</param>
    /// <param name="inPsi">The row is in psi rather than bar.</param>
    /// <returns>For example <c>11.5</c> or <c>166.79</c>.</returns>
    public static string EditText(
        double psi,
        bool inPsi) => (inPsi ? psi : psi / PsiPerBar).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// Reads a full pressure typed in the edit box.
    /// </summary>
    /// <param name="text">The text: a number, with <c>.</c> or <c>,</c> as the decimal sign.</param>
    /// <param name="inPsi">The number is in psi rather than bar.</param>
    /// <param name="psi">The pressure, in psi; 0 when the text is not a number.</param>
    /// <returns><see langword="true"/> when the text is a pressure a tank can have (<see cref="AirTankMemory.IsPlausible"/>).</returns>
    public static bool TryParse(
        string? text,
        bool inPsi,
        out double psi)
    {
        psi = 0;
        var number = (text ?? "").Trim().Replace(',', '.');
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        psi = inPsi ? value : value * PsiPerBar;
        return AirTankMemory.IsPlausible(psi);
    }

    /// <summary>
    /// Says what the edit box takes, after a value it refused.
    /// </summary>
    /// <param name="inPsi">The box is in psi rather than bar.</param>
    /// <returns>The line.</returns>
    public static string Range(bool inPsi)
    {
        var most = inPsi
            ? AirTankMemory.GlitchPsi.ToString("0", CultureInfo.InvariantCulture) + " psi"
            : (Math.Floor(AirTankMemory.GlitchPsi / PsiPerBar * 10) / 10).ToString("0.0", CultureInfo.InvariantCulture) + " bar";
        return $"Type the full pressure as a number above 0 and below {most}.";
    }

    private static string Psi(double psi) => psi.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Bar(double psi) => (psi / PsiPerBar).ToString("0.0#", CultureInfo.InvariantCulture);

    private static string Trucks(int count) => count == 1 ? "1 truck" : count.ToString(CultureInfo.InvariantCulture) + " trucks";
}
