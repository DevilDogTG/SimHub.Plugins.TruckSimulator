using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Jobs;

/// <summary>
/// A special transport job, as telemetry reports it: cities and cargo, no companies.
/// </summary>
/// <param name="Game">The game.</param>
/// <param name="Key">What tells this job from another.</param>
/// <param name="CargoId">The cargo id, for example <c>mystery_box</c>.</param>
/// <param name="PlannedKm">The planned distance, in kilometres.</param>
/// <param name="SourceCityId">The source city id.</param>
/// <param name="DestinationCityId">The destination city id.</param>
/// <param name="TruckX">The truck's world X now.</param>
/// <param name="TruckZ">The truck's world Z now.</param>
/// <param name="CargoLoaded">The cargo is loaded: the truck is at, or has been at, the source.</param>
/// <param name="RouteMetres">The route advisor's distance left, in metres; 0 without a route.</param>
public sealed record SpecialJobQuery(
    TruckGame Game,
    string Key,
    string CargoId,
    int PlannedKm,
    string SourceCityId,
    string DestinationCityId,
    double TruckX,
    double TruckZ,
    bool CargoLoaded,
    double RouteMetres);

/// <summary>
/// The companies found for a special transport job so far; a side not found yet is empty.
/// </summary>
/// <param name="SourceId">The source company's token.</param>
/// <param name="Source">The source company's name.</param>
/// <param name="DestinationId">The destination company's token.</param>
/// <param name="Destination">The destination company's name.</param>
public sealed record SpecialCompanies(
    string SourceId,
    string Source,
    string DestinationId,
    string Destination)
{
    /// <summary>Nothing found.</summary>
    public static SpecialCompanies Unknown { get; } = new("", "", "", "");
}

/// <summary>
/// Finds the companies of a special transport job, which telemetry leaves empty (docs/adr/ADR-0014).
/// </summary>
public interface ISpecialJobCompanies
{
    /// <summary>
    /// Returns what is known about the job's companies; called every update while the job runs, so it must
    /// return at once and do any slow work (reading the save) in the background.
    /// </summary>
    /// <param name="query">The job.</param>
    /// <returns>The companies found so far.</returns>
    SpecialCompanies Find(SpecialJobQuery query);
}
