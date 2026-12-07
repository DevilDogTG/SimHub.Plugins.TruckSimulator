using System.Collections.Generic;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.GameConfig;

/// <summary>
/// A currency the game can display money in.
/// </summary>
/// <param name="Code">The ISO code as the game names it, for example <c>EUR</c>.</param>
/// <param name="Ratio">Units of this currency per unit of the game's native currency (EUR in ETS2, USD in ATS).</param>
/// <param name="Prefix">Written before the number, after any minus sign (<c>currency_sign2</c>), for example <c>€</c>.</param>
/// <param name="Suffix">Written after the number (<c>currency_sign3</c>), for example <c> Kč</c>.</param>
public sealed record Currency(
    string Code,
    double Ratio,
    string Prefix,
    string Suffix);

/// <summary>
/// The currencies of each game, in the order of <c>currency_code[]</c> in <c>def/economy_data.sii</c>, which is
/// the order the <c>g_currency</c> option indexes. Copied from ETS2 and ATS 1.62.3; every <c>currency_sign1</c>
/// (before the minus sign) is empty, so it is left out.
/// </summary>
public static class Currencies
{
    private static readonly Currency[] _ets2 =
    [
        new("EUR", 1, "€", ""),
        new("CHF", 0.9334, "", " CHF"),
        new("CZK", 24.4, "", " Kč"),
        new("GBP", 0.8474, "£", ""),
        new("PLN", 4.3778, "", " zł"),
        new("HUF", 365.3654, "", " Ft"),
        new("DKK", 7.4745, "", " kr"),
        new("SEK", 11.1825, "", " kr"),
        new("NOK", 10.7157, "", " kr"),
        new("RUB", 95.44, "₽", ""),
        new("BGN", 1.9558, "лв", ""),
        new("RON", 5.3470, "", " lei"),
        new("TRY", 55.1129, "₺", ""),
        new("ALL", 91.6955, "", " lek"),
        new("BAM", 1.9558, "KM ", ""),
        new("MKD", 61.5575, "", " ден"),
        new("RSD", 117.402, "дин ", ""),
        new("ISK", 137, "", " kr"),
    ];

    private static readonly Currency[] _ats =
    [
        new("USD", 1, "$", ""),
        new("CAD", 1.3909, "$", ""),
        new("MXN", 17.156, "$", ""),
        new("EUR", 0.8667, "€", ""),
    ];

    /// <summary>
    /// Gets a game's currency list.
    /// </summary>
    /// <param name="game">The game; an unknown game gets the ETS2 list.</param>
    /// <returns>The currencies, native first.</returns>
    public static IReadOnlyList<Currency> For(TruckGame game) => game == TruckGame.Ats ? _ats : _ets2;

    /// <summary>
    /// Looks up the currency the <c>g_currency</c> option selects.
    /// </summary>
    /// <param name="game">The running game.</param>
    /// <param name="index">The option's value.</param>
    /// <returns>The currency; an index outside the list gives the native currency.</returns>
    public static Currency Find(
        TruckGame game,
        int index)
    {
        var list = For(game);
        return index >= 0 && index < list.Count ? list[index] : list[0];
    }
}
