using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Radar;

/// <summary>
/// Where a game's camera list comes from.
/// </summary>
public enum CameraListSource
{
    /// <summary>No list for the game.</summary>
    None,

    /// <summary>The list that comes with the plugin.</summary>
    BuiltIn,

    /// <summary>A list built on this PC from the installed game.</summary>
    Built,
}

/// <summary>
/// The camera list a game uses, for the plugin page and the Navigation Dash slot.
/// </summary>
/// <param name="Game">The game.</param>
/// <param name="Source">Where the list comes from.</param>
/// <param name="GameVersion">The game version the list was read from; empty for <see cref="CameraListSource.None"/>.</param>
/// <param name="Cameras">How many fining cameras it has.</param>
/// <param name="Traps">How many police speed traps it has.</param>
/// <param name="BuiltAt">When a built list was built (UTC, <c>yyyy-MM-ddTHH:mm:ssZ</c>); <see langword="null"/> otherwise.</param>
/// <param name="Problem">
/// Why a built list in the store is not used (it cannot be read, is for another game, or is empty); <see langword="null"/>
/// when there is none or it is used.
/// </param>
public sealed record CameraListInfo(
    TruckGame Game,
    CameraListSource Source,
    string GameVersion,
    int Cameras,
    int Traps,
    string? BuiltAt,
    string? Problem);

/// <summary>
/// The camera list each game uses (docs/adr/ADR-0012): the one built on this PC from the installed game, from
/// <c>&lt;store&gt;\&lt;game&gt;\camera_db.csv</c> and <c>camera_db.meta.json</c> (written by
/// <c>DevDogs.TruckSimulator.DataBuilder.exe</c>), when it reads; else the list that comes with the plugin.
/// <see cref="For"/> is called on every telemetry update: it returns the same instance until the store changes, and
/// looks at the store's files at most every <c>checkEvery</c>; <see cref="Refresh"/> looks at once (after a build).
/// Safe to use from several threads.
/// </summary>
public sealed class CameraLists
{
    /// <summary>The list's CSV file name, in the store and in an export.</summary>
    public const string CsvFile = "camera_db.csv";

    /// <summary>The list's metadata file name, in the store and in an export.</summary>
    public const string MetaFile = "camera_db.meta.json";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Func<TruckGame, CameraDatabase?> _builtIn;
    private readonly Func<DateTime> _utcNow;
    private readonly TimeSpan _checkEvery;
    private readonly object _gate = new();
    private readonly Dictionary<TruckGame, Entry> _games = [];
    private readonly Dictionary<TruckGame, CameraDatabase?> _builtInLists = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="CameraLists"/> class.
    /// </summary>
    /// <param name="storeRoot">The store's folder, usually <see cref="DefaultStoreRoot"/>.</param>
    /// <param name="builtIn">Loads the list that comes with the plugin, usually <see cref="CameraDatabase.LoadEmbedded"/>.</param>
    /// <param name="utcNow">The clock.</param>
    /// <param name="checkEvery">How often <see cref="For"/> looks at the store.</param>
    public CameraLists(
        string storeRoot,
        Func<TruckGame, CameraDatabase?> builtIn,
        Func<DateTime> utcNow,
        TimeSpan checkEvery)
    {
        StoreRoot = storeRoot ?? throw new ArgumentNullException(nameof(storeRoot));
        _builtIn = builtIn ?? throw new ArgumentNullException(nameof(builtIn));
        _utcNow = utcNow ?? throw new ArgumentNullException(nameof(utcNow));
        _checkEvery = checkEvery;
    }

    /// <summary>
    /// Gets the store the builder writes to by default: <c>%LOCALAPPDATA%\DevDogs\TruckSimulator\radar</c>.
    /// </summary>
    public static string DefaultStoreRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevDogs", "TruckSimulator", "radar");

    /// <summary>Gets the store's folder.</summary>
    public string StoreRoot { get; }

    /// <summary>
    /// The store folder of a game's built list.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The folder; <see langword="null"/> for a game with no id.</returns>
    public string? GameFolder(TruckGame game) => GameId(game) is { } id ? Path.Combine(StoreRoot, id) : null;

    /// <summary>
    /// The list a game uses now.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The built list when it reads, else the built-in one; <see langword="null"/> when the game has neither.</returns>
    public CameraDatabase? For(TruckGame game)
    {
        lock (_gate)
        {
            return Current(game, force: false).List;
        }
    }

    /// <summary>
    /// Describes the list a game uses now, looking at the store first.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The description.</returns>
    public CameraListInfo Describe(TruckGame game)
    {
        lock (_gate)
        {
            var entry = Current(game, force: true);
            var list = entry.List;
            var source = list is null ? CameraListSource.None : list.IsBuilt ? CameraListSource.Built : CameraListSource.BuiltIn;
            return new CameraListInfo(
                game,
                source,
                list?.GameVersion ?? "",
                list?.Cameras.Count(c => c.Kind == SpeedCameraKind.Camera) ?? 0,
                list?.Cameras.Count(c => c.Kind == SpeedCameraKind.Trap) ?? 0,
                list?.BuiltAt,
                entry.Problem);
        }
    }

    /// <summary>
    /// Writes the list a game uses now, looking at the store first, as <c>&lt;folder&gt;\&lt;game&gt;\camera_db.csv</c>
    /// and <c>camera_db.meta.json</c>: the text the list was read from, as UTF-8 without a byte order mark.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="folder">The folder to write the game's folder in.</param>
    /// <returns>The CSV's path, or <see langword="null"/> when the game has no list (or none read from files).</returns>
    /// <exception cref="IOException">A file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder cannot be written.</exception>
    public string? Export(
        TruckGame game,
        string folder)
    {
        if (folder is null)
        {
            throw new ArgumentNullException(nameof(folder));
        }

        CameraListFiles? files;
        lock (_gate)
        {
            files = Current(game, force: true).List?.Files;
        }

        if (files is null || GameId(game) is not { } id)
        {
            return null;
        }

        var target = Path.Combine(folder, id);
        Directory.CreateDirectory(target);
        var csv = Path.Combine(target, CsvFile);
        File.WriteAllText(csv, files.Csv, Utf8NoBom);
        File.WriteAllText(Path.Combine(target, MetaFile), files.Meta, Utf8NoBom);
        return csv;
    }

    /// <summary>
    /// Looks at the store now, for every game, instead of at the next check (call after a build).
    /// </summary>
    public void Refresh()
    {
        lock (_gate)
        {
            foreach (var game in _games.Keys.ToList())
            {
                Current(game, force: true);
            }
        }
    }

    /// <summary>
    /// The store folder name of a game.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns><c>ets2</c>, <c>ats</c>, or <see langword="null"/>.</returns>
    private static string? GameId(TruckGame game) => game switch
    {
        TruckGame.Ets2 => "ets2",
        TruckGame.Ats => "ats",
        _ => null,
    };

    /// <summary>
    /// What identifies the built list's files: their write times and the CSV's length (default when missing).
    /// </summary>
    /// <param name="folder">The game's store folder.</param>
    /// <returns>The stamp.</returns>
    private static (DateTime Meta, DateTime Csv, long Length) Stamp(string folder)
    {
        try
        {
            var meta = new FileInfo(Path.Combine(folder, MetaFile));
            var csv = new FileInfo(Path.Combine(folder, CsvFile));
            return meta.Exists && csv.Exists ? (meta.LastWriteTimeUtc, csv.LastWriteTimeUtc, csv.Length) : default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return default;
        }
    }

    /// <summary>
    /// Reads a file without keeping the builder from moving or replacing it.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Its text.</returns>
    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// The game's entry, looking at the store when it is due (or <paramref name="force"/>) and loading the built list
    /// when its files changed. Call under the lock.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="force">Look at the store now.</param>
    /// <returns>The entry.</returns>
    private Entry Current(
        TruckGame game,
        bool force)
    {
        var now = _utcNow();
        if (_games.TryGetValue(game, out var entry) && !force && now - entry.CheckedAt < _checkEvery)
        {
            return entry;
        }

        var folder = GameFolder(game);
        var stamp = folder is null ? default : Stamp(folder);
        if (entry is not null && stamp == entry.Stamp)
        {
            entry.CheckedAt = now;
            return entry;
        }

        CameraDatabase? built = null;
        string? problem = null;
        if (folder is not null && stamp != default)
        {
            (built, problem) = LoadBuilt(game, folder, ref stamp);
        }

        entry = new Entry(built ?? BuiltIn(game), problem, stamp, now);
        _games[game] = entry;
        return entry;
    }

    /// <summary>
    /// Reads a game's built list. When its files change while being read (a build just finished), reads once more.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="folder">The game's store folder.</param>
    /// <param name="stamp">The files' stamp; updated when they changed during the read.</param>
    /// <returns>The list, or why it is not used.</returns>
    private (CameraDatabase? List, string? Problem) LoadBuilt(
        TruckGame game,
        string folder,
        ref (DateTime Meta, DateTime Csv, long Length) stamp)
    {
        for (var attempt = 0; ; attempt++)
        {
            CameraDatabase? list = null;
            string? problem;
            try
            {
                var meta = ReadShared(Path.Combine(folder, MetaFile));
                var csv = ReadShared(Path.Combine(folder, CsvFile));
                list = CameraDatabase.Parse(game, new CameraListFiles(meta, csv));
                problem = list.Cameras.Count == 0 ? "The camera list built from your game has no cameras." : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Newtonsoft.Json.JsonException)
            {
                problem = $"The camera list built from your game cannot be read: {ex.Message}";
            }

            var after = Stamp(folder);
            if (after != stamp && attempt == 0)
            {
                stamp = after;
                continue;
            }

            return problem is null ? (list, null) : (null, problem);
        }
    }

    /// <summary>
    /// The built-in list of a game, loaded once.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The list, or <see langword="null"/>.</returns>
    private CameraDatabase? BuiltIn(TruckGame game)
    {
        if (!_builtInLists.TryGetValue(game, out var list))
        {
            list = _builtIn(game);
            _builtInLists[game] = list;
        }

        return list;
    }

    /// <summary>
    /// A game's list and what it was loaded from.
    /// </summary>
    private sealed class Entry
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="Entry"/> class.
        /// </summary>
        /// <param name="list">The list in use.</param>
        /// <param name="problem">Why the built list is not used, or <see langword="null"/>.</param>
        /// <param name="stamp">The built list's file stamp when it was looked at.</param>
        /// <param name="checkedAt">When the store was last looked at.</param>
        public Entry(
            CameraDatabase? list,
            string? problem,
            (DateTime Meta, DateTime Csv, long Length) stamp,
            DateTime checkedAt)
        {
            List = list;
            Problem = problem;
            Stamp = stamp;
            CheckedAt = checkedAt;
        }

        /// <summary>Gets the list in use.</summary>
        public CameraDatabase? List { get; }

        /// <summary>Gets why the built list is not used.</summary>
        public string? Problem { get; }

        /// <summary>Gets the built list's file stamp.</summary>
        public (DateTime Meta, DateTime Csv, long Length) Stamp { get; }

        /// <summary>Gets or sets when the store was last looked at.</summary>
        public DateTime CheckedAt { get; set; }
    }
}
