using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Air;

public class AirTankTextTests
{
    [Fact]
    public void Summary_Empty_SaysNoneYet() => AirTankText.Summary(new AirTankMemory()).Should().Be("None learned yet");

    [Fact]
    public void Summary_CountsEachGame()
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ets2, "man.tgx", 166.8);
        memory.Set(TruckGame.Ets2, "volvo.fh16", 145.04);
        memory.Set(TruckGame.Ats, "peterbilt.579", 123.28);

        AirTankText.Summary(memory).Should().Be("ETS2: 2 trucks · ATS: 1 truck");
    }

    [Fact]
    public void Details_ListsEachModelInPsiAndBar()
    {
        var memory = new AirTankMemory();
        memory.Set(TruckGame.Ets2, "man.tgx_euro6", 166.79);
        memory.Set(TruckGame.Ats, "peterbilt.579", 123.28);

        AirTankText.Details(memory).Split(Environment.NewLine).Should().Equal(
            "ETS2 man.tgx_euro6: 166.8 psi (11.5 bar)",
            "ATS peterbilt.579: 123.3 psi (8.5 bar)");
    }

    [Fact]
    public void Details_Empty_ExplainsTheGamesTanks() =>
        AirTankText.Details(new AirTankMemory()).Should().Contain("ETS2 10 bar").And.Contain("ATS 8.5 bar");
}
