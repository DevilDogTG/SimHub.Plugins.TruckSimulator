using System.Text;
using DevDogs.TruckSimulator.GameData.Companies;
using DevDogs.TruckSimulator.GameData.Scs;

namespace DevDogs.TruckSimulator.Core.Tests.GameData;

public class DepotScanTests
{
    private static readonly Dictionary<ulong, string> Companies = new()
    {
        [ScsToken.Encode("cont_port")] = "cont_port",
        [ScsToken.Encode("ateria")] = "ateria",
    };

    /// <summary>
    /// A sector's bytes: some other data, a company item (header, city, prefab, company, node, no spawn points), more
    /// data, and the node record when <paramref name="nodeRecord"/>.
    /// </summary>
    private static byte[] Sector(
        string company,
        string city,
        bool nodeRecord = true,
        uint type = MapDepots.CompanyItemType)
    {
        var m = new MemoryStream();
        var w = new BinaryWriter(m);
        w.Write(907);
        w.Write(new byte[33]);
        w.Write(type);
        w.Write(0xABCDEF01UL); // uid
        foreach (var f in new[] { 46400f, 0f, -56200f, 0f, 0f, 46700f, 20f, -55900f, 0f, 0f })
        {
            w.Write(f); // kdop min[5], max[5]
        }

        w.Write(0u); // flags
        w.Write((byte)0); // view distance
        w.Write(ScsToken.Encode(city));
        w.Write(0x1234UL); // prefab
        w.Write(ScsToken.Encode(company));
        w.Write(0x777UL); // node
        w.Write(0); // spawn points
        w.Write(new byte[40]);
        if (nodeRecord)
        {
            w.Write(0x777UL);
            w.Write(46580 * 256);
            w.Write(5 * 256);
            w.Write(-56010 * 256);
            w.Write(new byte[36]);
        }

        w.Write(new byte[16]);
        return m.ToArray();
    }

    private static Dictionary<ulong, MapDepot> Scan(byte[] sector)
    {
        var depots = new Dictionary<ulong, MapDepot>();
        MapDepots.Scan(sector, "sec+0090-0109", Companies, depots);
        return depots;
    }

    [Fact]
    public void Scan_CompanyItem_TheDepotAtItsNode()
    {
        Scan(Sector("cont_port", "helsinki")).Values.Should().ContainSingle()
            .Which.Should().Be(new MapDepot(0xABCDEF01UL, "cont_port", "helsinki", 46580, -56010, "sec+0090-0109"));
    }

    [Fact]
    public void Scan_NoNodeRecord_TheItemsMiddle()
    {
        var depot = Scan(Sector("cont_port", "helsinki", nodeRecord: false)).Values.Single();

        (depot.X, depot.Z).Should().Be((46550, -56050));
    }

    [Fact]
    public void Scan_UnknownCompanyOrOtherItemType_Nothing()
    {
        Scan(Sector("marina", "helsinki")).Should().BeEmpty();
        Scan(Sector("cont_port", "helsinki", type: 5)).Should().BeEmpty();
    }

    [Fact]
    public void Token_OnlyWholeTokens()
    {
        MapDepots.Token(ScsToken.Encode("helsinki")).Should().Be("helsinki");
        MapDepots.Token(0).Should().BeNull();
        MapDepots.Token(ulong.MaxValue).Should().BeNull();
        MapDepots.Token(38UL * 5).Should().BeNull("a zero digit before the last is no token");
    }

    [Fact]
    public void CompanyNames_Parse_NameOrToken()
    {
        var sii = """
            SiiNunit
            {
            company_permanent: company.permanent.cont_port
            {
            	name: "Container port"
            	sort_name: "container port"
            }
            company_permanent : company.permanent.secret
            {
            	name: "@@company_secret@@"
            }
            company_permanent: company.permanent.plain
            {
            	sort_name: "plain"
            }
            }
            """;

        CompanyNames.Parse(sii).Should().Equal(("cont_port", "Container port"), ("secret", "secret"), ("plain", "plain"));
    }

    [Fact]
    public void DepotListFile_Write_OneLinePerDepotNameLast()
    {
        var text = new StringWriter { NewLine = "\n" };

        DepotListFile.Write(
            text,
            [new MapDepot(1, "cont_port", "helsinki", 46580.126, -56010.5, "s"), new MapDepot(2, "ateria", "helsinki", 1, 2, "s")],
            new Dictionary<string, string> { ["cont_port"] = "Container port, Helsinki" });

        text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().Equal(
            DepotListFile.Header,
            "cont_port,helsinki,46580.13,-56010.5,Container port, Helsinki",
            "ateria,helsinki,1,2,ateria");
    }
}
