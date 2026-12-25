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
/// save proves the parts for every row of the stretch it was written in, and nothing for the other side of a gap. The saves
/// are kept across drives. Times are on the rows' clock, which nobody can set back. Used by one thread at a time.
/// </summary>
internal sealed class DriveTruckParts
{
    // No visit to a workshop and no loading of a save is shorter, but the game's stutter at an autosave is.
    private const double ShortestGap = 3;

    // What a new drive can still need of the time before it.
    private const int MostOlderSaves = 20;

    private readonly List<SeenSave> _saves = []; // the oldest first
    private readonly List<Stretch> _stretches = []; // of the drive; the first can have begun before it, the last goes on
    private readonly List<SeenTruck> _trucks = [];
    private SeenTruck? _truck; // of the drive now, or of the last one
    private double _startedAt;
    private DateTime _startedAtUtc;
    private DateTime? _clockZero; // the PC's time at 0 on the rows' clock, at the last look for a save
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
        var isNewStretch = Note(truck, row.Clock) || IsAfterGap(row);
        _saves.RemoveRange(0, Math.Max(0, _saves.Count - MostOlderSaves));
        _stretches.RemoveRange(0, isNewStretch ? _stretches.Count : _stretches.Count - 1);
        (_startedAt, _startedAtUtc) = (row.Clock, row.Utc);
        Follow(row, isNewStretch);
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
    public void Confirm(DriveTruck truck) => Note(truck, _startedAt);

    /// <summary>
    /// The last moment the drive's truck surely was the one the drive has, when a row shows another one or other parts: the
    /// change was made in the gap before the row, also when it is seen a few rows later.
    /// </summary>
    /// <param name="row">The row that shows it; not added yet.</param>
    /// <returns>The time of the last row before the change.</returns>
    public double LastBefore(DriveRow row) => _stretches[IsAfterGap(row) || _stretches.Count == 1 ? ^1 : ^2].End;

    /// <summary>
    /// Takes note of the profile's newest save.
    /// </summary>
    /// <param name="saved">The save's truck, or <see langword="null"/> when there is none.</param>
    /// <param name="clock">The time on the rows' clock.</param>
    /// <param name="now">The same moment on the PC's clock, UTC.</param>
    public void Saw(
        DriveSavedTruck? saved,
        double clock,
        DateTime now)
    {
        var zero = now.AddSeconds(-clock);
        var isClockSet = _clockZero is { } before && Math.Abs((zero - before).TotalSeconds) > ShortestGap;
        _clockZero = zero;
        if (saved is null
            || saved.Truck.Parts is { Chassis: null, Cab: null, Engine: null, Transmission: null, Tyres.Count: 0 }
            || _saves.Exists(known => known.Saved.WrittenAt == saved.WrittenAt))
        {
            return;
        }

        // The PC's clock was set since the last look, or since the save was written: nobody knows when it is from.
        var age = (now - saved.WrittenAt).TotalSeconds;
        var at = isClockSet || age < -ShortestGap ? double.NegativeInfinity : clock - Math.Max(0, age);

        // When a save is deleted, the newest one is one from before those seen.
        _saves.Insert(_saves.FindLastIndex(known => known.At <= at) + 1, new SeenSave(saved, at));
    }

    /// <summary>
    /// Whether a row is from after every save seen. It is not when rows still wait for the disk.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <returns><see langword="false"/> when a save was written later.</returns>
    public bool IsAfterSaves(DriveRow row) => _saves.Count == 0 || row.Clock >= _saves[^1].At;

    /// <summary>
    /// The parts of the running drive, or of the one that ends.
    /// </summary>
    /// <param name="truckId">The drive's truck, for example <c>vehicle.volvo.fh_2021</c>.</param>
    /// <param name="plate">Its licence plate; empty when not known.</param>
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
        double? changedAfter)
    {
        var last = changedAfter ?? _stretches[^1].End;
        var all = _saves
            .Where(save => !(save.At < _truck?.CountsFrom)
                && string.Equals(truckId, "vehicle." + save.Saved.Truck.Model, StringComparison.OrdinalIgnoreCase))
            .Select(save => new Evidence(
                save,
                SamePlate(plate, save.Saved.Truck.LicensePlate),
                _stretches.Find(stretch => stretch.Start <= save.At && save.At <= stretch.End)))
            .Where(evidence => evidence.Counts(_startedAt, last))
            .ToList();
        Evidence? known = null;
        Evidence? others = null;
        foreach (var found in all)
        {
            if (known is null)
            {
                // After a change the telemetry showed, it can be from the other side of it.
                known = changedAfter is null || found.At <= last ? found : null;
            }
            else if (Same(known.Parts, found.Parts) || found.From <= _startedAt)
            {
                // The same again, or others that the drive had from its first row on: then the older save was from before a change
                // made before the drive.
                (known, others) = (found, null);
            }
            else
            {
                others = found;
            }
        }

        if (others is not null && changedAfter is null && known!.To < _startedAt)
        {
            // The save from before the drive proves none of its rows, and a later one has other parts: the change can have been made
            // on either side of the drive's start. When the telemetry showed a change, it was made after the drive.
            known = null;
        }

        return (
            known is null ? null : Info(known, Proven(all, known.Parts), isWholeDrive: true),
            others is null ? null : Info(others, Proven(all, others.Parts), isWholeDrive: false));
    }

    // The stretches that surely ran with these parts: a save was written in them, and none with others.
    private List<Stretch> Proven(
        List<Evidence> all,
        SaveTruckParts parts) =>
        _stretches.FindAll(stretch =>
        {
            var inIt = all.FindAll(evidence => evidence.Stretch == stretch && evidence.PlateMatches != false);
            return inIt.Count > 0 && inIt.TrueForAll(evidence => Same(evidence.Parts, parts));
        });

    // Parts that others came after are asked for the whole drive, the later ones for its last row.
    private DriveInfoParts Info(
        Evidence evidence,
        List<Stretch> proven,
        bool isWholeDrive)
    {
        var (saved, parts) = (evidence.Saved, evidence.Parts);
        var isSure = isWholeDrive ? proven.Count == _stretches.Count : proven.Contains(_stretches[^1]);
        return new DriveInfoParts
        {
            Chassis = parts.Chassis,
            Cab = parts.Cab,
            Engine = parts.Engine,
            Transmission = parts.Transmission,
            Tyres = parts.Tyres.Select(tyre => new DriveInfoTyre { Path = tyre.Path, Offset = tyre.Offset }).ToList(),
            Certainty = isSure ? DriveInfoParts.Sure : DriveInfoParts.Likely,
            Proven = proven
                .Select(stretch => new[] { Math.Round(Math.Max(0, stretch.Start - _startedAt), 3), Math.Round(stretch.End - _startedAt, 3) })
                .ToList(),
            PlateMatches = evidence.PlateMatches,
            Save = new DriveInfoSave
            {
                Slot = saved.Slot,
                WrittenAt = saved.WrittenAt,
                Time = Math.Round((saved.WrittenAt - _startedAtUtc).TotalSeconds, 3),
                GameMinutes = saved.Truck.GameMinutes,
            },
        };
    }

    // Remembers what the telemetry says of a truck. True when it is another one, or has other parts, than before.
    private bool Note(
        DriveTruck truck,
        double since)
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
        if (isNewStretch)
        {
            _stretches.Add(new Stretch(row.Clock));
        }

        _stretches[^1].End = row.Clock;
        _lastGameTimestamp = row.GameTimestamp;
    }

    // Also when a save was loaded in a moment: the game's own clock starts over then.
    private bool IsAfterGap(DriveRow row) =>
        _stretches.Count == 0
        || row.GameTimestamp < _lastGameTimestamp
        || row.Clock - _stretches[^1].End > ShortestGap;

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

    // Driving without a gap: nothing can have been changed in it.
    private sealed class Stretch(double start)
    {
        public double Start { get; } = start;

        public double End { get; set; } = start;
    }

    // A save and when it was written.
    private sealed record SeenSave(
        DriveSavedTruck Saved,
        double At);

    private sealed class SeenTruck(
        string id,
        string plate)
    {
        public string Id { get; } = id;

        public string Plate { get; } = plate;

        // As the telemetry last had it with all its values.
        public DriveTruck? Truck { get; set; }

        // Older saves have parts the truck no longer has.
        public double CountsFrom { get; set; } = double.NegativeInfinity;

        public bool HadOtherParts(DriveTruck now) => Truck is not null && now.IsComplete && !Truck.SameParts(now);
    }

    // A save, and the time it speaks for: the stretch it was written in, or its own moment in a gap.
    private sealed class Evidence(
        SeenSave save,
        bool? plateMatches,
        Stretch? stretch)
    {
        public DriveSavedTruck Saved => save.Saved;

        public SaveTruckParts Parts => save.Saved.Truck.Parts;

        public bool? PlateMatches { get; } = plateMatches;

        public Stretch? Stretch { get; } = stretch;

        public double At => save.At;

        public double From => Stretch?.Start ?? At;

        public double To => Stretch?.End ?? At;

        // Written while the drive drove, it is this truck's. In a pause of it, it can also be the truck driven before a quick job,
        // and at another time any truck of the model: then only the same plate says that it is this one.
        public bool Counts(
            double startedAt,
            double last) =>
            PlateMatches == true
            || (Stretch is not null && From <= last)
            || (PlateMatches is null && At >= startedAt && At <= last);
    }
}
