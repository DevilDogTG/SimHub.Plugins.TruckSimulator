using System.IO;
using DevDogs.TruckSimulator.Core.Updates;

namespace DevDogs.TruckSimulator.Core.AddOns;

/// <summary>
/// What the plugin page says about a dashboard's check or install (docs/adr/ADR-0013), in its block under UPDATES and on
/// the bar above the tabs.
/// </summary>
public static class DashboardNotice
{
    /// <summary>
    /// The notice for a status, or <see langword="null"/> when there is nothing to say. A check the page started by itself
    /// says nothing unless it found a release; one the user asked for also reports "up to date" and failures.
    /// </summary>
    /// <param name="status">The status.</param>
    /// <param name="product">The dashboard's name where the notice must name it (the bar), or <see langword="null"/>.</param>
    /// <returns>The text.</returns>
    public static string? Text(DashboardStatus status, string? product = null)
    {
        if (status.Restored is { } restored)
        {
            return RestoreText(status, restored, product);
        }

        var name = Name(status.Release, product);
        var of = product is null ? "" : product + " ";
        return status.Stage switch
        {
            UpdateStage.Checking when status.Manual => $"Checking for {of}updates...",
            UpdateStage.UpToDate when status.Manual && status.Presence is { Kind: DashboardPresenceKind.Installed, Version: { } version } =>
                $"You have the latest {of}version ({version}).",
            UpdateStage.CheckFailed when status.Manual => $"Could not check for {of}updates: {Sentence(status.Error)}",
            UpdateStage.Available when status.IsFirstInstall => $"{Capitalised(name)} can be installed.",
            UpdateStage.Available => $"{Capitalised(name)} is available."
                + (status.Presence.Version is null ? " The installed copy does not say which version it is." : "")
                + (status.Release?.CannotInstallReason is { } reason ? $" It cannot be installed from here ({reason}): download it from the release page." : ""),
            UpdateStage.Installing => $"Installing {name}...",
            UpdateStage.Installed => $"{Capitalised(name)} is installed, and SimHub shows it already."
                + (status.Result?.Backup is { } backup ? $" The copy you had is kept as {Path.GetFileName(backup)} in SimHub's DashTemplates folder." : "")
                + (status.Result?.FontsAdded.Count > 0 ? " Restart SimHub to load the fonts it added." : "")
                + (status.Result?.FontsError is { } fonts ? $" Some of its fonts could not be added ({fonts.TrimEnd('.')})." : ""),
            UpdateStage.InstallFailed => $"Could not install {name}: {Sentence(status.Error)}",
            _ => null,
        };
    }

    /// <summary>
    /// Whether the notice also goes on the bar above the tabs: news only (a newer version of an installed dashboard, an
    /// install running, done or failed); a check's result stays in the block, and a first install is offered by its card.
    /// </summary>
    /// <param name="status">The status.</param>
    /// <returns><see langword="true"/> to show it on the bar.</returns>
    public static bool OnBar(DashboardStatus status) => status.Restored is null && status.Stage switch
    {
        UpdateStage.Available => !status.IsFirstInstall,
        UpdateStage.Installing or UpdateStage.Installed or UpdateStage.InstallFailed => true,
        _ => false,
    };

    /// <summary>
    /// Whether a check's result still fits the dashboard as it is now: the user may have installed, removed or edited it
    /// since (a release offered for a missing dashboard is stale once it is there, "up to date" once its version changed).
    /// </summary>
    /// <param name="status">The status.</param>
    /// <param name="presence">The dashboard now.</param>
    /// <returns><see langword="true"/> when the notice may be shown.</returns>
    public static bool IsCurrent(DashboardStatus status, DashboardPresence presence) => status.Stage switch
    {
        UpdateStage.Available when status.IsFirstInstall => presence.Kind == DashboardPresenceKind.Missing,
        UpdateStage.Available => presence.Kind == DashboardPresenceKind.Installed
            && (presence.Version is null || status.Release is null || status.Release.Version.CompareTo(presence.Version) > 0),
        UpdateStage.UpToDate => presence.Kind == status.Presence.Kind
            && presence.Version?.ToString() == status.Presence.Version?.ToString(),
        _ => true,
    };

    /// <summary>Whether SimHub has to restart to load what the install added (its fonts).</summary>
    /// <param name="status">The status.</param>
    /// <returns><see langword="true"/> when a restart is needed.</returns>
    public static bool NeedsRestart(DashboardStatus status) =>
        status.Stage == UpdateStage.Installed && status.Result?.FontsAdded.Count > 0;

    /// <summary>
    /// The notice for a restore (docs/adr/ADR-0013, backups): only in the block, where the player clicked Restore.
    /// </summary>
    private static string? RestoreText(DashboardStatus status, DashboardBackup restored, string? product)
    {
        var held = restored.Version is { } version
            ? (product is null ? "" : product + " ") + (version.IsPreRelease ? "pre-release " : "version ") + version
            : product ?? "the dashboard";
        var from = "the backup of " + DashboardBackups.When(restored.Time);
        return status.Stage switch
        {
            UpdateStage.Installing => $"Restoring {held} from {from}...",
            UpdateStage.Installed => $"{Capitalised(held)} is restored from {from}, and SimHub shows it already."
                + (status.Result?.Backup is not null ? " The one you had is kept as a backup." : "")
                + (status.Result?.FontsAdded.Count > 0 ? " Restart SimHub to load the fonts it added." : "")
                + (status.Result?.FontsError is { } fonts ? $" Some of its fonts could not be added ({fonts.TrimEnd('.')})." : ""),
            UpdateStage.InstallFailed => $"Could not restore {from}: {Sentence(status.Error)}",
            _ => null,
        };
    }

    /// <summary>
    /// How the notice names a release: <c>version 2.4.0</c>, or <c>pre-release 2.5.0-dev.1</c>; with the dashboard's name in
    /// front when one is given; the dashboard's name alone (or "the dashboard") before the channel was read.
    /// </summary>
    private static string Name(PackageRelease? release, string? product) =>
        release is null
            ? product ?? "the dashboard"
            : (product is null ? "" : product + " ") + (release.Version.IsPreRelease ? "pre-release " : "version ") + release.Version;

    /// <summary>The text with its first letter in upper case.</summary>
    private static string Capitalised(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    /// <summary>The text with one full stop at the end.</summary>
    private static string Sentence(string? text) => (text ?? "unknown error").TrimEnd('.', ' ') + ".";
}
