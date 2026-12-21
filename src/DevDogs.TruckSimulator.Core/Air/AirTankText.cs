using System.Globalization;
using System.Text;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Air;

/// <summary>
/// What the plugin page says about the learned air tanks (docs/adr/ADR-0017).
/// </summary>
public static class AirTankText
{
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
    /// Lists every learned value, one line each, for the row's tooltip.
    /// </summary>
    /// <param name="memory">The learned values.</param>
    /// <returns>For example <c>ETS2 man.tgx_euro6: 166.8 psi (11.5 bar)</c> lines; a hint when empty.</returns>
    public static string Details(AirTankMemory memory)
    {
        var entries = memory.Entries();
        if (entries.Count == 0)
        {
            return "Each truck model's full air pressure is learned as its tank fills. Until then it has the game's tank: ETS2 10 bar (145 psi), ATS 8.5 bar (123 psi).";
        }

        var text = new StringBuilder();
        foreach (var entry in entries)
        {
            if (text.Length > 0)
            {
                text.AppendLine();
            }

            text.Append(entry.Game == TruckGame.Ats ? "ATS " : "ETS2 ")
                .Append(entry.Model)
                .Append(": ")
                .Append(entry.Psi.ToString("0.0", CultureInfo.InvariantCulture))
                .Append(" psi (")
                .Append((entry.Psi / PsiPerBar).ToString("0.0#", CultureInfo.InvariantCulture))
                .Append(" bar)");
        }

        return text.ToString();
    }

    private static string Trucks(int count) => count == 1 ? "1 truck" : count.ToString(CultureInfo.InvariantCulture) + " trucks";
}
