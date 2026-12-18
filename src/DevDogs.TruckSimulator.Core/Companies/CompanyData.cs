using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DevDogs.TruckSimulator.Core.GameFiles;
using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Companies;

/// <summary>
/// Where a game's company data stands.
/// </summary>
public enum CompanyDataState
{
    /// <summary>Not read yet this session (no game profile seen).</summary>
    None,

    /// <summary>A mod's set is being built; the data shown is the last one.</summary>
    Building,

    /// <summary>The data follows the loaded profile's active mods.</summary>
    Ready,
}

/// <summary>
/// Where a stored set stands for the loaded profile.
/// </summary>
public enum CompanySetStatus
{
    /// <summary>The mod is active in the loaded profile.</summary>
    InUse,

    /// <summary>The mod is installed but not active in the loaded profile.</summary>
    NotInUse,

    /// <summary>The mod's file or folder is gone (an older local version, an unsubscribed Workshop item).</summary>
    ModNotFound,

    /// <summary>No profile of this game was seen yet this session, so whether it is in use is not known.</summary>
    Unknown,
}

/// <summary>
/// A company as the active mods change it.
/// </summary>
/// <param name="Token">The company's token.</param>
/// <param name="Name">The name the highest mod that names it gives, or <see langword="null"/> when the mods only bring
/// its logo.</param>
/// <param name="Added">Whether the game itself has no such company.</param>
/// <param name="Logo">Whether a mod brings its logo.</param>
public sealed record MergedCompany(
    string Token,
    string? Name,
    bool Added,
    bool Logo);

/// <summary>
/// A stored set as the Company data card lists it.
/// </summary>
/// <param name="Package">The mod's package.</param>
/// <param name="DisplayName">The mod's name.</param>
/// <param name="Version">The mod's version, or <see langword="null"/>.</param>
/// <param name="Workshop">Whether it is a Workshop item.</param>
/// <param name="Renamed">How many companies it renames.</param>
/// <param name="Added">How many companies it adds.</param>
/// <param name="Logos">How many logos it brings.</param>
/// <param name="BuiltAt">When it was built (UTC), or <see langword="null"/>.</param>
/// <param name="Status">Whether it is in use.</param>
/// <param name="Bytes">Its files' size.</param>
public sealed record CompanySetEntry(
    string Package,
    string DisplayName,
    string? Version,
    bool Workshop,
    int Renamed,
    int Added,
    int Logos,
    DateTime? BuiltAt,
    CompanySetStatus Status,
    long Bytes);

/// <summary>
/// An installed mod that can change companies, as a picker offers it (Navigation Dash's Simulator tab).
/// </summary>
/// <param name="Mod">What to give <see cref="CompanyData.RefreshMods"/>: the mod's file, or its Workshop item's folder.</param>
/// <param name="Package">The package, as <c>profile.sii</c> names it.</param>
/// <param name="Name">The name to show: the manifest's, else the game log's for a Workshop item, else the package's.</param>
/// <param name="Version">The version, or <see langword="null"/>.</param>
/// <param name="Workshop">Whether it is a Workshop item.</param>
public sealed record InstalledMod(
    string Mod,
    string Package,
    string Name,
    string? Version,
    bool Workshop);

/// <summary>
/// A game's company data: the active mods' sets merged in load order.
/// </summary>
public sealed class CompanyView
{
    private static readonly IReadOnlyDictionary<string, byte[]> NoLogos = new Dictionary<string, byte[]>();

    internal CompanyView(
        CompanyDataState state,
        string stamp,
        IReadOnlyList<string> mods,
        IReadOnlyList<string> packages,
        string? problem,
        IReadOnlyList<MergedCompany> companies,
        IReadOnlyDictionary<string, byte[]> logos,
        string? building = null)
    {
        State = state;
        Stamp = stamp;
        Mods = mods;
        Packages = packages;
        Problem = problem;
        Companies = companies;
        Logos = logos;
        Building = building;
        Names = companies.Where(c => c.Name is not null).ToDictionary(c => c.Token, c => c.Name!, StringComparer.Ordinal);
    }

    /// <summary>Gets the data of a game not read yet.</summary>
    public static CompanyView Empty { get; } = new(CompanyDataState.None, GameStamp, [], [], null, [], NoLogos);

    /// <summary>Gets where the data stands.</summary>
    public CompanyDataState State { get; }

    /// <summary>Gets a stamp that changes whenever the merged data changes (16 hex digits); <c>game</c> when the mods change
    /// nothing.</summary>
    public string Stamp { get; }

    /// <summary>Gets the mods that change companies, in load order (lowest priority first), by their names.</summary>
    public IReadOnlyList<string> Mods { get; }

    /// <summary>Gets the packages of the sets in use (every active mod with company files), in load order.</summary>
    public IReadOnlyList<string> Packages { get; }

    /// <summary>Gets what went wrong (a mod not found or not readable), or <see langword="null"/>.</summary>
    public string? Problem { get; }

    /// <summary>Gets the companies the mods change.</summary>
    public IReadOnlyList<MergedCompany> Companies { get; }

    /// <summary>Gets the names the mods give, by token.</summary>
    public IReadOnlyDictionary<string, string> Names { get; }

    /// <summary>Gets the mod whose set is being built, or <see langword="null"/>.</summary>
    public string? Building { get; }

    /// <summary>Gets the logos the mods bring (PNG by token).</summary>
    internal IReadOnlyDictionary<string, byte[]> Logos { get; }

    private static string GameStamp => "game";

    /// <summary>
    /// The same data while a mod's set is built.
    /// </summary>
    /// <param name="mod">The mod being built.</param>
    /// <returns>The view.</returns>
    internal CompanyView AsBuilding(string mod) => new(CompanyDataState.Building, Stamp, Mods, Packages, Problem, Companies, Logos, mod);

    /// <summary>
    /// Merges the active mods' sets in load order: for each company the name of the highest mod that names it and the
    /// logo of the highest mod that brings one.
    /// </summary>
    /// <param name="sets">The sets, lowest priority first, with each set's logos (read when asked).</param>
    /// <param name="problem">What went wrong, or <see langword="null"/>.</param>
    /// <returns>The view.</returns>
    internal static CompanyView Merge(
        IReadOnlyList<(string Label, CompanySet Set, Func<IReadOnlyDictionary<string, byte[]>> Logos)> sets,
        string? problem)
    {
        var companies = new SortedDictionary<string, MergedCompany>(StringComparer.Ordinal);
        var logos = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var stamp = new StringBuilder();
        var mods = new List<string>();
        foreach (var (label, set, readLogos) in sets)
        {
            if (set.Companies.Count == 0)
            {
                continue;
            }

            mods.Add(label);
            stamp.Append(set.Mod.Package).Append('@').Append(set.Mod.FileStamp).Append('@').Append(set.GameVersion)
                .Append('@').Append(set.BuiltAt).Append('|');
            IReadOnlyDictionary<string, byte[]>? setLogos = null;
            foreach (var company in set.Companies)
            {
                companies.TryGetValue(company.Token, out var merged);
                var name = company.Name ?? merged?.Name;
                var hasLogo = merged?.Logo ?? false;
                if (company.Logo)
                {
                    setLogos ??= readLogos();
                    if (setLogos.TryGetValue(company.Token, out var png))
                    {
                        logos[company.Token] = png;
                        hasLogo = true;
                    }
                }

                companies[company.Token] = new MergedCompany(company.Token, name, company.Added || (merged?.Added ?? false), hasLogo);
            }
        }

        // The stamp follows the content: the sets (a rebuild in the same second changes their file stamps or game
        // version) and what they give.
        foreach (var company in companies.Values)
        {
            stamp.Append(company.Token).Append('=').Append(company.Name).Append(company.Added ? "+" : "").Append(company.Logo ? "*" : "").Append('|');
        }

        return new CompanyView(
            CompanyDataState.Ready,
            companies.Count == 0 ? GameStamp : Hash(stamp.ToString()),
            mods,
            sets.Select(s => s.Set.Mod.Package).ToList(),
            problem,
            companies.Values.ToList(),
            logos);
    }

    private static string Hash(string text)
    {
        using var sha = SHA1.Create();
        var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
        return string.Concat(hash.Take(8).Select(b => b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));
    }
}

/// <summary>
/// Company data from the loaded profile's active mods (docs/adr/ADR-0015): each active mod that has company files gets a
/// set built over the game alone and stored (<see cref="CompanyStore"/>); the sets of the active mods are merged in
/// load order, <c>active_mods[0]</c> (the bottom of Mod Manager) first, so the top mod wins. A set is built
/// automatically when it is missing or its mod's file, its Workshop package or the game's minor version changed; a
/// deleted set the profile still uses is built again on the next check. Shared by every plugin instance; thread-safe.
/// </summary>
public sealed class CompanyData
{
    private readonly CompanyStore _store;
    private readonly string _builtWith;
    private readonly Action<string> _log;
    private readonly string _documents;
    private readonly object _gate = new();
    private readonly Dictionary<TruckGame, CompanyView> _views = [];
    private readonly Func<DateTime> _clock;
    private readonly Dictionary<TruckGame, (string Inputs, DateTime? RetryAt, int Generation)> _checked = [];
    private readonly Dictionary<string, (string Stamp, DateTime RetryAt, string Problem)> _failed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<TruckGame, int> _generation = [];
    private readonly Dictionary<string, (string Stamp, bool Changes)> _content = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Stamp, string? Name, string? Version)> _manifests = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<TruckGame, string> _failures = [];
    private readonly HashSet<TruckGame> _refreshing = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="CompanyData"/> class.
    /// </summary>
    /// <param name="store">Where the sets are stored.</param>
    /// <param name="builtWith">What builds the sets (<c>DevDogs.TruckSimulator 1.16.0</c>).</param>
    /// <param name="log">Writes a line to SimHub's log: what changed, what was built, what failed.</param>
    /// <param name="documents">The user's Documents folder; the system's when <see langword="null"/>.</param>
    /// <param name="clock">The time (UTC), for trying a failed mod again; the system's when <see langword="null"/>.</param>
    public CompanyData(
        CompanyStore store,
        string builtWith,
        Action<string> log,
        string? documents = null,
        Func<DateTime>? clock = null)
    {
        _clock = clock ?? (() => DateTime.UtcNow);
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _builtWith = builtWith ?? "";
        _log = log ?? (_ => { });
        _documents = documents ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    }

    /// <summary>Gets how long a mod that could not be read or built waits before it is tried again, unless its file
    /// changes first.</summary>
    public static TimeSpan RetryAfter { get; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Raised when a game's data or its stored sets change (on the thread that changed them).
    /// </summary>
    public event EventHandler<TruckGame>? Changed;

    /// <summary>Gets the store.</summary>
    public CompanyStore Store => _store;

    /// <summary>
    /// A game's data as last merged.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The view; <see cref="CompanyView.Empty"/> before the first read.</returns>
    public CompanyView View(TruckGame game)
    {
        lock (_gate)
        {
            return _views.TryGetValue(game, out var view) ? view : CompanyView.Empty;
        }
    }

    /// <summary>
    /// A company's logo when the active mods bring one.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="token">The company's token.</param>
    /// <returns>The PNG, or <see langword="null"/>.</returns>
    public byte[]? Logo(
        TruckGame game,
        string token) => token is not null && View(game).Logos.TryGetValue(token, out var png) ? png : null;

    /// <summary>
    /// Follows the loaded profile: reads its active mods, builds the sets that are missing or out of date, and merges
    /// them. Does nothing when nothing changed since the last check (the profile's mods, their files, the game's
    /// version), except trying again, after <see cref="RetryAfter"/>, a mod that could not be read or built. Never
    /// throws.
    /// </summary>
    /// <param name="game">The game the profile belongs to.</param>
    /// <param name="profileFolder">The loaded profile's folder, or <see langword="null"/> when none is known.</param>
    /// <param name="gameFolder">Finds the game's folder (to build sets and find Workshop items); asked when needed.</param>
    /// <param name="gameVersion">Finds the game's version (Workshop packages, out-of-date sets); asked when needed.</param>
    /// <returns><see langword="true"/> when the data follows the profile (merged now, or nothing changed);
    /// <see langword="false"/> when it could not be read (no profile known, <c>profile.sii</c> being written, another
    /// check running): call again later.</returns>
    public bool Refresh(
        TruckGame game,
        string? profileFolder,
        Func<string?> gameFolder,
        Func<string?> gameVersion)
    {
        if (profileFolder is null)
        {
            return false;
        }

        return Run(game, "profile:" + profileFolder, gameFolder, gameVersion, (folder, version) =>
        {
            var mods = ActiveMods.Read(profileFolder);
            var local = ModLocator.LocalFolder(game, _documents);
            var workshop = mods.Any(m => m.WorkshopId is not null) ? ModLocator.WorkshopFolder(game, folder()) : null;
            return mods
                .Select(mod =>
                {
                    var (path, problem) = Locate(mod, local, workshop, mod.WorkshopId is not null ? version() : null);
                    return (mod, path, problem);
                })
                .ToList();
        });
    }

    /// <summary>
    /// Builds and merges the company data of mods given one by one instead of a profile's active mods, for tools such
    /// as Navigation Dash's simulator: a mod never used in the game is built from its file like any other. The same
    /// rules as <see cref="Refresh(TruckGame, string?, Func{string?}, Func{string?})"/>, and the same data afterwards
    /// (<see cref="View"/>, <see cref="Logo"/>, <see cref="CompanySlot"/>). Never throws.
    /// </summary>
    /// <param name="game">The game the mods are for.</param>
    /// <param name="mods">The mods in load order, lowest priority first (the bottom of Mod Manager first), each a
    /// <c>.scs</c> / <c>.zip</c> file, a mod folder, a Workshop item's folder, a Workshop item's id, or a package name
    /// as <c>profile.sii</c> writes it (found in the game's <c>mod</c> folder or the Workshop, as the game finds
    /// it).</param>
    /// <param name="gameFolder">Finds the game's folder (to build sets and find Workshop items); asked when needed.</param>
    /// <param name="gameVersion">Finds the game's version (Workshop packages, out-of-date sets); asked when needed.</param>
    /// <returns><see langword="true"/> when the data follows the mods; <see langword="false"/> when another check runs
    /// or the game is not ETS2 or ATS.</returns>
    public bool RefreshMods(
        TruckGame game,
        IReadOnlyList<string> mods,
        Func<string?> gameFolder,
        Func<string?> gameVersion)
    {
        if (mods is null)
        {
            throw new ArgumentNullException(nameof(mods));
        }

        return Run(game, "mods", gameFolder, gameVersion, (folder, version) =>
            mods.Select(mod => ModFiles.Resolve(game, mod, _documents, folder, version)).ToList());
    }

    /// <summary>
    /// The installed mods that can change companies (company definitions or logos), for a picker: the game's
    /// <c>mod</c> folder and its Workshop items, by name. Opens each mod not seen before (about 10 ms each; kept by its
    /// file stamp), so call it off a UI thread. Never throws; a mod that cannot be read is left out.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="gameFolder">Finds the game's folder (its Steam library holds the Workshop items).</param>
    /// <param name="gameVersion">Finds the game's version (a Workshop item's package for it).</param>
    /// <returns>The mods.</returns>
    public IReadOnlyList<InstalledMod> InstalledMods(
        TruckGame game,
        Func<string?> gameFolder,
        Func<string?> gameVersion)
    {
        if (CompanyStore.GameId(game) is null)
        {
            return [];
        }

        try
        {
            string? folder = null;
            var asked = false;
            string? Folder()
            {
                if (!asked)
                {
                    asked = true;
                    folder = gameFolder?.Invoke();
                }

                return folder;
            }

            var logged = DevDogs.TruckSimulator.Core.GameConfig.GameFolders.For(game, _documents, null) is { } folders
                ? ModFiles.WorkshopNames(folders.GameLog)
                : [];
            var found = new List<InstalledMod>();
            foreach (var mod in ModFiles.Installed(game, _documents, ModLocator.WorkshopFolder(game, Folder())))
            {
                var (active, path, _) = ModFiles.Resolve(game, mod, _documents, Folder, gameVersion ?? (() => null));
                if (path is null || !CompanyStore.IsStorable(active.Package))
                {
                    continue;
                }

                var stamp = CompanyFiles.Stamp(path);
                try
                {
                    if (!ChangesCompanies(path, stamp))
                    {
                        continue;
                    }
                }
                catch (Exception)
                {
                    continue; // damaged or protected: nothing to offer
                }

                var (name, version) = Manifest(path, stamp);
                if (active.WorkshopId is { } id && logged.TryGetValue(id, out var log))
                {
                    name ??= log.Name.Length > 0 ? log.Name : null;
                    version ??= log.Version.Length > 0 ? log.Version : null;
                }

                found.Add(new InstalledMod(mod, active.Package, name ?? active.Label, version, active.WorkshopId is not null));
            }

            return found
                .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Version, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex)
        {
            Fail(game, $"Company data ({CompanyStore.GameId(game)}): installed mods not listed ({ex.GetType().Name}: {ex.Message}).");
            return [];
        }
    }

    private (string? Name, string? Version) Manifest(
        string path,
        string stamp)
    {
        lock (_gate)
        {
            if (_manifests.TryGetValue(path, out var known) && known.Stamp == stamp)
            {
                return (known.Name, known.Version);
            }
        }

        string? name = null, version = null;
        try
        {
            using var archive = GameArchive.Open(path);
            (name, version, _) = ModManifest.Read(archive);
        }
        catch (Exception)
        {
            // no manifest name
        }

        lock (_gate)
        {
            _manifests[path] = (stamp, name, version);
        }

        return (name, version);
    }

    private bool Run(
        TruckGame game,
        string source,
        Func<string?> gameFolder,
        Func<string?> gameVersion,
        Func<Func<string?>, Func<string?>, IReadOnlyList<(ActiveMod Mod, string? Path, string? Problem)>> locate)
    {
        if (CompanyStore.GameId(game) is not { } gameId)
        {
            return false;
        }

        lock (_gate)
        {
            if (!_refreshing.Add(game))
            {
                return false;
            }
        }

        try
        {
            return Check(game, gameId, source, locate, gameFolder ?? (() => null), gameVersion ?? (() => null));
        }
        catch (Exception ex)
        {
            Fail(game, $"Company data ({gameId}): not read ({ex.GetType().Name}: {ex.Message}).");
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
    /// The stored sets of a game, with whether the loaded profile uses them.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The sets, by name.</returns>
    public IReadOnlyList<CompanySetEntry> List(TruckGame game)
    {
        var view = View(game);
        var inUse = new HashSet<string>(view.Packages, StringComparer.OrdinalIgnoreCase);
        return _store.List(game)
            .Select(stored =>
            {
                var (set, bytes) = stored;
                var status = inUse.Contains(set.Mod.Package) ? CompanySetStatus.InUse
                    : !File.Exists(set.Mod.Path) && !Directory.Exists(set.Mod.Path) ? CompanySetStatus.ModNotFound
                    : view.State != CompanyDataState.Ready ? CompanySetStatus.Unknown // a set built now may be in use
                    : CompanySetStatus.NotInUse;
                return new CompanySetEntry(
                    set.Mod.Package,
                    set.Mod.DisplayName is { Length: > 0 } name ? name : set.Mod.Package,
                    set.Mod.Version,
                    set.Mod.WorkshopId is not null,
                    set.Companies.Count(c => c.Renamed && !c.Added),
                    set.Companies.Count(c => c.Added),
                    set.Companies.Count(c => c.Logo),
                    DateTime.TryParse(set.BuiltAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var built) ? built : null,
                    status,
                    bytes);
            })
            .OrderBy(e => e.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Version, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Deletes a stored set. One the loaded profile uses is built again on the next check.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="package">The mod's package.</param>
    /// <returns><see langword="true"/> when one was deleted.</returns>
    /// <exception cref="IOException">It cannot be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">It cannot be deleted.</exception>
    public bool Delete(
        TruckGame game,
        string package)
    {
        var deleted = _store.Delete(game, package);
        if (deleted)
        {
            Forget(game);
            _log($"Company data ({CompanyStore.GameId(game)}): deleted {package}.");
            Changed?.Invoke(this, game);
        }

        return deleted;
    }

    /// <summary>
    /// Deletes every stored set the loaded profile does not use (not in use, or its mod is gone). Sets whose use is not
    /// known yet (no profile of the game seen this session) are kept, except those whose mod is gone.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>How many were deleted.</returns>
    /// <exception cref="IOException">One cannot be deleted (the others before it are).</exception>
    /// <exception cref="UnauthorizedAccessException">One cannot be deleted.</exception>
    public int DeleteUnused(TruckGame game)
    {
        var unused = List(game).Where(e => e.Status is CompanySetStatus.NotInUse or CompanySetStatus.ModNotFound).ToList();
        var deleted = 0;
        try
        {
            foreach (var entry in unused)
            {
                if (_store.Delete(game, entry.Package))
                {
                    deleted++;
                }
            }
        }
        finally
        {
            if (deleted > 0)
            {
                Forget(game);
                _log($"Company data ({CompanyStore.GameId(game)}): deleted {deleted} unused.");
                Changed?.Invoke(this, game);
            }
        }

        return deleted;
    }

    private static string Minor(string version)
    {
        var parts = version.Split('.');
        return parts.Length >= 2 ? parts[0] + "." + parts[1] : version;
    }

    private static bool Fresh(
        CompanySet set,
        string path,
        string stamp,
        string? gameVersion) =>
        set.Format == CompanySet.CurrentFormat
        && set.Mod.FileStamp == stamp
        && string.Equals(Full(set.Mod.Path), Full(path), StringComparison.OrdinalIgnoreCase)
        && (gameVersion is null || set.GameVersion is null || Minor(set.GameVersion) == Minor(gameVersion));

    private static string Full(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private bool Check(
        TruckGame game,
        string gameId,
        string source,
        Func<Func<string?>, Func<string?>, IReadOnlyList<(ActiveMod Mod, string? Path, string? Problem)>> locate,
        Func<string?> gameFolder,
        Func<string?> gameVersion)
    {
        int generation;
        lock (_gate)
        {
            generation = _generation.TryGetValue(game, out var g) ? g : 0;
        }

        string? folder = null, version = null;
        var folderAsked = false;
        var versionAsked = false;
        string? Folder()
        {
            if (!folderAsked)
            {
                folderAsked = true;
                folder = gameFolder();
            }

            return folder;
        }

        string? Version()
        {
            if (!versionAsked)
            {
                versionAsked = true;
                version = gameVersion();
            }

            return version;
        }

        var located = locate(Folder, Version)
            .Select(m => (m.Mod, m.Path, m.Problem, Stamp: m.Path is null ? "" : CompanyFiles.Stamp(m.Path)))
            .ToList();
        var inputs = source + "\n" + Version() + "\n" + string.Join("\n", located.Select(m => $"{m.Mod.Package}>{m.Path}:{m.Stamp}"));
        var now = _clock();
        lock (_gate)
        {
            if (_checked.TryGetValue(game, out var last) && last.Inputs == inputs && last.Generation == generation
                && (last.RetryAt is null || now < last.RetryAt))
            {
                return true;
            }
        }

        var before = View(game);
        var building = false;
        try
        {
            return CheckMods(game, gameId, located.Count, located, inputs, generation, now, Folder, Version, ref building);
        }
        catch
        {
            // Never leave the data marked as building.
            if (building)
            {
                Publish(game, before, raise: true);
            }

            throw;
        }
    }

    private bool CheckMods(
        TruckGame game,
        string gameId,
        int modCount,
        List<(ActiveMod Mod, string? Path, string? Problem, string Stamp)> located,
        string inputs,
        int generation,
        DateTime now,
        Func<string?> gameFolder,
        Func<string?> gameVersion,
        ref bool building)
    {
        var problems = new List<string>();
        DateTime? retryAt = null;
        void Failed(
            string path,
            string stamp,
            string problem)
        {
            problems.Add(problem);
            var at = now + RetryAfter;
            retryAt = retryAt is { } earlier && earlier < at ? earlier : at;
            lock (_gate)
            {
                _failed[path] = (stamp, at, problem);
            }
        }

        var used = new List<(string Label, CompanySet Set, Func<IReadOnlyDictionary<string, byte[]>> Logos)>();
        var built = new List<string>();
        GameCompanies? gameFiles = null;
        try
        {
            foreach (var (mod, path, problem, stamp) in located)
            {
                if (path is null)
                {
                    problems.Add($"{mod.Label} ({problem})");
                    continue;
                }

                if (!CompanyStore.IsStorable(mod.Package))
                {
                    continue;
                }

                var package = mod.Package;
                (string Stamp, DateTime RetryAt, string Problem) failed;
                lock (_gate)
                {
                    _failed.TryGetValue(path, out failed);
                }

                if (failed.Problem is not null && failed.Stamp == stamp && now < failed.RetryAt)
                {
                    // Failed lately and unchanged: not opened again until it is due.
                    problems.Add(failed.Problem);
                    retryAt = retryAt is { } earlier && earlier < failed.RetryAt ? earlier : failed.RetryAt;
                    if (_store.Read(game, package) is { } kept)
                    {
                        used.Add((Label(kept, mod), kept, () => _store.ReadLogos(game, package)));
                    }

                    continue;
                }

                bool changes;
                try
                {
                    changes = ChangesCompanies(path, stamp);
                }
                catch (Exception ex)
                {
                    // Any failure of a damaged or protected archive is that mod's only.
                    Failed(path, stamp, $"{mod.Label} (not readable: {ex.Message})");
                    continue;
                }

                if (!changes)
                {
                    continue;
                }

                var stored = _store.Read(game, package);
                if (stored is not null && Fresh(stored, path, stamp, gameVersion()))
                {
                    used.Add((Label(stored, mod), stored, () => _store.ReadLogos(game, package)));
                    continue;
                }

                if (gameFolder() is not { } gameFolderPath)
                {
                    problems.Add($"{mod.Label} (not built: the game's folder is not known; choose it on the Speed-camera lists card)");
                    retryAt = now + RetryAfter;
                    if (stored is not null)
                    {
                        used.Add((Label(stored, mod), stored, () => _store.ReadLogos(game, package)));
                    }

                    continue;
                }

                building = true;
                Publish(game, View(game).AsBuilding(mod.Label), raise: true);
                try
                {
                    var clock = Stopwatch.StartNew();
                    gameFiles ??= GameCompanies.Open(gameFolderPath);
                    using var archive = GameArchive.Open(path);
                    var manifest = ModManifest.Read(archive);
                    var description = new CompanySetMod
                    {
                        Package = package,
                        DisplayName = manifest.DisplayName ?? mod.Label,
                        Version = manifest.Version,
                        Author = manifest.Author,
                        WorkshopId = mod.WorkshopId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        Path = path,
                        FileStamp = stamp,
                    };
                    var warnings = new List<string>();
                    var (set, logos) = CompanySetBuilder.Build(gameFiles, archive, description, gameId, gameVersion(), _builtWith, warnings);
                    _store.Write(game, set, logos);
                    used.Add((Label(set, mod), set, () => logos));
                    built.Add($"{Label(set, mod)} in {clock.Elapsed.TotalSeconds:0.0} s ({set.Companies.Count(c => c.Renamed && !c.Added)} renamed, {set.Companies.Count(c => c.Added)} added, {logos.Count} logos"
                        + (warnings.Count > 0 ? $"; {warnings.Count} logos not read: {string.Join("; ", warnings.Take(3))}" : "") + ")");
                    lock (_gate)
                    {
                        _failed.Remove(path);
                    }
                }
                catch (Exception ex)
                {
                    Failed(path, stamp, $"{mod.Label} (not built: {ex.Message})");
                    if (stored is not null)
                    {
                        used.Add((Label(stored, mod), stored, () => _store.ReadLogos(game, package)));
                    }
                }
            }
        }
        finally
        {
            gameFiles?.Dispose();
        }

        var view = CompanyView.Merge(used, problems.Count == 0 ? null : "Not used: " + string.Join(", ", problems) + ".");
        bool changed;
        lock (_gate)
        {
            changed = !_views.TryGetValue(game, out var old) || old.Stamp != view.Stamp || old.Problem != view.Problem
                || old.State != CompanyDataState.Ready || !old.Packages.SequenceEqual(view.Packages);
            if (!_generation.TryGetValue(game, out var current) || current == generation)
            {
                _checked[game] = (inputs, retryAt, generation);
            }

            _failures.Remove(game);
        }

        building = false;
        Publish(game, view, raise: changed);
        if (changed || built.Count > 0)
        {
            var line = new StringBuilder($"Company data ({gameId}): {modCount} active mods; ");
            line.Append(view.Mods.Count == 0
                ? "none changes companies"
                : string.Join(", ", used.Where(u => u.Set.Companies.Count > 0).Select(u => $"{u.Label} {u.Set.Companies.Count}")));
            if (built.Count > 0)
            {
                line.Append("; built ").Append(string.Join(", ", built));
            }

            if (view.Problem is not null)
            {
                line.Append("; ").Append(view.Problem.TrimEnd('.'));
            }

            _log(line.Append('.').ToString());
        }

        return true;
    }

    private static string Label(
        CompanySet set,
        ActiveMod mod) =>
        (set.Mod.DisplayName is { Length: > 0 } name ? name : mod.Label) + (set.Mod.Version is { Length: > 0 } v ? " " + v : "");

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

    private bool ChangesCompanies(
        string path,
        string stamp)
    {
        lock (_gate)
        {
            if (_content.TryGetValue(path, out var known) && known.Stamp == stamp)
            {
                return known.Changes;
            }
        }

        bool changes;
        using (var archive = GameArchive.Open(path))
        {
            changes = CompanySetBuilder.ChangesCompanies(archive);
        }

        lock (_gate)
        {
            _content[path] = (stamp, changes);
        }

        return changes;
    }

    private void Publish(
        TruckGame game,
        CompanyView view,
        bool raise)
    {
        lock (_gate)
        {
            _views[game] = view;
        }

        if (raise)
        {
            Changed?.Invoke(this, game);
        }
    }

    private void Forget(TruckGame game)
    {
        lock (_gate)
        {
            _generation[game] = (_generation.TryGetValue(game, out var g) ? g : 0) + 1;
        }
    }

    private void Fail(
        TruckGame game,
        string line)
    {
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
    }
}

/// <summary>
/// The company names the loaded profile's mods give, for special transport (docs/adr/ADR-0014): one plugin instance's
/// view of the shared <see cref="CompanyData"/>, with that instance's profile and game folders.
/// </summary>
public sealed class ProfileCompanyNames : IModCompanyNames
{
    private readonly CompanyData _data;
    private readonly Func<string?> _profileFolder;
    private readonly Func<TruckGame, string?> _gameFolder;
    private readonly Func<TruckGame, string?> _gameVersion;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProfileCompanyNames"/> class.
    /// </summary>
    /// <param name="data">The shared company data.</param>
    /// <param name="profileFolder">The loaded profile's folder, or <see langword="null"/> when none is known.</param>
    /// <param name="gameFolder">The game's folder, or <see langword="null"/>.</param>
    /// <param name="gameVersion">The game's version, or <see langword="null"/>.</param>
    public ProfileCompanyNames(
        CompanyData data,
        Func<string?> profileFolder,
        Func<TruckGame, string?> gameFolder,
        Func<TruckGame, string?> gameVersion)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _profileFolder = profileFolder ?? throw new ArgumentNullException(nameof(profileFolder));
        _gameFolder = gameFolder ?? throw new ArgumentNullException(nameof(gameFolder));
        _gameVersion = gameVersion ?? throw new ArgumentNullException(nameof(gameVersion));
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string> Names(TruckGame game) => _data.View(game).Names;

    /// <inheritdoc />
    public bool Refresh(TruckGame game) =>
        _data.Refresh(game, _profileFolder(), () => _gameFolder(game), () => _gameVersion(game));
}
