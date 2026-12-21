using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Steering;

/// <summary>
/// What the plugin page's Wheel base section shows (docs/adr/ADR-0016): whether AZOM and the wheel base are there, the
/// base's steering lock, and which set is in use.
/// </summary>
/// <param name="AzomBaseConnected">AZOM's <c>BaseConnected</c>; <see langword="null"/> when AZOM is not in SimHub.</param>
/// <param name="BaseLock">The base's steering lock, in degrees; <see langword="null"/> when not known.</param>
/// <param name="State">The vehicle setup's state.</param>
public sealed record WheelBaseStatus(
    bool? AzomBaseConnected,
    int? BaseLock,
    VehicleSetupState State)
{
    /// <summary>The column of the ETS2 trucks' set.</summary>
    public const int Ets2TrucksColumn = 0;

    /// <summary>The column of the ATS trucks' set.</summary>
    public const int AtsTrucksColumn = 1;

    /// <summary>The column of the ATS cars' set.</summary>
    public const int AtsCarsColumn = 2;

    /// <summary>Gets a value indicating whether AZOM runs with the wheel base connected.</summary>
    public bool Connected => AzomBaseConnected == true;

    /// <summary>Gets the line beside "Control through AZOM".</summary>
    public string Text => AzomBaseConnected switch
    {
        null => "not found: the force feedback needs the AZOM plugin in SimHub",
        false => "found; the wheel base is not connected",
        _ => BaseLock is { } degrees ? $"connected, the base is at {degrees}°" : "connected",
    };

    /// <summary>
    /// Describes the ATS car list in a few words, for the line the page shows while the list box is closed.
    /// </summary>
    /// <param name="list">The list as the setting holds it.</param>
    /// <returns>The line.</returns>
    public static string AtsCarListSummary(string? list)
    {
        var count = VehicleClassifier.ParseList(list).Count;
        if (count == 0)
        {
            return "none: every ATS vehicle is a truck";
        }

        var vehicles = count == 1 ? "1 vehicle" : $"{count} vehicles";
        return string.Equals(list, VehicleClassifier.DefaultCars, System.StringComparison.Ordinal)
            ? vehicles + ", the Road Trip cars"
            : vehicles;
    }

    /// <summary>
    /// Gets the column of the set in use (<see cref="Ets2TrucksColumn"/>, <see cref="AtsTrucksColumn"/>,
    /// <see cref="AtsCarsColumn"/>); -1 when none is.
    /// </summary>
    public int Column => (State.Game, State.Class) switch
    {
        (TruckGame.Ets2, VehicleClass.Truck) => Ets2TrucksColumn,
        (TruckGame.Ats, VehicleClass.Truck) => AtsTrucksColumn,
        (TruckGame.Ats, VehicleClass.Car) => AtsCarsColumn,
        _ => -1,
    };
}
