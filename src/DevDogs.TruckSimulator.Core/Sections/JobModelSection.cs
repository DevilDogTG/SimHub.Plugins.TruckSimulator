using System;
using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Sections;

/// <summary>
/// The job model every job kind shares: its kind, where it starts and goes, what it carries and pays, and the
/// bus line's and car job's own values (docs/adr/ADR-0014). The time left is in <see cref="JobSection"/>, the
/// status in <see cref="JobStatusSection"/>.
/// </summary>
/// <param name="jobs">Returns the job worked out for this update.</param>
public sealed class JobModelSection(Func<ActiveJob> jobs) : ITelemetrySection
{
    /// <summary>Property: the job's kind: None, Freight, Special, Car or Bus.</summary>
    public const string Kind = "Job.Kind";

    /// <summary>Property: the source company (a bus line's current stop).</summary>
    public const string SourceCompany = "Job.Source.Company";

    /// <summary>Property: the source city.</summary>
    public const string SourceCity = "Job.Source.City";

    /// <summary>Property: the destination company (a bus line's next stop).</summary>
    public const string DestinationCompany = "Job.Destination.Company";

    /// <summary>Property: the destination city.</summary>
    public const string DestinationCity = "Job.Destination.City";

    /// <summary>Property: the cargo's name, or its id when the game gives no name.</summary>
    public const string Cargo = "Job.Cargo";

    /// <summary>Property: the job's pay in the game's base currency.</summary>
    public const string Income = "Job.Income";

    /// <summary>Property: the number of the stop being driven to (1 = the first stop after the start).</summary>
    public const string BusStopIndex = "Job.Bus.StopIndex";

    /// <summary>Property: the number of stops after the start.</summary>
    public const string BusStopCount = "Job.Bus.StopCount";

    /// <summary>Property: the next stop's name.</summary>
    public const string BusNextStop = "Job.Bus.NextStop";

    /// <summary>Property: the next stop's type.</summary>
    public const string BusNextStopType = "Job.Bus.NextStopType";

    /// <summary>Property: in-game minutes left until the planned arrival at the next stop.</summary>
    public const string BusMinutesToArrival = "Job.Bus.MinutesToArrival";

    /// <summary>Property: in-game minutes left until the bus must leave the current stop.</summary>
    public const string BusMinutesToDeparture = "Job.Bus.MinutesToDeparture";

    /// <summary>Property: the planned number of passengers boarding at the current stop.</summary>
    public const string BusPassengersBoarding = "Job.Bus.PassengersBoarding";

    /// <summary>Property: the planned number of passengers leaving at the next stop.</summary>
    public const string BusPassengersLeaving = "Job.Bus.PassengersLeaving";

    /// <summary>Property: the passengers' average satisfaction.</summary>
    public const string BusSatisfaction = "Job.Bus.Satisfaction";

    /// <summary>Property: the car's customer cares most about the delivery time.</summary>
    public const string CarPrioritizesTime = "Job.Car.PrioritizesTime";

    /// <summary>Property: the car's customer cares most about its appearance.</summary>
    public const string CarPrioritizesAppearance = "Job.Car.PrioritizesAppearance";

    /// <summary>Property: the car's customer cares most about the cargo's handling.</summary>
    public const string CarPrioritizesHandling = "Job.Car.PrioritizesHandling";

    /// <inheritdoc />
    public void Register(ISectionHost host)
    {
        host.AddProperty(Kind, nameof(JobKind.None));
        foreach (var name in new[] { SourceCompany, SourceCity, DestinationCompany, DestinationCity, Cargo, BusNextStop, BusNextStopType })
        {
            host.AddProperty(name, "");
        }

        host.AddProperty(Income, 0L);
        foreach (var name in new[] { BusStopIndex, BusStopCount, BusMinutesToArrival, BusMinutesToDeparture, BusPassengersBoarding, BusPassengersLeaving })
        {
            host.AddProperty(name, 0);
        }

        host.AddProperty(BusSatisfaction, 0f);
        host.AddProperty(CarPrioritizesTime, false);
        host.AddProperty(CarPrioritizesAppearance, false);
        host.AddProperty(CarPrioritizesHandling, false);
    }

    /// <inheritdoc />
    public void Update(
        TruckTelemetry telemetry,
        DateTime now,
        ISectionOutput output)
    {
        var job = jobs();
        output.SetProperty(Kind, job.Kind.ToString());
        output.SetProperty(SourceCompany, job.Source.Company);
        output.SetProperty(SourceCity, job.Source.City);
        output.SetProperty(DestinationCompany, job.Destination.Company);
        output.SetProperty(DestinationCity, job.Destination.City);
        output.SetProperty(Cargo, job.Cargo);
        output.SetProperty(Income, job.Income);

        var bus = job.Bus;
        output.SetProperty(BusStopIndex, bus is null ? 0 : bus.StageIndex + 1);
        output.SetProperty(BusStopCount, bus?.StageCount ?? 0);
        output.SetProperty(BusNextStop, bus?.Stage.DestinationStopName ?? "");
        output.SetProperty(BusNextStopType, bus?.Stage.DestinationStopType ?? "");
        output.SetProperty(BusMinutesToArrival, bus is null ? 0 : (int)bus.Stage.TimeToArrival.TotalMinutes);
        output.SetProperty(BusMinutesToDeparture, bus is null ? 0 : (int)bus.Stage.TimeToDeparture.TotalMinutes);
        output.SetProperty(BusPassengersBoarding, bus?.Stage.PassengersBoarding ?? 0);
        output.SetProperty(BusPassengersLeaving, bus?.Stage.PassengersLeaving ?? 0);
        output.SetProperty(BusSatisfaction, bus?.Satisfaction ?? 0f);

        var car = job.Car;
        output.SetProperty(CarPrioritizesTime, car?.PrioritizesTime ?? false);
        output.SetProperty(CarPrioritizesAppearance, car?.PrioritizesAppearance ?? false);
        output.SetProperty(CarPrioritizesHandling, car?.PrioritizesHandling ?? false);
    }
}
