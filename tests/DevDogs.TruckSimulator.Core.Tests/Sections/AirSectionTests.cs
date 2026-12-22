using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Sections;

public class AirSectionTests
{
    [Fact]
    public void Register_DeclaresTheEts2TankWithAir()
    {
        var host = new FakeSectionHost();

        new AirSection(new PluginSettings(), new AirTankMemory()).Register(host);

        host.Defaults.Should().Contain(AirSection.TankMax, 145.04);
        host.Defaults.Should().Contain(AirSection.HasAir, true);
    }

    [Theory]
    [InlineData(TruckGame.Ets2, "vehicle.scania.r_2016", 145.04)]
    [InlineData(TruckGame.Ats, "vehicle.peterbilt.579", 123.28)]
    [InlineData(TruckGame.Ats, "", 123.28)]
    public void Update_ModelNeverLearned_PublishesTheGamesTank(
        TruckGame game,
        string id,
        double expected)
    {
        var host = new FakeSectionHost();

        new AirSection(new PluginSettings(), new AirTankMemory()).Update(Truck(game, id, 60), DateTime.UnixEpoch, host);

        host.Properties.Should().Contain(AirSection.TankMax, expected);
        host.Properties.Should().Contain(AirSection.HasAir, true);
    }

    [Fact]
    public void Update_LearnedModel_PublishesItsValue()
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ets2, "man.tgx_euro6", 166.79);
        var host = new FakeSectionHost();

        new AirSection(new PluginSettings(), memory).Update(Truck(TruckGame.Ets2, "vehicle.man.tgx_euro6", 120), DateTime.UnixEpoch, host);

        host.Properties.Should().Contain(AirSection.TankMax, 166.79);
    }

    [Fact]
    public void Update_ReadingsAboveTheValue_RaiseWhatIsPublished()
    {
        var memory = new AirTankMemory();
        var section = new AirSection(new PluginSettings(), memory);
        var host = new FakeSectionHost();

        section.Update(Truck(TruckGame.Ets2, "vehicle.man.tgx_euro6", 160), DateTime.UnixEpoch, host);
        section.Update(Truck(TruckGame.Ets2, "vehicle.man.tgx_euro6", 166.8f), DateTime.UnixEpoch, host);

        host.Properties.Should().Contain(AirSection.TankMax, 160.0);
        memory.Learned(TruckGame.Ets2, "man.tgx_euro6").Should().Be(160);
    }

    [Fact]
    public void Update_AtsCar_HasNoAirKeepsTheGamesTankAndLearnsNothing()
    {
        var memory = new AirTankMemory();
        var section = new AirSection(new PluginSettings(), memory);
        var host = new FakeSectionHost();

        section.Update(Truck(TruckGame.Ats, "vehicle.ford.victoria_06", 150), DateTime.UnixEpoch, host);
        section.Update(Truck(TruckGame.Ats, "vehicle.ford.victoria_06", 150), DateTime.UnixEpoch, host);

        host.Properties.Should().Contain(AirSection.HasAir, false);
        host.Properties.Should().Contain(AirSection.TankMax, 123.28);
        memory.Entries().Should().BeEmpty();
    }

    [Fact]
    public void Update_CarListFollowsTheSetting()
    {
        var settings = new PluginSettings { WheelAtsCarList = "kenworth" };
        var host = new FakeSectionHost();

        new AirSection(settings, new AirTankMemory()).Update(Truck(TruckGame.Ats, "vehicle.kenworth.w900", 100), DateTime.UnixEpoch, host);

        host.Properties.Should().Contain(AirSection.HasAir, false);
    }

    [Fact]
    public void Update_Ets2VehicleNamedLikeAnAtsCar_HasAir()
    {
        var host = new FakeSectionHost();

        new AirSection(new PluginSettings(), new AirTankMemory()).Update(Truck(TruckGame.Ets2, "vehicle.ford.f150_23", 100), DateTime.UnixEpoch, host);

        host.Properties.Should().Contain(AirSection.HasAir, true);
    }

    [Fact]
    public void Driven_IsTheModelAndItsTank()
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ets2, "man.tgx_euro6", 166.79);
        var section = new AirSection(new PluginSettings(), memory);

        section.Driven.Should().BeNull();
        section.Update(Truck(TruckGame.Ets2, "vehicle.MAN.tgx_euro6", 120), DateTime.UnixEpoch, new FakeSectionHost());

        section.Driven.Should().Be(new AirTank(TruckGame.Ets2, "man.tgx_euro6", 166.79));
    }

    [Theory]
    [InlineData(TruckGame.Ats, "vehicle.ford.f150_23")]
    [InlineData(TruckGame.Ets2, "")]
    public void Driven_NoAirOrNoId_IsNull(
        TruckGame game,
        string id)
    {
        var section = new AirSection(new PluginSettings(), new AirTankMemory());
        section.Update(Truck(game, "vehicle.man.tgx", 100), DateTime.UnixEpoch, new FakeSectionHost());

        section.Update(Truck(game, id, 100), DateTime.UnixEpoch, new FakeSectionHost());

        section.Driven.Should().BeNull();
    }

    private static TruckTelemetry Truck(
        TruckGame game,
        string id,
        float psi) => new()
    {
        Game = game,
        Truck = new TruckState { Id = id, AirPressure = psi, EngineEnabled = true },
        Sdk = new SdkState { Timestamp = 1_000_000 },
    };
}
