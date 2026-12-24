using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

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
    IReadOnlyDictionary<string, string?> Options);

/// <summary>
/// Reads what a drive ran with from <c>game.log.txt</c>, the profile's <c>profile.sii</c> and the <c>config.cfg</c> files.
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
    /// Reads what a drive runs with. Never throws for a file that is missing or cannot be read: that part is
    /// <see langword="null"/>.
    /// </summary>
    /// <param name="folders">Where the game keeps its files; <see langword="null"/> when not known.</param>
    /// <param name="profileFolder">The profile's folder; <see langword="null"/> when not known.</param>
    /// <returns>What it runs with.</returns>
    public static DriveSetup Read(
        GameFolders? folders,
        string? profileFolder)
    {
        var logged = folders is null ? [] : Try(() => LoggedMods(folders.GameLog)) ?? [];
        var active = profileFolder is null ? null : Try(() => ActiveMods.Read(profileFolder));

        // The profile's own options first; a few (g_abs) are only in the game's own file, which every profile shares.
        var configs = new[] { profileFolder, folders?.DocumentsFolder }
            .Where(folder => folder is not null)
            .Select(folder => Try(() => ReadShared(Path.Combine(folder!, ProfileConfigLocator.ConfigFileName)))) // filtered above
            .Where(text => text is not null)
            .ToList();
        return new DriveSetup(
            folders is null ? null : GameLogVersion.Read(folders.GameLog),
            Mods(active, logged),
            OptionNames.ToDictionary(
                name => name,
                name => configs.Select(text => ProfileConfig.FindValue(text!, name)).FirstOrDefault(value => value is not null))); // filtered above
    }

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

    private static IReadOnlyList<DriveInfoMod>? Mods(
        IReadOnlyList<ActiveMod>? active,
        IReadOnlyList<DriveInfoMod> logged)
    {
        if (active is null or { Count: 0 })
        {
            // Without the profile's list, the log's is as good; without either, nobody knows.
            return logged.Count > 0 ? logged : active is null ? null : [];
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

    private static IReadOnlyList<DriveInfoMod> LoggedMods(string gameLog)
    {
        using var stream = new FileStream(gameLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return LoggedMods(Lines(reader));
    }

    private static IEnumerable<string> Lines(StreamReader reader)
    {
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static T? Try<T>(Func<T> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
