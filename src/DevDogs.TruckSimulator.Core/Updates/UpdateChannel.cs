namespace DevDogs.TruckSimulator.Core.Updates;

/// <summary>
/// The "Update channel" plugin setting: which releases the plugin page offers (docs/adr/ADR-0009).
/// </summary>
public enum UpdateChannel
{
    /// <summary>Releases only: GitHub's latest release, never a pre-release.</summary>
    Stable = 0,

    /// <summary>The highest version GitHub has, pre-release (dev build) or release.</summary>
    PreRelease = 1,
}
