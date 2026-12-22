using System.Net;
using System.Net.Sockets;
using System.Text;
using DevDogs.TruckSimulator.Core.Steering;
using DevDogs.TruckSimulator.Core.Telemetry;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DevDogs.TruckSimulator.Core.Tests.Steering;

public class WheelDataTests
{
    private static readonly DateTime _now = new(2026, 12, 20, 4, 30, 0, 123, DateTimeKind.Utc);

    private static readonly Dictionary<string, object?> _azom = new()
    {
        ["BaseConnected"] = true,
        ["CurrentTorque"] = 2.3,
        ["CurrentTorqueRaw"] = -2.3,
        ["MaxTorque"] = 6.1,
        ["TorqueLimit"] = 9.0,
        ["SteeringAngle"] = -45.25,
        ["SteeringPosition"] = 47.5,
        ["MotorTemp"] = 41.0,
        ["FfbStrength"] = 115,
        ["Damper"] = 50,
        ["Friction"] = 20,
        ["Spring"] = 30,
        ["NaturalInertia"] = 1500,
        ["GameDamper"] = 100,
        ["SpeedDamping"] = -1,
    };

    private static JObject Read(
        VehicleSetupState? state = null,
        Func<string, object?>? azom = null) =>
        JsonConvert.DeserializeObject<JObject>(
            WheelData.Json(
                _now,
                "Ats",
                state ?? new VehicleSetupState("vehicle.ford.victoria_06", VehicleClass.Car, 900, VehicleClass.Car, TruckGame.Ats),
                900,
                azom ?? (name => _azom.TryGetValue(name, out var value) ? value : null)),
            new JsonSerializerSettings { DateParseHandling = DateParseHandling.None })!;

    [Fact]
    public void Json_HasTheTimeGameVehicleAndLock()
    {
        var json = Read();

        json["time"]!.Value<string>().Should().Be("2026-12-20T04:30:00.123Z");
        json["unixMs"]!.Value<long>().Should().Be(1797741000123);
        json["game"]!.Value<string>().Should().Be("Ats");
        json["vehicleId"]!.Value<string>().Should().Be("vehicle.ford.victoria_06");
        json["vehicleClass"]!.Value<string>().Should().Be("Car");
        json["lockTarget"]!.Value<int>().Should().Be(900);
        json["lockApplied"]!.Value<int>().Should().Be(900);
        json["ffbSet"]!.Value<string>().Should().Be("Car");
    }

    [Fact]
    public void Json_HasAzomsValuesByAzomsNames()
    {
        var azom = (JObject)Read()["azom"]!;

        azom.Properties().Select(property => property.Name)
            .Should().Equal(WheelData.AzomLive.Concat(WheelData.AzomSettings));
        azom["BaseConnected"]!.Value<bool>().Should().BeTrue();
        azom["CurrentTorqueRaw"]!.Value<double>().Should().Be(-2.3);
        azom["SteeringAngle"]!.Value<double>().Should().Be(-45.25);
        azom["Damper"]!.Value<int>().Should().Be(50);
        azom["TorqueLimit"]!.Type.Should().Be(JTokenType.Integer); // 9.0 is written as 9
        azom["SpeedDamping"]!.Value<int>().Should().Be(-1); // AZOM's "not supported"
        azom["Rotation"]!.Type.Should().Be(JTokenType.Null); // not there
    }

    [Fact]
    public void Json_NothingKnown_EmptyAndZero()
    {
        var json = Read(VehicleSetupState.None, _ => null);

        json["vehicleId"]!.Value<string>().Should().BeEmpty();
        json["vehicleClass"]!.Value<string>().Should().BeEmpty();
        json["lockTarget"]!.Value<int>().Should().Be(0);
        json["ffbSet"]!.Value<string>().Should().BeEmpty();
        ((JObject)json["azom"]!).Properties().Should().OnlyContain(property => property.Value.Type == JTokenType.Null);
    }

    [Fact]
    public void Json_OddValues_AreNullOrText()
    {
        var azom = (JObject)Read(azom: name => name switch
        {
            "CurrentTorque" => double.NaN,
            "MaxTorque" => throw new InvalidOperationException("gone"),
            "BaseState" => "Ready",
            _ => null,
        })["azom"]!;

        azom["CurrentTorque"]!.Type.Should().Be(JTokenType.Null);
        azom["MaxTorque"]!.Type.Should().Be(JTokenType.Null);
        azom["BaseState"]!.Value<string>().Should().Be("Ready");
    }

    [Fact]
    public void Json_CabAndHead_AfterTheFieldsToolsAlreadyRead()
    {
        Read().Properties().Select(property => property.Name).Should().Equal(
            "time", "unixMs", "game", "vehicleId", "vehicleClass", "lockTarget", "lockApplied", "ffbSet", "azom", "cabin", "head");
    }

    [Fact]
    public void Json_NoCab_EveryCabAndHeadKeyIsNull()
    {
        var json = Read();

        var cabin = (JObject)json["cabin"]!;
        var head = (JObject)json["head"]!;
        cabin.Properties().Select(property => property.Name).Should().Equal(WheelData.CabinKeys);
        head.Properties().Select(property => property.Name).Should().Equal(WheelData.HeadKeys);
        cabin.Properties().Concat(head.Properties()).Should().OnlyContain(property => property.Value.Type == JTokenType.Null);
    }

    [Fact]
    public void Json_Cab_InMetresAndDegrees()
    {
        var cab = new CabMotion(
            CabPlacement.FromSdk(0.001f, -0.02f, 0.0035f, 0.99f, 0.002f, -0.004f),
            CabVector.FromSdkTurns(0.01f, 0f, -0.05f),
            CabVector.FromSdkTurns(-0.5f, 0.25f, 1f),
            CabPlacement.FromSdk(-0.05f, 0.01f, 0.1f, 0.25f, -0.03f, 0f));

        var json = JsonConvert.DeserializeObject<JObject>(
            WheelData.Json(_now, "Ats", VehicleSetupState.None, null, _ => null, cab))!;

        var cabin = (JObject)json["cabin"]!;
        cabin.Properties().Select(property => property.Name).Should().Equal(WheelData.CabinKeys);
        cabin["x"]!.Value<double>().Should().Be(0.001);
        cabin["y"]!.Value<double>().Should().Be(-0.02);
        cabin["z"]!.Value<double>().Should().Be(0.0035);
        cabin["heading"]!.Value<double>().Should().Be(-3.6); // 0.99 turn: a little to the right
        cabin["pitch"]!.Value<double>().Should().Be(0.72);
        cabin["roll"]!.Value<double>().Should().Be(-1.44);
        cabin["angularVelocityX"]!.Value<double>().Should().Be(3.6);
        cabin["angularVelocityY"]!.Value<double>().Should().Be(0);
        cabin["angularVelocityZ"]!.Value<double>().Should().Be(-18);
        cabin["angularAccelerationX"]!.Value<double>().Should().Be(-180);
        cabin["angularAccelerationY"]!.Value<double>().Should().Be(90);
        cabin["angularAccelerationZ"]!.Value<double>().Should().Be(360);

        var head = (JObject)json["head"]!;
        head.Properties().Select(property => property.Name).Should().Equal(WheelData.HeadKeys);
        head["x"]!.Value<double>().Should().Be(-0.05);
        head["y"]!.Value<double>().Should().Be(0.01);
        head["z"]!.Value<double>().Should().Be(0.1);
        head["heading"]!.Value<double>().Should().Be(90); // looking left
        head["pitch"]!.Value<double>().Should().Be(-10.8);
        head["roll"]!.Value<double>().Should().Be(0);
    }

    [Fact]
    public void Json_CabPartMissingOrNotANumber_IsNull()
    {
        var cab = new CabMotion(new CabPlacement(double.NaN, 0, 0, 0, 0, 0), null, CabVector.FromSdkTurns(float.PositiveInfinity, 0f, 0f), null);

        var json = JsonConvert.DeserializeObject<JObject>(
            WheelData.Json(_now, "Ets2", VehicleSetupState.None, null, _ => null, cab))!;

        json["cabin"]!["x"]!.Type.Should().Be(JTokenType.Null);
        json["cabin"]!["y"]!.Value<double>().Should().Be(0);
        json["cabin"]!["angularVelocityX"]!.Type.Should().Be(JTokenType.Null);
        json["cabin"]!["angularAccelerationX"]!.Type.Should().Be(JTokenType.Null);
        json["cabin"]!["angularAccelerationY"]!.Value<double>().Should().Be(0);
        ((JObject)json["head"]!).Properties().Should().OnlyContain(property => property.Value.Type == JTokenType.Null);
    }

    [Theory]
    [InlineData("GET /wheel HTTP/1.1", "200 OK")]
    [InlineData("GET / HTTP/1.1", "200 OK")]
    [InlineData("GET /wheel/ HTTP/1.0", "200 OK")]
    [InlineData("GET /wheel?n=1 HTTP/1.1", "200 OK")]
    [InlineData("GET /other HTTP/1.1", "404 Not Found")]
    [InlineData("POST /wheel HTTP/1.1", "405 Method Not Allowed")]
    [InlineData("hello", "400 Bad Request")]
    [InlineData("", "400 Bad Request")]
    public void Respond_Status(
        string requestLine,
        string status)
    {
        var response = Encoding.UTF8.GetString(WheelDataServer.Respond(requestLine + "\r\nHost: x\r\n\r\n", () => "{}"));

        response.Should().StartWith("HTTP/1.1 " + status + "\r\n");
    }

    [Fact]
    public void Respond_Get_IsTheJsonWithItsLength()
    {
        var response = Encoding.UTF8.GetString(WheelDataServer.Respond("GET /wheel HTTP/1.1\r\n\r\n", () => "{\"a\":\"é\"}"));

        response.Should().Contain("Content-Type: application/json; charset=utf-8\r\n");
        response.Should().Contain("Content-Length: 10\r\n"); // é is two bytes
        response.Should().Contain("Connection: close\r\n");
        response.Should().EndWith("\r\n\r\n{\"a\":\"é\"}");
    }

    [Fact]
    public void Respond_Head_HasNoBody()
    {
        var response = Encoding.UTF8.GetString(WheelDataServer.Respond("HEAD /wheel HTTP/1.1\r\n\r\n", () => "{}"));

        response.Should().EndWith("\r\n\r\n");
        response.Should().Contain("Content-Length: 2\r\n");
    }

    [Fact]
    public void Respond_JsonFails_Is500()
    {
        var response = Encoding.UTF8.GetString(WheelDataServer.Respond("GET /wheel HTTP/1.1\r\n\r\n", () => throw new InvalidOperationException("boom")));

        response.Should().StartWith("HTTP/1.1 500 ");
    }

    [Fact]
    public async Task Server_AnswersAGetOnLoopback()
    {
        var log = new List<string>();
        using var server = new WheelDataServer(() => "{\"ok\":true}", log.Add);
        server.Start(0).Should().BeTrue();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        var first = await http.GetStringAsync($"http://127.0.0.1:{server.Port}/wheel", TestContext.Current.CancellationToken);
        var second = await http.GetAsync($"http://127.0.0.1:{server.Port}/nothing", TestContext.Current.CancellationToken);

        first.Should().Be("{\"ok\":true}");
        second.StatusCode.Should().Be(HttpStatusCode.NotFound);
        log.Should().Contain($"wheel data: serving http://127.0.0.1:{server.Port}/wheel");
    }

    [Fact]
    public async Task Server_ManyRequests_AreAllAnswered()
    {
        using var server = new WheelDataServer(() => "{}", _ => { });
        server.Start(0).Should().BeTrue();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        var answers = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => http.GetStringAsync($"http://127.0.0.1:{server.Port}/wheel", TestContext.Current.CancellationToken)));

        answers.Should().OnlyContain(answer => answer == "{}");
    }

    [Fact]
    public void Server_Stopped_RefusesConnections()
    {
        using var server = new WheelDataServer(() => "{}", _ => { });
        server.Start(0).Should().BeTrue();
        var port = server.Port;

        server.Stop();

        server.Port.Should().Be(0);
        var act = () => new TcpClient().Connect(IPAddress.Loopback, port);
        act.Should().Throw<SocketException>();
    }

    [Fact]
    public void Server_PortInUse_SaysSo()
    {
        using var taken = new TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        var port = ((IPEndPoint)taken.LocalEndpoint).Port;
        var log = new List<string>();
        using var server = new WheelDataServer(() => "{}", log.Add);

        server.Start(port).Should().BeFalse();

        server.Port.Should().Be(0);
        log.Should().ContainSingle(line => line.StartsWith($"wheel data: could not listen on 127.0.0.1:{port}", StringComparison.Ordinal));
        taken.Stop();
    }
}
