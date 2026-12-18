using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.GameFiles;
using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Jobs;

/// <summary>
/// The company names the loaded profile's mods give, for the depots that special transport names
/// (docs/adr/ADR-0014): a mod that renames companies (for example to real brands) is what the game shows.
/// </summary>
public interface IModCompanyNames
{
    /// <summary>
    /// The names the active mods give, as last read.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>Name by company token: only the companies a mod names; empty before the first read.</returns>
    IReadOnlyDictionary<string, string> Names(TruckGame game);

    /// <summary>
    /// Reads the names again when the profile's mod list or a mod changed since the last read. Never throws.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns><see langword="true"/> when the names are current (read now, or nothing changed);
    /// <see langword="false"/> when they could not be read (no profile known yet, a file being written, another read
    /// running): call again later.</returns>
    bool Refresh(TruckGame game);
}

/// <summary>
/// A mod the profile has active: <c>active_mods[i]: "&lt;package&gt;|&lt;display name&gt;"</c> in <c>profile.sii</c>.
/// </summary>
/// <param name="Package">The package: a local mod's file name without its extension, or
/// <c>mod_workshop_package.&lt;Workshop id as 16 hex digits&gt;</c>.</param>
/// <param name="DisplayName">The name the game shows.</param>
public sealed record ActiveMod(
    string Package,
    string DisplayName)
{
    /// <summary>The start of a Workshop item's package.</summary>
    public const string WorkshopPrefix = "mod_workshop_package.";

    /// <summary>Gets the Workshop item's id, or <see langword="null"/> for a local mod.</summary>
    public ulong? WorkshopId =>
        Package.StartsWith(WorkshopPrefix, StringComparison.Ordinal)
        && ulong.TryParse(Package.Substring(WorkshopPrefix.Length), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    /// <summary>Gets the mod as a log line names it.</summary>
    public string Label => DisplayName.Length > 0 ? DisplayName : Package;
}

/// <summary>
/// Reads a profile's active mods.
/// </summary>
public static class ActiveMods
{
    private static readonly Regex Entry = new(
        "^\\s*active_mods\\[(?<index>\\d+)\\]\\s*:\\s*\"(?<value>(?:[^\"\\\\]|\\\\.)*)\"",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>
    /// The active mods of a <c>profile.sii</c>'s text, in the file's order, which is the game's load order:
    /// <c>active_mods[0]</c> is mounted first, the bottom of Mod Manager's list (lowest priority); the last one is the
    /// top of the list and wins over the others. <c>game.log.txt</c>'s <c>[mods] Active</c> lines and the mounts after
    /// them run in the same order.
    /// </summary>
    /// <param name="profileSii">The text.</param>
    /// <returns>The mods.</returns>
    public static IReadOnlyList<ActiveMod> Parse(string profileSii) =>
        Entry.Matches(profileSii ?? "")
            .Cast<Match>()
            .OrderBy(m => int.Parse(m.Groups["index"].Value, CultureInfo.InvariantCulture))
            .Select(m => SiiText.Unescape(m.Groups["value"].Value))
            .Select(value => value.IndexOf('|') is var bar and >= 0
                ? new ActiveMod(value.Substring(0, bar), value.Substring(bar + 1))
                : new ActiveMod(value, ""))
            .Where(mod => mod.Package.Length > 0)
            .ToList();

    /// <summary>
    /// Reads a profile's <c>profile.sii</c> (encrypted or not).
    /// </summary>
    /// <param name="profileFolder">The profile's folder.</param>
    /// <returns>The mods; empty when the profile has no <c>profile.sii</c>.</returns>
    /// <exception cref="InvalidDataException">The file is binary SII or does not decrypt.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static IReadOnlyList<ActiveMod> Read(string profileFolder)
    {
        var path = Path.Combine(profileFolder, "profile.sii");
        if (!File.Exists(path))
        {
            return [];
        }

        return Parse(SiiText.Read(SharedFile.ReadAllBytes(path)) ?? throw new InvalidDataException("profile.sii is binary SII."));
    }
}

/// <summary>
/// Finds an active mod's file, the way the game does (Navigation Dash's <c>ModDiscovery</c>): a local mod is
/// <c>Documents\&lt;game&gt;\mod\&lt;package&gt;.scs|.zip</c>; a Workshop item is a folder under
/// <c>steamapps\workshop\content\&lt;app id&gt;\&lt;id&gt;</c> whose <c>versions.sii</c> names the package for the game's
/// version (a folder, <c>.scs</c> or <c>.zip</c> in the item's folder).
/// </summary>
public static class ModLocator
{
    private static readonly Regex PackageUnit = new(
        @"package_version_info\s*:\s*[\w.]+\s*\{(?<body>[^}]*)\}",
        RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex PackageName = new(
        "^\\s*package_name\\s*:\\s*\"(?<value>[^\"]*)\"",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    private static readonly Regex Informational = new(
        @"^\s*informational\s*:\s*true\b",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    private static readonly Regex CompatibleVersion = new(
        "^\\s*compatible_versions\\[\\d*\\]\\s*:\\s*\"(?<value>[^\"]*)\"",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>
    /// The game's Steam app id.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The id, or <see langword="null"/> for another game.</returns>
    public static string? AppId(TruckGame game) => game switch
    {
        TruckGame.Ets2 => "227300",
        TruckGame.Ats => "270880",
        _ => null,
    };

    /// <summary>
    /// The folder of the game's local mods.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="documents">The user's Documents folder.</param>
    /// <returns>The folder, or <see langword="null"/> for another game.</returns>
    public static string? LocalFolder(
        TruckGame game,
        string documents) => SteamGames.FolderName(game) is { } name ? Path.Combine(documents, name, "mod") : null;

    /// <summary>
    /// The game's Workshop items' folder: in the Steam library that holds the game.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="gameFolder">The game's folder (<c>&lt;library&gt;\steamapps\common\&lt;game&gt;</c>), or <see langword="null"/>.</param>
    /// <returns>The folder, or <see langword="null"/> when the game is not in a Steam library.</returns>
    public static string? WorkshopFolder(
        TruckGame game,
        string? gameFolder)
    {
        if (string.IsNullOrEmpty(gameFolder) || AppId(game) is not { } app)
        {
            return null;
        }

        var common = Directory.GetParent(Path.GetFullPath(gameFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return common is { Parent: { } steamapps } && string.Equals(common.Name, "common", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(steamapps.FullName, "workshop", "content", app)
            : null;
    }

    /// <summary>
    /// Finds a mod's file or folder.
    /// </summary>
    /// <param name="mod">The mod.</param>
    /// <param name="localFolder">The local mods' folder, or <see langword="null"/>.</param>
    /// <param name="workshopFolder">The Workshop items' folder, or <see langword="null"/>.</param>
    /// <param name="gameVersion">The game's version (<c>1.62.4.2</c>), or <see langword="null"/> when not known.</param>
    /// <returns>The path, or why there is none.</returns>
    public static (string? Path, string? Problem) Locate(
        ActiveMod mod,
        string? localFolder,
        string? workshopFolder,
        string? gameVersion)
    {
        if (mod.WorkshopId is { } id)
        {
            if (workshopFolder is null)
            {
                return (null, "no Workshop folder");
            }

            var item = Path.Combine(workshopFolder, id.ToString(CultureInfo.InvariantCulture));
            var versions = Path.Combine(item, "versions.sii");
            if (!File.Exists(versions))
            {
                return (null, $"not in {workshopFolder}");
            }

            if (ChoosePackage(SiiText.Read(SharedFile.ReadAllBytes(versions)) ?? "", gameVersion) is not { } package)
            {
                return (null, $"no package for the game's version {gameVersion}");
            }

            var path = new[] { package, package + ".scs", package + ".zip" }
                .Select(name => Path.Combine(item, name))
                .FirstOrDefault(p => Directory.Exists(p) || File.Exists(p));
            return path is null ? (null, $"package {package} not in {item}") : (path, null);
        }

        if (localFolder is null)
        {
            return (null, "no mod folder");
        }

        var local = new[] { ".scs", ".zip" }
            .Select(extension => Path.Combine(localFolder, mod.Package + extension))
            .FirstOrDefault(File.Exists);
        return local is null ? (null, $"not in {localFolder}") : (local, null);
    }

    /// <summary>
    /// The package a Workshop item's <c>versions.sii</c> names for a game version: the first whose
    /// <c>compatible_versions</c> match it, else the first with none.
    /// </summary>
    /// <param name="versionsSii">The file's text.</param>
    /// <param name="gameVersion">The game's version, or <see langword="null"/>.</param>
    /// <returns>The package's name, or <see langword="null"/>.</returns>
    internal static string? ChoosePackage(
        string versionsSii,
        string? gameVersion)
    {
        var packages = PackageUnit.Matches(versionsSii)
            .Cast<Match>()
            .Select(unit => unit.Groups["body"].Value)
            .Where(body => !Informational.IsMatch(body)) // a note for other game versions, not the mod
            .Select(body => (
                Name: PackageName.Match(body) is { Success: true } name ? name.Groups["value"].Value : "",
                Versions: CompatibleVersion.Matches(body).Cast<Match>().Select(v => v.Groups["value"].Value).ToList()))
            .Where(p => p.Name.Length > 0)
            .ToList();
        if (gameVersion is not null
            && packages.FirstOrDefault(p => p.Versions.Any(v => VersionMatches(v, gameVersion))) is { Name: { } matched })
        {
            return matched;
        }

        return packages.FirstOrDefault(p => p.Versions.Count == 0).Name;
    }

    /// <summary>
    /// Whether a <c>compatible_versions</c> pattern (<c>1.62.*</c>, <c>1.62</c>) matches a game version.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="version">The game's version.</param>
    /// <returns><see langword="true"/> when it matches.</returns>
    internal static bool VersionMatches(
        string pattern,
        string version)
    {
        var p = pattern.Trim().Split('.');
        var v = version.Trim().Split('.');
        for (var i = 0; i < p.Length; i++)
        {
            if (p[i] == "*")
            {
                return true;
            }

            if (i >= v.Length || !string.Equals(p[i], v[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return p.Length == v.Length || v.Skip(p.Length).All(x => x == "0");
    }
}
