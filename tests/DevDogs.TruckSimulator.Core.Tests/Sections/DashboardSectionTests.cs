using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Sections;

namespace DevDogs.TruckSimulator.Core.Tests.Sections;

public class DashboardSectionTests
{
    [Fact]
    public void Register_UnknownProfile_DeclaresMetricAndAction()
    {
        var host = new FakeSectionHost();
        var section = new DashboardSection(new PluginSettings(), () => null);

        section.Register(host);

        host.Defaults.Should().Contain(DashboardSection.DisplayUnitMetric, true);
        host.Actions.Should().ContainKey(DashboardSection.SwitchDisplayUnit);
    }

    [Fact]
    public void Register_ProfileInMiles_DeclaresImperial()
    {
        var host = new FakeSectionHost();
        var section = new DashboardSection(new PluginSettings(), () => UnitOptions.Usa);

        section.Register(host);

        host.Defaults.Should().Contain(DashboardSection.DisplayUnitMetric, false);
    }

    [Theory]
    [InlineData(UnitsMode.AutoDetect, false, true)]
    [InlineData(UnitsMode.AutoDetect, true, false)]
    [InlineData(UnitsMode.Europe, true, true)]
    [InlineData(UnitsMode.Uk, false, false)]
    [InlineData(UnitsMode.Usa, false, false)]
    public void Update_FollowsTheUnitsSetting(
        UnitsMode mode,
        bool profileInMiles,
        bool metric)
    {
        var host = new FakeSectionHost();
        var profile = profileInMiles ? UnitOptions.Usa : UnitOptions.Europe;
        var section = new DashboardSection(new PluginSettings { Units = mode }, () => profile);

        section.Update(host);

        host.Properties.Should().Contain(DashboardSection.DisplayUnitMetric, metric);
        section.Metric.Should().Be(metric);
    }

    [Fact]
    public void Update_ProfileChanges_FollowsIt()
    {
        var host = new FakeSectionHost();
        UnitOptions? profile = UnitOptions.Europe;
        var section = new DashboardSection(new PluginSettings(), () => profile);
        section.Update(host);

        profile = UnitOptions.Usa;
        section.Update(host);

        host.Properties.Should().Contain(DashboardSection.DisplayUnitMetric, false);
    }

    [Fact]
    public void SwitchDisplayUnit_TurnsTheUnitsOverAndBack()
    {
        var host = new FakeSectionHost();
        var section = new DashboardSection(new PluginSettings(), () => UnitOptions.Europe);
        section.Register(host);

        host.RunAction(DashboardSection.SwitchDisplayUnit);

        host.Properties.Should().Contain(DashboardSection.DisplayUnitMetric, false);
        section.Metric.Should().BeFalse();

        section.Update(host);

        host.Properties.Should().Contain(DashboardSection.DisplayUnitMetric, false);

        host.RunAction(DashboardSection.SwitchDisplayUnit);

        host.Properties.Should().Contain(DashboardSection.DisplayUnitMetric, true);
    }

    [Fact]
    public void SwitchDisplayUnit_EndsWhenTheUnitsChange()
    {
        var host = new FakeSectionHost();
        var settings = new PluginSettings { Units = UnitsMode.Europe };
        var section = new DashboardSection(settings, () => null);
        section.Register(host);
        host.RunAction(DashboardSection.SwitchDisplayUnit);

        settings.Units = UnitsMode.Usa;
        section.Update(host);

        host.Properties.Should().Contain(DashboardSection.DisplayUnitMetric, false);

        settings.Units = UnitsMode.Europe;
        section.Update(host);

        host.Properties.Should().Contain(DashboardSection.DisplayUnitMetric, true);
    }
}
