using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Jobs;

public sealed class DepotListTests : IDisposable
{
    internal const string Csv = """
        company,city,x,z,name
        cont_port,helsinki,46522.7,-56000,Container port
        ateria,helsinki,46900,-56066,Ateria
        sc_frm,yakima,-96100,-56200,Sunshine Crops, Yakima
        bad,line
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ddts-depots-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    [Fact]
    public void Parse_LinesThatParse()
    {
        var list = DepotList.Parse(new StringReader(Csv));

        list.Count.Should().Be(3);
        list.Nearest("yakima", -96118, -56195, 1000).Should().Be(new Depot("sc_frm", "Sunshine Crops, Yakima", "yakima", -96100, -56200));
    }

    [Fact]
    public void Nearest_TheCitysNearestDepotWithinTheDistance()
    {
        var list = DepotList.Parse(new StringReader(Csv));

        list.Nearest("helsinki", 46522.71, -56066.07, 1000)!.Company.Should().Be("cont_port");
        list.Nearest("helsinki", 46880, -56066, 1000)!.Company.Should().Be("ateria");
        list.Nearest("helsinki", 50000, -56066, 1000).Should().BeNull();
        list.Nearest("espoo", 46522.71, -56066.07, 1000).Should().BeNull("only the city's own depots count");
    }

    [Theory]
    [InlineData(TruckGame.Ets2, "helsinki", 46522.71, -56066.07, "cont_port")]
    [InlineData(TruckGame.Ats, "yakima", -96118.39, -56195.26, "sc_frm")]
    public void LoadEmbedded_TheMeasuredSpecialTransportTargets(
        TruckGame game,
        string city,
        double x,
        double z,
        string company)
    {
        // The targets of the special transports driven on 2026-12-16 (ETS2 to Helsinki, ATS Omak - Yakima).
        var list = DepotList.LoadEmbedded(game)!;

        list.Count.Should().BeGreaterThan(1500);
        list.Nearest(city, x, z, 1000)!.Company.Should().Be(company);
    }

    [Fact]
    public void LoadEmbedded_OtherGame_None()
    {
        DepotList.LoadEmbedded(TruckGame.Unknown).Should().BeNull();
    }

    [Fact]
    public void DepotLists_BuiltListAheadOfTheBuiltIn_ReadAgainWhenChanged()
    {
        Directory.CreateDirectory(_folder);
        var builtIn = DepotList.Parse(new StringReader("company,city,x,z,name\nbuiltin,helsinki,0,0,Built in\n"));
        var lists = new DepotLists(_ => _folder, _ => builtIn);

        lists.For(TruckGame.Ets2).Should().BeSameAs(builtIn, "no list was built");

        File.WriteAllText(Path.Combine(_folder, DepotLists.FileName), Csv);
        lists.For(TruckGame.Ets2)!.Count.Should().Be(3);

        File.WriteAllText(Path.Combine(_folder, DepotLists.FileName), "company,city,x,z,name\nnew,helsinki,0,0,New\n");
        File.SetLastWriteTimeUtc(Path.Combine(_folder, DepotLists.FileName), DateTime.UtcNow.AddMinutes(1));
        lists.For(TruckGame.Ets2)!.Nearest("helsinki", 0, 0, 1)!.Company.Should().Be("new");
    }
}
