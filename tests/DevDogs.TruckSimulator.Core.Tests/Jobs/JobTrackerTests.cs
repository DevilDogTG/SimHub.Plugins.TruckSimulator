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
        var held = tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarDelivered }, _start.AddSeconds(2.5));
        var after = tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarDelivered }, _start.AddSeconds(3.5));
        var minutesLater = tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarDelivered }, _start.AddMinutes(5));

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
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { CarJob = Car }, _start);

        var job = tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = ends }, _start.AddSeconds(1));

        job.Ended.Should().Be(expected);
        job.InProgress.Should().BeFalse();
    }

    [Fact]
    public void Update_FinishedAlone_EndedNowCompletedAfterTheGrace()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { CarJob = Car }, _start);

        var finished = tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarFinished }, _start.AddSeconds(1));
        var later = tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarFinished }, _start.AddSeconds(1) + JobTracker.FinishedGrace);

        finished.InProgress.Should().BeFalse();
        finished.Ended.Should().Be(JobOutcome.None, "the flag saying how it ended may change an update later");
        later.Ended.Should().Be(JobOutcome.Completed);
    }

    [Fact]
    public void Update_FinishedThenCancelled_Abandoned()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { CarJob = Car }, _start);
        tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarFinished }, _start.AddSeconds(1));

        var cancelled = tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarFinished | JobEnds.CarCancelled }, _start.AddSeconds(1.1));

        cancelled.Ended.Should().Be(JobOutcome.Abandoned);
    }

    [Fact]
    public void Update_TheSameBusLineTakenAgain_ANewJob()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { BusJob = Bus with { FirstDepartureMinutes = 600 } }, _start);
        tracker.Update(new TruckTelemetry { BusJob = Bus with { FirstDepartureMinutes = 600 }, JobEnds = JobEnds.BusCompleted }, _start.AddSeconds(1));

        var again = tracker.Update(new TruckTelemetry { BusJob = Bus with { FirstDepartureMinutes = 900 }, JobEnds = JobEnds.BusCompleted }, _start.AddMinutes(3));

        again.Kind.Should().Be(JobKind.Bus);
        again.InProgress.Should().BeTrue();
    }

    [Fact]
    public void Update_EndFlagStillSetForTheNextCarJob_NewJobNotEnded()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { CarJob = Car }, _start);
        tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarDelivered }, _start.AddSeconds(1));

        var next = tracker.Update(new TruckTelemetry { CarJob = Car with { Income = 1_000 }, JobEnds = JobEnds.CarDelivered }, _start.AddSeconds(10));

        next.Kind.Should().Be(JobKind.Car);
        next.InProgress.Should().BeTrue();
    }

    [Fact]
    public void Update_EndFlagSetWhenSimHubStarts_NotAnEnd()
    {
        var job = new JobTracker().Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarDelivered | JobEnds.CarFinished }, _start);

        job.InProgress.Should().BeTrue();
        job.Ended.Should().Be(JobOutcome.None);
    }

    [Fact]
    public void Update_EndFlagClearedAsTheSecondCarJobEnds_Ended()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarDelivered | JobEnds.CarFinished }, _start);

        var ended = tracker.Update(new TruckTelemetry { CarJob = Car }, _start.AddMinutes(10));

        ended.Ended.Should().Be(JobOutcome.Completed);
    }

    [Fact]
    public void Update_AnotherCarJobAfterTheEnd_InProgressAgain()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { CarJob = Car }, _start);
        tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarDelivered }, _start.AddSeconds(1));
        tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.CarDelivered }, _start.AddMinutes(1));

        var next = tracker.Update(new TruckTelemetry { CarJob = Car with { CompanyDestinationId = "vh_other" }, JobEnds = JobEnds.CarDelivered }, _start.AddMinutes(2));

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
        var after = tracker.Update(new TruckTelemetry { BusJob = Bus, JobEnds = ends }, _start.AddSeconds(4));

        ended.Ended.Should().Be(expected);
        ended.InProgress.Should().BeFalse();
        after.Kind.Should().Be(JobKind.None);
    }

    [Fact]
    public void Update_FreightEndFlag_DoesNotEndACarJob()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { CarJob = Car }, _start);

        var job = tracker.Update(new TruckTelemetry { CarJob = Car, JobEnds = JobEnds.Delivered | JobEnds.BusCompleted }, _start.AddSeconds(1));

        job.InProgress.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, true, "freight_market", true)]
    [InlineData(true, false, "freight_market", false)]
    [InlineData(false, true, "freight_market", false)]
    [InlineData(true, false, "cargo_market", false)]
    [InlineData(true, true, "cargo_market", true)]
    [InlineData(true, false, "", true)]
    public void Update_FreightJob_CargoOnTheTruckWhenLoadedAndAttached(
        bool attached,
        bool loaded,
        string market,
        bool expected)
    {
        var telemetry = new TruckTelemetry { Job = Freight with { CargoLoaded = loaded, Market = market }, Truck = new TruckState { TrailerAttached = attached } };

        var job = new JobTracker().Update(telemetry, _start);

        job.CargoOnTruck.Should().Be(expected);
    }

    [Fact]
    public void Update_NoTrailerValues_CargoOnTruckUnknown()
    {
        var job = new JobTracker().Update(new TruckTelemetry { Job = Freight }, _start);

        job.CargoOnTruck.Should().BeNull();
    }

    [Fact]
    public void FreightKey_SameJobWithAnotherDeadline_AnotherKey()
    {
        var first = JobTracker.FreightKey(Freight with { DeadlineMinutes = 600 });

        var again = JobTracker.FreightKey(Freight with { DeadlineMinutes = 900 });

        again.Should().NotBe(first);
    }

    [Theory]
    [InlineData(JobEnds.Delivered | JobEnds.Finished, JobOutcome.Completed)]
    [InlineData(JobEnds.Cancelled | JobEnds.Finished, JobOutcome.Abandoned)]
    public void Update_FreightJobGoneWithAnEndFlag_EndedWithItsLastValuesForTwoSeconds(
        JobEnds ends,
        JobOutcome expected)
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { Job = Freight }, _start);

        var ended = tracker.Update(new TruckTelemetry { JobEnds = ends }, _start.AddSeconds(1));
        var held = tracker.Update(new TruckTelemetry { JobEnds = ends }, _start.AddSeconds(3));
        var after = tracker.Update(new TruckTelemetry { JobEnds = ends }, _start.AddSeconds(3.5));

        ended.Kind.Should().Be(JobKind.Freight);
        ended.Ended.Should().Be(expected);
        ended.InProgress.Should().BeFalse();
        ended.Destination.City.Should().Be("Prague");
        held.Ended.Should().Be(expected);
        after.Kind.Should().Be(JobKind.None);
    }

    [Fact]
    public void Update_DeliveredFlagBeforeTheJobIsGone_CompletedWhenItGoes()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { Job = Freight }, _start);
        var still = tracker.Update(new TruckTelemetry { Job = Freight, JobEnds = JobEnds.Delivered }, _start.AddSeconds(1));

        var gone = tracker.Update(new TruckTelemetry { JobEnds = JobEnds.Delivered | JobEnds.Finished }, _start.AddSeconds(1.1));

        still.InProgress.Should().BeTrue();
        gone.Ended.Should().Be(JobOutcome.Completed);
    }

    [Fact]
    public void Update_FreightJobGoneWithoutAFlag_ShownAsGoingForTheGrace()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { Job = Freight }, _start);

        var going = tracker.Update(new TruckTelemetry(), _start.AddSeconds(1));
        var gone = tracker.Update(new TruckTelemetry(), _start.AddSeconds(1) + JobTracker.FinishedGrace);

        going.Kind.Should().Be(JobKind.Freight);
        going.InProgress.Should().BeFalse();
        going.Ended.Should().Be(JobOutcome.None);
        gone.Kind.Should().Be(JobKind.None, "short of its destination, no end is shown");
    }

    [Fact]
    public void Update_FreightJobGoneWithoutAFlagAtItsDestination_Completed()
    {
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { Job = Freight, Navigation = new NavigationState { Distance = 900f, SpeedLimitMph = 50f } }, _start);
        tracker.Update(new TruckTelemetry { Job = Freight, Navigation = new NavigationState { Distance = 12f } }, _start.AddSeconds(60));
        tracker.Update(new TruckTelemetry(), _start.AddSeconds(61));

        var job = tracker.Update(new TruckTelemetry(), _start.AddSeconds(62));

        job.Ended.Should().Be(JobOutcome.Completed);
    }

    [Fact]
    public void Update_PickupWithinThirtyMetresBeforeTheCargoIsOn_NotTheDestination()
    {
        var waiting = new TruckState { TrailerAttached = false };
        var tracker = new JobTracker();
        tracker.Update(new TruckTelemetry { Job = Freight with { CargoLoaded = true, Market = "freight_market" }, Truck = waiting, Navigation = new NavigationState { Distance = 900f, SpeedLimitMph = 50f } }, _start);
        tracker.Update(new TruckTelemetry { Job = Freight with { CargoLoaded = true, Market = "freight_market" }, Truck = waiting, Navigation = new NavigationState { Distance = 12f } }, _start.AddSeconds(60));
        tracker.Update(new TruckTelemetry { Truck = waiting }, _start.AddSeconds(61));

        var job = tracker.Update(new TruckTelemetry { Truck = waiting }, _start.AddSeconds(62));

        job.Kind.Should().Be(JobKind.None);
    }

    [Fact]
    public void Update_GameNotReporting_KeepsTheJob()
    {
        var tracker = new JobTracker();
        var on = tracker.Update(new TruckTelemetry { Job = Freight }, _start);

        var inactive = tracker.Update(new TruckTelemetry { Sdk = new SdkState { Active = false } }, _start.AddSeconds(1));

        inactive.Should().Be(on);
    }

    [Fact]
    public void Update_SpecialTransport_TheFinderHearsTheCargoIsOnOnlyWhenAttached()
    {
        var finder = new FixedCompanies(SpecialCompanies.Unknown);
        var tracker = new JobTracker(finder);
        var special = Special with { CargoLoaded = true };

        tracker.Update(new TruckTelemetry { Job = special, Truck = new TruckState { TrailerAttached = false } }, _start);
        tracker.Update(new TruckTelemetry { Job = special, Truck = new TruckState { TrailerAttached = true } }, _start.AddSeconds(1));

        finder.Queries.Select(q => q.CargoLoaded).Should().Equal(false, true);
    }

    [Fact]
    public void Update_Log_TellsTheStartTheCargoAndTheEnd()
    {
        var lines = new List<string>();
        var tracker = new JobTracker(log: lines.Add);
        var job = Freight with { CargoLoaded = true, Market = "freight_market" };

        tracker.Update(new TruckTelemetry { Job = job, Truck = new TruckState { TrailerAttached = false } }, _start);
        tracker.Update(new TruckTelemetry { Job = job, Truck = new TruckState { TrailerAttached = true } }, _start.AddSeconds(1));
        tracker.Update(new TruckTelemetry { JobEnds = JobEnds.Delivered | JobEnds.Finished }, _start.AddSeconds(2));

        lines.Should().Equal(
            "Job: freight Wood to Prague, freight_market; cargo loaded, trailer not attached.",
            "Job: cargo on the truck (cargo loaded, trailer attached).",
            "Job end flags changed: Delivered, Finished (now set: Delivered, Finished).",
            "Job ended: Completed (Delivered changed): freight Wood to Prague.");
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
