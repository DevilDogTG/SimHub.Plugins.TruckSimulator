using System;
using System.Globalization;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// What the plugin's page says of drives.
/// </summary>
public static class DriveText
{
    /// <summary>
    /// A truck's name for the page.
    /// </summary>
    /// <param name="brand">The brand's name.</param>
    /// <param name="name">The model's name.</param>
    /// <param name="id">The game's id, used when the game gives no name.</param>
    /// <returns>For example <c>Scania R 2016</c>.</returns>
    public static string Truck(
        string? brand,
        string? name,
        string? id)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.IsNullOrWhiteSpace(id) ? "Unknown truck" : id!; // not null: checked just before
        }

        return string.IsNullOrWhiteSpace(brand) || name!.StartsWith(brand, StringComparison.OrdinalIgnoreCase) // not null: checked above
            ? name!
            : brand + " " + name;
    }

    /// <summary>
    /// A drive's length.
    /// </summary>
    /// <param name="seconds">The seconds driven.</param>
    /// <returns>For example <c>1 h 05 min</c> or <c>12 min</c>.</returns>
    public static string Length(double seconds)
    {
        var minutes = (long)Math.Floor(Math.Max(0, seconds) / 60);
        return minutes >= 60
            ? string.Format(CultureInfo.InvariantCulture, "{0} h {1:00} min", minutes / 60, minutes % 60)
            : string.Format(CultureInfo.InvariantCulture, "{0} min", minutes);
    }

    /// <summary>
    /// A running drive's length, to the second.
    /// </summary>
    /// <param name="seconds">The seconds driven.</param>
    /// <returns>For example <c>1:05:09</c> or <c>0:42</c>.</returns>
    public static string Clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Floor(Math.Max(0, seconds)));
        return time.TotalHours >= 1
            ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", (long)time.TotalHours, time.Minutes, time.Seconds)
            : string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}", time.Minutes, time.Seconds);
    }

    /// <summary>
    /// A distance.
    /// </summary>
    /// <param name="kilometres">The kilometres.</param>
    /// <returns>For example <c>84.2 km</c>.</returns>
    public static string Distance(double kilometres) => kilometres.ToString("0.0", CultureInfo.InvariantCulture) + " km";

    /// <summary>
    /// A size on disk.
    /// </summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>For example <c>14.3 MB</c>.</returns>
    public static string Size(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => (bytes / (1024d * 1024 * 1024)).ToString("0.00", CultureInfo.InvariantCulture) + " GB",
        >= 1024 * 1024 => (bytes / (1024d * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
        >= 1024 => (bytes / 1024d).ToString("0", CultureInfo.InvariantCulture) + " KB",
        _ => bytes.ToString(CultureInfo.InvariantCulture) + " bytes",
    };

    /// <summary>
    /// A number of drives.
    /// </summary>
    /// <param name="count">The number.</param>
    /// <returns><c>1 drive</c>, <c>12 drives</c>.</returns>
    public static string Count(int count) => count == 1 ? "1 drive" : count.ToString(CultureInfo.InvariantCulture) + " drives";

    /// <summary>
    /// A number of marked moments.
    /// </summary>
    /// <param name="count">The number.</param>
    /// <returns><c>1 mark</c>, <c>12 marks</c>.</returns>
    public static string Marks(int count) => count == 1 ? "1 mark" : count.ToString(CultureInfo.InvariantCulture) + " marks";

    /// <summary>
    /// The status line of the History tab.
    /// </summary>
    /// <param name="status">The recorder's state.</param>
    /// <returns>The line.</returns>
    public static string Status(DriveStatus status)
    {
        switch (status.Stage)
        {
            case DriveStage.Off:
                return "Off. No drive is recorded.";
            case DriveStage.Waiting:
                return "On. Waiting for a drive in ETS2 or ATS.";
            case DriveStage.Failed:
                return "Writing failed, trying again in a few minutes: " + status.Error;
        }

        var drive = $"{status.Game}, {status.Profile ?? "unknown profile"}, {status.Truck}: "
            + $"{Clock(status.DrivingSeconds)}, {Distance(status.Metres / 1000)}, "
            + $"{status.Rows.ToString(CultureInfo.InvariantCulture)} rows, {status.Dropped.ToString(CultureInfo.InvariantCulture)} dropped"
            + (status.Marks > 0 ? ", " + Marks(status.Marks) : "");
        return (status.Stage, status.Paused) switch
        {
            (DriveStage.Starting, _) => $"Started {drive}. Kept from the first minute of driving on.",
            (_, true) => $"Paused {drive}.",
            _ => $"Recording {drive}.",
        };
    }

    /// <summary>
    /// Why a drive ended.
    /// </summary>
    /// <param name="reason">One of <see cref="DriveEnds"/>, or <see langword="null"/>.</param>
    /// <returns>A short text; an unknown reason as it is.</returns>
    public static string End(string? reason) => reason switch
    {
        null or "" => "Not closed",
        DriveEnds.GameClosed => "Game closed",
        DriveEnds.NoData => "Game sent no data",
        DriveEnds.ProfileChanged => "Profile changed",
        DriveEnds.TruckChanged => "Truck changed",
        DriveEnds.OptionsChanged => "Game options changed",
        DriveEnds.ModsChanged => "Mods changed",
        DriveEnds.NewDrive => "New drive started",
        DriveEnds.SwitchedOff => "History switched off",
        DriveEnds.SimHubClosed => "SimHub closed",
        DriveEnds.WriteFailed => "Writing failed",
        DriveEnds.Interrupted => "Cut off by a crash",
        _ => reason,
    };
}
