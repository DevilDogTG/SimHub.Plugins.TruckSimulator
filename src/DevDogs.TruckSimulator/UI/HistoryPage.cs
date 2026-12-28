using System;
using DevDogs.TruckSimulator.Core;
using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// What the History tab needs from the plugin (docs/adr/ADR-0018).
/// </summary>
/// <param name="Settings">The user settings: the switch and the folder.</param>
/// <param name="Save">Saves the settings now, so a crash does not switch the history off again.</param>
/// <param name="DefaultFolder">The folder used when the player picked none.</param>
/// <param name="Status">What the recorder is doing now.</param>
/// <param name="Store">The drives on disk. Reads the disk: never on the page's thread.</param>
/// <param name="Log">Receives a line for SimHub's log.</param>
internal sealed record HistoryPage(
    PluginSettings Settings,
    Action Save,
    string DefaultFolder,
    Func<DriveStatus> Status,
    DriveStore Store,
    Action<string> Log)
{
    /// <summary>Gets where the drives started and ended. Reads the disk: never on the page's thread.</summary>
    public DriveTrips Trips { get; } = new();

    /// <summary>Gets the history's folder now.</summary>
    public string Folder => FolderOf(Settings, DefaultFolder);

    /// <summary>
    /// The history's folder: the one the player picked, else the plugin's own.
    /// </summary>
    /// <param name="settings">The user settings.</param>
    /// <param name="defaultFolder">The plugin's own.</param>
    /// <returns>The folder.</returns>
    public static string FolderOf(
        PluginSettings settings,
        string defaultFolder) => settings.DriveHistoryFolder is { } picked && !string.IsNullOrWhiteSpace(picked) ? picked : defaultFolder;
}
