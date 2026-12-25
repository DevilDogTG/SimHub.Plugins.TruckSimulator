using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Writes one drive (docs/adr/ADR-0018). Until the drive is long enough to keep it is only in memory, so a short one leaves
/// nothing to clean up. Not safe to use from two threads.
/// </summary>
internal sealed class DriveWriter
{
    /// <summary>
    /// The most entries of a list in the information file: a drive can last a day, and these lists are not a second log.
    /// </summary>
    internal const int LongestList = 500;

    // A truck or a trailer that was just loaded can say 0 for a moment.
    private const double WearSettleSeconds = 2;

    private readonly DriveOptions _options;
    private readonly string _root;
    private readonly DriveCsv _csv = new();
    private readonly DriveDetails _info;
    private readonly double _startClock;
    private MemoryStream? _pending = new();
    private FileStream? _file;
    private long _wholeLength;
    private double _blockClock;
    private double _infoClock;
    private bool _infoFailed;
    private double _lastTime;
    private ulong _lastGameTimestamp;
    private readonly Dictionary<int, DriveInfoTrailer> _coupled = []; // the entries of the trailers coupled now, by their number
    private DriveInfoWear<DriveTruckWear>? _truckWear;
    private double _truckWearSince;
    private DriveWear? _wear;
    private IReadOnlyList<DriveTrailer> _trailers = [];
    private DriveCargo? _cargo;

    /// <summary>
    /// Initializes a new instance of the <see cref="DriveWriter"/> class; the drive's first row is still to be added.
    /// </summary>
    /// <param name="options">How drives are recorded.</param>
    /// <param name="first">The drive's first row.</param>
    /// <param name="truck">The truck.</param>
    public DriveWriter(
        DriveOptions options,
        DriveRow first,
        DriveTruck truck)
    {
        _options = options;
        _root = options.Root();
        _startClock = first.Clock;
        _blockClock = first.Clock;
        _infoClock = first.Clock;
        Game = first.Game;
        Truck = truck;
        LicensePlate = truck.LicensePlate;
        Profile = first.Profile;
        StartedAt = first.Utc;
        _info = new DriveDetails
        {
            Format = DriveDetails.FormatName,
            Version = DriveDetails.CurrentVersion,
            PluginVersion = options.PluginVersion,
            Game = DriveFolders.GameName(first.Game),
            StartedAt = first.Utc,
        };
        _csv.WriteHeader();
    }

    /// <summary>Gets the game.</summary>
    public TruckGame Game { get; }

    /// <summary>Gets when the drive started, UTC.</summary>
    public DateTime StartedAt { get; }

    /// <summary>Gets or sets the truck; set again only when the game had not filled its values yet.</summary>
    public DriveTruck Truck { get; set; }

    /// <summary>Gets or sets the truck's licence plate as far as it is known; not written to the files.</summary>
    public string LicensePlate { get; set; }

    /// <summary>Gets or sets what the game's saves say of the truck's parts.</summary>
    public DriveTruckParts Parts { get; set; } = new();

    /// <summary>Gets or sets the profile; set again only while the drive's folder is not made yet.</summary>
    public DriveProfile? Profile { get; set; }

    /// <summary>Gets or sets what the drive runs with; the same for all its rows.</summary>
    public DriveSetup Setup { get; set; } = DriveSetup.Unknown;

    /// <summary>Gets the drive's length, distance and top speed.</summary>
    public DriveStats Stats { get; } = new();

    /// <summary>Gets the rows added.</summary>
    public long Rows { get; private set; }

    /// <summary>Gets the rows lost because the disk was too slow.</summary>
    public long Dropped { get; private set; }

    /// <summary>Gets how many moments the player marked.</summary>
    public int Marks => _info.Marks.Count;

    /// <summary>Gets the clock of the last row.</summary>
    public double LastClock => _startClock + _lastTime;

    /// <summary>Gets the information file; <see langword="null"/> while the drive is too short to keep.</summary>
    public string? InfoPath { get; private set; }

    /// <summary>
    /// Adds a row, and writes to disk when a block is full.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <exception cref="IOException">Writing failed.</exception>
    public void Add(DriveRow row)
    {
        var time = row.Clock - _startClock;
        var jumped = Stats.Add(
            time,
            row.Number(DriveColumns.SpeedKmh),
            row.Number(DriveColumns.X),
            row.Number(DriveColumns.Y),
            row.Number(DriveColumns.Z),
            row.AfterPause);

        // The game's own clock starts over when a save is loaded, also one saved on the same spot.
        jumped |= row.GameTimestamp > 0 && row.GameTimestamp < _lastGameTimestamp;
        if (row.GameTimestamp > 0)
        {
            _lastGameTimestamp = row.GameTimestamp;
        }

        time = Math.Round(time, 3);
        if (jumped && _info.Jumps.Count < LongestList)
        {
            _info.Jumps.Add(time);
        }

        NoteTrailers(row.Trailers, time);
        NoteCargo(row.Cargo, time);
        NoteWear(row.Wear, time);
        if (_info.Substances is null && row.Substances is { Count: > 0 } substances)
        {
            _info.Substances = [.. substances];
        }

        _csv.WriteRow(row, time);
        Rows++;
        Dropped += row.DroppedBefore;
        _lastTime = time;

        if (InfoPath is null && Stats.DrivingSeconds >= _options.ShortestDrive)
        {
            Start();
        }

        Tick(row.Clock);
    }

    /// <summary>
    /// Marks a moment the player asked for, and writes it at once, so a crash does not lose it.
    /// </summary>
    /// <param name="clock">The time of it on the rows' clock.</param>
    public void Mark(double clock)
    {
        if (_info.Marks.Count >= LongestList)
        {
            return;
        }

        _info.Marks.Add(Math.Round(Math.Max(0, clock - _startClock), 3));
        if (InfoPath is not null)
        {
            RefreshInfo();
        }
    }

    /// <summary>
    /// Looks for the truck's parts in a save.
    /// </summary>
    /// <param name="saved">The truck in the profile's newest save, or <see langword="null"/>.</param>
    public void LookAtSave(DriveSavedTruck? saved) => Parts.Look(saved, Truck.Id, LicensePlate, StartedAt, _lastTime);

    /// <summary>
    /// Writes what waited long enough. Called with every row, and while the game is paused.
    /// </summary>
    /// <param name="clock">The time on the rows' clock.</param>
    /// <exception cref="IOException">Writing failed.</exception>
    public void Tick(double clock)
    {
        if (_csv.Length > 0 && clock - _blockClock >= _options.BlockSeconds)
        {
            WriteBlock();
            _blockClock = clock;
        }
        else if (_csv.Length == 0)
        {
            _blockClock = clock;
        }

        if (InfoPath is not null && clock - _infoClock >= _options.InfoSeconds && _info.Rows != Rows)
        {
            _infoClock = clock;
            RefreshInfo();
        }
    }

    /// <summary>
    /// Writes the rest of the rows and closes the data file; <see cref="WriteLast"/> then says so in the information file.
    /// </summary>
    /// <param name="reason">Why the drive ended, one of <see cref="DriveEnds"/>.</param>
    /// <param name="changedOptions">The options that have another value now, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the drive was long enough to keep.</returns>
    /// <exception cref="IOException">Writing failed; <see cref="Abandon"/> closes the files.</exception>
    public bool Close(
        string reason,
        IReadOnlyDictionary<string, string>? changedOptions)
    {
        _pending?.Dispose();
        _pending = null;
        if (InfoPath is null)
        {
            return false;
        }

        // A failure here leaves the file open, for Abandon to cut at the last whole block.
        WriteBlock();
        Fill();
        _file?.Dispose();
        _file = null;
        _info.EndReason = reason;
        _info.Complete = true;
        _info.GameOptionsAtEnd = changedOptions is { Count: > 0 }
            ? new SortedDictionary<string, string>(changedOptions.ToDictionary(option => option.Key, option => option.Value), StringComparer.Ordinal)
            : null;
        return true;
    }

    /// <summary>
    /// Writes the information file of a closed drive. The rows are safe by then: while another program has the file open, this
    /// can be tried again as often as it takes.
    /// </summary>
    /// <returns>Why it could not be written, or <see langword="null"/> when it was.</returns>
    public string? WriteLast()
    {
        try
        {
            WholeFile.Retry(() => DriveInfoFile.Write(InfoPath!, _info)); // not null: only called for a drive that is kept
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Closes the files after a failure: keeps the blocks that are whole, and says so when the information file can still
    /// be written. Never throws; what is left undone is done at the next start.
    /// </summary>
    public void Abandon()
    {
        _pending?.Dispose();
        _pending = null;
        var file = _file;
        _file = null;
        try
        {
            file?.SetLength(_wholeLength);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            // The disk is gone or full: the reader stops at the last whole block, and the next start cuts it there.
        }

        try
        {
            file?.Dispose();
        }
        catch (IOException)
        {
            // As above.
        }

        if (InfoPath is null)
        {
            return;
        }

        try
        {
            // Counted from the file itself: rows in memory when it failed are not in it.
            DriveRepair.Close(InfoPath, DriveEnds.WriteFailed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _options.Log($"drive history: {InfoPath} is closed at the next start: {ex.Message}");
        }
    }

    // The drive is long enough: makes its folder and files and writes what was kept in memory.
    private void Start()
    {
        var folder = DriveFolders.For(_root, Game, Profile?.Name, Truck.Id);
        Directory.CreateDirectory(folder);
        var name = Path.Combine(folder, DriveFolders.Name(StartedAt));
        for (var later = 1; File.Exists(name + DriveFolders.InfoExtension) || File.Exists(name + DriveFolders.DataExtension); later++)
        {
            name = Path.Combine(folder, DriveFolders.Name(StartedAt.AddSeconds(later)));
        }

        // The information file first: a data file without one would belong to nobody.
        WriteBlock();
        Fill();
        WholeFile.Retry(() => DriveInfoFile.Write(name + DriveFolders.InfoExtension, _info));
        InfoPath = name + DriveFolders.InfoExtension;
        WholeFile.Retry(() => _file = new FileStream(name + DriveFolders.DataExtension, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        _pending!.WriteTo(_file!); // not null: only Start and the end of the drive take it away; the file was just opened
        _pending.Dispose();
        _pending = null;
        _file!.Flush(flushToDisk: true);
        _wholeLength = _file.Length;
    }

    private void WriteBlock()
    {
        if (_csv.Length == 0)
        {
            return;
        }

        Stream? target = _file is not null ? _file : _pending;
        if (target is null)
        {
            return;
        }

        DriveBlocks.Write(target, _csv.Buffer, _csv.Length);
        if (_file is not null)
        {
            _file.Flush(flushToDisk: true);
            _wholeLength = _file.Length;
        }

        _csv.Clear();
    }

    private void RefreshInfo()
    {
        Fill();
        try
        {
            DriveInfoFile.Write(InfoPath!, _info); // not null: only called once the files exist
            _infoFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another program may have it open for a moment; the next one is 30 s away and the drive goes on.
            if (!_infoFailed)
            {
                _infoFailed = true;
                _options.Log($"drive history: {InfoPath} could not be written, trying again: {ex.Message}");
            }
        }
    }

    private void Fill()
    {
        _info.Profile = new DriveInfoProfile
        {
            Name = Profile?.Name,
            Storage = Profile?.Storage switch
            {
                ProfileStorage.SteamCloud => "steam",
                ProfileStorage.Local => "local",
                _ => null,
            },
        };
        _info.Truck = InfoOf(Truck);
        _info.Truck.Parts = Parts.Known;
        _info.Truck.PartsAtEnd = Parts.Others;
        _info.Truck.Wear = _truckWear;
        _info.GameVersion = Setup.GameVersion;
        _info.Mods = Setup.Mods?.ToList();
        _info.GameOptions = new SortedDictionary<string, string?>(
            DriveSurroundings.OptionNames.ToDictionary(name => name, Setup.Option),
            StringComparer.Ordinal);
        _info.EndedAt = StartedAt.AddSeconds(_lastTime);
        _info.Rows = Rows;
        _info.Dropped = Dropped;
        _info.DrivingSeconds = Math.Round(Stats.DrivingSeconds, 1);
        _info.DistanceKm = Math.Round(Stats.Metres / 1000, 3);
        _info.TopSpeedKmh = Math.Round(Stats.TopSpeedKmh, 1);
        _info.SizeBytes = _file is null ? _wholeLength : _file.Length;
    }

    private static DriveInfoTruck InfoOf(DriveTruck truck) => new()
    {
        Id = truck.Id,
        Brand = NullIfEmpty(truck.Brand),
        Name = NullIfEmpty(truck.Name),
        Wheels = truck.WheelCount == 0
            ? null
            : new DriveInfoWheels
            {
                Count = truck.WheelCount,
                Radius = Rounded(truck.WheelRadius),
                Powered = [.. truck.WheelPowered],
                Steerable = [.. truck.WheelSteerable],
                Liftable = [.. truck.WheelLiftable],
            },
        ForwardRatios = Rounded(truck.ForwardRatios),
        ReverseRatios = Rounded(truck.ReverseRatios),
        DifferentialRatio = truck.DifferentialRatio == 0 ? null : Math.Round(truck.DifferentialRatio, 5),
        RetarderSteps = truck.IsComplete ? truck.RetarderSteps : null,
        RpmMax = truck.RpmMax == 0 ? null : Math.Round(truck.RpmMax, 2),
    };

    private static List<double> Rounded(IReadOnlyList<float> values) => values.Select(value => Math.Round(value, 5)).ToList();

    private static string? NullIfEmpty(string text) => text.Length == 0 ? null : text;

    private void NoteTrailers(
        IReadOnlyList<DriveTrailer> trailers,
        double time)
    {
        if (ReferenceEquals(trailers, _trailers))
        {
            return;
        }

        foreach (var trailer in trailers)
        {
            if (_trailers.Contains(trailer))
            {
                continue;
            }

            var entry = new DriveInfoTrailer
            {
                Time = time,
                Number = trailer.Number,
                Id = NullIfEmpty(trailer.Id),
                Brand = NullIfEmpty(trailer.Brand),
                BodyType = NullIfEmpty(trailer.BodyType),
                ChainType = NullIfEmpty(trailer.ChainType),
                WheelCount = trailer.WheelCount,
            };
            _coupled[trailer.Number] = entry;
            if (_info.Trailers.Count < LongestList)
            {
                _info.Trailers.Add(entry);
            }
        }

        foreach (var gone in _coupled.Keys.Where(number => trailers.All(trailer => trailer.Number != number)).ToList())
        {
            _coupled.Remove(gone);
        }

        _trailers = trailers;
    }

    private void NoteWear(
        DriveWear? wear,
        double time)
    {
        if (wear is null || ReferenceEquals(wear, _wear))
        {
            return;
        }

        _wear = wear;
        if (wear.Truck is { } truck)
        {
            if (_truckWear is null)
            {
                _truckWear = new DriveInfoWear<DriveTruckWear>();
                _truckWearSince = time;
            }

            _truckWear.Start = time - _truckWearSince <= WearSettleSeconds ? truck : _truckWear.Start;
            _truckWear.End = truck;
        }

        foreach (var (number, trailer) in wear.Trailers)
        {
            if (_coupled.TryGetValue(number, out var entry))
            {
                entry.Wear ??= new DriveInfoWear<DriveTrailerWear>();
                entry.Wear.Start = entry.Wear.Start is null || time - entry.Time <= WearSettleSeconds ? trailer : entry.Wear.Start;
                entry.Wear.End = trailer;
            }
        }
    }

    private void NoteCargo(
        DriveCargo? cargo,
        double time)
    {
        if (cargo is { Name.Length: 0, MassKg: 0 })
        {
            cargo = null;
        }

        if (cargo == _cargo)
        {
            return;
        }

        _cargo = cargo;
        if (_info.Cargo.Count < LongestList)
        {
            // No cargo any more is an entry too, so the last one does not seem to go on to the drive's end.
            _info.Cargo.Add(new DriveInfoCargo
            {
                Time = time,
                Name = cargo is null ? null : NullIfEmpty(cargo.Name),
                MassKg = cargo is null ? 0 : Math.Round(cargo.MassKg, 2),
                Loaded = cargo is null ? false : cargo.Loaded,
            });
        }
    }
}
