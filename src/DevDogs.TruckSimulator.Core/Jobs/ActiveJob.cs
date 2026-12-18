using System;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Jobs;

/// <summary>
/// What kind of job the driver has (<c>Job.Kind</c>; docs/adr/ADR-0014).
/// </summary>
public enum JobKind
{
    /// <summary>No job.</summary>
    None,

    /// <summary>A freight job.</summary>
    Freight,

    /// <summary>A special transport: a freight job the game names no companies for.</summary>
    Special,

    /// <summary>An ATS Road Trip car job.</summary>
    Car,

    /// <summary>An ETS2 Coaches bus line.</summary>
    Bus,
}

/// <summary>
/// How a job ended, from the game's end flags (a freight job without one: from where it ended).
/// </summary>
public enum JobOutcome
{
    /// <summary>Not ended.</summary>
    None,

    /// <summary>Delivered or completed.</summary>
    Completed,

    /// <summary>Cancelled.</summary>
    Abandoned,
}

/// <summary>
/// One end of a job: a company (or bus stop) and its city.
/// </summary>
public sealed record JobPlace
{
    /// <summary>An empty place.</summary>
    public static JobPlace Empty { get; } = new();

    /// <summary>Gets the company id (a bus stop's id); empty when unknown.</summary>
    public string CompanyId { get; init; } = "";

    /// <summary>Gets the company name as the game names it (a bus stop's name).</summary>
    public string Company { get; init; } = "";

    /// <summary>Gets the city id; empty when unknown.</summary>
    public string CityId { get; init; } = "";

    /// <summary>Gets the city name as the game names it.</summary>
    public string City { get; init; } = "";
}

/// <summary>
/// The job the driver has, whatever its kind: the one model behind <c>Job.Kind</c>, <c>Job.InProgress</c>,
/// <c>Job.Status</c>, <c>Job.Source.*</c>, <c>Job.Destination.*</c> and the rest (docs/adr/ADR-0014).
/// </summary>
public sealed record ActiveJob
{
    /// <summary>No job.</summary>
    public static ActiveJob None { get; } = new();

    /// <summary>Gets the job's kind.</summary>
    public JobKind Kind { get; init; }

    /// <summary>Gets what tells this job from another of the same kind; empty for no job.</summary>
    public string Key { get; init; } = "";

    /// <summary>
    /// Gets a value indicating whether the job is under way: a freight job while the game reports one, a car
    /// job or bus line until its end flag.
    /// </summary>
    public bool InProgress { get; init; }

    /// <summary>
    /// Gets how the job ended, while it is still shown for <see cref="JobTracker.EndHold"/> after its end;
    /// <see cref="JobOutcome.None"/> otherwise.
    /// </summary>
    public JobOutcome Ended { get; init; }

    /// <summary>
    /// Gets a value indicating whether a freight job's cargo is on the truck: loaded and its trailer attached.
    /// <see langword="null"/> when the game does not tell (a SimHub without trailer values) and for a car job or bus
    /// line.
    /// </summary>
    public bool? CargoOnTruck { get; init; }

    /// <summary>Gets where the job starts (a bus line's current leg: the stop it starts at).</summary>
    public JobPlace Source { get; init; } = JobPlace.Empty;

    /// <summary>Gets where the job goes (a bus line's current leg: the next stop).</summary>
    public JobPlace Destination { get; init; } = JobPlace.Empty;

    /// <summary>Gets the cargo id.</summary>
    public string CargoId { get; init; } = "";

    /// <summary>Gets the cargo name as the game names it, or its id when the game gives no name.</summary>
    public string Cargo { get; init; } = "";

    /// <summary>Gets the job's pay in the game's base currency.</summary>
    public long Income { get; init; }

    /// <summary>Gets the job's planned distance, in kilometres.</summary>
    public int PlannedKm { get; init; }

    /// <summary>Gets the in-game time left: to deliver, or a bus line's time to the next stop.</summary>
    public TimeSpan RemainingDeliveryTime { get; init; }

    /// <summary>Gets the car job's values; <see langword="null"/> unless <see cref="Kind"/> is <see cref="JobKind.Car"/>.</summary>
    public CarJobState? Car { get; init; }

    /// <summary>Gets the bus line's values; <see langword="null"/> unless <see cref="Kind"/> is <see cref="JobKind.Bus"/>.</summary>
    public BusJobState? Bus { get; init; }
}
