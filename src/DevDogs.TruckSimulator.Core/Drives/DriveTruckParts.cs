using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// The truck in one of the game's saves.
/// </summary>
/// <param name="Slot">The save's folder, for example <c>autosave_drive_1</c>.</param>
/// <param name="WrittenAt">When it was written, UTC.</param>
/// <param name="Truck">The truck.</param>
public sealed record DriveSavedTruck(
    string Slot,
    DateTime WrittenAt,
    SaveTruck Truck);

/// <summary>
/// Works out which parts a drive's truck had, and how sure that is (docs/adr/ADR-0018). Telemetry names the model only, and a
/// company can have ten trucks of one model with other engines; the game's saves name the parts. Parts are changed, and
/// another save loaded, only while no rows come. So this keeps the stretches of driving without a gap and the saves seen: a
/// save proves the parts for every row of the stretch it was written in, and nothing for the other side of a gap. Kept across
/// drives, because a new drive can start in the middle of a stretch. Used by one thread at a time.
/// </summary>
internal sealed class DriveTruckParts
{
    // No visit to a workshop and no loading of a save is shorter, but the game's stutter at an autosave is.
    private const double ShortestGap = 3;

    // What a new drive can still need of the time before it.
    private const int MostOlderSaves = 20;

    // A save can be read a little after it was written, for example when the game still had it open.
    private const int StretchesKept = 20;

    private readonly List<SeenSave> _saves = []; // the oldest first
    private readonly List<Stretch> _stretches = []; // the last ones, and before them those a save was written in
    private readonly List<DateTime> _loads = []; // the first rows after another save may have been loaded
    private readonly List<SeenTruck> _trucks = [];
    private Stretch? _now;
    private SeenTruck? _truck; // of the drive now, or of the last one
    private TruckGame? _game;
    private DriveProfile? _profile;
    private ulong _lastGameTimestamp;

    /// <summary>
    /// Whether two licence plates are the same, whatever the save adds to it: the look (<c>&lt;...&gt;</c>), the country
    /// after <c>|</c>, and spaces.
    /// </summary>
    /// <param name="one">One plate.</param>
    /// <param name="other">The other.</param>
    /// <returns><see langword="null"/> when one of them is not known.</returns>
    public static bool? SamePlate(
        string? one,
        string? other)
    {
        var (first, second) = (Letters(one), Letters(other));
        return first.Length == 0 || second.Length == 0 ? null : first == second;
    }

    /// <summary>
    /// Forgets the saves and trucks of another game or profile. In a running drive, <see cref="Confirm"/> has to follow.
    /// </summary>
    /// <param name="game">The game now.</param>
    /// <param name="profile">The profile now; <see langword="null"/> when not known, which says nothing.</param>
    public void Of(
        TruckGame game,
        DriveProfile? profile)
    {
        if (_game != game || (_profile is { } known && profile is not null && !(known.IsSame(profile) && known.IsSameFolder(profile))))
        {
            _saves.Clear();
            _trucks.Clear();
            (_truck, _profile) = (null, null);
        }

        _game = game;
        _profile = profile ?? _profile;
    }

    /// <summary>
    /// A drive starts with this row.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="truck">Its truck.</param>
    public void Start(
        DriveRow row,
        DriveTruck truck)
    {
        _saves.RemoveRange(0, Math.Max(0, _saves.Count - MostOlderSaves));
        if (_saves.Count > 0)
        {
            _stretches.RemoveAll(stretch => stretch.End < _saves[0].At && stretch != _now);
            _loads.RemoveAll(load => load < _saves[0].At);
        }

        Follow(row, Note(truck, row.Utc) || IsAfterGap(row));
        foreach (var save in _saves.Where(save => save.At > row.Utc))
        {
            // The PC's clock was set back. The save was seen before this row, so it is not from after it.
            save.At = _now!.Start.AddTicks(-1); // not null: the row was just added
        }
    }

    /// <summary>
    /// The drive goes on with this row.
    /// </summary>
    /// <param name="row">The row.</param>
    public void Add(DriveRow row) => Follow(row, IsAfterGap(row));

    /// <summary>
    /// The truck of the running drive is known better now: its values were not filled yet, or its licence plate or the profile
    /// was not known.
    /// </summary>
    /// <param name="truck">The truck.</param>
    /// <param name="startedAt">When the drive started, UTC.</param>
    public void Confirm(
        DriveTruck truck,
        DateTime startedAt) => Note(truck, startedAt);

    /// <summary>
    /// The last moment the drive's truck surely was the one the drive has, when a row shows another one or other parts: the
    /// change was made in the gap before the row, also when it is seen a few rows later.
    /// </summary>
    /// <param name="row">The row that shows it; not added yet.</param>
    /// <param name="startedAt">When the drive started, UTC.</param>
    /// <returns>The time of the last row before the change.</returns>
    public DateTime LastBefore(
        DriveRow row,
        DateTime startedAt) => _now is not { } now ? row.Utc : !IsAfterGap(row) && now.Start > startedAt ? now.Before : now.End;

    /// <summary>
    /// Takes note of the profile's newest save.
    /// </summary>
    /// <param name="saved">The save's truck, or <see langword="null"/> when there is none.</param>
    public void Saw(DriveSavedTruck? saved)
    {
        if (saved is null
            || saved.Truck.Parts is { Chassis: null, Cab: null, Engine: null, Transmission: null, Tyres.Count: 0 }
            || _saves.Exists(known => known.Saved.WrittenAt == saved.WrittenAt))
        {
            return;
        }

        // When a save is deleted, the newest one is one from before those seen.
        _saves.Insert(_saves.FindLastIndex(known => known.At < saved.WrittenAt) + 1, new SeenSave(saved));
    }

    /// <summary>
    /// The parts of the running drive, or of the one that ends.
    /// </summary>
    /// <param name="truckId">The drive's truck, for example <c>vehicle.volvo.fh_2021</c>.</param>
    /// <param name="plate">Its licence plate; empty when not known.</param>
    /// <param name="startedAt">When the drive started, UTC.</param>
    /// <param name="changedAfter">
    /// The last moment before the telemetry showed another truck or other parts; <see langword="null"/> when it did not.
    /// </param>
    /// <returns>
    /// The parts the drive ran with, and those a later save of the truck names when they are others; <see langword="null"/>
    /// where no save says it.
    /// </returns>
    public (DriveInfoParts? Known, DriveInfoParts? Others) Find(
        string truckId,
        string plate,
        DateTime startedAt,
        DateTime? changedAfter)
    {
        var last = changedAfter ?? _now?.End ?? startedAt;
        Evidence? known = null;
        Evidence? others = null;
        DateTime? provenTo = null; // every row from the drive's first one to this moment had the known parts
        foreach (var save in _saves)
        {
            if (save.At < _truck?.CountsFrom || !string.Equals(truckId, "vehicle." + save.Saved.Truck.Model, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var found = new Evidence(
                save,
                SamePlate(plate, save.Saved.Truck.LicensePlate),
                _stretches.Find(stretch => stretch.Start <= save.At && save.At <= stretch.End));
            if (!found.Counts(startedAt, last))
            {
                continue;
            }

            var isSame = known is not null && Same(known.Parts, found.Parts);
            if (known is not null && !isSame && found.From > startedAt)
            {
                others = found;
                continue;
            }

            if (known is null && changedAfter is not null && save.At > last)
            {
                continue; // it can be from after the change the telemetry showed
            }

            // Either the first save, or the same parts again, or others that the drive had from its first row on: then the older
            // save was from before a change made before the drive.
            var isProven = found.From <= startedAt
                || (isSame && provenTo is { } to && (found.Before <= to || IsJoined(known!, found))); // not null: the same parts as the known ones
            provenTo = !isProven || found.PlateMatches == false
                ? (isSame ? provenTo : null)
                : found.To;
            known = found;
            others = null;
        }

        if (others is not null && changedAfter is null && known!.To < startedAt)
        {
            // The save from before the drive proves none of its rows, and a later one has other parts: the change can have been made
            // on either side of the drive's start. When the telemetry showed a change, it was made after the drive.
            known = null;
        }

        return (
            known?.Info(startedAt, provenTo >= last),
            others?.Info(startedAt, others.PlateMatches != false && others.From <= last && others.To >= last));
    }

    // Whether two saves with the same parts prove what is between them. Not when another save can have been loaded there, and not
    // without a plate: a quick job in a truck of the same model shows nothing else.
    private bool IsJoined(
        Evidence earlier,
        Evidence later) =>
        earlier.PlateMatches == true
        && later.PlateMatches == true
        && !_loads.Exists(load => load > earlier.At && load <= later.At);

    // Remembers what the telemetry says of a truck. True when it is another one, or has other parts, than before.
    private bool Note(
        DriveTruck truck,
        DateTime since)
    {
        var plate = Letters(truck.LicensePlate);
        var before = _truck;
        var isOther = before is null || before.Id != truck.Id || (before.Plate.Length > 0 && plate.Length > 0 && before.Plate != plate);
        _truck = _trucks.Find(known => known.Id == truck.Id && known.Plate == plate);
        if (_truck is null)
        {
            _truck = new SeenTruck(truck.Id, plate);
            _trucks.Add(_truck);
        }

        var isChanged = _truck.HadOtherParts(truck);
        if (!isOther && before != _truck)
        {
            // The same truck: its plate became known, or is missing for a moment.
            isChanged |= before!.HadOtherParts(truck); // not null: not another truck
            _truck.Truck = before.Truck ?? _truck.Truck;
            _truck.CountsFrom = before.CountsFrom > _truck.CountsFrom ? before.CountsFrom : _truck.CountsFrom;
        }

        _truck.CountsFrom = isChanged ? since : _truck.CountsFrom;
        _truck.Truck = truck.IsComplete ? truck : _truck.Truck;
        return isOther || isChanged;
    }

    private void Follow(
        DriveRow row,
        bool isNewStretch)
    {
        if (_now is null || isNewStretch)
        {
            // The game's own clock starts over when a save is loaded. Before the first row, and without that clock, nobody knows.
            if (_now is null || row.GameTimestamp <= _lastGameTimestamp)
            {
                _loads.Add(row.Utc);
            }

            _now = new Stretch(row.Utc, _now?.End ?? row.Utc);
            _stretches.Add(_now);

            // A stretch without a save in it proves nothing.
            var old = _stretches.Count - 1 - StretchesKept;
            if (old >= 0 && !_saves.Exists(save => save.At >= _stretches[old].Start && save.At <= _stretches[old].End))
            {
                _stretches.RemoveAt(old);
            }
        }

        _now.End = row.Utc;
        _lastGameTimestamp = row.GameTimestamp;
    }

    // Also when a save was loaded in a moment, or the PC's clock was set back.
    private bool IsAfterGap(DriveRow row) =>
        _now is not { } now
        || row.GameTimestamp < _lastGameTimestamp
        || (row.Utc - now.End).TotalSeconds is < 0 or > ShortestGap;

    // A part a save does not name says nothing.
    private static bool Same(
        SaveTruckParts one,
        SaveTruckParts other) =>
        SamePart(one.Chassis, other.Chassis)
        && SamePart(one.Cab, other.Cab)
        && SamePart(one.Engine, other.Engine)
        && SamePart(one.Transmission, other.Transmission)
        && one.Tyres.Count == other.Tyres.Count
        && one.Tyres.Zip(other.Tyres, (first, second) => first.Offset == second.Offset && SamePart(first.Path, second.Path)).All(same => same);

    private static bool SamePart(
        string? one,
        string? other) => one is null || other is null || string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private static string Letters(string? plate)
    {
        var letters = new StringBuilder();
        var isLook = false;
        foreach (var c in plate ?? "")
        {
            if (c == '|')
            {
                break;
            }

            if (c is '<' or '>')
            {
                isLook = c == '<';
            }
            else if (!isLook && char.IsLetterOrDigit(c))
            {
                letters.Append(char.ToUpperInvariant(c));
            }
        }

        return letters.ToString();
    }

    // Driving without a gap: nothing can have been changed in it. Before is the last row before it.
    private sealed class Stretch(
        DateTime start,
        DateTime before)
    {
        public DateTime Start { get; } = start;

        public DateTime End { get; set; } = start;

        public DateTime Before { get; } = before;
    }

    private sealed class SeenSave(DriveSavedTruck saved)
    {
        public DriveSavedTruck Saved { get; } = saved;

        // When it was written, as far as the PC's clock can be believed.
        public DateTime At { get; set; } = saved.WrittenAt;
    }

    private sealed class SeenTruck(
        string id,
        string plate)
    {
        public string Id { get; } = id;

        public string Plate { get; } = plate;

        // As the telemetry last had it with all its values.
        public DriveTruck? Truck { get; set; }

        // Older saves have parts the truck no longer has.
        public DateTime CountsFrom { get; set; }

        public bool HadOtherParts(DriveTruck now) => Truck is not null && now.IsComplete && !Truck.SameParts(now);
    }

    // A save, and the time it speaks for: the stretch it was written in, or its own moment in a gap.
    private sealed class Evidence(
        SeenSave save,
        bool? plateMatches,
        Stretch? stretch)
    {
        public bool? PlateMatches { get; } = plateMatches;

        public DateTime At { get; } = save.At;

        public DateTime From { get; } = stretch?.Start ?? save.At;

        public DateTime To { get; } = stretch?.End ?? save.At;

        // No row is between this and From.
        public DateTime Before { get; } = stretch?.Before ?? save.At;

        public SaveTruckParts Parts => save.Saved.Truck.Parts;

        // Written while the drive drove, it is this truck's. In a pause of it, it can also be the truck driven before a quick job,
        // and at another time any truck of the model: then only the same plate says that it is this one.
        public bool Counts(
            DateTime startedAt,
            DateTime last) =>
            PlateMatches == true
            || (stretch is not null && From <= last && To >= startedAt)
            || (PlateMatches is null && At >= startedAt && At <= last);

        public DriveInfoParts Info(
            DateTime startedAt,
            bool isSure) => new()
        {
            Chassis = Parts.Chassis,
            Cab = Parts.Cab,
            Engine = Parts.Engine,
            Transmission = Parts.Transmission,
            Tyres = Parts.Tyres.Select(tyre => new DriveInfoTyre { Path = tyre.Path, Offset = tyre.Offset }).ToList(),
            Certainty = isSure ? DriveInfoParts.Sure : DriveInfoParts.Likely,
            PlateMatches = PlateMatches,
            Save = new DriveInfoSave
            {
                Slot = save.Saved.Slot,
                WrittenAt = save.Saved.WrittenAt,
                Time = Math.Round((save.Saved.WrittenAt - startedAt).TotalSeconds, 3),
                GameMinutes = save.Saved.Truck.GameMinutes,
            },
        };
    }
}
