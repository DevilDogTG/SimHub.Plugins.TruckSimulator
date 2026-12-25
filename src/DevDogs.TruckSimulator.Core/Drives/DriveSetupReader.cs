using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.GameFiles;
using DevDogs.TruckSimulator.Core.Jobs;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Reads what a drive runs with from <c>game.log.txt</c>, the profile's <c>profile.sii</c> and newest save, and the
/// <c>config.cfg</c> and <c>config_local.cfg</c> files, again and again while it drives: a file is only read when it changed.
/// Reads the disk, so never on SimHub's thread; used by one thread at a time.
/// </summary>
/// <param name="log">Receives a line for SimHub's log.</param>
public sealed class DriveSetupReader(Action<string>? log = null)
{
    private static readonly Regex ModCount = new(
        @"^\s*active_mods\s*:\s*(?<count>\d+)",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    private readonly Dictionary<string, WatchedFile> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly DriveSaveReader _save = new(log ?? (_ => { }));
    private string? _logRead;
    private IReadOnlyList<DriveInfoMod> _logged = [];
    private string? _gameVersion;

    /// <summary>
    /// Reads what the game runs with now. Never throws for a file that is missing or cannot be read: what was read of it
    /// before still holds, and without that it is not known.
    /// </summary>
    /// <param name="folders">Where the game keeps its files; <see langword="null"/> when not known.</param>
    /// <param name="profileFolder">The loaded profile's folder; <see langword="null"/> when not known.</param>
    /// <param name="logToo">
    /// Whether the game was paused or loading: the log is read again, which lists the mods each time a profile loads, and a
    /// new save is looked for at once.
    /// </param>
    /// <returns>What it runs with. A file that changed since the last call counts from the next call on, once it stays the same.</returns>
    public DriveSetup Read(
        GameFolders? folders,
        string? profileFolder,
        bool logToo)
    {
        if (folders is not null && (logToo || _logRead != folders.GameLog))
        {
            ReadLog(folders.GameLog);
        }

        var active = profileFolder is null ? null : Look(Path.Combine(profileFolder, "profile.sii"), ReadMods);
        var configs = ConfigFiles(folders, profileFolder).Select(path => Look(path, ReadOptions)).ToList();
        return new DriveSetup(
            _gameVersion,
            DriveSurroundings.Mods(active, _logged),
            DriveSurroundings.OptionNames.ToDictionary(
                name => name,
                name => configs.Select(config => Value(config, name)).FirstOrDefault(value => value is not null)))
        {
            SavedTruck = _save.Read(profileFolder, logToo),
        };
    }

    // The profile's own options first; a few (g_abs) are only in the game's own file, which every profile shares.
    private static IEnumerable<string> ConfigFiles(
        GameFolders? folders,
        string? profileFolder)
    {
        if (profileFolder is not null)
        {
            yield return Path.Combine(profileFolder, ProfileConfigLocator.ConfigFileName);
            if (folders is not null)
            {
                yield return ProfileConfigLocator.LocalConfig(folders, profileFolder);
            }
        }

        if (folders is not null)
        {
            yield return Path.Combine(folders.DocumentsFolder, ProfileConfigLocator.ConfigFileName);
        }
    }

    private static string? Value(
        Dictionary<string, string>? options,
        string name) => options is not null && options.TryGetValue(name, out var value) ? value : null;

    private static Dictionary<string, string> ReadOptions(string path)
    {
        var text = Encoding.UTF8.GetString(SharedFile.ReadAllBytes(path));
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in DriveSurroundings.OptionNames)
        {
            if (ProfileConfig.FindValue(text, name) is { } value)
            {
                options[name] = value;
            }
        }

        return options;
    }

    // The file always says how many mods there are, also when there are none: without that many it is not whole.
    private static IReadOnlyList<ActiveMod>? ReadMods(string path)
    {
        if (SiiText.Read(SharedFile.ReadAllBytes(path)) is not { } text)
        {
            return null;
        }

        var mods = ActiveMods.Parse(text);
        return ModCount.Match(text).Groups["count"].Value == mods.Count.ToString(CultureInfo.InvariantCulture) ? mods : null;
    }

    private static (DateTime Written, long Length)? Stamp(string path)
    {
        try
        {
            return new FileInfo(path) is { Exists: true } file ? (file.LastWriteTimeUtc, file.Length) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private void ReadLog(string gameLog)
    {
        try
        {
            using (var stream = new FileStream(gameLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                _logged = DriveSurroundings.LoggedMods(Lines(reader));
            }

            _gameVersion = GameLogVersion.Read(gameLog);
            _logRead = gameLog;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (_logRead != gameLog)
            {
                // The other game's log says nothing about this one.
                (_logged, _gameVersion) = ([], null);
            }
        }
    }

    private static IEnumerable<string> Lines(StreamReader reader)
    {
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    // What a file says: read when its time or size changed and is the same as at the last look, so not while the game writes it.
    private T? Look<T>(
        string path,
        Func<string, T?> read)
        where T : class
    {
        if (!_files.TryGetValue(path, out var file))
        {
            _files[path] = file = new WatchedFile();
        }

        var stamp = Stamp(path);
        if (stamp is null || stamp == file.Read)
        {
            // Unchanged, or gone: the game goes on with what it had read.
            return (T?)file.Contents;
        }

        var settled = file.Contents is null || stamp == file.Seen;
        file.Seen = stamp;
        if (!settled)
        {
            return (T?)file.Contents;
        }

        T? contents;
        try
        {
            contents = read(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (T?)file.Contents; // in use: tried again at the next look
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException)
        {
            contents = null; // not readable at all: not tried again until it changes
        }

        if (Stamp(path) == stamp)
        {
            file.Read = stamp;
            file.Contents = contents ?? file.Contents;
        }

        return (T?)file.Contents;
    }

    /// <summary>
    /// A file that is looked at again and again.
    /// </summary>
    private sealed class WatchedFile
    {
        /// <summary>Gets or sets the file's time and size when it was read.</summary>
        public (DateTime Written, long Length)? Read { get; set; }

        /// <summary>Gets or sets the file's time and size at the last look.</summary>
        public (DateTime Written, long Length)? Seen { get; set; }

        /// <summary>Gets or sets what was read; <see langword="null"/> before it could be.</summary>
        public object? Contents { get; set; }
    }
}
