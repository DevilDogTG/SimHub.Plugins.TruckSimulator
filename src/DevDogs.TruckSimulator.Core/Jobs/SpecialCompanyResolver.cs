using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Jobs;

/// <summary>
/// Finds a special transport's companies, which telemetry leaves empty (docs/adr/ADR-0014):
/// <list type="bullet">
///   <item>the destination: the save's <c>player_job</c> holds where the job ends (<c>target_placement</c>); the
///   destination city's depot nearest it, within <see cref="DepotRadius"/>. ETS2 saves the job the moment it is
///   taken, ATS about a minute later, so the newest save of the loaded profile is checked every
///   <see cref="SaveCheckInterval"/>, in the background, until it holds this job;</item>
///   <item>the source: the save names none, so the source city's depot nearest the truck at the start, remembered for
///   the job (<see cref="SpecialJobSources"/>), as a restart later in the job cannot find it again: within
///   <see cref="DepotRadius"/> the update the cargo turns loaded, or, for a job first seen loaded, within
///   <see cref="StartRadius"/> while the route left is still most of the job (<see cref="StartShare"/>). Such a job may
///   have been driven before it was seen, so a truck further from every depot leaves the source unknown.</item>
/// </list>
/// A side not found stays unknown for the rest of the job.
/// </summary>
public sealed class SpecialCompanyResolver : ISpecialJobCompanies
{
    /// <summary>How far, in metres, a depot may be from the save's target, or the truck as it loads, to be the
    /// company.</summary>
    public const double DepotRadius = 1000;

    /// <summary>
    /// How far, in metres, a depot may be from the truck of a job first seen with its cargo on. A special transport starts
    /// at its depot (measured: 20 m), and a few hundred metres on another company's depot can be the nearest.
    /// </summary>
    public const double StartRadius = 100;

    /// <summary>How often the newest save is checked while the destination is not known.</summary>
    public static readonly TimeSpan SaveCheckInterval = TimeSpan.FromSeconds(5);

    /// <summary>The share of the planned distance the route must still have for a loaded job to be at its start.</summary>
    public const double StartShare = 0.95;

    private readonly Func<TruckGame, DepotList?> _depots;
    private readonly Func<string?> _profileFolder;
    private readonly Func<DateTime> _utcNow;
    private readonly Action<string> _log;
    private readonly Action<Action> _runInBackground;
    private readonly Func<string, SaveJob?> _readSave;
    private readonly IModCompanyNames? _modNames;
    private readonly SpecialJobSources? _sources;
    private readonly object _gate = new();

    private string _key = "";
    private Depot? _source;
    private Depot? _destination;
    private bool _sourceDone;
    private bool _seenUnloaded;
    private bool _failureLogged;
    private bool _destinationDone;
    private bool _checking;
    private DateTime _nextCheck;
    private bool _modNamesPending;
    private bool _modNamesReading;
    private DateTime _nextModNamesRead;
    private (string Path, DateTime Written)? _lastSave;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpecialCompanyResolver"/> class.
    /// </summary>
    /// <param name="depots">Gets a game's depot list.</param>
    /// <param name="profileFolder">Gets the loaded profile's folder, or <see langword="null"/> when unknown.</param>
    /// <param name="log">Writes a line to the plugin's log.</param>
    /// <param name="utcNow">The clock; <see cref="DateTime.UtcNow"/> when <see langword="null"/>.</param>
    /// <param name="runInBackground">Runs the save check; on the thread pool when <see langword="null"/>.</param>
    /// <param name="readSave">Reads a save's job; <see cref="SaveJobFile.Read(string)"/> when <see langword="null"/>.</param>
    /// <param name="modNames">The company names the profile's mods give, which win over the list's; read again (in the
    /// background) when a special transport job starts. None when <see langword="null"/>.</param>
    /// <param name="sources">Remembers where a job started across restarts. Nothing is remembered when
    /// <see langword="null"/>.</param>
    public SpecialCompanyResolver(
        Func<TruckGame, DepotList?> depots,
        Func<string?> profileFolder,
        Action<string> log,
        Func<DateTime>? utcNow = null,
        Action<Action>? runInBackground = null,
        Func<string, SaveJob?>? readSave = null,
        IModCompanyNames? modNames = null,
        SpecialJobSources? sources = null)
    {
        _depots = depots;
        _profileFolder = profileFolder;
        _log = log;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _runInBackground = runInBackground ?? (work => Task.Run(work));
        _readSave = readSave ?? SaveJobFile.Read;
        _modNames = modNames;
        _sources = sources;
    }

    /// <inheritdoc />
    public SpecialCompanies Find(SpecialJobQuery query)
    {
        var startCheck = false;
        var readModNames = false;
        var saveSource = false;
        SpecialCompanies found;
        lock (_gate)
        {
            if (query.Key != _key)
            {
                _modNamesPending = _modNames is not null;
                _nextModNamesRead = DateTime.MinValue;
                _key = query.Key;
                _source = _destination = null;
                _sourceDone = _destinationDone = _seenUnloaded = false;
                _nextCheck = DateTime.MinValue;
                _lastSave = null; // the save read for the last job may hold this one
                if (_sources?.TryGet(query.Game, query.Key, out _source) == true)
                {
                    _sourceDone = true;
                    _log($"Special transport from {query.SourceCityId}: {Describe(_source, query.Game)}, as found when the job started.");
                }
            }

            _seenUnloaded |= !query.CargoLoaded;
            var atStart = query.RouteMetres >= StartShare * query.PlannedKm * 1000;
            if (!_sourceDone && query.CargoLoaded && (_seenUnloaded || atStart))
            {
                _sourceDone = true;
                var radius = _seenUnloaded ? DepotRadius : StartRadius;
                _source = _depots(query.Game)?.Nearest(query.SourceCityId, query.TruckX, query.TruckZ, radius);
                _sources?.Remember(query.Game, query.Key, _source);
                saveSource = _sources is not null;
                _log(_source is null
                    ? $"Special transport from {query.SourceCityId}: no depot within {radius:0} m of the truck with the cargo loaded."
                    : $"Special transport from {query.SourceCityId}: {Describe(_source, query.Game)}, the depot nearest the truck with the cargo loaded.");
            }

            var now = _utcNow();
            if (_modNamesPending && !_modNamesReading && now >= _nextModNamesRead)
            {
                // Read when the job starts; again every few seconds until a read succeeds (the profile may not be known
                // yet when SimHub starts mid-job, or profile.sii may be being written).
                _modNamesReading = true;
                _nextModNamesRead = now + SaveCheckInterval;
                readModNames = true;
            }

            if (!_destinationDone && !_checking && now >= _nextCheck)
            {
                _checking = true;
                _nextCheck = now + SaveCheckInterval;
                startCheck = true;
            }

            found = new SpecialCompanies(
                _source?.Company ?? "",
                Name(_source, query.Game),
                _destination?.Company ?? "",
                Name(_destination, query.Game));
        }

        if (saveSource)
        {
            _runInBackground(_sources!.Save); // set only when there are sources
        }

        if (readModNames)
        {
            _runInBackground(() => ReadModNames(query));
        }

        if (startCheck)
        {
            _runInBackground(() => CheckSave(query));
        }

        return found;
    }

    /// <summary>
    /// Reads the profile's mods' company names; done for this job once a read succeeds.
    /// </summary>
    private void ReadModNames(SpecialJobQuery query)
    {
        var current = false;
        try
        {
            current = _modNames!.Refresh(query.Game);
        }
        catch (Exception)
        {
            // Refresh says its own failures; nothing may escape onto the thread pool.
        }
        finally
        {
            lock (_gate)
            {
                if (current && query.Key == _key)
                {
                    _modNamesPending = false;
                }

                _modNamesReading = false;
            }
        }
    }

    /// <summary>
    /// A depot's company name: the one the profile's mods give, else the list's.
    /// </summary>
    private string Name(
        Depot? depot,
        TruckGame game)
    {
        if (depot is null)
        {
            return "";
        }

        return _modNames?.Names(game).TryGetValue(depot.Company, out var name) == true ? name : depot.Name;
    }

    /// <summary>
    /// A depot for the log: its company's name and token.
    /// </summary>
    /// <param name="depot">The depot, or <see langword="null"/>.</param>
    /// <param name="game">The game.</param>
    /// <returns>The text.</returns>
    private string Describe(
        Depot? depot,
        TruckGame game) => depot is null ? "company not known" : $"{Name(depot, game)} ({depot.Company})";

    /// <summary>
    /// Finds the newest save of a profile: its newest <c>save/&lt;slot&gt;/game.sii</c> (autosaves, quick save,
    /// numbered saves).
    /// </summary>
    /// <param name="profileFolder">The profile's folder.</param>
    /// <returns>The save and when it was written, or <see langword="null"/> when there is none.</returns>
    public static (string Path, DateTime Written)? NewestSave(string profileFolder)
    {
        var saves = Path.Combine(profileFolder, "save");
        if (!Directory.Exists(saves))
        {
            return null;
        }

        return Directory.EnumerateDirectories(saves)
            .Select(slot => new FileInfo(Path.Combine(slot, "game.sii")))
            .Where(file => file.Exists)
            .Select(file => ((string Path, DateTime Written)?)(file.FullName, file.LastWriteTimeUtc))
            .OrderByDescending(save => save!.Value.Written)
            .FirstOrDefault();
    }

    /// <summary>
    /// Reads the newest save, when it changed since the last check, and finds the destination from its job.
    /// </summary>
    private void CheckSave(SpecialJobQuery query)
    {
        try
        {
            if (_profileFolder() is not { } folder || NewestSave(folder) is not { } save)
            {
                return;
            }

            lock (_gate)
            {
                if (query.Key != _key || save == _lastSave)
                {
                    return;
                }

                _lastSave = save;
            }

            var job = _readSave(save.Path);
            if (job is null || !job.IsSpecialJob(query.CargoId, query.PlannedKm))
            {
                return; // an older save, or a text save: checked again
            }

            Depot? depot = null;
            string line;
            if (job.TargetX is not { } x || job.TargetZ is not { } z)
            {
                line = $"Special transport to {query.DestinationCityId}: the save has no target.";
            }
            else if (_depots(query.Game) is not { } list)
            {
                line = $"Special transport to {query.DestinationCityId}: no depot list for {query.Game}.";
            }
            else
            {
                depot = list.Nearest(query.DestinationCityId, x, z, DepotRadius);
                line = depot is null
                    ? $"Special transport to {query.DestinationCityId}: no depot within {DepotRadius:0} m of the target ({x:0}, {z:0})."
                    : $"Special transport to {query.DestinationCityId}: {Name(depot, query.Game)} ({depot.Company}), the depot nearest the target in {Path.GetFileName(Path.GetDirectoryName(save.Path))}.";
            }

            lock (_gate)
            {
                if (query.Key != _key)
                {
                    return;
                }

                _destination = depot;
                _destinationDone = true;
            }

            _log(line);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // A save being written, or a folder being synced: read again at the next check.
            lock (_gate)
            {
                _lastSave = null;
            }
        }
        catch (Exception ex)
        {
            // Anything else (a save this reader does not understand) is left out, and said once: an exception must not
            // escape onto the thread pool.
            if (!_failureLogged)
            {
                _failureLogged = true;
                _log($"Special transport: the save could not be read ({ex.GetType().Name}: {ex.Message}).");
            }
        }
        finally
        {
            lock (_gate)
            {
                _checking = false;
            }
        }
    }
}
