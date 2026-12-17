using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Sections;

public class JobSectionTests
{
    private static TruckTelemetry Driving(
        float speedMph,
        float limitMph) => new()
    {
        Truck = new TruckState { SpeedMph = speedMph },
        Navigation = new NavigationState { SpeedLimitMph = limitMph },
        NextRestStop = TimeSpan.FromHours(5),
    };

    /// <summary>
    /// Runs one update with the game in miles, so the mph margin applies.
    /// </summary>
    private static FakeSectionHost Run(
        TruckTelemetry telemetry,
        int overSpeedMargin = 3)
    {
        var host = new FakeSectionHost();
        new JobSection(new PluginSettings { OverSpeedMarginMph = overSpeedMargin }, () => UnitOptions.Usa, () => new JobTracker().Update(telemetry, DateTime.UnixEpoch)).Update(telemetry, DateTime.UnixEpoch, host);
        return host;
    }

    [Theory]
    [InlineData(UnitsMode.AutoDetect, null, false)]
    [InlineData(UnitsMode.AutoDetect, false, false)]
    [InlineData(UnitsMode.AutoDetect, true, true)]
    [InlineData(UnitsMode.Uk, null, true)]
    [InlineData(UnitsMode.Usa, false, true)]
    [InlineData(UnitsMode.Europe, true, false)]
    public void Update_UnitsPickTheMargin(
        UnitsMode mode,
        bool? profileInMiles,
        bool expected)
    {
        // 55 mph on a 50 mph road: over a 3 mph margin, not over a 10 km/h (6.2 mph) one.
        var profile = profileInMiles switch
        {
            true => UnitOptions.Usa,
            false => UnitOptions.Europe,
            null => null,
        };
        var settings = new PluginSettings { Units = mode, OverSpeedMarginKmh = 10, OverSpeedMarginMph = 3 };
        var host = new FakeSectionHost();

        new JobSection(settings, () => profile, () => ActiveJob.None).Update(Driving(55f, 50f), DateTime.UnixEpoch, host);

        host.Properties.Should().Contain(JobSection.OverSpeedLimit, expected);
    }

    [Fact]
    public void Update_KmhMargin_PercentageRampsToTheConvertedThreshold()
    {
        // Halfway between a 50 mph limit and the limit plus 8 km/h (about 4.97 mph).
        var settings = new PluginSettings { OverSpeedMarginKmh = 8 };
        var host = new FakeSectionHost();
        var threshold = 50f + (float)(8 / 1.609344);

        new JobSection(settings, () => UnitOptions.Europe, () => ActiveJob.None).Update(Driving((50f + threshold) / 2, 50f), DateTime.UnixEpoch, host);

        ((float)host.Properties[JobSection.OverSpeedLimitPercentage]).Should().BeApproximately(0.5f, 0.0001f);
    }

    [Theory]
    [InlineData(53f, false)]
    [InlineData(53.5f, true)]
    [InlineData(40f, false)]
    public void Update_SpeedAgainstLimitPlusMargin_PublishesOverSpeed(
        float speed,
        bool expected)
    {
        var host = Run(Driving(speed, 50f));

        host.Properties.Should().Contain(JobSection.OverSpeedLimit, expected);
    }

    [Fact]
    public void Update_NoSpeedLimit_NeverOverSpeed()
    {
        var host = Run(Driving(90f, 0f));

        host.Properties.Should().Contain(JobSection.OverSpeedLimit, false);
        host.Properties.Should().Contain(JobSection.OverSpeedLimitPercentage, 0f);
    }

    [Theory]
    [InlineData(50f, 0f)]
    [InlineData(51.5f, 0.5f)]
    [InlineData(60f, 1f)]
    public void Update_PositiveMargin_PercentageRampsFromLimitToThreshold(
        float speed,
        float expected)
    {
        var host = Run(Driving(speed, 50f));

        ((float)host.Properties[JobSection.OverSpeedLimitPercentage]).Should().BeApproximately(expected, 0.0001f);
    }

    [Theory]
    [InlineData(48f, 0f)]
    [InlineData(49f, 0.5f)]
    [InlineData(50f, 1f)]
    public void Update_NegativeMargin_PercentageRampsFromThresholdToLimit(
        float speed,
        float expected)
    {
        var host = Run(Driving(speed, 50f), overSpeedMargin: -2);

        ((float)host.Properties[JobSection.OverSpeedLimitPercentage]).Should().BeApproximately(expected, 0.0001f);
    }

    [Theory]
    [InlineData(0, 59, true)]
    [InlineData(1, 0, false)]
    [InlineData(24, 30, false)]
    public void Update_TimeUntilRest_WarnsUnderOneHourTotal(
        int hours,
        int minutes,
        bool expected)
    {
        var host = Run(Driving(0f, 0f) with { NextRestStop = new TimeSpan(hours, minutes, 0) });

        host.Properties.Should().Contain(JobSection.NextRestWarning, expected);
    }

    [Fact]
    public void Update_LateJob_NegativeTimeLeftAsTheGameReportsIt()
    {
        var telemetry = Driving(0f, 0f) with { Job = new JobState { OnJob = true, RemainingDeliveryTime = TimeSpan.FromMinutes(-75) } };

        var host = Run(telemetry);

        host.Properties.Should().Contain(JobSection.RemainingHours, -1);
        host.Properties.Should().Contain(JobSection.RemainingMinutes, -15);
        host.Properties.Should().Contain(JobSection.RemainingTotalMinutes, -75);
    }

    [Fact]
    public void Update_RemainingDeliveryTime_PublishesParts()
    {
        var telemetry = Driving(0f, 0f) with { Job = new JobState { OnJob = true, RemainingDeliveryTime = new TimeSpan(2, 7, 15, 0) } };

        var host = Run(telemetry);

        host.Properties.Should().Contain(JobSection.RemainingDays, 2);
        host.Properties.Should().Contain(JobSection.RemainingHours, 7);
        host.Properties.Should().Contain(JobSection.RemainingMinutes, 15);
    }
}
