using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.Jobs;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// What a drive ran with, from the game's own files: they change how a truck drives, so a drive says nothing without them.
/// </summary>
/// <param name="GameVersion">The game's version, or <see langword="null"/> when not known.</param>
/// <param name="Mods">The profile's active mods in load order, or <see langword="null"/> when they could not be read.</param>
/// <param name="Options">The game's options in <see cref="DriveSurroundings.OptionNames"/>, <see langword="null"/> where not set.</param>
public sealed record DriveSetup(
    string? GameVersion,
    IReadOnlyList<DriveInfoMod>? Mods,
    IReadOnlyDictionary<string, string?> Options)
{
    /// <summary>Gets the truck in the profile's newest save, or <see langword="null"/>; <see cref="DriveTruckParts"/> says whether it is the drive's.</summary>
    public DriveSavedTruck? SavedTruck { get; init; }

    /// <summary>Gets a setup of which nothing is known.</summary>
    public static DriveSetup Unknown { get; } = new(null, null, new Dictionary<string, string?>());

    /// <summary>
    /// Why a drive that ran with this cannot go on with what the game runs with now. A value that is not known now is no
    /// change; one that was not known before is, because nobody can say it held for the rows so far.
    /// </summary>
    /// <param name="now">What the game runs with now.</param>
    /// <returns>One of <see cref="DriveEnds"/>, or <see langword="null"/> when it can go on.</returns>
    public string? EndedBy(DriveSetup now) =>
        ChangedOptions(now).Count > 0 ? DriveEnds.OptionsChanged
        : now.Mods is not null && !SameMods(now.Mods) ? DriveEnds.ModsChanged
        : null;

    /// <summary>
    /// The options that are known to be another value now.
    /// </summary>
    /// <param name="now">What the game runs with now.</param>
    /// <returns>Each with its new value.</returns>
    public IReadOnlyDictionary<string, string> ChangedOptions(DriveSetup now) =>
        now.Options
            .Where(option => option.Value is not null && !SameValue(option.Value, Option(option.Key)))
            .ToDictionary(option => option.Key, option => option.Value!); // not null: filtered above

    /// <summary>
    /// Fills in what the game's log names a moment later than its other files: the versions.
    /// </summary>
    /// <param name="now">What the game runs with now, not changed.</param>
    /// <returns>This, with the versions known by now.</returns>
    public DriveSetup With(DriveSetup now) => this with
    {
        GameVersion = GameVersion ?? now.GameVersion,
        Mods = now.Mods is null
            ? Mods
            : Mods?.Zip(now.Mods, (mod, same) => mod.Version is null ? same : mod).ToList(),
    };

    /// <summary>
    /// Gets an option's value.
    /// </summary>
    /// <param name="name">The option.</param>
    /// <returns>The value, or <see langword="null"/> when it is not known.</returns>
    public string? Option(string name) => Options.TryGetValue(name, out var value) ? value : null;

    // The game writes the same number as "1" or as "1.0".
    private static bool SameValue(
        string now,
        string? before) =>
        now == before
        || (double.TryParse(now, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && double.TryParse(before, NumberStyles.Float, CultureInfo.InvariantCulture, out var known)
            && Math.Abs(number - known) < 1e-6);

    // In the load order too: of two mods that change the same thing, the later one wins.
    private bool SameMods(IReadOnlyList<DriveInfoMod> now) =>
        Mods is not null
        && Mods.Count == now.Count
        && Mods.Zip(now, (before, after) =>
            string.Equals(before.File, after.File, StringComparison.OrdinalIgnoreCase)
            && (before.Version is null || after.Version is null || before.Version == after.Version)).All(same => same);
}

/// <summary>
/// What of the game's files a drive needs to know; <see cref="DriveSetupReader"/> reads them.
/// </summary>
public static class DriveSurroundings
{
    private static readonly Regex ModCount = new(@"\[mods\] Active \d+ mods?\b", RegexOptions.CultureInvariant);

    private static readonly Regex ModLine = new(
        @"\[mods\] Active (?<kind>local mod|workshop mod ID) (?<id>.+?) \(name: (?<name>.*), version: (?<version>.*?), author: .*\)\s*$",
        RegexOptions.CultureInvariant);

    /// <summary>Gets the game options kept: the ones that change the physics or what the telemetry shows.</summary>
    public static IReadOnlyList<string> OptionNames { get; } =
    [
        "g_truck_stability", "g_trailer_stability", "g_cabin_suspension_stiffness", "g_suspension_stiffness",
        "g_brake_intensity", "g_retarder_auto", "g_motor_brake_auto", "g_abs", "g_adaptive_shift", "g_driveshaft_torque",
        "g_steer_anim_range",
    ];

    /// <summary>
    /// The mods the game says it loaded last: it lists them each time a profile loads.
    /// </summary>
    /// <param name="lines">The log's lines.</param>
    /// <returns>The mods, each with the version its manifest gives.</returns>
    public static IReadOnlyList<DriveInfoMod> LoggedMods(IEnumerable<string> lines)
    {
        var mods = new List<DriveInfoMod>();
        foreach (var line in lines)
        {
            if (line.IndexOf("[mods] Active", StringComparison.Ordinal) < 0)
            {
                continue;
            }

            if (ModCount.IsMatch(line))
            {
                mods.Clear();
                continue;
            }

            var match = ModLine.Match(line);
            if (match.Success)
            {
                var id = match.Groups["id"].Value;
                mods.Add(new DriveInfoMod
                {
                    File = match.Groups["kind"].Value == "local mod" ? id : WorkshopPackage(id),
                    Name = match.Groups["name"].Value,
                    Version = match.Groups["version"].Value,
                });
            }
        }

        return mods;
    }

    /// <summary>
    /// The mods a profile runs with.
    /// </summary>
    /// <param name="active">The profile's own list; <see langword="null"/> when it could not be read.</param>
    /// <param name="logged">The game's log's list, which has the versions.</param>
    /// <returns>The mods in load order, or <see langword="null"/> when nobody knows them.</returns>
    internal static IReadOnlyList<DriveInfoMod>? Mods(
        IReadOnlyList<ActiveMod>? active,
        IReadOnlyList<DriveInfoMod> logged)
    {
        if (active is null)
        {
            // The log's is as good; without either, nobody knows.
            return logged.Count > 0 ? logged : null;
        }

        return active
            .Select(mod => (
                Mod: mod,
                Logged: logged.FirstOrDefault(entry => string.Equals(mod.Package, entry.File, StringComparison.OrdinalIgnoreCase))))
            .Select(pair => new DriveInfoMod
            {
                File = pair.Mod.Package,
                Name = pair.Mod.Label,
                Version = pair.Logged?.Version,
            })
            .ToList();
    }

    // The log gives a Workshop item's id in decimal, the profile's list as 16 hex digits.
    private static string WorkshopPackage(string id) =>
        ActiveMod.WorkshopPrefix
        + (ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number.ToString("X16", CultureInfo.InvariantCulture)
            : id);
}
