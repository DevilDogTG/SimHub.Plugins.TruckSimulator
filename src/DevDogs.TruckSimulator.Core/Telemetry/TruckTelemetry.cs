using System;

namespace DevDogs.TruckSimulator.Core.Telemetry;

/// <summary>
/// An immutable snapshot of the game values the calculators need for one update tick.
/// Built by the plugin from SimHub's raw telemetry; every value has a safe default when the game
/// does not provide it.
/// </summary>
public sealed record TruckTelemetry
{
    /// <summary>Gets the game the snapshot came from.</summary>
    public TruckGame Game { get; init; }

    /// <summary>Gets the truck's state.</summary>
    public TruckState Truck { get; init; } = new();

    /// <summary>Gets the current freight job (special transport included).</summary>
    public JobState Job { get; init; } = new();

    /// <summary>Gets the ATS Road Trip car job; empty on a SimHub too old to report one.</summary>
    public CarJobState CarJob { get; init; } = new();

    /// <summary>Gets the ETS2 Coaches bus line; empty on a SimHub too old to report one.</summary>
    public BusJobState BusJob { get; init; } = new();

    /// <summary>
    /// Gets the job end flags as the game's telemetry plugin holds them: each flips as a job ends and stays so until
    /// the next end, so a change between updates, not the value, tells that a job ended (docs/adr/ADR-0014).
    /// </summary>
    public JobEnds JobEnds { get; init; }

    /// <summary>Gets the state of the game's telemetry plugin.</summary>
    public SdkState Sdk { get; init; } = new();

    /// <summary>Gets the route advisor's navigation values.</summary>
    public NavigationState Navigation { get; init; } = new();

    /// <summary>Gets the in-game time left until the driver must rest.</summary>
    public TimeSpan NextRestStop { get; init; }

    /// <summary>Gets the fine state: whether one was just given, and the last fine's details.</summary>
    public FineState Fine { get; init; } = new();
}

/// <summary>
/// The game's telemetry plugin: whether it is active, and its clock, which runs on across reconnects within one game
/// process and starts again when the game is restarted.
/// </summary>
public sealed record SdkState
{
    /// <summary>Gets a value indicating whether the game's telemetry plugin is active; true when SimHub does not say.</summary>
    public bool Active { get; init; } = true;

    /// <summary>Gets the plugin's clock, in microseconds; 0 when unknown.</summary>
    public ulong Timestamp { get; init; }
}

/// <summary>
/// Fines the game gives the driver. <see cref="Active"/> is raised when a fine is given, but stays
/// raised afterwards (seen for 6.5 minutes, through a disconnect, on 2026-10-10), so it marks only the
/// first fine reliably; a change in <see cref="Offence"/> or <see cref="Amount"/> also signals a new
/// fine, though two identical fines in a row can't be told apart.
/// </summary>
public sealed record FineState
{
    /// <summary>Gets a value indicating whether the game reports that a fine was given.</summary>
    public bool Active { get; init; }

    /// <summary>Gets the last fine's offence as the game names it, for example <c>Speeding_camera</c> or <c>Speeding</c>; empty before the first fine.</summary>
    public string Offence { get; init; } = "";

    /// <summary>Gets the last fine's amount in the game's currency; 0 before the first fine.</summary>
    public long Amount { get; init; }
}

/// <summary>
/// The truck's identity, drivetrain, fuel, lights and damage.
/// </summary>
public sealed record TruckState
{
    /// <summary>Gets the game's truck id, for example <c>vehicle.scania.r_2016</c>; empty when unknown.</summary>
    public string Id { get; init; } = "";

    /// <summary>Gets the engine speed in revolutions per minute.</summary>
    public double EngineRpm { get; init; }

    /// <summary>Gets a value indicating whether the engine is running.</summary>
    public bool EngineEnabled { get; init; }

    /// <summary>Gets the gear shown on the dashboard: negative for reverse, 0 for neutral.</summary>
    public int GearDashboard { get; init; }

    /// <summary>Gets the number of forward gears of the transmission.</summary>
    public int ForwardGearCount { get; init; }

    /// <summary>Gets the truck's speed in miles per hour.</summary>
    public float SpeedMph { get; init; }

    /// <summary>Gets the average fuel consumption in litres per kilometre; 0 when the game has no value yet.</summary>
    public float FuelAverageConsumption { get; init; }

    /// <summary>Gets the estimated fuel range in kilometres; 0 when the game has no value yet.</summary>
    public float FuelRange { get; init; }

    /// <summary>Gets the brakes' air pressure in psi; 0 when the game has no value.</summary>
    public float AirPressure { get; init; }

    /// <summary>Gets the truck's position in the game world, in metres.</summary>
    public WorldPosition Position { get; init; } = new();

    /// <summary>
    /// Gets the truck's heading as a fraction of a full turn (0..1), as the SCS SDK reports it.
    /// </summary>
    public float Heading { get; init; }

    /// <summary>Gets a value indicating whether the left blinker is on.</summary>
    public bool BlinkerLeftOn { get; init; }

    /// <summary>Gets a value indicating whether the right blinker is on.</summary>
    public bool BlinkerRightOn { get; init; }

    /// <summary>Gets the wear of the truck's parts.</summary>
    public TruckDamage Damage { get; init; } = new();

    /// <summary>
    /// Gets a value indicating whether a trailer is attached to the truck; <see langword="null"/> when SimHub reports
    /// no trailer values.
    /// </summary>
    public bool? TrailerAttached { get; init; }
}

/// <summary>
/// A point in the game world, in metres. X and Z are the ground plane; Y is height.
/// </summary>
public sealed record WorldPosition
{
    /// <summary>Gets the X coordinate.</summary>
    public double X { get; init; }

    /// <summary>Gets the Y coordinate (height).</summary>
    public double Y { get; init; }

    /// <summary>Gets the Z coordinate.</summary>
    public double Z { get; init; }
}

/// <summary>
/// Wear of the truck's parts, each from 0 (new) to 1 (fully worn).
/// </summary>
public sealed record TruckDamage
{
    /// <summary>Gets the cabin wear.</summary>
    public float Cabin { get; init; }

    /// <summary>Gets the chassis wear.</summary>
    public float Chassis { get; init; }

    /// <summary>Gets the engine wear.</summary>
    public float Engine { get; init; }

    /// <summary>Gets the transmission wear.</summary>
    public float Transmission { get; init; }

    /// <summary>Gets the average wear of the wheels.</summary>
    public float WheelsAverage { get; init; }
}

/// <summary>
/// The job the driver currently has. All ids are empty when there is no job.
/// </summary>
public sealed record JobState
{
    /// <summary>Gets the cargo id.</summary>
    public string CargoId { get; init; } = "";

    /// <summary>Gets the source company id.</summary>
    public string CompanySourceId { get; init; } = "";

    /// <summary>Gets the source city id.</summary>
    public string CitySourceId { get; init; } = "";

    /// <summary>Gets the source city name as the game reports it.</summary>
    public string CitySource { get; init; } = "";

    /// <summary>Gets the destination company id.</summary>
    public string CompanyDestinationId { get; init; } = "";

    /// <summary>Gets the destination city id.</summary>
    public string CityDestinationId { get; init; } = "";

    /// <summary>Gets the destination city name as the game reports it.</summary>
    public string CityDestination { get; init; } = "";

    /// <summary>Gets the in-game time left to deliver.</summary>
    public TimeSpan RemainingDeliveryTime { get; init; }

    /// <summary>Gets a value indicating whether the game reports that a job is active.</summary>
    public bool OnJob { get; init; }

    /// <summary>Gets the source company name as the game reports it; empty for special transport.</summary>
    public string CompanySource { get; init; } = "";

    /// <summary>Gets the destination company name as the game reports it; empty for special transport.</summary>
    public string CompanyDestination { get; init; } = "";

    /// <summary>Gets the cargo name as the game reports it.</summary>
    public string CargoName { get; init; } = "";

    /// <summary>Gets the job's pay in the game's base currency.</summary>
    public long Income { get; init; }

    /// <summary>Gets the job's planned distance, in kilometres.</summary>
    public int PlannedKm { get; init; }

    /// <summary>
    /// Gets a value indicating whether the game flags a special transport. It stays set after the job,
    /// into a later bus line, so it only counts while <see cref="OnJob"/> is set.
    /// </summary>
    public bool SpecialJob { get; init; }

    /// <summary>
    /// Gets a value indicating whether the cargo is loaded. The game loads a cargo-market job's cargo onto the
    /// driver's own trailer at the source; any other job's reads loaded from the start.
    /// </summary>
    public bool CargoLoaded { get; init; }

    /// <summary>
    /// Gets the job market the job is from: <c>cargo_market</c>, <c>quick_job</c>, <c>freight_market</c>,
    /// <c>external_contracts</c> or <c>external_market</c>; empty when unknown.
    /// </summary>
    public string Market { get; init; } = "";

    /// <summary>Gets when the cargo is due, in in-game minutes since the game's start; tells one run from the same run taken again.</summary>
    public int DeadlineMinutes { get; init; }
}

/// <summary>
/// An ATS Road Trip car job (<c>CarJobValues</c>). Its values and <see cref="OnJob"/> stay set for minutes
/// after the job ends; only the end flags in <see cref="TruckTelemetry.JobEnds"/> tell that it ended.
/// </summary>
public sealed record CarJobState
{
    /// <summary>Gets a value indicating whether the game reports a car job (<c>OnCarJob</c>).</summary>
    public bool OnJob { get; init; }

    /// <summary>Gets the source dealer's company id.</summary>
    public string CompanySourceId { get; init; } = "";

    /// <summary>Gets the source dealer's company name.</summary>
    public string CompanySource { get; init; } = "";

    /// <summary>Gets the source city id.</summary>
    public string CitySourceId { get; init; } = "";

    /// <summary>Gets the source city name.</summary>
    public string CitySource { get; init; } = "";

    /// <summary>Gets the destination company id.</summary>
    public string CompanyDestinationId { get; init; } = "";

    /// <summary>Gets the destination company name.</summary>
    public string CompanyDestination { get; init; } = "";

    /// <summary>Gets the destination city id.</summary>
    public string CityDestinationId { get; init; } = "";

    /// <summary>Gets the destination city name.</summary>
    public string CityDestination { get; init; } = "";

    /// <summary>Gets the cargo id, for example <c>dealerdocs</c>.</summary>
    public string CargoId { get; init; } = "";

    /// <summary>Gets the cargo name as the game reports it.</summary>
    public string CargoName { get; init; } = "";

    /// <summary>Gets the job's pay in the game's base currency.</summary>
    public long Income { get; init; }

    /// <summary>Gets the job's planned distance, in kilometres.</summary>
    public int PlannedKm { get; init; }

    /// <summary>Gets the in-game time left to deliver.</summary>
    public TimeSpan RemainingDeliveryTime { get; init; }

    /// <summary>Gets when the car is due, in in-game minutes since the game's start; tells one run from the same run taken again.</summary>
    public int DeadlineMinutes { get; init; }

    /// <summary>Gets a value indicating whether the customer cares most about the delivery time.</summary>
    public bool PrioritizesTime { get; init; }

    /// <summary>Gets a value indicating whether the customer cares most about the car's appearance.</summary>
    public bool PrioritizesAppearance { get; init; }

    /// <summary>Gets a value indicating whether the customer cares most about the cargo's handling.</summary>
    public bool PrioritizesHandling { get; init; }
}

/// <summary>
/// An ETS2 Coaches bus line (<c>BusJobValues</c>). Like a car job, its values and <see cref="OnJob"/> stay
/// set after the line ends.
/// </summary>
public sealed record BusJobState
{
    /// <summary>Gets a value indicating whether the game reports a bus line (<c>OnBusJob</c>).</summary>
    public bool OnJob { get; init; }

    /// <summary>Gets the job market, for example <c>tourist_job</c>.</summary>
    public string Market { get; init; } = "";

    /// <summary>Gets the line's pay in the game's base currency.</summary>
    public long Income { get; init; }

    /// <summary>Gets the line's planned distance, in kilometres.</summary>
    public int PlannedKm { get; init; }

    /// <summary>Gets the passengers' average satisfaction.</summary>
    public float Satisfaction { get; init; }

    /// <summary>Gets the number of legs (stop to stop) in the line.</summary>
    public int StageCount { get; init; }

    /// <summary>Gets the 0-based index of the leg being driven.</summary>
    public int StageIndex { get; init; }

    /// <summary>Gets the id of the line's first stop, which tells one line from another.</summary>
    public string FirstStopId { get; init; } = "";

    /// <summary>Gets the planned departure from the first stop, in in-game minutes since the game's start; tells one run from the same line taken again.</summary>
    public int FirstDepartureMinutes { get; init; }

    /// <summary>Gets the leg being driven.</summary>
    public BusStageState Stage { get; init; } = new();
}

/// <summary>
/// One leg of a bus line: from one stop to the next.
/// </summary>
public sealed record BusStageState
{
    /// <summary>Gets the type of the stop the leg starts at.</summary>
    public string SourceStopType { get; init; } = "";

    /// <summary>Gets the id of the stop the leg starts at.</summary>
    public string SourceStopId { get; init; } = "";

    /// <summary>Gets the name of the stop the leg starts at.</summary>
    public string SourceStopName { get; init; } = "";

    /// <summary>Gets the type of the stop the leg goes to.</summary>
    public string DestinationStopType { get; init; } = "";

    /// <summary>Gets the id of the stop the leg goes to.</summary>
    public string DestinationStopId { get; init; } = "";

    /// <summary>Gets the name of the stop the leg goes to.</summary>
    public string DestinationStopName { get; init; } = "";

    /// <summary>Gets the in-game time left until the bus must leave the stop the leg starts at.</summary>
    public TimeSpan TimeToDeparture { get; init; }

    /// <summary>Gets the in-game time left until the planned arrival at the next stop.</summary>
    public TimeSpan TimeToArrival { get; init; }

    /// <summary>Gets the planned number of passengers boarding at the stop the leg starts at.</summary>
    public int PassengersBoarding { get; init; }

    /// <summary>Gets the planned number of passengers leaving at the next stop.</summary>
    public int PassengersLeaving { get; init; }
}

/// <summary>
/// The game's job end flags (<c>SpecialEventsValues</c>). The game's telemetry plugin flips each one as the game ends
/// a job and leaves it so until the next end (seen set minutes after a delivery, across profile loads, 2026-12-17), so a
/// flag that changed between two updates, either way, tells that a job ended.
/// </summary>
[Flags]
public enum JobEnds
{
    /// <summary>No end flag.</summary>
    None = 0,

    /// <summary>A freight job was delivered.</summary>
    Delivered = 1,

    /// <summary>A freight job ended.</summary>
    Finished = 2,

    /// <summary>A freight job was cancelled.</summary>
    Cancelled = 4,

    /// <summary>A car job was delivered.</summary>
    CarDelivered = 8,

    /// <summary>A car job ended.</summary>
    CarFinished = 16,

    /// <summary>A car job was cancelled.</summary>
    CarCancelled = 32,

    /// <summary>A bus line was completed.</summary>
    BusCompleted = 64,

    /// <summary>A bus line ended.</summary>
    BusFinished = 128,

    /// <summary>A bus line was cancelled.</summary>
    BusCancelled = 256,

    /// <summary>Any of the car job's end flags.</summary>
    Car = CarDelivered | CarFinished | CarCancelled,

    /// <summary>Any of the bus line's end flags.</summary>
    Bus = BusCompleted | BusFinished | BusCancelled,
}

/// <summary>
/// Route advisor values.
/// </summary>
public sealed record NavigationState
{
    /// <summary>Gets the distance left on the planned route, in metres; 0 when there is no route.</summary>
    public float Distance { get; init; }

    /// <summary>Gets the estimated in-game time left on the planned route.</summary>
    public TimeSpan Time { get; init; }

    /// <summary>Gets the current road's speed limit in miles per hour; 0 when there is none.</summary>
    public float SpeedLimitMph { get; init; }
}
