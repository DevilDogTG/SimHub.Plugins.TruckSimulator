using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Jobs;

public class JobTrackerTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    internal static JobState Freight => new()
    {
        OnJob = true,
        CargoId = "wood",
        CargoName = "Wood",
        CompanySourceId = "tradeaux",
        CompanySource = "Tradeaux",
        CitySourceId = "berlin",
        CitySource = "Berlin",
        CompanyDestinationId = "posped",
        CompanyDestination = "Posped",
        CityDestinationId = "praha",
        CityDestination = "Prague",
        Income = 12_345,
        PlannedKm = 351,
        RemainingDeliveryTime = TimeSpan.FromMinutes(600),
    };

    internal static JobState Special => new()
    {
        OnJob = true,
        SpecialJob = true,
        CargoId = "mystery_box",
        CitySourceId = "kiel",
        CitySource = "Kiel",
        CityDestinationId = "hamburg",
        CityDestination = "Hamburg",
        Income = 50_000,
        PlannedKm = 96,
    };

    internal static CarJobState Car => new()
    {
        OnJob = true,
        CompanySourceId = "vh_dealer",
        CompanySource = "VH Dealer",
        CitySourceId = "reno",
        CitySource = "Reno",
        CompanyDestinationId = "vh_home",
        CompanyDestination = "Customer",
        CityDestinationId = "carson_city",
        CityDestination = "Carson City",
        CargoId = "dealerdocs",
        Income = 900,
        PlannedKm = 51,
        RemainingDeliveryTime = TimeSpan.FromMinutes(95),
        PrioritizesAppearance = true,
    };

    internal static BusJobState Bus => new()
    {
        OnJob = true,
        Market = "tourist_job",
        Income = 1_500,
        PlannedKm = 120,
        Satisfaction = 0.8f,
        StageCount = 4,
        StageIndex = 1,
        FirstStopId = "stop.a",
        Stage = new BusStageState
        {
            SourceStopId = "stop.b",
            SourceStopName = "Bus Station B",
            SourceStopType = "bus_station",
            DestinationStopId = "stop.c",
            DestinationStopName = "Stop C",
            DestinationStopType = "bus_stop",
            TimeToArrival = TimeSpan.FromMinutes(42),
            TimeToDeparture = TimeSpan.FromMinutes(3),
            PassengersBoarding = 12,
            PassengersLeaving = 5,
        },
    };

    [Fact]
    public void Update_NoJob_None()
    {
        var job = new JobTracker().Update(new TruckTelemetry(), _start);

        job.Kind.Should().Be(JobKind.None);
        job.InProgress.Should().BeFalse();
        job.Source.Should().Be(JobPlace.Empty);
    }

    [Fact]
    public void Update_FreightJob_FreightWithTheGamesNames()
    {
        var job = new JobTracker().Update(new TruckTelemetry { Job = Freight }, _start);

        job.Kind.Should().Be(JobKind.Freight);
        job.InProgress.Should().BeTrue();
        job.Source.Should().Be(new JobPlace { CompanyId = "tradeaux", Company = "Tradeaux", CityId = "berlin", City = "Berlin" });
        job.Destination.Should().Be(new JobPlace { CompanyId = "posped", Company = "Posped", CityId = "praha", City = "Prague" });
        job.Cargo.Should().Be("Wood");
        job.Income.Should().Be(12_345);
        job.RemainingDeliveryTime.Should().Be(TimeSpan.FromMinutes(600));
    }

    [Fact]
    public void Update_CargoWithoutName_CargoIsItsId()
    {
        var job = new JobTracker().Update(new TruckTelemetry { Job = Freight with { CargoName = "" } }, _start);

        job.Cargo.Should().Be("wood");
    }

    [Fact]
    public void Update_SpecialTransportWithoutCompanies_SpecialTransportOnBothSides()
    {
        var job = new JobTracker().Update(new TruckTelemetry { Job = Special }, _start);

        job.Kind.Should().Be(JobKind.Special);
        job.Source.Company.Should().Be(JobTracker.SpecialTransport);
        job.Destination.Company.Should().Be(JobTracker.SpecialTransport);
        job.Destination.City.Should().Be("Hamburg");
        job.Cargo.Should().Be("mystery_box");
    }

    [Fact]
    public void Update_SpecialTransport_CompaniesFromTheFinder()
    {
        var finder = new FixedCompanies(new SpecialCompanies("", "", "hs_harbour", "HS Harbour"));
        var telemetry = new TruckTelemetry
        {
            Game = TruckGame.Ets2,
            Job = Special,
            Truck = new TruckState { Position = new WorldPosition { X = 10, Z = 20 } },
        };

        var job = new JobTracker(finder).Update(telemetry, _start);

        job.Destination.Should().Be(new JobPlace { CompanyId = "hs_harbour", Company = "HS Harbour", CityId = "hamburg", City = "Hamburg" });
        job.Source.Company.Should().Be(JobTracker.SpecialTransport);
        finder.Queries.Should().ContainSingle().Which.Should().Be(
            new SpecialJobQuery(TruckGame.Ets2, job.Key, "mystery_box", 96, "kiel", "hamburg", 10, 20, false, 0));
    }

    [Fact]
    public void Update_SpecialFlagWithADestinationCompany_Freight()
    {
        var job = new JobTracker().Update(new TruckTelemetry { Job = Freight with { SpecialJob = true } }, _start);

        job.Kind.Should().Be(JobKind.Freight);
    }

    [Fact]
    public void Update_SpecialFlagLeftOverIntoABusLine_Bus()
    {
        var telemetry = new TruckTelemetry { Job = Special with { OnJob = false }, BusJob = Bus };

        var job = new JobTracker().Update(telemetry, _start);

        job.Kind.Should().Be(JobKind.Bus);
    }

    [Fact]
    public void Update_FreightJobBesideAStaleCarJob_Freight()
    {
        var job = new JobTracker().Update(new TruckTelemetry { Job = Freight, CarJob = Car }, _start);

        job.Kind.Should().Be(JobKind.Freight);
    }

    [Fact]
    public void Update_CarJob_CarWithItsValues()
    {
        var job = new JobTracker().Update(new TruckTelemetry { CarJob = Car }, _start);

        job.Kind.Should().Be(JobKind.Car);
        job.InProgress.Should().BeTrue();
        job.Ended.Should().Be(JobOutcome.None);
        job.Destination.Should().Be(new JobPlace { CompanyId = "vh_home", Company = "Customer", CityId = "carson_city", City = "Carson City" });
        job.Cargo.Should().Be("dealerdocs");
        job.Income.Should().Be(900);
        job.RemainingDeliveryTime.Should().Be(TimeSpan.FromMinutes(95));
        job.Car!.PrioritizesAppearance.Should().BeTrue();
    }

    [Fact]
    public void Update_CarJobDelivered_EndedThenNoJobWhileItsValuesStaySet()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { CarJob = Car }, _start);

        var ended = tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarDelivered }, _start.AddSeconds(1));
        var held = tracker.Update(new TruckTelemetry { CarJob = Car }, _start.AddSeconds(2.5));
        var after = tracker.Update(new TruckTelemetry { CarJob = Car }, _start.AddSeconds(3.5));
        var minutesLater = tracker.Update(new TruckTelemetry { CarJob = Car }, _start.AddMinutes(5));

        ended.Kind.Should().Be(JobKind.Car);
        ended.InProgress.Should().BeFalse();
        ended.Ended.Should().Be(JobOutcome.Completed);
        held.Kind.Should().Be(JobKind.Car, "the end is shown for two seconds");
        after.Kind.Should().Be(JobKind.None);
        minutesLater.Kind.Should().Be(JobKind.None, "the car job's values and flag stay set for minutes");
    }

    [Theory]
    [InlineData(JobEnds.CarCancelled, JobOutcome.Abandoned)]
    [InlineData(JobEnds.CarDelivered, JobOutcome.Completed)]
    [InlineData(JobEnds.CarFinished | JobEnds.CarCancelled, JobOutcome.Abandoned)]
    [InlineData(JobEnds.CarFinished | JobEnds.CarDelivered, JobOutcome.Completed)]
    public void Update_CarJobEndFlag_Outcome(
        JobEnds ends,
        JobOutcome expected)
    {
        var job = new JobTracker().Update(new TruckTelemetry { CarJob = Car, JobEnds = ends }, _start);

        job.Ended.Should().Be(expected);
        job.InProgress.Should().BeFalse();
    }

    [Fact]
    public void Update_FinishedAlone_EndedNowCompletedAfterTheGrace()
    {
        var tracker = new JobTracker();

        var finished = tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarFinished }, _start);
        var later = tracker.Update(new TruckTelemetry { CarJob = Car }, _start + JobTracker.FinishedGrace);

        finished.InProgress.Should().BeFalse();
        finished.Ended.Should().Be(JobOutcome.None, "the flag saying how it ended may rise an update later");
        later.Ended.Should().Be(JobOutcome.Completed);
    }

    [Fact]
    public void Update_FinishedThenCancelled_Abandoned()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarFinished }, _start);

        var cancelled = tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarFinished | JobEnds.CarCancelled }, _start.AddSeconds(0.1));

        cancelled.Ended.Should().Be(JobOutcome.Abandoned);
    }

    [Fact]
    public void Update_TheSameBusLineTakenAgain_ANewJob()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { BusJob = Bus with { FirstDepartureMinutes = 600 } }, _start);
        tracker.Update(new TruckTelemetry { BusJob = Bus with { FirstDepartureMinutes = 600 }, JobEnds = JobEnds.BusCompleted }, _start.AddSeconds(1));

        var again = tracker.Update(new TruckTelemetry { BusJob = Bus with { FirstDepartureMinutes = 900 } }, _start.AddMinutes(3));

        again.Kind.Should().Be(JobKind.Bus);
        again.InProgress.Should().BeTrue();
    }

    [Fact]
    public void Update_EndFlagStillRaisedForTheNextCarJob_NewJobNotEnded()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarDelivered }, _start);

        var next = tracker.Update(new TruckTelemetry { CarJob = Car with { Income = 1_000 }, JobEnds = JobEnds.CarDelivered }, _start.AddSeconds(10));

        next.Kind.Should().Be(JobKind.Car);
        next.InProgress.Should().BeTrue();
    }

    [Fact]
    public void Update_AnotherCarJobAfterTheEnd_InProgressAgain()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarDelivered }, _start);
        tracker.Update(new TruckTelemetry { CarJob = Car }, _start.AddMinutes(1));

        var next = tracker.Update(new TruckTelemetry { CarJob = Car with { CompanyDestinationId = "vh_other" } }, _start.AddMinutes(2));

        next.Kind.Should().Be(JobKind.Car);
        next.InProgress.Should().BeTrue();
    }

    [Fact]
    public void Update_CarFlagWithoutValues_None()
    {
        var job = new JobTracker().Update(new TruckTelemetry { CarJob = new CarJobState { OnJob = true } }, _start);

        job.Kind.Should().Be(JobKind.None);
    }

    [Fact]
    public void Update_BusLine_TheCurrentLeg()
    {
        var job = new JobTracker().Update(new TruckTelemetry { BusJob = Bus }, _start);

        job.Kind.Should().Be(JobKind.Bus);
        job.InProgress.Should().BeTrue();
        job.Source.Should().Be(new JobPlace { CompanyId = "stop.b", Company = "Bus Station B" });
        job.Destination.Should().Be(new JobPlace { CompanyId = "stop.c", Company = "Stop C" });
        job.RemainingDeliveryTime.Should().Be(TimeSpan.FromMinutes(42));
        job.Income.Should().Be(1_500);
        job.Cargo.Should().BeEmpty();
        job.Bus.Should().Be(Bus);
    }

    [Fact]
    public void Update_BusLineMovesToTheNextLeg_SameJob()
    {
        var tracker = new JobTracker();
        var first = tracker.Update(new TruckTelemetry { BusJob = Bus }, _start);

        var next = tracker.Update(new TruckTelemetry { BusJob = Bus with { StageIndex = 2, Stage = Bus.Stage with { DestinationStopName = "Stop D" } } }, _start.AddMinutes(1));

        next.Key.Should().Be(first.Key);
        next.Destination.Company.Should().Be("Stop D");
    }

    [Theory]
    [InlineData(JobEnds.BusCompleted, JobOutcome.Completed)]
    [InlineData(JobEnds.BusCancelled, JobOutcome.Abandoned)]
    public void Update_BusLineEnds_Outcome(
        JobEnds ends,
        JobOutcome expected)
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { BusJob = Bus }, _start);

        var ended = tracker.Update(new TruckTelemetry { BusJob = Bus, JobEnds = ends }, _start.AddSeconds(1));
        var after = tracker.Update(new TruckTelemetry { BusJob = Bus }, _start.AddSeconds(4));

        ended.Ended.Should().Be(expected);
        ended.InProgress.Should().BeFalse();
        after.Kind.Should().Be(JobKind.None);
    }

    [Fact]
    public void Update_FreightEndFlag_DoesNotEndACarJob()
    {
        var job = new JobTracker().Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.Delivered | JobEnds.BusCompleted }, _start);

        job.InProgress.Should().BeTrue();
    }

    private sealed class FixedCompanies(SpecialCompanies companies) : ISpecialJobCompanies
    {
        public List<SpecialJobQuery> Queries { get; } = [];

        public SpecialCompanies Find(SpecialJobQuery query)
        {
            Queries.Add(query);
            return companies;
        }
    }
}
