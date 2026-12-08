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
        var name = status.Release is { } release ? Name(release) : "";
        return status.Stage switch
        {
            UpdateStage.Checking when status.Manual => "Checking for updates...",
            UpdateStage.UpToDate when status.Manual && status.Channel == UpdateChannel.Stable && status.Installed.IsPreRelease =>
                $"You have pre-release {status.Installed}. No release is newer yet; the first one that is will be offered here.",
            UpdateStage.UpToDate when status.Manual => $"You have the latest version ({status.Installed}).",
            UpdateStage.CheckFailed when status.Manual => $"Could not check for updates: {Sentence(status.Error)}",
            UpdateStage.Available => $"{Capitalised(name)} is available."
                + (status.IsBreaking ? " It renames or removes properties, so dashboards made for this version may need changes." : "")
                + (status.CannotInstallReason is { } reason ? $" It cannot be installed from here ({reason}): download it from the release page." : ""),
            UpdateStage.Installing => $"Installing {name}...",
            UpdateStage.Installed => $"{Capitalised(name)} is installed. Restart SimHub to start using it.",
            UpdateStage.InstallFailed => $"Could not install {name}: {Sentence(status.Error)}",
            _ => null,
        };
    }

    /// <summary>
    /// How the notice names a release: <c>version 1.7.0</c>, or <c>pre-release 1.7.0-dev.1</c> for a pre-release.
    /// </summary>
    /// <param name="release">The release.</param>
    /// <returns>The name, in lower case.</returns>
    public static string Name(ReleaseInfo release) => (release.IsPreRelease ? "pre-release " : "version ") + release.Version;

    /// <summary>The text with its first letter in upper case.</summary>
    private static string Capitalised(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    /// <summary>The text with one full stop at the end.</summary>
    private static string Sentence(string? text) => (text ?? "unknown error").TrimEnd('.', ' ') + ".";
}
