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

/// <summary>
/// The company names a profile's active mods give (docs/adr/ADR-0014). Each mod's
/// <c>company_permanent</c> units (<c>def/company*.sii</c>, <c>def/company/*.sui</c>) name companies; a
/// <c>@@key@@</c> name is looked up in the same mod's English texts, and left out when it is not there. The mods are
/// read in the game's load order, lowest priority (<c>active_mods[0]</c>) first, so the last active mod (the top of
/// Mod Manager's list) wins, as in the game.
/// </summary>
public sealed class ModCompanyNameSource : IModCompanyNames
{
    private readonly Func<string?> _profileFolder;
    private readonly Func<TruckGame, string?> _gameFolder;
    private readonly Func<TruckGame, string?> _gameVersion;
    private readonly Action<string> _log;
    private readonly string _documents;
    private readonly object _gate = new();
    private readonly Dictionary<TruckGame, (string Stamp, IReadOnlyDictionary<string, string> Names)> _read = [];
    private readonly HashSet<TruckGame> _refreshing = [];
    private readonly Dictionary<TruckGame, string> _failures = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="ModCompanyNameSource"/> class.
    /// </summary>
    /// <param name="profileFolder">The loaded profile's folder, or <see langword="null"/> when none is known.</param>
    /// <param name="gameFolder">The game's folder (for its Workshop items), or <see langword="null"/>.</param>
    /// <param name="gameVersion">The game's version (to choose a Workshop item's package), or <see langword="null"/>.</param>
    /// <param name="log">Writes a line to SimHub's log: what was read, when it changed.</param>
    /// <param name="documents">The user's Documents folder; the system's when <see langword="null"/>.</param>
    public ModCompanyNameSource(
        Func<string?> profileFolder,
        Func<TruckGame, string?> gameFolder,
        Func<TruckGame, string?> gameVersion,
        Action<string> log,
        string? documents = null)
    {
        _profileFolder = profileFolder;
        _gameFolder = gameFolder;
        _gameVersion = gameVersion;
        _log = log;
        _documents = documents ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Names(TruckGame game)
    {
        lock (_gate)
        {
            return _read.TryGetValue(game, out var read) ? read.Names : Empty;
        }
    }

    /// <inheritdoc />
    public bool Refresh(TruckGame game)
    {
        lock (_gate)
        {
            if (!_refreshing.Add(game))
            {
                return false; // already being read
            }
        }

        try
        {
            if (_profileFolder() is not { } folder)
            {
                return false; // the profile is not known yet (SimHub started mid-job)
            }

            var mods = ActiveMods.Read(folder);
            var local = ModLocator.LocalFolder(game, _documents);
            var workshop = ModLocator.WorkshopFolder(game, _gameFolder(game));
            var version = mods.Any(m => m.WorkshopId is not null) ? _gameVersion(game) : null;
            var located = mods.Select(mod => (Mod: mod, Found: Locate(mod, local, workshop, version))).ToList();
            var stamp = Stamp(folder, located);
            lock (_gate)
            {
                if (_read.TryGetValue(game, out var last) && last.Stamp == stamp)
                {
                    return true;
                }
            }

            var (names, report) = Read(located);
            lock (_gate)
            {
                _read[game] = (stamp, names);
                _failures.Remove(game);
            }

            _log(report);
            return true;
        }
        catch (Exception ex)
        {
            // Read again later (the resolver asks again while the job lasts); never onto the thread pool. The same
            // failure is said once.
            var line = $"Company names from the profile's mods: not read ({ex.GetType().Name}: {ex.Message}).";
            bool repeated;
            lock (_gate)
            {
                repeated = _failures.TryGetValue(game, out var last) && last == line;
                _failures[game] = line;
            }

            if (!repeated)
            {
                _log(line);
            }

            return false;
        }
        finally
        {
            lock (_gate)
            {
                _refreshing.Remove(game);
            }
        }
    }

    /// <summary>
    /// The names one mod gives.
    /// </summary>
    /// <param name="archive">The mod.</param>
    /// <returns>Name by company token.</returns>
    internal static Dictionary<string, string> FromArchive(IGameArchive archive)
    {
        var written = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in CompanyUnits.Files(archive.ListFiles))
        {
            if (archive.ReadFile(path) is { } bytes && SiiText.Read(bytes) is { } text)
            {
                foreach (var (token, name) in CompanyUnits.Parse(text))
                {
                    written[token] = name;
                }
            }
        }

        var texts = written.Values.Any(n => n.Contains("@@")) ? CompanyUnits.Locale(archive) : [];
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var unit in written)
        {
            if (CompanyUnits.Resolve(unit.Value, texts) is { } name)
            {
                names[unit.Key] = name;
            }
        }

        return names;
    }

    /// <summary>
    /// Reads the located mods' names in the game's load order: <c>active_mods[0]</c>, the lowest priority, first, so a
    /// later mod's name replaces an earlier one's and the last active mod wins.
    /// </summary>
    /// <param name="located">The active mods in <c>profile.sii</c>'s order, with their paths or why there is none.</param>
    /// <returns>The names, and the log line.</returns>
    internal static (IReadOnlyDictionary<string, string> Names, string Report) Read(
        IReadOnlyList<(ActiveMod Mod, (string? Path, string? Problem) Found)> located)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var naming = new List<string>();
        var problems = new List<string>();
        foreach (var (mod, (path, problem)) in located)
        {
            if (path is null)
            {
                problems.Add($"{mod.Label} ({problem})");
                continue;
            }

            try
            {
                using var archive = GameArchive.Open(path);
                var found = FromArchive(archive);
                if (found.Count > 0)
                {
                    naming.Add($"{mod.Label} {found.Count}");
                }

                foreach (var name in found)
                {
                    names[name.Key] = name.Value;
                }
            }
            catch (Exception ex)
            {
                // A damaged or protected mod leaves out its own names only.
                problems.Add($"{mod.Label} ({ex.Message})");
            }
        }

        var report = new StringBuilder($"Company names from the profile's mods: {located.Count} active");
        report.Append(naming.Count == 0 ? ", none names a company" : "; " + string.Join(", ", naming));
        if (problems.Count > 0)
        {
            report.Append("; not read: ").Append(string.Join(", ", problems));
        }

        return (names, report.Append('.').ToString());
    }

    private static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>();

    /// <summary>
    /// Finds a mod's file; a Workshop item whose <c>versions.sii</c> cannot be read is only that mod's problem.
    /// </summary>
    private static (string? Path, string? Problem) Locate(
        ActiveMod mod,
        string? local,
        string? workshop,
        string? version)
    {
        try
        {
            return ModLocator.Locate(mod, local, workshop, version);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>
    /// What the names were read from: the profile, its mod list, and each mod's file with its size and time. Not
    /// <c>profile.sii</c>'s time: the game writes it with every save. A folder package counts by the folder's own time.
    /// </summary>
    private static string Stamp(
        string profileFolder,
        IEnumerable<(ActiveMod Mod, (string? Path, string? Problem) Found)> located)
    {
        var stamp = new StringBuilder(profileFolder);
        foreach (var (mod, (path, _)) in located)
        {
            stamp.Append('|').Append(mod.Package).Append('>').Append(path);
            if (path is null)
            {
                continue;
            }

            if (File.Exists(path))
            {
                var file = new FileInfo(path);
                stamp.Append(':').Append(file.Length).Append(':').Append(file.LastWriteTimeUtc.Ticks);
            }
            else
            {
                stamp.Append(':').Append(Directory.GetLastWriteTimeUtc(path).Ticks);
            }
        }

        return stamp.ToString();
    }
}
