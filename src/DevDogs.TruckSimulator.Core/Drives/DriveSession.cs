using System;
using System.Collections.Generic;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Decides where one drive ends and the next starts (docs/adr/ADR-0018), and has it written. A drive ends when the game
/// closes or sends nothing for a long time, when the profile, the truck, a game option or the mods change, or when the player
/// says so; a pause, a loading screen, a teleport and a ferry stay inside it. Used by one thread at a time.
/// </summary>
/// <param name="options">How drives are recorded.</param>
public sealed class DriveSession(DriveOptions options)
{
    // The game can report a truck's values half filled for a moment, so on the road a change must last to count.
    private const double PartsSettleSeconds = 3;
    private const double GameCheckSeconds = 2;

    // Drives whose rows are safe, but whose information file was in use when they ended.
    private readonly List<DriveWriter> _unwritten = [];

    // What the game's saves say of the trucks driven.
    private readonly DriveTruckParts _parts = new();

    private DriveWriter? _drive;
    private string? _setupChange; // why the drive ends at its next row
    private bool _setupFailed;
    private double _setupReadAt = double.NegativeInfinity;
    private double _unwrittenTriedAt = double.NegativeInfinity;
    private double _partsChangedAt = double.NaN;
    private double _gameCheckedAt = double.NegativeInfinity;
    private double _failedAt = double.NaN;
    private string? _error;

    /// <summary>Gets a value indicating whether there is a drive now.</summary>
    public bool HasDrive => _drive is not null;

    /// <summary>Gets a value indicating whether <see cref="Tick"/> has something to do: a drive, or an ended one to finish.</summary>
    public bool HasWork => HasDrive || _unwritten.Count > 0;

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

        if (_drive is { } drive)
        {
            if (row.AfterPause)
            {
                LookAtSetup(drive, row.Clock, afterPause: true);
            }

            // Rows that waited for the disk are older than what was found meanwhile: a save ends the drive at its own time.
            var setupChange = _parts.IsAfterSaves(row) ? _setupChange : null;
            if ((EndedBy(drive, row, truck) ?? setupChange) is { } reason)
            {
                // Values that are not filled yet are others than the drive's: they do not say that the truck is still the same.
                End(reason, row.Clock, IsStillThis(drive, truck) ? null : _parts.LastBefore(row));
            }
        }

        if (_drive is null)
        {
            _parts.Of(row.Game, row.Profile);
            _parts.Start(row, truck);
            _drive = new DriveWriter(options, row, truck);
            _partsChangedAt = double.NaN;
            _setupFailed = false;
            StartWithSetup(_drive, row.Clock);

            // What happened before the drive is not part of it.
            row.AfterPause = false;
            row.DroppedBefore = 0;
        }
        else
        {
            _parts.Add(row);
        }

        Guard(row.Clock, () => _drive.Add(row));
    }

    /// <summary>
    /// Marks a moment in the drive for the player. Without a drive there is nothing to mark.
    /// </summary>
    /// <param name="clock">The time of it on the rows' clock.</param>
    public void Mark(double clock)
    {
        if (_drive is { } drive)
        {
            Guard(clock, () => drive.Mark(clock));
        }
        else
        {
            options.Log("drive history: no drive to mark a moment in");
        }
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
        if (clock - _unwrittenTriedAt >= options.InUseSeconds)
        {
            _unwrittenTriedAt = clock;
            WriteRest();
        }

        if (_drive is not { } drive)
        {
            return;
        }

        LookAtSetup(drive, clock, afterPause: false);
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
        double clock) => End(reason, clock, truckChangedAfter: null);

    // The time is the last one before the telemetry showed another truck, or other parts.
    private void End(
        string reason,
        double clock,
        double? truckChangedAfter)
    {
        if (_drive is not { } drive)
        {
            return;
        }

        // Whatever goes wrong here, the next drive starts with the next row.
        _drive = null;
        try
        {
            var changedOptions = ChangedAtTheEnd(drive, reason, clock);
            drive.Parts = PartsOf(drive, truckChangedAfter);
            var kept = drive.Close(reason, changedOptions);
            options.Log(kept
                ? $"drive history: drive ended ({reason}), {drive.Rows} rows, {drive.Dropped} dropped: {drive.InfoPath}"
                : $"drive history: a drive of {drive.Stats.DrivingSeconds:0} s is too short to keep ({reason})");
            if (kept && drive.WriteLast() is { } error)
            {
                _unwritten.Add(drive);
                _unwrittenTriedAt = clock;
                options.Log($"drive history: {drive.InfoPath} is in use, trying again until it can be written: {error}");
            }
        }
        catch (Exception ex)
        {
            options.Log($"drive history: closing a drive failed: {ex.GetType().Name}: {ex.Message}");
            drive.Abandon();
        }
    }

    /// <summary>
    /// Ends the drive because SimHub closes, and tries a last time to write what waits for a file in use. What cannot be
    /// written now either is closed at the next start.
    /// </summary>
    /// <param name="clock">The time on the rows' clock.</param>
    public void Stop(double clock)
    {
        End(DriveEnds.SimHubClosed, clock);
        WriteRest();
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
            Marks = drive.Marks,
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
            if (drive.Profile is null ? drive.InfoPath is null : drive.Profile.IsSame(profile))
            {
                // The same profile is named again after a loading screen. That says nothing new about the rows so far, so what
                // changed since the drive's start still ends it.
                var isNews = drive.Profile is not { } known
                    || (profile.Folder is not null && !string.Equals(profile.Folder, known.Folder, StringComparison.OrdinalIgnoreCase));
                drive.Profile = profile.Folder is null && drive.Profile?.Folder is { } folder ? profile with { Folder = folder } : profile;
                if (isNews && drive.InfoPath is null)
                {
                    // Now it is known whose options, mods and saves these are.
                    _parts.Of(row.Game, drive.Profile);
                    _parts.Confirm(drive.Truck with { LicensePlate = drive.LicensePlate });
                    StartWithSetup(drive, row.Clock);
                }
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

        if (IsStillThis(drive, truck))
        {
            _parts.Confirm(truck);
            drive.Truck = truck;
            drive.LicensePlate = truck.LicensePlate.Length > 0 ? truck.LicensePlate : drive.LicensePlate;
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

    // Whether the telemetry says nothing against it being the drive's truck, with the parts it had. Ten trucks of one model can
    // have the same wheels and gears, but not the same plate.
    private static bool IsStillThis(
        DriveWriter drive,
        DriveTruck truck) =>
        string.Equals(truck.Id, drive.Truck.Id, StringComparison.Ordinal)
        && DriveTruckParts.SamePlate(drive.LicensePlate, truck.LicensePlate) != false
        && (!drive.Truck.IsComplete || drive.Truck.SameParts(truck));

    private (DriveInfoParts? Known, DriveInfoParts? Others) PartsOf(
        DriveWriter drive,
        double? truckChangedAfter = null) => _parts.Find(drive.Truck.Id, drive.LicensePlate, truckChangedAfter);

    private void StartWithSetup(
        DriveWriter drive,
        double clock)
    {
        _setupReadAt = clock;
        _setupChange = null;
        if (SetupNow(drive) is { } now)
        {
            drive.Setup = now;
            _parts.Saw(now.SavedTruck, clock, options.Now());
        }

        drive.Parts = PartsOf(drive);
    }

    private void LookAtSetup(
        DriveWriter drive,
        double clock,
        bool afterPause)
    {
        if (!afterPause && clock - _setupReadAt < options.SetupSeconds)
        {
            return;
        }

        _setupReadAt = clock;

        // After a pause at once: the player may have closed the options a moment ago, and the row that waits is already driven
        // with them. A file caught half written says less, not something else.
        if ((afterPause ? SetupNow(drive) : ReadSetup(drive, afterPause: false)) is not { } now)
        {
            return;
        }

        _parts.Saw(now.SavedTruck, clock, options.Now());
        drive.Parts = PartsOf(drive);
        _setupChange = drive.Setup.EndedBy(now);
        if (_setupChange is null)
        {
            drive.Setup = drive.Setup.With(now);

            // An engine changed in the workshop: the telemetry does not show it, the next save does.
            _setupChange = drive.Parts.Others is null ? null : DriveEnds.TruckChanged;
        }
    }

    // The game may write its options only as it closes, and saves then too. When something changed is not known then, but that
    // it did is.
    private IReadOnlyDictionary<string, string>? ChangedAtTheEnd(
        DriveWriter drive,
        string reason,
        double clock)
    {
        if (drive.InfoPath is null || reason is DriveEnds.OptionsChanged or DriveEnds.ModsChanged || SetupNow(drive) is not { } now)
        {
            return null;
        }

        _parts.Saw(now.SavedTruck, clock, options.Now());
        return drive.Setup.ChangedOptions(now);
    }

    // Twice, because a file that changed counts from the second look on.
    private DriveSetup? SetupNow(DriveWriter drive)
    {
        ReadSetup(drive, afterPause: false);
        return ReadSetup(drive, afterPause: true);
    }

    private DriveSetup? ReadSetup(
        DriveWriter drive,
        bool afterPause)
    {
        try
        {
            return options.Setup(drive.Game, drive.Profile, afterPause);
        }
        catch (Exception ex)
        {
            // The mods and options are worth having, not worth losing the drive for.
            if (!_setupFailed)
            {
                _setupFailed = true;
                options.Log($"drive history: the mods and options could not be read: {ex.GetType().Name}: {ex.Message}");
            }

            return null;
        }
    }

    private void WriteRest() =>
        _unwritten.RemoveAll(drive =>
        {
            var written = drive.WriteLast() is null;
            if (written)
            {
                options.Log($"drive history: {drive.InfoPath} is written now");
            }

            return written;
        });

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
