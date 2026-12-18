using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Telemetry;
using DevDogs.TruckSimulator.Core.Tests.Jobs;

namespace DevDogs.TruckSimulator.Core.Tests.Sections;

/// <summary>
/// Job.Status, Job.InProgress and the job events for a freight job (special transport included): taken when it
/// appears, loading at the pickup, ongoing once the cargo is on the truck, completed or abandoned by the game's end
/// flags, which flip as a job ends and stay so.
/// </summary>
public class JobStatusSectionTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static (FakeSectionHost Host, List<string> Statuses, List<bool> InProgress) Drive(params (TruckTelemetry Telemetry, double At)[] ticks)
    {
        var host = new FakeSectionHost();
        var section = TrackedSection.Status();
        section.Register(host);
        var statuses = new List<string>();
        var inProgress = new List<bool>();
        foreach (var (telemetry, at) in ticks)
        {
            section.Update(telemetry, _start.AddSeconds(at), host);
            statuses.Add((string)host.Properties[JobStatusSection.Status]);
            inProgress.Add((bool)host.Properties[JobStatusSection.InProgress]);
        }

        return (host, statuses, inProgress);
    }

    /// <summary>A freight job update: a company trailer (freight market) unless told otherwise.</summary>
    private static TruckTelemetry Freight(
        float distance = 0f,
        bool? attached = false,
        bool loaded = true,
        string market = "freight_market",
        JobEnds ends = JobEnds.None,
        bool onJob = true,
        float speedLimit = 0f,
        string cargo = "wood") => new()
        {
            Job = JobTrackerTests.Freight with { OnJob = onJob, CargoId = cargo, CargoLoaded = loaded, Market = market },
            Truck = new TruckState { TrailerAttached = attached },
            Navigation = new NavigationState { Distance = distance, SpeedLimitMph = speedLimit },
            JobEnds = ends,
        };

    /// <summary>The job gone: the game dropped it, its values cleared.</summary>
    private static TruckTelemetry Gone(JobEnds ends = JobEnds.None) => new() { JobEnds = ends, Truck = new TruckState { TrailerAttached = false } };

    [Fact]
    public void Update_NoJob_StatusNoneWithoutEvents()
    {
        var (host, statuses, _) = Drive((new TruckTelemetry(), 0));

        statuses.Should().Equal("None");
        host.TriggeredEvents.Should().BeEmpty();
    }

    [Fact]
    public void Update_JobAppears_StatusTaken()
    {
        var (host, statuses, inProgress) = Drive((Freight(), 0));

        statuses.Should().Equal("Taken");
        inProgress.Should().Equal(true);
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken);
    }

    [Fact]
    public void FreightMarket_TakenWhileDrivingToTheTrailer_LoadingThere_OngoingOnceAttached()
    {
        var (host, statuses, _) = Drive(
            (Freight(), 0),
            (Freight(4_000f), 1),
            (Freight(3_000f), 60),
            (Freight(0f), 120),
            (Freight(0f), 122.5),
            (Freight(250_000f, attached: true), 150));

        statuses.Should().Equal("Taken", "Taken", "Taken", "Taken", "Loading", "Ongoing");
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobLoading, JobStatusSection.JobOngoing);
    }

    [Fact]
    public void Update_NoRouteYetAtTheStart_NotLoading()
    {
        var (_, statuses, _) = Drive((Freight(), 0), (Freight(), 1), (Freight(), 5));

        statuses.Should().Equal("Taken", "Taken", "Taken");
    }

    [Fact]
    public void CargoMarket_OwnTrailerAttached_OngoingOnceLoaded()
    {
        var (_, statuses, _) = Drive(
            (Freight(attached: true, loaded: false, market: "cargo_market"), 0),
            (Freight(2_000f, attached: true, loaded: false, market: "cargo_market"), 1),
            (Freight(300_000f, attached: true, loaded: true, market: "cargo_market"), 90));

        statuses.Should().Equal("Taken", "Taken", "Ongoing");
    }

    [Fact]
    public void QuickJob_CargoOnFromTheStart_OngoingAtTheNextUpdate()
    {
        var (host, statuses, _) = Drive((Freight(attached: true, market: "quick_job"), 0), (Freight(attached: true, market: "quick_job"), 0.1));

        statuses.Should().Equal("Taken", "Ongoing");
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobOngoing);
    }

    [Fact]
    public void Update_TrailerDetachedAfterOngoing_StaysOngoing()
    {
        var (_, statuses, _) = Drive((Freight(attached: true), 0), (Freight(500f, attached: true), 1), (Freight(40f, attached: false), 600));

        statuses[^1].Should().Be("Ongoing");
    }

    [Fact]
    public void Update_PickupRouteEndsCloseThenJumpsToTheDelivery_NotCompleted()
    {
        var (host, statuses, _) = Drive(
            (Freight(), 0),
            (Freight(900f, speedLimit: 50f), 1),
            (Freight(20f), 60),
            (Freight(5_000f, attached: true), 70),
            (Freight(5_000f, attached: true), 70.1),
            (Freight(5_000f, attached: true), 70.2));

        statuses[^1].Should().Be("Ongoing");
        host.TriggeredEvents.Should().NotContain(JobStatusSection.JobCompleted);
    }

    [Fact]
    public void Delivered_CompletedForTwoSeconds_ThenNone()
    {
        var (host, statuses, inProgress) = Drive(
            (Freight(attached: true), 0),
            (Freight(800f, attached: true), 1),
            (Freight(63f, attached: true), 600),
            (Gone(JobEnds.Delivered | JobEnds.Finished), 640),
            (Gone(JobEnds.Delivered | JobEnds.Finished), 641),
            (Gone(JobEnds.Delivered | JobEnds.Finished), 643));

        statuses.Should().Equal("Taken", "Ongoing", "Ongoing", "Completed", "Completed", "None");
        inProgress.Should().Equal(true, true, true, false, false, false);
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobOngoing, JobStatusSection.JobCompleted);
    }

    [Fact]
    public void Cancelled_Abandoned()
    {
        var (host, statuses, _) = Drive(
            (Freight(attached: true), 0),
            (Freight(800f, attached: true), 1),
            (Gone(JobEnds.Cancelled | JobEnds.Finished), 30));

        statuses[^1].Should().Be("Abandoned");
        host.TriggeredEvents.Should().EndWith(JobStatusSection.JobAbandoned);
    }

    [Fact]
    public void TwoDeliveriesInOneGameSession_BothCompleted()
    {
        const JobEnds set = JobEnds.Delivered | JobEnds.Finished;
        var (host, _, _) = Drive(
            (Freight(800f, attached: true), 0),
            (Freight(800f, attached: true), 1),
            (Gone(set), 600),
            (Gone(set), 700),
            (Freight(900f, attached: true, cargo: "steel", ends: set), 800),
            (Freight(900f, attached: true, cargo: "steel", ends: set), 801),
            (Gone(), 1_400));

        host.TriggeredEvents.Count(e => e == JobStatusSection.JobCompleted).Should().Be(2, "the flags flip back as the second job ends");
    }

    [Fact]
    public void FlagsAlreadySetWhenSimHubStarts_JobNotEnded()
    {
        var (host, statuses, _) = Drive(
            (Freight(800f, attached: true, ends: JobEnds.Delivered | JobEnds.Finished), 0),
            (Freight(800f, attached: true, ends: JobEnds.Delivered | JobEnds.Finished), 1));

        statuses.Should().Equal("Taken", "Ongoing");
        host.TriggeredEvents.Should().NotContain(JobStatusSection.JobCompleted);
    }

    [Fact]
    public void ResultsScreen_FrozenNearTheDestination_OngoingUntilTheGameEndsTheJob()
    {
        var (_, statuses, _) = Drive(
            (Freight(attached: true), 0),
            (Freight(800f, attached: true, speedLimit: 19f), 1),
            (Freight(5f, attached: true), 500),
            (Freight(63f, attached: true), 520),
            (Freight(63f, attached: true), 525));

        statuses[^1].Should().Be("Ongoing");
    }

    [Fact]
    public void ResultsScreenLeftForTheMenu_CompletedAtTheNextProfileLoad()
    {
        var (host, statuses, _) = Drive(
            (Freight(attached: true), 0),
            (Freight(63f, attached: true), 1),
            (Gone(JobEnds.Delivered | JobEnds.Finished), 900));

        statuses[^1].Should().Be("Completed");
        host.TriggeredEvents.Should().EndWith(JobStatusSection.JobCompleted);
    }

    [Fact]
    public void GameRestarted_FlagsResetWithTheJobGone_NotCompleted()
    {
        const JobEnds set = JobEnds.Delivered | JobEnds.Finished;
        var (host, statuses, _) = Drive(
            (Freight(800f, attached: true, ends: set) with { Sdk = new SdkState { Timestamp = 9_000_000 } }, 0),
            (Freight(800f, attached: true, ends: set) with { Sdk = new SdkState { Timestamp = 9_100_000 } }, 1),
            (Gone() with { Sdk = new SdkState { Timestamp = 50_000 } }, 300),
            (Gone() with { Sdk = new SdkState { Timestamp = 60_000 } }, 301));

        statuses[^1].Should().Be("None");
        host.TriggeredEvents.Should().NotContain(JobStatusSection.JobCompleted);
    }

    [Fact]
    public void GameRestarted_FirstUpdateWithTheClockAtZero_NotCompleted()
    {
        const JobEnds set = JobEnds.Delivered | JobEnds.Finished;
        var (host, statuses, _) = Drive(
            (Freight(800f, attached: true, ends: set) with { Sdk = new SdkState { Timestamp = 9_000_000 } }, 0),
            (Freight(800f, attached: true, ends: set) with { Sdk = new SdkState { Timestamp = 9_100_000 } }, 1),
            (Gone() with { Sdk = new SdkState { Timestamp = 0 } }, 300),
            (Gone() with { Sdk = new SdkState { Timestamp = 20_000 } }, 301),
            (Gone() with { Sdk = new SdkState { Timestamp = 40_000 } }, 302));

        statuses[^1].Should().Be("None");
        host.TriggeredEvents.Should().NotContain(JobStatusSection.JobCompleted);
    }

    [Fact]
    public void GameRestarted_TheSameJobBackAfterAClockAtZero_ACancelIsStillAbandoned()
    {
        const JobEnds set = JobEnds.Delivered | JobEnds.Finished;
        var (_, statuses, _) = Drive(
            (Freight(800f, attached: true, ends: set) with { Sdk = new SdkState { Timestamp = 9_000_000 } }, 0),
            (Freight(800f, attached: true, ends: set) with { Sdk = new SdkState { Timestamp = 9_100_000 } }, 1),
            (Freight(800f, attached: true) with { Sdk = new SdkState { Timestamp = 0 } }, 300),
            (Freight(800f, attached: true) with { Sdk = new SdkState { Timestamp = 20_000 } }, 301),
            (Gone(JobEnds.Cancelled | JobEnds.Finished) with { Sdk = new SdkState { Timestamp = 900_000 } }, 400));

        statuses[^1].Should().Be("Abandoned");
    }

    [Fact]
    public void SaveLoadedBackIntoADeliveredJob_TakenAgain()
    {
        const JobEnds set = JobEnds.Delivered | JobEnds.Finished;
        var (host, _, _) = Drive(
            (Freight(800f, attached: true), 0),
            (Freight(800f, attached: true), 1),
            (Gone(set), 600),
            (Gone(set), 603),
            (Freight(800f, attached: true, ends: set), 700),
            (Freight(800f, attached: true, ends: set), 701));

        host.TriggeredEvents.Should().Equal(
            JobStatusSection.JobTaken,
            JobStatusSection.JobOngoing,
            JobStatusSection.JobCompleted,
            JobStatusSection.JobTaken,
            JobStatusSection.JobOngoing);
    }

    [Fact]
    public void WithoutTrailerValues_OngoingOnARoute_CompletedWhenGoneAtTheDestination()
    {
        var (host, statuses, _) = Drive(
            (Freight(attached: null), 0),
            (Freight(800f, attached: null, speedLimit: 50f), 1),
            (Freight(20f, attached: null), 500),
            (Gone() with { Truck = new TruckState() }, 520),
            (Gone() with { Truck = new TruckState() }, 520.6));

        statuses.Should().Equal("Taken", "Ongoing", "Ongoing", "Ongoing", "Completed");
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobOngoing, JobStatusSection.JobCompleted);
    }

    [Fact]
    public void GoneShortOfTheDestinationWithoutAFlag_NoneWithoutEvents_BackCarriesOn()
    {
        var (host, statuses, _) = Drive(
            (Freight(attached: true), 0),
            (Freight(80_000f, attached: true, speedLimit: 50f), 1),
            (Gone(), 2),
            (Gone(), 3),
            (Freight(80_000f, attached: true), 4));

        statuses.Should().Equal("Taken", "Ongoing", "Ongoing", "None", "Ongoing");
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobOngoing);
    }

    [Fact]
    public void ReplacedByAnotherJobWithoutAFlag_AbandonedThenTheNewJob()
    {
        var (host, statuses, _) = Drive(
            (Freight(attached: true), 0),
            (Freight(80_000f, attached: true), 1),
            (Freight(10_000f, cargo: "steel"), 2),
            (Freight(10_000f, cargo: "steel"), 4.5));

        statuses.Should().Equal("Taken", "Ongoing", "Abandoned", "Taken");
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobOngoing, JobStatusSection.JobAbandoned, JobStatusSection.JobTaken);
    }

    [Fact]
    public void JobStatusReset_TriggersResetAndRetakesCurrentJob()
    {
        var host = new FakeSectionHost();
        var section = TrackedSection.Status();
        section.Register(host);
        section.Update(Freight(), _start, host);

        host.RunAction(JobStatusSection.JobStatusReset);
        section.Update(Freight(), _start.AddSeconds(1), host);

        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobReset, JobStatusSection.JobTaken);
        host.Properties.Should().Contain(JobStatusSection.Status, "Taken");
    }

    [Fact]
    public void SpecialTransport_DeliveredKeepsItsKindThroughTheHold()
    {
        var special = new TruckTelemetry { Job = JobTrackerTests.Special with { CargoLoaded = true }, Truck = new TruckState { TrailerAttached = true } };
        var tracked = TrackedSection.Status();
        var host = new FakeSectionHost();
        tracked.Register(host);

        tracked.Update(special, _start, host);
        tracked.Update(special, _start.AddSeconds(1), host);
        tracked.Update(Gone(JobEnds.Delivered | JobEnds.Finished), _start.AddSeconds(300), host);

        tracked.Job.Kind.Should().Be(JobKind.Special);
        tracked.Job.Ended.Should().Be(JobOutcome.Completed);
        host.Properties.Should().Contain(JobStatusSection.Status, "Completed");
    }
}
