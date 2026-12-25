using System;
using System.Linq;
using System.Text;
using DevDogs.TruckSimulator.Core.Jobs;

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
/// Decides whether a save's truck is the one of a drive, and how sure that is (docs/adr/ADR-0018). Telemetry names the model
/// only, and a company can have ten trucks of one model with other engines: a save counts when it was written while the
/// drive's truck drove, or, at another time, when the licence plate is the same.
/// </summary>
internal sealed class DriveTruckParts
{
    private bool _ownSavesOnly;

    /// <summary>Gets the parts the drive runs with, or <see langword="null"/> while no save says it.</summary>
    public DriveInfoParts? Known { get; private set; }

    /// <summary>Gets the parts the newest save of this truck has when they are others than <see cref="Known"/>.</summary>
    public DriveInfoParts? Others { get; private set; }

    /// <summary>
    /// The parts of a drive that goes on with the same truck where another one ended.
    /// </summary>
    /// <param name="before">What was known in the drive before.</param>
    /// <param name="startedAt">When the new drive starts, UTC.</param>
    /// <param name="afterPause">Whether the game was paused between the two, so the truck may have been in a workshop.</param>
    /// <returns>What is known at the start of the new one.</returns>
    public static DriveTruckParts Continued(
        DriveTruckParts before,
        DateTime startedAt,
        bool afterPause)
    {
        var parts = new DriveTruckParts();
        if ((before.Others ?? before.Known) is { Save: { } save } known)
        {
            parts.Known = new DriveInfoParts
            {
                Chassis = known.Chassis,
                Cab = known.Cab,
                Engine = known.Engine,
                Transmission = known.Transmission,
                Tyres = known.Tyres,
                Certainty = afterPause ? DriveInfoParts.Likely : known.Certainty,
                PlateMatches = known.PlateMatches,
                Save = new DriveInfoSave
                {
                    Slot = save.Slot,
                    WrittenAt = save.WrittenAt,
                    Time = SecondsBetween(startedAt, save.WrittenAt ?? startedAt),
                    GameMinutes = save.GameMinutes,
                },
            };
        }

        return parts;
    }

    /// <summary>
    /// The parts of a drive that starts because the telemetry shows other parts: a save from before it has the old ones.
    /// </summary>
    /// <returns>Nothing known, and only saves from the drive's start on count.</returns>
    public static DriveTruckParts Changed() => new() { _ownSavesOnly = true };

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
    /// Looks at the profile's newest save.
    /// </summary>
    /// <param name="saved">The save's truck, or <see langword="null"/> when there is none.</param>
    /// <param name="truckId">The drive's truck, for example <c>vehicle.volvo.fh_2021</c>.</param>
    /// <param name="plate">Its licence plate; empty when not known.</param>
    /// <param name="startedAt">When the drive started, UTC.</param>
    /// <param name="lastTime">The time of its last row.</param>
    public void Look(
        DriveSavedTruck? saved,
        string truckId,
        string plate,
        DateTime startedAt,
        double lastTime)
    {
        if (saved is not { Truck: { } truck }
            || !string.Equals(truckId, "vehicle." + truck.Model, StringComparison.OrdinalIgnoreCase)
            || truck.Parts is { Chassis: null, Cab: null, Engine: null, Transmission: null, Tyres.Count: 0 })
        {
            return;
        }

        var plateMatches = SamePlate(plate, truck.LicensePlate);
        var time = SecondsBetween(startedAt, saved.WrittenAt);
        var inDrive = time >= 0 && time <= lastTime;
        if (!inDrive && (plateMatches != true || (time < 0 && _ownSavesOnly)))
        {
            return;
        }

        var parts = new DriveInfoParts
        {
            Chassis = truck.Parts.Chassis,
            Cab = truck.Parts.Cab,
            Engine = truck.Parts.Engine,
            Transmission = truck.Parts.Transmission,
            Tyres = truck.Parts.Tyres.Select(tyre => new DriveInfoTyre { Path = tyre.Path, Offset = tyre.Offset }).ToList(),
            Certainty = inDrive && plateMatches != false ? DriveInfoParts.Sure : DriveInfoParts.Likely,
            PlateMatches = plateMatches,
            Save = new DriveInfoSave
            {
                Slot = saved.Slot,
                WrittenAt = saved.WrittenAt,
                Time = time,
                GameMinutes = truck.GameMinutes,
            },
        };
        if (Known is null)
        {
            Known = parts;
            return;
        }

        if (!Same(Known, parts))
        {
            Others = parts;
            return;
        }

        Others = null;
        if (Known.Certainty != DriveInfoParts.Sure && (parts.Certainty == DriveInfoParts.Sure || (Known.Save!.Time < 0 && time >= 0 && plateMatches == true))) // not null: always set with the parts
        {
            // The same before the drive and after its last row is as good as in between.
            parts.Certainty = DriveInfoParts.Sure;
            Known = parts;
        }
    }

    /// <summary>
    /// Takes the newest save's parts for the drive's: it has no rows yet that could have run with others.
    /// </summary>
    public void TakeNewest()
    {
        Known = Others ?? Known;
        Others = null;
    }

    private static double SecondsBetween(
        DateTime start,
        DateTime end) => Math.Round((end - start).TotalSeconds, 3);

    // A part a save does not name says nothing.
    private static bool Same(
        DriveInfoParts one,
        DriveInfoParts other) =>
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
}
