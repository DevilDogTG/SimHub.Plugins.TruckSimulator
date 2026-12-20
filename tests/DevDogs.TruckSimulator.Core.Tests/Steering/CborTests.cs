using DevDogs.TruckSimulator.Core.Steering;

namespace DevDogs.TruckSimulator.Core.Tests.Steering;

public class CborTests
{
    private static byte[] Hex(string hex) => Convert.FromHexString(hex);

    // Examples from RFC 8949, Appendix A.
    [Theory]
    [InlineData(0L, "00")]
    [InlineData(23L, "17")]
    [InlineData(24L, "1818")]
    [InlineData(255L, "18ff")]
    [InlineData(256L, "190100")]
    [InlineData(1080L, "190438")]
    [InlineData(65536L, "1a00010000")]
    [InlineData(4294967296L, "1b0000000100000000")]
    [InlineData(-1L, "20")]
    [InlineData(-1000L, "3903e7")]
    public void Int_WritesTheShortestForm(
        long value,
        string hex)
    {
        new CborWriter().Int(value).ToArray().Should().Equal(Hex(hex));
        CborReader.Read(Hex(hex)).Should().Be(value);
    }

    [Fact]
    public void Text_WritesUtf8WithItsLength()
    {
        new CborWriter().Text("ü").ToArray().Should().Equal(Hex("62c3bc"));
        CborReader.Read(Hex("62c3bc")).Should().Be("ü");
    }

    [Fact]
    public void Map_KeepsTheOrderWritten()
    {
        var bytes = new CborWriter().Map(2).Text("b").Int(1).Text("a").Array(2).Int(2).Int(3).ToArray();

        bytes.Should().Equal(Hex("a26162016161820203"));
        var map = (IDictionary<string, object?>)CborReader.Read(bytes)!;
        map["b"].Should().Be(1L);
        map["a"].Should().BeEquivalentTo(new object[] { 2L, 3L });
    }

    [Theory]
    [InlineData("f4", false)]
    [InlineData("f5", true)]
    public void Read_Booleans(
        string hex,
        bool expected)
    {
        CborReader.Read(Hex(hex)).Should().Be(expected);
    }

    [Theory]
    [InlineData("f6")] // null
    [InlineData("f7")] // undefined
    public void Read_NullAndUndefined_AreNull(string hex)
    {
        CborReader.Read(Hex(hex)).Should().BeNull();
    }

    [Theory]
    [InlineData("f93c00", 1.0)] // half
    [InlineData("f9c400", -4.0)]
    [InlineData("fa47c35000", 100000.0)] // single
    [InlineData("fb3ff199999999999a", 1.1)] // double
    public void Read_Floats(
        string hex,
        double expected)
    {
        CborReader.Read(Hex(hex)).Should().Be(expected);
    }

    [Fact]
    public void Read_IndefiniteLengths()
    {
        // {_ "a": 1, "b": [_ 2, 3]}
        var map = (IDictionary<string, object?>)CborReader.Read(Hex("bf61610161629f0203ffff"))!;

        map["a"].Should().Be(1L);
        map["b"].Should().BeEquivalentTo(new object[] { 2L, 3L });

        // (_ "strea", "ming")
        CborReader.Read(Hex("7f657374726561646d696e67ff")).Should().Be("streaming");
    }

    [Fact]
    public void Read_SkipsTags()
    {
        CborReader.Read(Hex("c11a514b67b0")).Should().Be(1363896240L);
    }

    [Fact]
    public void Read_ByteString()
    {
        CborReader.Read(Hex("4401020304")).Should().BeEquivalentTo(new byte[] { 1, 2, 3, 4 });
    }

    [Fact]
    public void Read_IntegerKeys_BecomeText()
    {
        var map = (IDictionary<string, object?>)CborReader.Read(Hex("a201020304"))!;

        map.Should().ContainKeys("1", "3");
    }

    [Theory]
    [InlineData("")] // nothing
    [InlineData("19")] // cut inside an integer
    [InlineData("6261")] // cut inside a text
    [InlineData("a161")] // cut inside a map
    [InlineData("8201")] // an array missing an item
    [InlineData("ff")] // a break out of place
    [InlineData("1c")] // a reserved length
    [InlineData("9f01")] // an indefinite array without its break
    public void Read_Malformed_Throws(string hex)
    {
        var act = () => CborReader.Read(Hex(hex));

        act.Should().Throw<FormatException>();
    }

    [Fact]
    public void Read_DeepNesting_Throws()
    {
        var bytes = Enumerable.Repeat((byte)0x81, 100).Append((byte)0x00).ToArray();

        var act = () => CborReader.Read(bytes);

        act.Should().Throw<FormatException>();
    }
}
