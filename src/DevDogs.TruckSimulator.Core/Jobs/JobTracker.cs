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
/// The game's end flags flip as a job ends and stay so until the next end, so a flag counts when it changed since the
/// last update, either way; the flags as they are when SimHub starts, or when the game was restarted, say nothing.
/// A freight job ends when the game drops it: completed when <c>Delivered</c> flipped, abandoned when
/// <c>Cancelled</c> flipped; without either, completed if it had reached its destination, abandoned if another job
/// took its place, else it is gone without an end. A car job's or bus line's values and on-job flag stay set for
/// minutes after it ends, so its end flag, seen once, is latched to that job. An ended job is shown as ended for
/// <see cref="EndHold"/> before it counts as no job.
/// </summary>
/// <param name="specials">Finds special transport companies, or <see langword="null"/> for none.</param>
/// <param name="log">Receives a line as a job starts, gets its cargo on the truck or ends, and as the end flags change.</param>
public sealed class JobTracker(
    ISpecialJobCompanies? specials = null,
    Action<string>? log = null)
{
    /// <summary>The company name shown for a special transport's side whose company is not known.</summary>
    public const string SpecialTransport = "Special transport";

    /// <summary>How long an ended job is still shown, as <c>Job.Status</c> holds Completed or Abandoned.</summary>
    public static readonly TimeSpan EndHold = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long a job's end waits for the flag that says how it ended (<c>Delivered</c>, <c>Completed</c> or
    /// <c>Cancelled</c>), which may change an update after <c>Finished</c> or after the job is gone.
    /// </summary>
    public static readonly TimeSpan FinishedGrace = TimeSpan.FromSeconds(0.5);

    /// <summary>Route distance, in metres, that counts as having reached the destination.</summary>
    private const float NearDestinationMetres = 30f;

    private const JobEnds FreightEnds = JobEnds.Delivered | JobEnds.Finished | JobEnds.Cancelled;

    private JobEnds? _lastEnds;
    private ulong _lastTimestamp;
    private Latch? _car;
    private Latch? _bus;
    private FollowedFreight? _freight;
    private Latch? _freightEnd;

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
        if (!telemetry.Sdk.Active || (telemetry.Sdk.Timestamp == 0 && _lastTimestamp != 0))
        {
            // The game's telemetry plugin is not running, or is starting again (its clock reads 0 until the game's first
            // frame): its values say nothing about the job.
            return Current;
        }

        var flipped = Flips(telemetry);

        var carKey = CarKey(telemetry.CarJob);
        var busKey = BusKey(telemetry.BusJob);
        _car = Track(_car, carKey, flipped & JobEnds.Car, JobEnds.CarDelivered, JobEnds.CarCancelled, now, "Car job");
        _bus = Track(_bus, busKey, flipped & JobEnds.Bus, JobEnds.BusCompleted, JobEnds.BusCancelled, now, "Bus line");

        var freight = telemetry.Job.OnJob ? Freight(telemetry) : null;
        FollowFreight(freight, telemetry, flipped & FreightEnds, now);

        Current = _freightEnd is { } end && now - end.At <= EndHold ? end.Job with { InProgress = false, Ended = end.Outcome }
            : freight is not null ? freight
            : _freight is { LeftAt: not null, Settled: false } left ? left.Job with { InProgress = false }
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
    /// A freight job's identity: its cargo, companies, cities, distance and deadline (which tells the same run taken
    /// again apart).
    /// </summary>
    /// <param name="job">The freight job.</param>
    /// <returns>The key.</returns>
    internal static string FreightKey(JobState job) =>
        string.Join(
            "|",
            "freight",
            job.CargoId,
            job.CompanySourceId,
            job.CitySourceId,
            job.CompanyDestinationId,
            job.CityDestinationId,
            job.PlannedKm.ToString(CultureInfo.InvariantCulture),
            job.DeadlineMinutes.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// The end flags that changed since the last update. None on the first update, and when the game's telemetry
    /// plugin was restarted (its clock went back), as the flags are then only as the last end, or the restart, left
    /// them.
    /// </summary>
    private JobEnds Flips(TruckTelemetry telemetry)
    {
        var ends = telemetry.JobEnds;
        var timestamp = telemetry.Sdk.Timestamp;
        var restarted = timestamp != 0 && timestamp < _lastTimestamp;
        if (timestamp != 0)
        {
            _lastTimestamp = timestamp;
        }

        var last = _lastEnds;
        _lastEnds = ends;
        if (last is null || restarted)
        {
            if (ends != JobEnds.None)
            {
                log?.Invoke($"Job end flags as found{(restarted ? " after the game restarted" : "")}: {ends}; they count when they change.");
            }

            return JobEnds.None;
        }

        var flipped = ends ^ last.Value;
        if (flipped != JobEnds.None)
        {
            log?.Invoke($"Job end flags changed: {flipped} (now set: {(ends == JobEnds.None ? "none" : ends.ToString())}).");
        }

        return flipped;
    }

    /// <summary>
    /// Follows the freight job: a new one from its second update on gathers the end flags that change, and whether it
    /// has reached its destination; one that leaves (the game drops it, or another takes its place) ends by them.
    /// </summary>
    private void FollowFreight(
        ActiveJob? job,
        TruckTelemetry telemetry,
        JobEnds flipped,
        DateTime now)
    {
        if (job is not null)
        {
            if (_freight is { } followed && followed.Key != job.Key)
            {
                if (!followed.Settled)
                {
                    followed.Flips |= flipped;
                    End(followed, replaced: true, now);
                }

                _freight = null;
            }

            if (_freight is null)
            {
                // The flags that change as a job appears belong to the job before it.
                _freight = new FollowedFreight(job.Key, job);
                log?.Invoke($"Job: {Describe(job)}, {(telemetry.Job.Market.Length > 0 ? telemetry.Job.Market : "market unknown")}; {Signals(telemetry)}.");
            }
            else
            {
                var current = _freight;
                if (current.LeftAt is not null)
                {
                    log?.Invoke($"Job: {Describe(job)} is back; carries on.");
                }

                current.LeftAt = null;
                current.Settled = false;
                current.Flips |= flipped;
                if (job.CargoOnTruck == true && current.Job.CargoOnTruck != true)
                {
                    log?.Invoke($"Job: cargo on the truck ({Signals(telemetry)}).");
                }

                current.Job = job;
            }

            // Where it got, for a job that ends without an end flag: near its destination with the cargo on.
            if (job.CargoOnTruck ?? true)
            {
                _freight.SpeedLimitSeen |= telemetry.Navigation.SpeedLimitMph > 0;
                var distance = telemetry.Navigation.Distance;
                _freight.ReachedDestination |= _freight.SpeedLimitSeen && distance > 0 && distance < NearDestinationMetres;
            }

            return;
        }

        if (_freight is not { Settled: false } gone)
        {
            return;
        }

        gone.Flips |= flipped;
        gone.LeftAt ??= now;
        if ((gone.Flips & (JobEnds.Delivered | JobEnds.Cancelled)) != 0 || now - gone.LeftAt.Value >= FinishedGrace)
        {
            End(gone, replaced: false, now);
        }
    }

    /// <summary>
    /// Ends a followed freight job by the flags that changed while it was followed; without <c>Delivered</c> or
    /// <c>Cancelled</c>, by where it was. A job that left without either and short of its destination is kept, in case
    /// it comes back, but no longer shown.
    /// </summary>
    private void End(
        FollowedFreight followed,
        bool replaced,
        DateTime now)
    {
        var flips = followed.Flips;
        var delivered = (flips & JobEnds.Delivered) != 0;
        var cancelled = (flips & JobEnds.Cancelled) != 0;
        var (outcome, reason) = (delivered, cancelled) switch
        {
            (true, true) => (JobOutcome.Completed, "Delivered and Cancelled changed"),
            (true, false) => (JobOutcome.Completed, "Delivered changed"),
            (false, true) => (JobOutcome.Abandoned, "Cancelled changed"),
            _ when followed.ReachedDestination => (JobOutcome.Completed, "no end flag; it had reached its destination"),
            _ when replaced => (JobOutcome.Abandoned, "no end flag; another job took its place"),
            _ => (JobOutcome.None, ""),
        };

        if (outcome == JobOutcome.None)
        {
            followed.Settled = true;
            log?.Invoke($"Job: {Describe(followed.Job)} gone without an end flag, short of its destination; no end shown.");
            return;
        }

        _freightEnd = new Latch(followed.Key, outcome, now, Certain: true, followed.Job);
        _freight = null;
        log?.Invoke($"Job ended: {outcome} ({reason}): {Describe(followed.Job)}.");
    }

    /// <summary>
    /// Keeps a job's end latch: another job, or none, forgets it; an end flag changing while the job is shown sets it.
    /// <c>Cancelled</c> means abandoned and <c>Delivered</c> / <c>Completed</c> completed; <c>Finished</c> alone says
    /// only that the job ended, so a <c>Cancelled</c> or <c>Delivered</c> changing after it still decides.
    /// </summary>
    private Latch? Track(
        Latch? latch,
        string key,
        JobEnds flipped,
        JobEnds delivered,
        JobEnds cancelled,
        DateTime now,
        string kind)
    {
        if (key.Length == 0 || (latch is not null && latch.Key != key))
        {
            latch = null;
        }

        if (key.Length == 0 || flipped == JobEnds.None)
        {
            return latch;
        }

        var outcome = (flipped & cancelled) != 0 ? JobOutcome.Abandoned : JobOutcome.Completed;
        var certain = (flipped & (cancelled | delivered)) != 0;
        if (latch is null)
        {
            log?.Invoke($"{kind} ended ({flipped} changed).");
            return new Latch(key, outcome, now, certain, null);
        }

        return !latch.Certain && certain ? latch with { Outcome = outcome, Certain = true } : latch;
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
        var key = FreightKey(job);
        var source = new JobPlace { CompanyId = job.CompanySourceId, Company = job.CompanySource, CityId = job.CitySourceId, City = job.CitySource };
        var destination = new JobPlace { CompanyId = job.CompanyDestinationId, Company = job.CompanyDestination, CityId = job.CityDestinationId, City = job.CityDestination };

        // Loaded and attached: a cargo-market job's own trailer is attached from the start and loaded at the source; a
        // company trailer reads loaded from the start and is attached at the pickup. Without a market (an older
        // SimHub), attached alone.
        var cargoOnTruck = telemetry.Truck.TrailerAttached is { } attached
            ? attached && (job.CargoLoaded || job.Market.Length == 0)
            : (bool?)null;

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
                cargoOnTruck ?? job.CargoLoaded,
                telemetry.Navigation.Distance)) ?? SpecialCompanies.Unknown;
            source = WithCompany(source, found.SourceId, found.Source);
            destination = WithCompany(destination, found.DestinationId, found.Destination);
        }

        return new ActiveJob
        {
            Kind = special ? JobKind.Special : JobKind.Freight,
            Key = key,
            InProgress = true,
            CargoOnTruck = cargoOnTruck,
            Source = source,
            Destination = destination,
            CargoId = job.CargoId,
            Cargo = CargoName(job.CargoName, job.CargoId),
            Income = job.Income,
            PlannedKm = job.PlannedKm,
            RemainingDeliveryTime = job.RemainingDeliveryTime,
        };
    }

    private static string Describe(ActiveJob job) =>
        $"{(job.Kind == JobKind.Special ? "special transport" : "freight")} {job.Cargo} to {job.Destination.City}";

    private static string Signals(TruckTelemetry telemetry) =>
        $"cargo {(telemetry.Job.CargoLoaded ? "loaded" : "not loaded")}, trailer {telemetry.Truck.TrailerAttached switch
        {
            true => "attached",
            false => "not attached",
            null => "unknown",
        }}";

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

    /// <summary>A job's end, seen once: the job it belongs to, how it ended and when (a freight job's last values).</summary>
    private sealed record Latch(
        string Key,
        JobOutcome Outcome,
        DateTime At,
        bool Certain,
        ActiveJob? FreightJob)
    {
        public ActiveJob Job => FreightJob ?? ActiveJob.None;
    }

    /// <summary>The freight job being followed: its last values, the end flags changed since it appeared, and where it got.</summary>
    private sealed class FollowedFreight(
        string key,
        ActiveJob job)
    {
        public string Key { get; } = key;

        public ActiveJob Job { get; set; } = job;

        public JobEnds Flips { get; set; }

        public bool SpeedLimitSeen { get; set; }

        public bool ReachedDestination { get; set; }

        /// <summary>When the game dropped it; null while it is on.</summary>
        public DateTime? LeftAt { get; set; }

        /// <summary>It left without an end: kept in case it comes back, no longer shown.</summary>
        public bool Settled { get; set; }
    }
}
