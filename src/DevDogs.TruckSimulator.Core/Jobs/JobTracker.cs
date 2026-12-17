using System;
using System.Globalization;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Jobs;

/// <summary>
/// Works out the driver's job, whatever its kind, once per update (docs/adr/ADR-0014):
/// <list type="number">
///   <item>a freight job while the game reports one (<c>OnJob</c>); a special transport when the game flags one
///   and names no destination company (the flag alone stays set into a later bus line);</item>
///   <item>else a car job, until its end flag;</item>
///   <item>else a bus line, until its end flag;</item>
///   <item>else none.</item>
/// </list>
/// A car job's or bus line's values and on-job flag stay set for minutes after it ends, so its end flag, seen
/// once, is latched to that job: the job stays ended while the same job is shown, and is shown as ended for
/// <see cref="EndHold"/> before it counts as no job.
/// </summary>
/// <param name="specials">Finds special transport companies, or <see langword="null"/> for none.</param>
public sealed class JobTracker(ISpecialJobCompanies? specials = null)
{
    /// <summary>The company name shown for a special transport's side whose company is not known.</summary>
    public const string SpecialTransport = "Special transport";

    /// <summary>How long a car job or bus line is still shown after it ended, as <c>Job.Status</c> holds Completed.</summary>
    public static readonly TimeSpan EndHold = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long a <c>Finished</c> flag alone waits for the flag that says how the job ended (<c>Delivered</c>,
    /// <c>Completed</c> or <c>Cancelled</c>), which may rise an update later, before it counts as completed.
    /// </summary>
    public static readonly TimeSpan FinishedGrace = TimeSpan.FromSeconds(0.5);

    private JobEnds _previousEnds;
    private Latch? _car;
    private Latch? _bus;

    /// <summary>Gets the job worked out by the last <see cref="Update"/>.</summary>
    public ActiveJob Current { get; private set; } = ActiveJob.None;

    /// <summary>
    /// Works out the job from this update's telemetry.
    /// </summary>
    /// <param name="telemetry">The telemetry.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The job, also in <see cref="Current"/>.</returns>
    public ActiveJob Update(
        TruckTelemetry telemetry,
        DateTime now)
    {
        // End flags count when they rise: a flag the game leaves raised (as it does Fined) must not end the next job.
        var risen = telemetry.JobEnds & ~_previousEnds;
        _previousEnds = telemetry.JobEnds;

        var carKey = CarKey(telemetry.CarJob);
        var busKey = BusKey(telemetry.BusJob);
        _car = Track(_car, carKey, risen & JobEnds.Car, JobEnds.CarDelivered, JobEnds.CarCancelled, now);
        _bus = Track(_bus, busKey, risen & JobEnds.Bus, JobEnds.BusCompleted, JobEnds.BusCancelled, now);

        Current = telemetry.Job.OnJob ? Freight(telemetry)
            : carKey.Length > 0 && Shown(_car, now) ? Car(telemetry.CarJob, carKey, _car, Outcome(_car, now))
            : busKey.Length > 0 && Shown(_bus, now) ? Bus(telemetry.BusJob, busKey, _bus, Outcome(_bus, now))
            : ActiveJob.None;
        return Current;
    }

    /// <summary>
    /// A car job's identity: its dealers and cities, distance, pay and deadline (the deadline tells the same run taken
    /// again apart); empty when there is no car job.
    /// </summary>
    /// <param name="car">The car job.</param>
    /// <returns>The key.</returns>
    internal static string CarKey(CarJobState car) =>
        !car.OnJob || (car.CompanyDestinationId.Length == 0 && car.CityDestinationId.Length == 0)
            ? ""
            : string.Join(
                "|",
                "car",
                car.CompanySourceId,
                car.CitySourceId,
                car.CompanyDestinationId,
                car.CityDestinationId,
                car.PlannedKm.ToString(CultureInfo.InvariantCulture),
                car.Income.ToString(CultureInfo.InvariantCulture),
                car.DeadlineMinutes.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// A bus line's identity: its market, pay, distance, legs, first stop and planned first departure (which tells the
    /// same line taken again apart); empty when there is no bus line.
    /// </summary>
    /// <param name="bus">The bus line.</param>
    /// <returns>The key.</returns>
    internal static string BusKey(BusJobState bus) =>
        !bus.OnJob || (bus.StageCount == 0 && bus.Income == 0)
            ? ""
            : string.Join(
                "|",
                "bus",
                bus.Market,
                bus.Income.ToString(CultureInfo.InvariantCulture),
                bus.PlannedKm.ToString(CultureInfo.InvariantCulture),
                bus.StageCount.ToString(CultureInfo.InvariantCulture),
                bus.FirstStopId,
                bus.FirstDepartureMinutes.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// Keeps a job's end latch: another job, or none, forgets it; an end flag rising while the job is shown sets it.
    /// <c>Cancelled</c> means abandoned and <c>Delivered</c> / <c>Completed</c> completed; <c>Finished</c> alone says
    /// only that the job ended, so a <c>Cancelled</c> or <c>Delivered</c> rising after it still decides.
    /// </summary>
    private static Latch? Track(
        Latch? latch,
        string key,
        JobEnds risen,
        JobEnds delivered,
        JobEnds cancelled,
        DateTime now)
    {
        if (key.Length == 0 || (latch is not null && latch.Key != key))
        {
            latch = null;
        }

        if (key.Length == 0 || risen == JobEnds.None)
        {
            return latch;
        }

        var outcome = (risen & cancelled) != 0 ? JobOutcome.Abandoned : JobOutcome.Completed;
        var certain = (risen & (cancelled | delivered)) != 0;
        return latch is null ? new Latch(key, outcome, now, certain)
            : !latch.Certain && certain ? latch with { Outcome = outcome, Certain = true }
            : latch;
    }

    private static bool Shown(
        Latch? latch,
        DateTime now) => latch is null || now - latch.At <= EndHold;

    /// <summary>How a latched job ended; none yet while a <c>Finished</c> flag alone waits for its outcome.</summary>
    private static JobOutcome Outcome(
        Latch? latch,
        DateTime now) =>
        latch is null || (!latch.Certain && now - latch.At < FinishedGrace) ? JobOutcome.None : latch.Outcome;

    private ActiveJob Freight(TruckTelemetry telemetry)
    {
        var job = telemetry.Job;
        var special = job.SpecialJob && job.CompanyDestinationId.Length == 0;
        var key = string.Join("|", "freight", job.CargoId, job.CompanySourceId, job.CitySourceId, job.CompanyDestinationId, job.CityDestinationId, job.PlannedKm.ToString(CultureInfo.InvariantCulture));
        var source = new JobPlace { CompanyId = job.CompanySourceId, Company = job.CompanySource, CityId = job.CitySourceId, City = job.CitySource };
        var destination = new JobPlace { CompanyId = job.CompanyDestinationId, Company = job.CompanyDestination, CityId = job.CityDestinationId, City = job.CityDestination };

        if (special)
        {
            var found = specials?.Find(new SpecialJobQuery(
                telemetry.Game,
                key,
                job.CargoId,
                job.PlannedKm,
                job.CitySourceId,
                job.CityDestinationId,
                telemetry.Truck.Position.X,
                telemetry.Truck.Position.Z,
                job.CargoLoaded,
                telemetry.Navigation.Distance)) ?? SpecialCompanies.Unknown;
            source = WithCompany(source, found.SourceId, found.Source);
            destination = WithCompany(destination, found.DestinationId, found.Destination);
        }

        return new ActiveJob
        {
            Kind = special ? JobKind.Special : JobKind.Freight,
            Key = key,
            InProgress = true,
            Source = source,
            Destination = destination,
            CargoId = job.CargoId,
            Cargo = CargoName(job.CargoName, job.CargoId),
            Income = job.Income,
            PlannedKm = job.PlannedKm,
            RemainingDeliveryTime = job.RemainingDeliveryTime,
        };
    }

    /// <summary>
    /// A special transport's side: the company found for it, else the game's own (when it names one), else
    /// <see cref="SpecialTransport"/>.
    /// </summary>
    private static JobPlace WithCompany(
        JobPlace place,
        string companyId,
        string company) =>
        companyId.Length > 0 || company.Length > 0
            ? place with { CompanyId = companyId, Company = company.Length > 0 ? company : companyId }
            : place.Company.Length > 0 ? place : place with { Company = SpecialTransport };

    private static ActiveJob Car(
        CarJobState car,
        string key,
        Latch? latch,
        JobOutcome ended) => new()
        {
            Kind = JobKind.Car,
            Key = key,
            InProgress = latch is null,
            Ended = ended,
            Source = new JobPlace { CompanyId = car.CompanySourceId, Company = car.CompanySource, CityId = car.CitySourceId, City = car.CitySource },
            Destination = new JobPlace { CompanyId = car.CompanyDestinationId, Company = car.CompanyDestination, CityId = car.CityDestinationId, City = car.CityDestination },
            CargoId = car.CargoId,
            Cargo = CargoName(car.CargoName, car.CargoId),
            Income = car.Income,
            PlannedKm = car.PlannedKm,
            RemainingDeliveryTime = car.RemainingDeliveryTime,
            Car = car,
        };

    /// <summary>
    /// A bus line, on its current leg: from the stop it starts at to the next stop, the time left to that stop's
    /// arrival. Telemetry names a stop, not its city.
    /// </summary>
    private static ActiveJob Bus(
        BusJobState bus,
        string key,
        Latch? latch,
        JobOutcome ended) => new()
        {
            Kind = JobKind.Bus,
            Key = key,
            InProgress = latch is null,
            Ended = ended,
            Source = new JobPlace { CompanyId = bus.Stage.SourceStopId, Company = bus.Stage.SourceStopName },
            Destination = new JobPlace { CompanyId = bus.Stage.DestinationStopId, Company = bus.Stage.DestinationStopName },
            Income = bus.Income,
            PlannedKm = bus.PlannedKm,
            RemainingDeliveryTime = bus.Stage.TimeToArrival,
            Bus = bus,
        };

    private static string CargoName(
        string name,
        string id) => name.Length > 0 ? name : id;

    /// <summary>A job's end, seen once: the job it belongs to, how it ended and when.</summary>
    private sealed record Latch(
        string Key,
        JobOutcome Outcome,
        DateTime At,
        bool Certain);
}
