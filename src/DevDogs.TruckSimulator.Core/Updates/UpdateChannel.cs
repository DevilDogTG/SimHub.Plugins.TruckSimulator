namespace DevDogs.TruckSimulator.Core.Updates;

/// <summary>
/// The "Update channel" plugin setting: which releases the plugin page offers (docs/adr/ADR-0009, ADR-0011).
/// </summary>
public enum UpdateChannel
{
    /// <summary>Releases only: the channel file's <c>stable</c> entry, never a pre-release.</summary>
    Stable = 0,

    /// <summary>The higher of the channel file's <c>stable</c> and <c>beta</c> entries, pre-release (dev build) or release.</summary>
    PreRelease = 1,
}
