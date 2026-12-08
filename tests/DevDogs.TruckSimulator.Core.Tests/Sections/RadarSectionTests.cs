using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Sections;

/// <summary>
/// Drive-through scenarios against the real ETS2 database, ported from the DriveDogs Radar harness:
/// 15 m/s through a Berlin <c>speed_camera_ch</c> (580b23, facing 260°, westbound), from 450 m out to
/// 200 m past it. By default the route follows the camera's facing, the direction it enforces.
/// </summary>
public class RadarSectionTests
{
    private static readonly DateTime _start = new(2026, 10, 9, 12, 0, 0, DateTimeKind.Utc);
    private static readonly CameraDatabase _ets2 = CameraDatabase.LoadEmbedded(TruckGame.Ets2)!;

    private static readonly SpeedCamera _berlinCamera = _ets2.Cameras.First(c =>
        c.Model == "speed_camera_ch" && c.X is > 8500 and < 13500 && c.Z is > -11500 and < -8000);

    /// <summary>
    /// Drives straight through the Berlin camera, recording every update's published values.
    /// </summary>
    /// <param name="heading">Compass heading of the drive; default: the camera's facing.</param>
    /// <param name="metric">Dashboards show metric units (<see cref="RadarSection.Distance"/> in metres, else miles).</param>
    /// <param name="units">The loaded profile's units; default unknown (km/h margin unless the setting says otherwise).</param>
    private static (FakeSectionHost Host, List<Dictionary<string, object>> Frames) DriveThroughBerlin(
        PluginSettings settings,
        TruckGame game = TruckGame.Ets2,
        float speedMph = 33f,
        float limitMph = 31f,
        double startMetres = 450,
        double? heading = null,
        bool metric = true,
        UnitOptions? units = null)
    {
        var radians = (heading ?? _berlinCamera.Facing!.Value) * Math.PI / 180;
        var (dirX, dirZ) = (Math.Sin(radians), -Math.Cos(radians));
        const double speed = 15;
        const double dt = 1.0 / 60;
        var host = new FakeSectionHost();
        var section = new RadarSection(settings, () => units, () => metric, CameraDatabase.LoadEmbedded);
        section.Register(host);
        var frames = new List<Dictionary<string, object>>();

        for (var s = -startMetres; s <= 200; s += speed * dt)
        {
            var telemetry = new TruckTelemetry
            {
                Game = game,
                Truck = new TruckState
                {
                    Position = new WorldPosition { X = _berlinCamera.X + (s * dirX), Y = _berlinCamera.Y, Z = _berlinCamera.Z + (s * dirZ) },
                    SpeedMph = speedMph,
                },
                Navigation = new NavigationState { SpeedLimitMph = limitMph },
            };
            section.Update(telemetry, _start.AddSeconds((s + startMetres) / speed), host);
            frames.Add(new Dictionary<string, object>(host.Properties));
        }

        return (host, frames);
    }

    [Fact]
    public void DriveThrough_BerlinCamera_FiresAheadOnceThenPassedOnce()
    {
        var (host, _) = DriveThroughBerlin(new PluginSettings());

        host.TriggeredEvents.Should().Equal(RadarSection.RadarCameraAhead, RadarSection.RadarCameraPassed);
    }

    [Fact]
    public void DriveThrough_OppositeToCameraFacing_NeverAlerts()
    {
        // The camera fines westbound traffic only; eastbound it can't fine, so the radar stays quiet.
        // Starts 300 m out: from further back, camera 580b28 (facing 86°, eastbound) is ahead and
        // rightly alerts, since it enforces that direction.
        var (host, frames) = DriveThroughBerlin(new PluginSettings(), startMetres: 300, heading: _berlinCamera.Facing!.Value - 180);

        host.TriggeredEvents.Should().BeEmpty();
        frames.Should().OnlyContain(f => !(bool)f[RadarSection.CameraAhead]);
    }

    [Fact]
    public void DriveThrough_OppositeWithFacingFilterOff_Alerts()
    {
        var (host, _) = DriveThroughBerlin(new PluginSettings { RadarFacingFilter = false }, startMetres: 300, heading: _berlinCamera.Facing!.Value - 180);

        host.TriggeredEvents.Should().Contain(RadarSection.RadarCameraAhead);
    }

    [Fact]
    public void DriveThrough_FacingCamera_ReportsSmallFacingDelta()
    {
        var (_, frames) = DriveThroughBerlin(new PluginSettings());

        var alerting = frames.First(f => (bool)f[RadarSection.CameraAhead]);

        ((double)alerting[RadarSection.DebugNearestFacingDelta]).Should().BeLessThan(5);
    }

    [Fact]
    public void DriveThrough_BerlinCamera_AlertStartsNearAlertDistanceWithCameraModel()
    {
        var (_, frames) = DriveThroughBerlin(new PluginSettings(), metric: true);

        var first = frames.First(f => (bool)f[RadarSection.CameraAhead]);

        ((double)first[RadarSection.Distance]).Should().BeInRange(340, 350);
        first[RadarSection.CameraModel].Should().Be(_berlinCamera.Model);
        first[RadarSection.Kind].Should().Be("Camera");
        first[RadarSection.TrapAhead].Should().Be(false);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(180.0)]
    public void DriveThrough_AtsPoliceTrap_AlertsFromEitherSideAsTrap(double heading)
    {
        // A parked police car has no enforced direction (empty facing), so the facing filter lets it
        // alert both ways.
        var trap = CameraDatabase.LoadEmbedded(TruckGame.Ats)!.Cameras.First(c => c.Kind == SpeedCameraKind.Trap);
        var radians = heading * Math.PI / 180;
        var (dirX, dirZ) = (Math.Sin(radians), -Math.Cos(radians));
        var host = new FakeSectionHost();
        var section = new RadarSection(new PluginSettings(), () => null, () => true, CameraDatabase.LoadEmbedded);
        section.Register(host);
        var alerting = new List<Dictionary<string, object>>();

        for (var s = -400.0; s <= 0; s += 0.25)
        {
            var telemetry = new TruckTelemetry
            {
                Game = TruckGame.Ats,
                Truck = new TruckState { Position = new WorldPosition { X = trap.X + (s * dirX), Y = trap.Y, Z = trap.Z + (s * dirZ) } },
            };
            section.Update(telemetry, _start.AddSeconds((s + 400) / 15), host);
            if ((bool)host.Properties[RadarSection.CameraAhead])
            {
                alerting.Add(new Dictionary<string, object>(host.Properties));
            }
        }

        alerting.Should().NotBeEmpty();
        alerting.Last()[RadarSection.Kind].Should().Be("Trap");
        alerting.Last()[RadarSection.TrapAhead].Should().Be(true);
        alerting.Last()[RadarSection.CameraModel].Should().Be("police_sc");
    }

    [Fact]
    public void DriveThrough_Imperial_PublishesDistanceInMiles()
    {
        var (_, frames) = DriveThroughBerlin(new PluginSettings(), metric: false);

        var first = frames.First(f => (bool)f[RadarSection.CameraAhead]);

        ((double)first[RadarSection.Distance]).Should().BeApproximately((double)first[RadarSection.DistanceMeters] / 1609.344, 1e-9);
    }

    [Theory]
    [InlineData(35f, 31f, 3, true)]
    [InlineData(33f, 31f, 3, false)]
    [InlineData(33f, 31f, 0, true)]
    [InlineData(60f, 0f, 3, false)]
    public void DriveThrough_SpeedAgainstLimitPlusMargin_PublishesOverSpeedWhileAlerting(
        float speedMph,
        float limitMph,
        int margin,
        bool expected)
    {
        var (_, frames) = DriveThroughBerlin(new PluginSettings { OverSpeedMarginMph = margin }, speedMph: speedMph, limitMph: limitMph, units: UnitOptions.Usa);

        var alerting = frames.First(f => (bool)f[RadarSection.CameraAhead]);

        alerting[RadarSection.OverSpeed].Should().Be(expected);
    }

    [Theory]
    [InlineData(35f, true)]
    [InlineData(34f, false)]
    public void DriveThrough_MetricUnits_UseTheKmhMargin(
        float speedMph,
        bool expected)
    {
        // 31 mph limit + 5 km/h (3.1 mph) = 34.1 mph; with the mph margin of 0 both speeds would be over.
        var settings = new PluginSettings { OverSpeedMarginKmh = 5, OverSpeedMarginMph = 0 };

        var (_, frames) = DriveThroughBerlin(settings, speedMph: speedMph, limitMph: 31f, units: UnitOptions.Europe);

        var alerting = frames.First(f => (bool)f[RadarSection.CameraAhead]);

        alerting[RadarSection.OverSpeed].Should().Be(expected);
    }

    [Fact]
    public void DriveThrough_GameWithoutDatabase_NeverAlertsAndReportsNoCameras()
    {
        var (host, frames) = DriveThroughBerlin(new PluginSettings(), game: TruckGame.Unknown);

        host.TriggeredEvents.Should().BeEmpty();
        frames.Should().OnlyContain(f => !(bool)f[RadarSection.CameraAhead]);
        host.Properties.Should().Contain(RadarSection.DebugCamerasLoaded, 0);
    }

    [Fact]
    public void DriveThrough_Debug_ReportsDatabaseAndTruckPosition()
    {
        var (host, _) = DriveThroughBerlin(new PluginSettings());

        host.Properties.Should().Contain(RadarSection.DebugCamerasLoaded, 707);
        host.Properties.Should().Contain(RadarSection.DebugGameVersion, "1.61.1.9");
        var radians = _berlinCamera.Facing!.Value * Math.PI / 180;
        ((double)host.Properties[RadarSection.DebugTruckX]).Should().BeApproximately(_berlinCamera.X + (200 * Math.Sin(radians)), 0.01);
        ((double)host.Properties[RadarSection.DebugTruckZ]).Should().BeApproximately(_berlinCamera.Z - (200 * Math.Cos(radians)), 0.01);
        host.Properties.Should().Contain(RadarSection.DebugAheadCount, 1);
        host.Properties.Should().Contain(RadarSection.DebugPassedCount, 1);
    }
}
