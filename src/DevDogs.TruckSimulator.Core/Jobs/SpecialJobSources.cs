using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Telemetry;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Jobs;

/// <summary>
/// Remembers, in a file, where each game's last special transport job started (docs/adr/ADR-0014, amended 1.20.1). The
/// game never names the source, and the truck shows it only at the start, so a job seen again after SimHub or the game
/// restarted takes what was found then. Thread-safe.
/// </summary>
public sealed class SpecialJobSources
{
    /// <summary>The file's name, in the plugin's folder of SimHub's common storage.</summary>
    public const string FileName = "special-jobs.json";

    private readonly string _path;
    private readonly Action<string> _log;
    private readonly Dictionary<TruckGame, Entry> _jobs;
    private readonly object _gate = new();
    private readonly object _writeGate = new();

    private SpecialJobSources(
        string path,
        Action<string> log,
        Dictionary<TruckGame, Entry> jobs)
    {
        _path = path;
        _log = log;
        _jobs = jobs;
    }

    /// <summary>
    /// Reads the file. One that is missing or does not read counts as empty.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="log">Receives a line when the file cannot be read or written.</param>
    /// <returns>What the file remembers.</returns>
    public static SpecialJobSources Load(
        string path,
        Action<string> log)
    {
        Dictionary<TruckGame, Entry>? jobs = null;
        try
        {
            if (File.Exists(path))
            {
                jobs = JsonConvert.DeserializeObject<Dictionary<TruckGame, Entry>>(File.ReadAllText(path, Encoding.UTF8));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log($"special transport: could not read {path}, starting empty: {ex.Message}");
        }

        return new SpecialJobSources(
            path,
            log,
            (jobs ?? []).Where(job => IsWhole(job.Value)).ToDictionary(job => job.Key, job => job.Value));
    }

    /// <summary>
    /// Finds what was remembered for a job.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="key">What tells the job from another.</param>
    /// <param name="source">The depot the job started at; <see langword="null"/> when it was not found at the start.</param>
    /// <returns><see langword="true"/> when the job is the game's last remembered one.</returns>
    public bool TryGet(
        TruckGame game,
        string key,
        out Depot? source)
    {
        lock (_gate)
        {
            var known = _jobs.TryGetValue(game, out var job) && string.Equals(job.Key, key, StringComparison.Ordinal);
            source = known ? job!.Source : null; // known: TryGetValue gave the job
            return known;
        }
    }

    /// <summary>
    /// Remembers a job in place of the game's last one. Nothing is written until <see cref="Save"/>.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="key">What tells the job from another.</param>
    /// <param name="source">The depot the job started at, or <see langword="null"/> when it was not found.</param>
    public void Remember(
        TruckGame game,
        string key,
        Depot? source)
    {
        lock (_gate)
        {
            _jobs[game] = new Entry(key, source);
        }
    }

    /// <summary>
    /// Writes the file. A write that fails is logged: the job is then remembered for this session only.
    /// </summary>
    public void Save()
    {
        lock (_writeGate)
        {
            try
            {
                string json;
                lock (_gate)
                {
                    json = JsonConvert.SerializeObject(_jobs, Formatting.Indented);
                }

                AirTankSaver.WriteFile(_path, json);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log($"special transport: could not write {_path}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Whether an entry of the file has all it needs: the file may have been edited or damaged.
    /// </summary>
    /// <param name="job">The entry as read.</param>
    /// <returns><see langword="true"/> when it can be used.</returns>
    private static bool IsWhole(Entry? job) =>
        !string.IsNullOrEmpty(job?.Key)
        && (job!.Source is not { } source || (!string.IsNullOrEmpty(source.Company) && !string.IsNullOrEmpty(source.Name)));

    /// <summary>
    /// A remembered job.
    /// </summary>
    /// <param name="Key">What tells the job from another.</param>
    /// <param name="Source">The depot it started at, or <see langword="null"/> when it was not found.</param>
    private sealed record Entry(
        string Key,
        Depot? Source);
}
