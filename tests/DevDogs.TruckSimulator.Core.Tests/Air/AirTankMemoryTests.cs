using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Telemetry;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Tests.Air;

public class AirTankMemoryTests
{
    [Theory]
    [InlineData(TruckGame.Ets2, 145.04)]
    [InlineData(TruckGame.Ats, 123.28)]
    [InlineData(TruckGame.Unknown, 145.04)]
    public void TankMax_ModelNeverLearned_IsTheGamesDefaultTank(
        TruckGame game,
        double expected) =>
        new AirTankMemory().TankMax(game, "vehicle.scania.r_2016").Should().Be(expected);

    [Theory]
    [InlineData(10, 145.04)]
    [InlineData(8.5, 123.28)]
    public void DefaultPsi_IsTheGamesTankInBar(
        double bar,
        double psi) =>
        Math.Round(bar * 14.503773773, 2).Should().Be(psi);

    [Theory]
    [InlineData("vehicle.MAN.TGX_Euro6", "man.tgx_euro6")]
    [InlineData("man.tgx_euro6", "man.tgx_euro6")]
    [InlineData(" vehicle.daf.2021 ", "daf.2021")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Model_DropsTheVehiclePrefixAndCase(
        string? id,
        string expected) =>
        AirTankMemory.Model(id).Should().Be(expected);

    [Fact]
    public void Set_WithOrWithoutPrefix_IsOneModel()
    {
        var memory = new AirTankMemory();

        memory.Set(TruckGame.Ets2, "vehicle.man.tgx_euro6", 166.789).Should().BeTrue();

        memory.TankMax(TruckGame.Ets2, "man.tgx_euro6").Should().Be(166.79);
        memory.Learned(TruckGame.Ats, "man.tgx_euro6").Should().BeNull();
        memory.Count(TruckGame.Ets2).Should().Be(1);
    }

    [Fact]
    public void Set_SameRoundedValue_IsNoChange()
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ats, "peterbilt.579", 123.281);
        var version = memory.Version;

        memory.Set(TruckGame.Ats, "peterbilt.579", 123.279).Should().BeFalse();

        memory.Version.Should().Be(version);
    }

    [Theory]
    [InlineData(TruckGame.Unknown, "scania.r", 140)]
    [InlineData(TruckGame.Ets2, "", 140)]
    [InlineData(TruckGame.Ets2, "scania.r", 0)]
    [InlineData(TruckGame.Ets2, "scania.r", -5)]
    [InlineData(TruckGame.Ets2, "scania.r", 250)]
    [InlineData(TruckGame.Ets2, "scania.r", double.NaN)]
    public void Set_UnknownGameEmptyIdOrImplausiblePressure_IsRefused(
        TruckGame game,
        string id,
        double psi)
    {
        var memory = new AirTankMemory();

        memory.Set(game, id, psi).Should().BeFalse();

        memory.Entries().Should().BeEmpty();
    }

    [Fact]
    public void Forget_ClearsBothGames()
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ets2, "man.tgx", 166.8);
        memory.Set(TruckGame.Ats, "kenworth.w900", 123.28);

        memory.Forget().Should().BeTrue();

        memory.Entries().Should().BeEmpty();
        memory.TankMax(TruckGame.Ets2, "man.tgx").Should().Be(AirTankMemory.Ets2DefaultPsi);
        memory.Forget().Should().BeFalse();
    }

    [Fact]
    public void Forget_OneModel_LeavesTheOthers()
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ets2, "man.tgx", 166.8);
        memory.Set(TruckGame.Ets2, "volvo.fh16", 150);
        memory.Set(TruckGame.Ats, "man.tgx", 130);
        var version = memory.Version;

        memory.Forget(TruckGame.Ets2, "vehicle.man.tgx").Should().BeTrue();

        memory.Version.Should().BeGreaterThan(version);
        memory.TankMax(TruckGame.Ets2, "man.tgx").Should().Be(AirTankMemory.Ets2DefaultPsi);
        memory.Entries().Should().Equal(
            new AirTank(TruckGame.Ets2, "volvo.fh16", 150),
            new AirTank(TruckGame.Ats, "man.tgx", 130));
    }

    [Theory]
    [InlineData(TruckGame.Ets2, "scania.r_2016")]
    [InlineData(TruckGame.Ats, "man.tgx")]
    [InlineData(TruckGame.Unknown, "man.tgx")]
    public void Forget_OneModelNotLearned_IsNoChange(
        TruckGame game,
        string model)
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ets2, "man.tgx", 166.8);
        var version = memory.Version;

        memory.Forget(game, model).Should().BeFalse();

        memory.Version.Should().Be(version);
        memory.Count(TruckGame.Ets2).Should().Be(1);
    }

    [Fact]
    public void Entries_ListsEts2FirstThenAtsByModel()
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ats, "peterbilt.579", 123.28);
        memory.Set(TruckGame.Ets2, "volvo.fh16", 145.04);
        memory.Set(TruckGame.Ets2, "man.tgx", 166.8);

        memory.Entries().Should().Equal(
            new AirTank(TruckGame.Ets2, "man.tgx", 166.8),
            new AirTank(TruckGame.Ets2, "volvo.fh16", 145.04),
            new AirTank(TruckGame.Ats, "peterbilt.579", 123.28));
    }

    [Fact]
    public void SnapshotAndFromJson_RoundTrip()
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ets2, "man.tgx_euro6", 166.79);
        memory.Set(TruckGame.Ats, "peterbilt.579", 123.28);

        var (json, version) = memory.Snapshot();
        var read = AirTankMemory.FromJson(json);

        version.Should().Be(memory.Version);
        read.Entries().Should().Equal(memory.Entries());
        json.Should().Contain("\"version\": 1");
    }

    [Fact]
    public void FromJson_SkipsValuesThatAreNotPressures()
    {
        const string json = """
            {"version":1,"ets2":{"vehicle.Scania.R":145.04,"bad":"x","zero":0,"glitch":300},"ats":[1,2],"future":{}}
            """;

        var memory = AirTankMemory.FromJson(json);

        memory.Entries().Should().Equal(new AirTank(TruckGame.Ets2, "scania.r", 145.04));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void FromJson_NotAJsonObject_Throws(string json)
    {
        var read = () => AirTankMemory.FromJson(json);

        read.Should().Throw<JsonException>();
    }
}
