namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Where a drive started and ended, for a simulator that finds its own way between the two (docs/adr/ADR-0019).
/// </summary>
/// <param name="StartX">The start, metres east.</param>
/// <param name="StartY">The start, metres south (the SDK's Z).</param>
/// <param name="StartHeading">Where the truck faced at the start: a fraction of a turn to the left, 0 is north.</param>
/// <param name="EndX">The end, metres east.</param>
/// <param name="EndY">The end, metres south.</param>
/// <param name="Metres">How far was driven between them.</param>
/// <param name="IsPart">Whether it is only the longest part of a drive with jumps in it.</param>
public sealed record DriveTrip(
    double StartX,
    double StartY,
    double StartHeading,
    double EndX,
    double EndY,
    double Metres,
    bool IsPart);

/// <summary>
/// A drive's trip, or why it has none.
/// </summary>
/// <param name="Trip">The trip, or <see langword="null"/>.</param>
/// <param name="Problem">Why there is none, as a sentence for the page; <see langword="null"/> with a trip.</param>
public sealed record DriveTripResult(
    DriveTrip? Trip,
    string? Problem);
