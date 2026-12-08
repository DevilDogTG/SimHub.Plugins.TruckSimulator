namespace DevDogs.TruckSimulator.Core.Updates;

/// <summary>
/// What the plugin page says about updates, under its version line (docs/adr/ADR-0009).
/// </summary>
public static class UpdateNotice
{
    /// <summary>
    /// The notice for a status, or <see langword="null"/> when there is nothing to say. A check the page started by itself
    /// says nothing unless it found a newer release; one the user asked for also reports "up to date" and failures.
    /// </summary>
    /// <param name="status">The update status.</param>
    /// <returns>The text.</returns>
    public static string? Text(UpdateStatus status)
    {
        var version = status.Release?.Version.ToString();
        return status.Stage switch
        {
            UpdateStage.Checking when status.Manual => "Checking for updates...",
            UpdateStage.UpToDate when status.Manual => $"You have the latest version ({status.Installed}).",
            UpdateStage.CheckFailed when status.Manual => $"Could not check for updates: {Sentence(status.Error)}",
            UpdateStage.Available => $"Version {version} is available."
                + (status.IsBreaking ? " It renames or removes properties, so dashboards made for this version may need changes." : "")
                + (status.CannotInstallReason is { } reason ? $" It cannot be installed from here ({reason}): download it from the release page." : ""),
            UpdateStage.Installing => $"Installing version {version}...",
            UpdateStage.Installed => $"Version {version} is installed. Restart SimHub to start using it.",
            UpdateStage.InstallFailed => $"Could not install version {version}: {Sentence(status.Error)}",
            _ => null,
        };
    }

    /// <summary>The text with one full stop at the end.</summary>
    private static string Sentence(string? text) => (text ?? "unknown error").TrimEnd('.', ' ') + ".";
}
