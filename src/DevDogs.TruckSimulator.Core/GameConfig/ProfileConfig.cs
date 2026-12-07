using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DevDogs.TruckSimulator.Core.GameConfig;

/// <summary>
/// Reads values from a game profile's <c>config.cfg</c>, a plain-text file of
/// <c>uset &lt;name&gt; "&lt;value&gt;"</c> lines.
/// </summary>
public static class ProfileConfig
{
    /// <summary>The variable behind the game's "Automatic high beams" option.</summary>
    public const string AutomaticHighBeams = "g_automatic_high_beams";

    private static readonly Regex _uset = new(
        @"^\s*uset\s+(\S+)\s+""([^""]*)""",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>
    /// Finds a variable's value. When the variable appears more than once, the last line wins, as it
    /// does when the game reads the file.
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <param name="name">The variable name, for example <c>g_automatic_high_beams</c>.</param>
    /// <returns>The value without its quotes, or <see langword="null"/> when the file does not set it.</returns>
    public static string? FindValue(
        string text,
        string name)
    {
        string? value = null;
        foreach (Match match in _uset.Matches(text))
        {
            if (string.Equals(match.Groups[1].Value, name, StringComparison.Ordinal))
            {
                value = match.Groups[2].Value;
            }
        }

        return value;
    }

    /// <summary>
    /// Reads the "Automatic high beams" option.
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <returns>
    /// <see langword="true"/> when the value is <c>"1"</c>, <see langword="false"/> for any other value,
    /// <see langword="null"/> when the file does not set it.
    /// </returns>
    public static bool? AutomaticHighBeamsOn(string text) =>
        FindValue(text, AutomaticHighBeams) is { } value ? value == "1" : null;

    /// <summary>
    /// Reads the Regional settings units: length, weight, temperature, pressure, volume, consumption and
    /// currency. A unit the file does not set, or sets to a value the game does not offer, takes the
    /// "Continental Europe" preset's value (ETS2's preset leaves pressure out, so the game keeps bar).
    /// </summary>
    /// <param name="text">The file's text.</param>
    /// <returns>The units, or <see langword="null"/> when the file sets none of them.</returns>
    public static UnitOptions? ReadUnits(string text)
    {
        var mph = FindValue(text, "g_mph");
        var pounds = FindValue(text, "g_pounds");
        var fahrenheit = FindValue(text, "g_fahrenheit");
        var psi = FindValue(text, "g_psi");
        var gallon = FindValue(text, "g_gallon");
        var mpg = FindValue(text, "g_mpg");
        var currency = FindValue(text, "g_currency");
        if (mph is null && pounds is null && fahrenheit is null && psi is null && gallon is null && mpg is null && currency is null)
        {
            return null;
        }

        var europe = UnitOptions.Europe;
        return new UnitOptions(
            Miles: mph == "1",
            Weight: pounds switch
            {
                "lb" => WeightUnit.LongTons,
                "lb_short" => WeightUnit.ShortTons,
                "lb_only" => WeightUnit.Pounds,
                _ => europe.Weight,
            },
            Fahrenheit: fahrenheit == "1",
            Psi: psi == "1",
            Volume: gallon switch
            {
                "1" => VolumeUnit.UsGallons,
                "2" => VolumeUnit.ImperialGallons,
                _ => europe.Volume,
            },
            Consumption: mpg switch
            {
                "1" => ConsumptionUnit.MpgUs,
                "2" => ConsumptionUnit.MpgImperial,
                "3" => ConsumptionUnit.KmPerLitre,
                _ => europe.Consumption,
            },
            Currency: int.TryParse(currency, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : europe.Currency);
    }
}
