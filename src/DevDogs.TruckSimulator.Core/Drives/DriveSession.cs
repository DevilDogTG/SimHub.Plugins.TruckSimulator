using System;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Decides where one drive ends and the next starts (docs/adr/ADR-0018), and has it written. A drive ends when the game
/// closes or sends nothing for a long time, when the profile or the truck changes, or when the player says so; a pause, a
/// loading screen, a teleport and a ferry stay inside it. Used by one thread at a time.
/// </summary>
/// <param name="options">How drives are recorded.</param>
public sealed class DriveSession(DriveOptions options)
{
    // The game can report a truck's values half filled for a moment, so on the road a change must last to count.
    private const double PartsSettleSeconds = 3;
    private const double GameCheckSeconds = 2;

    private DriveWriter? _drive;
    private double _partsChangedAt = double.NaN;
    private double _gameCheckedAt = double.NegativeInfinity;
    private double _failedAt = double.NaN;
    private string? _error;

    /// <summary>Gets a value indicating whether there is a drive now.</summary>
    public bool HasDrive => _drive is not null;

    /// <summary>
    /// Adds a row: ends the drive it no longer belongs to, starts one when there is none, and writes it.
    /// </summary>
    /// <param name="row">The row; not kept.</param>
    public void Add(DriveRow row)
    {
        if (row.Truck is not { Id.Length: > 0 } truck)
        {
            return;
        }

        if (!double.IsNaN(_failedAt))
        {
            if (row.Clock - _failedAt < options.RetrySeconds && !row.StartsNewDrive)
            {
                return;
            }

            _failedAt = double.NaN;
            _error = null;
        }

        if (_drive is { } drive && EndedBy(drive, row, truck) is { } reason)
        {
            End(reason, row.Clock);
            if (!double.IsNaN(_failedAt))
            {
                return;
            }
        }

        if (_drive is null)
        {
            _drive = new DriveWriter(options, row, truck);
            _partsChangedAt = double.NaN;

            // What happened before the drive is not part of it.
            row.AfterPause = false;
            row.DroppedBefore = 0;
        }

        Guard(row.Clock, () => _drive.Add(row));
    }

    /// <summary>
    /// Ends a drive whose game closed or went silent, and writes what waited long enough. Called about twice a second, with
    /// or without rows.
    /// </summary>
    /// <param name="clock">The time on the rows' clock.</param>
    /// <param name="lastContact">When SimHub last reported the game running, paused or not, on the same clock.</param>
    public void Tick(
        double clock,
        double lastContact)
    {
        if (_drive is not { } drive)
        {
            return;
        }

        var silence = clock - Math.Max(lastContact, drive.LastClock);
        if (silence >= options.LongestSilence)
        {
            End(DriveEnds.NoData, clock);
            return;
        }

        if (silence >= options.SilenceSeconds && clock - _gameCheckedAt >= GameCheckSeconds)
        {
            _gameCheckedAt = clock;
            if (!options.GameRuns(drive.Game))
            {
                End(DriveEnds.GameClosed, clock);
                return;
            }
        }

        Guard(clock, () => drive.Tick(clock));
    }

    /// <summary>
    /// Ends the drive, if there is one. A drive too short to keep leaves nothing.
    /// </summary>
    /// <param name="reason">Why, one of <see cref="DriveEnds"/>.</param>
    /// <param name="clock">The time on the rows' clock.</param>
    public void End(
        string reason,
        double clock)
    {
        if (_drive is not { } drive)
        {
            return;
        }

        Guard(clock, () =>
        {
            var kept = drive.Close(reason);
            _drive = null;
            options.Log(kept
                ? $"drive history: drive ended ({reason}), {drive.Rows} rows, {drive.Dropped} dropped: {drive.InfoPath}"
                : $"drive history: a drive of {drive.Stats.DrivingSeconds:0} s is too short to keep ({reason})");
        });
    }

    /// <summary>
    /// Forgets a failure, so the next row starts a drive: the player switched the history off and on again.
    /// </summary>
    public void ForgetFailure()
    {
        _failedAt = double.NaN;
        _error = null;
    }

    /// <summary>
    /// The state, for the plugin's page.
    /// </summary>
    /// <param name="clock">The time on the rows' clock.</param>
    /// <returns>The state.</returns>
    public DriveStatus Status(double clock)
    {
        if (_drive is not { } drive)
        {
            return double.IsNaN(_failedAt)
                ? new DriveStatus(DriveStage.Waiting)
                : new DriveStatus(DriveStage.Failed) { Error = _error };
        }

        return new DriveStatus(drive.InfoPath is null ? DriveStage.Starting : DriveStage.Recording)
        {
            Paused = clock - drive.LastClock > 1.5,
            Game = DriveFolders.GameName(drive.Game),
            Profile = drive.Profile?.Name,
            Truck = DriveText.Truck(drive.Truck.Brand, drive.Truck.Name, drive.Truck.Id),
            DrivingSeconds = drive.Stats.DrivingSeconds,
            Metres = drive.Stats.Metres,
            Rows = drive.Rows,
            Dropped = drive.Dropped,
            InfoPath = drive.InfoPath,
        };
    }

    private string? EndedBy(
        DriveWriter drive,
        DriveRow row,
        DriveTruck truck)
    {
        if (row.StartsNewDrive)
        {
            return DriveEnds.NewDrive;
        }

        if (row.Game != drive.Game)
        {
            return DriveEnds.GameClosed;
        }

        if (row.Profile is { } profile && !ReferenceEquals(profile, drive.Profile))
        {
            // The log names the profile a moment after the first data; until the folder is made it is not too late.
            if (drive.Profile is null ? drive.InfoPath is null : SameProfile(drive.Profile, profile))
            {
                drive.Profile = profile;
            }
            else
            {
                return DriveEnds.ProfileChanged;
            }
        }

        if (!string.Equals(truck.Id, drive.Truck.Id, StringComparison.Ordinal))
        {
            return DriveEnds.TruckChanged;
        }

        if (ReferenceEquals(truck, drive.Truck) || !truck.IsComplete)
        {
            return null;
        }

        if (!drive.Truck.IsComplete || drive.Truck.SameParts(truck))
        {
            drive.Truck = truck;
            _partsChangedAt = double.NaN;
            return null;
        }

        // Other wheels, gearbox or axle in the same truck: a workshop. The game was paused there, so the change shows on
        // the first row after it.
        if (double.IsNaN(_partsChangedAt))
        {
            _partsChangedAt = row.Clock;
        }

        return row.AfterPause || row.Clock - _partsChangedAt >= PartsSettleSeconds ? DriveEnds.TruckChanged : null;
    }

    private static bool SameProfile(
        DriveProfile known,
        DriveProfile now) =>
        string.Equals(known.Name, now.Name, StringComparison.Ordinal)
        && (known.Storage == now.Storage || known.Storage == ProfileStorage.Unknown || now.Storage == ProfileStorage.Unknown);

    // Whatever goes wrong with a drive ends that drive only: the files are closed as far as they are whole, and the next
    // drive is tried later rather than at once, so a full disk does not fill with stubs.
    private void Guard(
        double clock,
        Action write)
    {
        try
        {
            write();
        }
        catch (Exception ex)
        {
            var drive = _drive;
            _drive = null;
            _failedAt = clock;
            _error = ex.Message;
            options.Log($"drive history: writing failed, trying again in {options.RetrySeconds / 60:0} minutes: {ex.GetType().Name}: {ex.Message}");
            drive?.Abandon();
        }
    }
}
