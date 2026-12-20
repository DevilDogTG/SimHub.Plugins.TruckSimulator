using System.Net;
using System.Net.Sockets;
using DevDogs.TruckSimulator.Core.Steering;

namespace DevDogs.TruckSimulator.Core.Tests.Steering;

public class PitHouseUdpTests
{
    // Bytes from steer_lock.py, the tool that set and read the lock on a MOZA base through AZOM 1.7.8 (2026-12-20).
    private const string Write1080 =
        "a26448656164a2685061636b65744964036756657273696f6e65312e302e30675061796c6f6164a278184d6f7453657453746565725f4d6178696d756d416e676c65190438764d6f7453657453746565725f4c696d6974416e676c65190438";

    private const string Read50123 =
        "a26448656164a3685061636b65744964046756657273696f6e65312e302e34695265706c79506f727419c3cb675061796c6f61648278184d6f7447657453746565725f4d6178696d756d416e676c65764d6f7447657453746565725f4c696d6974416e676c65";

    private const string Reply1800 =
        "a26448656164a1685061636b6574496404675061796c6f6164a278184d6f7447657453746565725f4d6178696d756d416e676c65190708764d6f7447657453746565725f4c696d6974416e676c65190708";

    private static byte[] Hex(string hex) => Convert.FromHexString(hex);

    [Fact]
    public void WritePacket_IsTheTestedPacket()
    {
        PitHouseUdp.WritePacket(1080).Should().Equal(Hex(Write1080));
    }

    [Fact]
    public void ReadPacket_IsTheTestedPacket()
    {
        PitHouseUdp.ReadPacket(50123).Should().Equal(Hex(Read50123));
    }

    [Fact]
    public void WritePacket_ReadsBackAsTheMapItWrites()
    {
        var packet = (IDictionary<string, object?>)CborReader.Read(PitHouseUdp.WritePacket(1800))!;

        var head = (IDictionary<string, object?>)packet["Head"]!;
        head["PacketId"].Should().Be(3L);
        head["Version"].Should().Be("1.0.0");
        var payload = (IDictionary<string, object?>)packet["Payload"]!;
        payload.Should().HaveCount(2);
        payload[PitHouseUdp.SetMaximumAngle].Should().Be(1800L);
        payload[PitHouseUdp.SetLimitAngle].Should().Be(1800L);
    }

    [Fact]
    public void ParseReadReply_ReadsBothAngles()
    {
        var reply = Hex(Reply1800);

        PitHouseUdp.ParseReadReply(reply, reply.Length).Should().Be(new SteeringLockReading(1800, 1800));
    }

    [Fact]
    public void ParseReadReply_DifferentAngles_KeepsEach()
    {
        var reply = new CborWriter().Map(1).Text("Payload").Map(2)
            .Text(PitHouseUdp.GetMaximumAngle).Int(1800)
            .Text(PitHouseUdp.GetLimitAngle).Int(1080)
            .ToArray();

        PitHouseUdp.ParseReadReply(reply, reply.Length).Should().Be(new SteeringLockReading(1800, 1080));
    }

    [Fact]
    public void ParseReadReply_NoLimit_TakesTheMaximum()
    {
        var reply = new CborWriter().Map(1).Text("Payload").Map(1).Text(PitHouseUdp.GetMaximumAngle).Int(900).ToArray();

        PitHouseUdp.ParseReadReply(reply, reply.Length).Should().Be(new SteeringLockReading(900, 900));
    }

    [Theory]
    [InlineData("")] // nothing
    [InlineData("a0")] // an empty map
    [InlineData("a1675061796c6f")] // cut inside a text
    [InlineData("a1675061796c6f6164a0")] // a payload without the angles
    [InlineData("a1675061796c6f6164a178184d6f7447657453746565725f4d6178696d756d416e676c6500")] // maximum 0: no base
    [InlineData("82a0a0")] // an array, not a map
    public void ParseReadReply_NotAnAnswer_ReturnsNull(string hex)
    {
        var data = Hex(hex);

        PitHouseUdp.ParseReadReply(data, data.Length).Should().BeNull();
    }

    [Fact]
    public void ParseReadReply_OnlyTheGivenLength_IsRead()
    {
        var reply = Hex(Reply1800);
        var buffer = new byte[4096];
        reply.CopyTo(buffer, 0);

        PitHouseUdp.ParseReadReply(buffer, reply.Length).Should().Be(new SteeringLockReading(1800, 1800));
        PitHouseUdp.ParseReadReply(buffer, reply.Length - 3).Should().BeNull();
    }

    [Theory]
    [InlineData(1080, 1080, true)]
    [InlineData(1080, 1081, true)] // AZOM keeps half-degrees: 1081 reads back as 1080
    [InlineData(1080, 1079, true)]
    [InlineData(1080, 1800, false)]
    public void Reading_Is_AllowsOneDegree(
        int read,
        int asked,
        bool expected)
    {
        new SteeringLockReading(read, read).Is(asked).Should().Be(expected);
    }

    [Fact]
    public void Reading_Is_NeedsBothAngles()
    {
        new SteeringLockReading(1080, 1800).Is(1080).Should().BeFalse();
    }

    [Fact]
    public void Client_Write_SendsTheWritePacket()
    {
        using var control = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        control.Client.ReceiveTimeout = 5000;
        var client = new PitHouseUdpClient((IPEndPoint)control.Client.LocalEndPoint!);

        client.Write(1080);

        IPEndPoint? from = null;
        control.Receive(ref from).Should().Equal(Hex(Write1080));
    }

    [Fact]
    public async Task Client_Read_AsksAndReadsTheAnswerOnItsReplyPort()
    {
        using var control = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        control.Client.ReceiveTimeout = 5000;
        var client = new PitHouseUdpClient((IPEndPoint)control.Client.LocalEndPoint!);
        var fake = Task.Run(() =>
        {
            IPEndPoint? from = null;
            var request = (IDictionary<string, object?>)CborReader.Read(control.Receive(ref from))!;
            var head = (IDictionary<string, object?>)request["Head"]!;
            var replyPort = (int)(long)head["ReplyPort"]!;
            var answer = Hex(Reply1800);
            control.Send([0x01, 0x02], 2, new IPEndPoint(IPAddress.Loopback, replyPort)); // noise first: skipped
            control.Send(answer, answer.Length, new IPEndPoint(IPAddress.Loopback, replyPort));
            return request;
        });

        var reading = client.Read(TimeSpan.FromSeconds(5));

        reading.Should().Be(new SteeringLockReading(1800, 1800));
        var asked = await fake;
        ((IDictionary<string, object?>)asked["Head"]!)["PacketId"].Should().Be(4L);
        asked["Payload"].Should().BeEquivalentTo(new object[] { PitHouseUdp.GetMaximumAngle, PitHouseUdp.GetLimitAngle });
    }

    [Fact]
    public void Client_Read_NothingListening_ReturnsNull()
    {
        int port;
        using (var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            port = ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
        }

        var client = new PitHouseUdpClient(new IPEndPoint(IPAddress.Loopback, port));

        client.Read(TimeSpan.FromMilliseconds(300)).Should().BeNull();
    }

    [Fact]
    public void Client_Read_NoAnswer_ReturnsNullAfterTheTimeout()
    {
        using var control = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var client = new PitHouseUdpClient((IPEndPoint)control.Client.LocalEndPoint!);

        client.Read(TimeSpan.FromMilliseconds(200)).Should().BeNull();
    }
}
