using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Telemetry;
using DevDogs.TruckSimulator.Core.Tests.Jobs;

namespace DevDogs.TruckSimulator.Core.Tests.Sections;

public class JobModelSectionTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static FakeSectionHost Run(params TruckTelemetry[] ticks)
    {
        var host = new FakeSectionHost();
        var section = TrackedSection.Model();
        section.Register(host);
        for (var i = 0; i < ticks.Length; i++)
        {
            section.Update(ticks[i], _start.AddSeconds(i), host);
        }

        return host;
    }

    [Fact]
    public void Register_DeclaresEveryProperty()
    {
        var host = new FakeSectionHost();

        TrackedSection.Model().Register(host);

        host.Defaults.Keys.Should().BeEquivalentTo(
            "Job.Kind",
            "Job.Source.Company",
            "Job.Source.City",
            "Job.Destination.Company",
            "Job.Destination.City",
            "Job.Cargo",
            "Job.Income",
            "Job.Bus.StopIndex",
            "Job.Bus.StopCount",
            "Job.Bus.NextStop",
            "Job.Bus.NextStopType",
            "Job.Bus.MinutesToArrival",
            "Job.Bus.MinutesToDeparture",
            "Job.Bus.PassengersBoarding",
            "Job.Bus.PassengersLeaving",
            "Job.Bus.Satisfaction",
            "Job.Car.PrioritizesTime",
            "Job.Car.PrioritizesAppearance",
            "Job.Car.PrioritizesHandling");
        host.Defaults.Should().Contain(JobModelSection.Kind, "None");
        host.Defaults[JobModelSection.Income].Should().BeOfType<long>();
    }

    [Fact]
    public void Update_FreightJob_PublishesTheJob()
    {
        var host = Run(new TruckTelemetry { Job = JobTrackerTests.Freight });

        host.Properties.Should().Contain(JobModelSection.Kind, "Freight");
        host.Properties.Should().Contain(JobModelSection.SourceCompany, "Tradeaux");
        host.Properties.Should().Contain(JobModelSection.SourceCity, "Berlin");
        host.Properties.Should().Contain(JobModelSection.DestinationCompany, "Posped");
        host.Properties.Should().Contain(JobModelSection.DestinationCity, "Prague");
        host.Properties.Should().Contain(JobModelSection.Cargo, "Wood");
        host.Properties.Should().Contain(JobModelSection.Income, 12_345L);
        host.Properties.Should().Contain(JobModelSection.BusStopCount, 0);
        host.Properties.Should().Contain(JobModelSection.CarPrioritizesAppearance, false);
    }

    [Fact]
    public void Update_BusLine_PublishesTheCurrentLeg()
    {
        var host = Run(new TruckTelemetry { BusJob = JobTrackerTests.Bus });

        host.Properties.Should().Contain(JobModelSection.Kind, "Bus");
        host.Properties.Should().Contain(JobModelSection.SourceCompany, "Bus Station B");
        host.Properties.Should().Contain(JobModelSection.DestinationCompany, "Stop C");
        host.Properties.Should().Contain(JobModelSection.BusStopIndex, 2);
        host.Properties.Should().Contain(JobModelSection.BusStopCount, 4);
        host.Properties.Should().Contain(JobModelSection.BusNextStop, "Stop C");
        host.Properties.Should().Contain(JobModelSection.BusNextStopType, "bus_stop");
        host.Properties.Should().Contain(JobModelSection.BusMinutesToArrival, 42);
        host.Properties.Should().Contain(JobModelSection.BusMinutesToDeparture, 3);
        host.Properties.Should().Contain(JobModelSection.BusPassengersBoarding, 12);
        host.Properties.Should().Contain(JobModelSection.BusPassengersLeaving, 5);
        host.Properties.Should().Contain(JobModelSection.BusSatisfaction, 0.8f);
    }

    [Fact]
    public void Update_CarJob_PublishesTheCustomersPriorities()
    {
        var host = Run(new TruckTelemetry { CarJob = JobTrackerTests.Car with { PrioritizesTime = true } });

        host.Properties.Should().Contain(JobModelSection.Kind, "Car");
        host.Properties.Should().Contain(JobModelSection.CarPrioritizesTime, true);
        host.Properties.Should().Contain(JobModelSection.CarPrioritizesAppearance, true);
        host.Properties.Should().Contain(JobModelSection.CarPrioritizesHandling, false);
    }

    [Fact]
    public void Update_JobGone_EmptiesTheValues()
    {
        var host = Run(new TruckTelemetry { BusJob = JobTrackerTests.Bus }, new TruckTelemetry());

        host.Properties.Should().Contain(JobModelSection.Kind, "None");
        host.Properties.Should().Contain(JobModelSection.SourceCompany, "");
        host.Properties.Should().Contain(JobModelSection.BusNextStop, "");
        host.Properties.Should().Contain(JobModelSection.BusStopIndex, 0);
        host.Properties.Should().Contain(JobModelSection.Income, 0L);
    }
}
