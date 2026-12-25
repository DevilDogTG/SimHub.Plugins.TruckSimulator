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

    private readonly List<DriveSavedTruck> _saves = []; // the oldest first
    private readonly List<Stretch> _stretches = []; // the last ones, and before them those a save was written in
    private readonly List<SeenTruck> _trucks = [];
    private Stretch? _now;
    private DriveTruck? _truck; // of the drive now, or of the last one
    private DateTime _countsFrom; // older saves have parts the truck no longer had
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
    /// Forgets the saves and trucks of another game or profile.
    /// </summary>
    /// <param name="game">The game now.</param>
    /// <param name="profile">The profile now; <see langword="null"/> when not known, which says nothing.</param>
    public void Of(
        TruckGame game,
        DriveProfile? profile)
    {
        if ((_game is not null && _game != game)
            || (_profile is { } known && profile is not null && !(known.IsSame(profile) && known.IsSameFolder(profile))))
        {
            _saves.Clear();
            _trucks.Clear();
            _stretches.RemoveAll(stretch => stretch != _now);
            (_truck, _countsFrom, _profile) = (null, default, null);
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
        if (_saves.Count > MostOlderSaves)
        {
            _saves.RemoveRange(0, _saves.Count - MostOlderSaves);
            _stretches.RemoveAll(stretch => stretch != _now && stretch.End < _saves[0].WrittenAt);
        }

        Follow(row, Note(truck, row.Utc) || IsAfterGap(row));
    }

    /// <summary>
    /// The drive goes on with this row.
    /// </summary>
    /// <param name="row">The row.</param>
    public void Add(DriveRow row) => Follow(row, IsAfterGap(row));

    /// <summary>
    /// The truck of the running drive is known better now: its values were not filled yet, or its licence plate was missing.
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
        if (saved is null || saved.Truck.Parts is { Chassis: null, Cab: null, Engine: null, Transmission: null, Tyres.Count: 0 })
        {
            return;
        }

        var place = _saves.FindLastIndex(known => known.WrittenAt <= saved.WrittenAt);
        if (place < 0 || _saves[place].WrittenAt != saved.WrittenAt)
        {
            _saves.Insert(place + 1, saved);
        }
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
        foreach (var saved in _saves)
        {
            if (saved.WrittenAt < _countsFrom || !string.Equals(truckId, "vehicle." + saved.Truck.Model, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var stretch = _stretches.Find(stretch => stretch.Start <= saved.WrittenAt && saved.WrittenAt <= stretch.End);
            var found = new Evidence(saved, SamePlate(plate, saved.Truck.LicensePlate), stretch?.Start ?? saved.WrittenAt, stretch?.End ?? saved.WrittenAt);

            // Written while the drive drove, it is this truck's. In a pause of it, it can also be the truck driven before a
            // quick job, and at another time any truck of the model: then only the same plate says that it is this one.
            var isDriven = stretch is not null && found.From <= last && found.To >= startedAt;
            var isInside = saved.WrittenAt >= startedAt && saved.WrittenAt <= last;
            if (!isDriven && found.PlateMatches != true && !(isInside && found.PlateMatches is null))
            {
                continue;
            }

            if (known is null)
            {
                // After a change the telemetry showed, a save has the parts from after it.
                known = changedAfter is not null && saved.WrittenAt > last ? null : found;
            }
            else if (Same(known.Saved.Truck.Parts, saved.Truck.Parts))
            {
                known = found.With(known);
                others = null;
            }
            else if (found.From <= startedAt)
            {
                // Every row of the drive so far is on this save's side of the last change: the older one was from before it.
                known = found;
                others = null;
            }
            else
            {
                others = found;
            }
        }

        return (
            known?.Info(startedAt, known.ProvenFrom <= startedAt && known.ProvenTo >= last),
            others?.Info(startedAt, others.ProvenFrom <= last && others.ProvenTo >= last));
    }

    // Remembers what the telemetry says of a truck. True when it is another one, or has other parts, than before.
    private bool Note(
        DriveTruck truck,
        DateTime since)
    {
        var before = _truck;
        var isOther = before is null
            || !string.Equals(before.Id, truck.Id, StringComparison.Ordinal)
            || SamePlate(before.LicensePlate, truck.LicensePlate) == false;
        var plate = Letters(truck.LicensePlate);
        var seen = _trucks.Find(known => known.Id == truck.Id && known.Plate == plate);
        if (seen is null)
        {
            seen = new SeenTruck(truck.Id, plate);
            _trucks.Add(seen);
        }

        var isChanged = (!isOther && HasOtherParts(before, truck)) || HasOtherParts(seen.Truck, truck);
        _countsFrom = isChanged ? since : isOther || seen.CountsFrom > _countsFrom ? seen.CountsFrom : _countsFrom;
        seen.CountsFrom = _countsFrom;
        seen.Truck = truck.IsComplete ? truck : seen.Truck;
        if (isOther)
        {
            _truck = truck;
        }
        else
        {
            // Values that are missing for a moment are not forgotten.
            _truck = (truck.IsComplete ? truck : before!) with { LicensePlate = plate.Length > 0 ? truck.LicensePlate : before!.LicensePlate }; // not null: not another truck
        }

        return isOther || isChanged;
    }

    private void Follow(
        DriveRow row,
        bool isNewStretch)
    {
        if (_now is null || isNewStretch)
        {
            _now = new Stretch(row.Utc, _now?.End ?? row.Utc);
            _stretches.Add(_now);

            // A stretch without a save in it proves nothing.
            var old = _stretches.Count - 1 - StretchesKept;
            if (old >= 0 && !_saves.Exists(saved => saved.WrittenAt >= _stretches[old].Start && saved.WrittenAt <= _stretches[old].End))
            {
                _stretches.RemoveAt(old);
            }
        }

        _now.End = row.Utc;
        _lastGameTimestamp = row.GameTimestamp > 0 ? row.GameTimestamp : _lastGameTimestamp;
    }

    // The game's own clock starts over when a save is loaded. The PC's clock can be set.
    private bool IsAfterGap(DriveRow row) =>
        _now is not { } now
        || (row.GameTimestamp > 0 && row.GameTimestamp < _lastGameTimestamp)
        || (row.Utc - now.End).TotalSeconds is < 0 or > ShortestGap;

    private static bool HasOtherParts(
        DriveTruck? before,
        DriveTruck now) => before is { IsComplete: true } && now.IsComplete && !before.SameParts(now);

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

    private sealed class SeenTruck(
        string id,
        string plate)
    {
        public string Id { get; } = id;

        public string Plate { get; } = plate;

        public DriveTruck? Truck { get; set; }

        public DateTime CountsFrom { get; set; }
    }

    // A save, and the time it speaks for. With another plate than the telemetry's it proves nothing.
    private sealed class Evidence(
        DriveSavedTruck saved,
        bool? plateMatches,
        DateTime from,
        DateTime to)
    {
        public DriveSavedTruck Saved { get; } = saved;

        public bool? PlateMatches { get; } = plateMatches;

        public DateTime From { get; } = from;

        public DateTime To { get; } = to;

        public DateTime ProvenFrom { get; private set; } = plateMatches == false ? DateTime.MaxValue : from;

        public DateTime ProvenTo { get; private set; } = plateMatches == false ? DateTime.MinValue : to;

        // Two saves with the same parts prove what is between them too.
        public Evidence With(Evidence earlier)
        {
            ProvenFrom = earlier.ProvenFrom < ProvenFrom ? earlier.ProvenFrom : ProvenFrom;
            ProvenTo = earlier.ProvenTo > ProvenTo ? earlier.ProvenTo : ProvenTo;
            return this;
        }

        public DriveInfoParts Info(
            DateTime startedAt,
            bool isSure)
        {
            var parts = Saved.Truck.Parts;
            return new DriveInfoParts
            {
                Chassis = parts.Chassis,
                Cab = parts.Cab,
                Engine = parts.Engine,
                Transmission = parts.Transmission,
                Tyres = parts.Tyres.Select(tyre => new DriveInfoTyre { Path = tyre.Path, Offset = tyre.Offset }).ToList(),
                Certainty = isSure ? DriveInfoParts.Sure : DriveInfoParts.Likely,
                PlateMatches = PlateMatches,
                Save = new DriveInfoSave
                {
                    Slot = Saved.Slot,
                    WrittenAt = Saved.WrittenAt,
                    Time = Math.Round((Saved.WrittenAt - startedAt).TotalSeconds, 3),
                    GameMinutes = Saved.Truck.GameMinutes,
                },
            };
        }
    }
}
