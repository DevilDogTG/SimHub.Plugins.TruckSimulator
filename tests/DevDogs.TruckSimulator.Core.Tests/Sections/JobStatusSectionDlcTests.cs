using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Telemetry;
using DevDogs.TruckSimulator.Core.Tests.Jobs;

namespace DevDogs.TruckSimulator.Core.Tests.Sections;

/// <summary>
/// Job.Status, Job.InProgress and the job events for car jobs and bus lines, which end by the game's end flags.
/// </summary>
public class JobStatusSectionDlcTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static (FakeSectionHost Host, List<(string Status, bool InProgress)> Seen) Drive(params (TruckTelemetry Telemetry, double At)[] ticks)
    {
        var host = new FakeSectionHost();
        var section = TrackedSection.Status();
        section.Register(host);
        var seen = new List<(string, bool)>();
        foreach (var (telemetry, at) in ticks)
        {
            section.Update(telemetry, _start.AddSeconds(at), host);
            seen.Add(((string)host.Properties[JobStatusSection.Status], (bool)host.Properties[JobStatusSection.InProgress]));
        }

        return (host, seen);
    }

    private static TruckTelemetry Car(
        float distance = 0f,
        JobEnds ends = JobEnds.None) => new()
        {
            CarJob = JobTrackerTests.Car,
            Navigation = new NavigationState { Distance = distance },
            JobEnds = ends,
        };

    [Fact]
    public void CarJob_TakenOngoingCompleted_ThenNoneWhileItsValuesStaySet()
    {
        var (host, seen) = Drive(
            (Car(), 0),
            (Car(5_000f), 1),
            (Car(20f, JobEnds.CarDelivered), 60),
            (Car(20f, JobEnds.CarDelivered), 61),
            (Car(20f, JobEnds.CarDelivered), 63),
            (Car(20f, JobEnds.CarDelivered), 300));

        seen.Should().Equal(
            ("Taken", true),
            ("Ongoing", true),
            ("Completed", false),
            ("Completed", false),
            ("None", false),
            ("None", false));
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobOngoing, JobStatusSection.JobCompleted);
    }

    [Fact]
    public void CarJob_GoneForAMomentAndBack_CarriesOnWithoutEvents()
    {
        var (host, seen) = Drive(
            (Car(), 0),
            (Car(5_000f), 1),
            (new TruckTelemetry(), 2),
            (Car(5_000f), 3),
            (Car(20f, JobEnds.CarDelivered), 60));

        seen.Select(s => s.Status).Should().Equal("Taken", "Ongoing", "None", "Ongoing", "Completed");
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobOngoing, JobStatusSection.JobCompleted);
    }

    [Fact]
    public void BusLine_Cancelled_Abandoned()
    {
        var bus = new TruckTelemetry { BusJob = JobTrackerTests.Bus, Navigation = new NavigationState { Distance = 900f } };

        var (host, seen) = Drive((bus, 0), (bus, 1), (bus with { JobEnds = JobEnds.BusCancelled }, 2));

        seen[^1].Should().Be(("Abandoned", false));
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobOngoing, JobStatusSection.JobAbandoned);
    }

    [Fact]
    public void CarJob_EndFlagAlreadySetWhenSimHubStarts_NotEnded()
    {
        var (host, seen) = Drive((Car(20f, JobEnds.CarDelivered), 0), (Car(20f, JobEnds.CarDelivered), 5));

        seen.Should().Equal(("Taken", true), ("Ongoing", true));
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobOngoing);
    }

    [Fact]
    public void CarJobs_TwoInOneGameSession_BothCompleted()
    {
        var second = JobTrackerTests.Car with { DeadlineMinutes = 9_000 };
        var (host, _) = Drive(
            (Car(5_000f), 0),
            (Car(20f, JobEnds.CarDelivered | JobEnds.CarFinished), 60),
            (Car(20f, JobEnds.CarDelivered | JobEnds.CarFinished), 120),
            (new TruckTelemetry { CarJob = second, Navigation = new NavigationState { Distance = 4_000f }, JobEnds = JobEnds.CarDelivered | JobEnds.CarFinished }, 300),
            (new TruckTelemetry { CarJob = second, Navigation = new NavigationState { Distance = 4_000f }, JobEnds = JobEnds.CarDelivered | JobEnds.CarFinished }, 301),
            (new TruckTelemetry { CarJob = second, Navigation = new NavigationState { Distance = 20f } }, 900));

        host.TriggeredEvents.Count(e => e == JobStatusSection.JobCompleted).Should().Be(2, "the flags flip back as the second car job ends");
    }

    [Fact]
    public void JobStatusReset_RetakesTheCurrentCarJob()
    {
        var host = new FakeSectionHost();
        var section = TrackedSection.Status();
        section.Register(host);
        section.Update(Car(), _start, host);

        host.RunAction(JobStatusSection.JobStatusReset);
        section.Update(Car(), _start.AddSeconds(1), host);

        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobReset, JobStatusSection.JobTaken);
    }

    [Fact]
    public void FreightJob_AfterACarJob_Taken()
    {
        var (host, seen) = Drive(
            (Car(5_000f), 0),
            (Car(5_000f, JobEnds.CarDelivered), 1),
            (new TruckTelemetry { Job = JobTrackerTests.Freight, CarJob = JobTrackerTests.Car }, 10));

        seen[^1].Should().Be(("Taken", true));
        host.TriggeredEvents.Should().Equal(JobStatusSection.JobTaken, JobStatusSection.JobCompleted, JobStatusSection.JobTaken);
    }
}
