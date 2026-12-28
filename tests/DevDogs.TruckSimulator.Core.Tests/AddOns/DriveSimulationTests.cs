using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.AddOns;

public sealed class DriveSimulationTests : IDisposable
{
    private static readonly SimulateButton Ready = new(true, true, "");

    private static readonly DriveTrip Trip = new(-1200.5, 3400.25, 0.75, 8000, -9000, 16_140, IsPart: false);

    private static readonly DriveEntry Drive = new(
        "20261224-183000Z.json",
        new DriveDetails
        {
            Game = "ETS2",
            StartedAt = new DateTime(2026, 12, 24, 18, 30, 0, DateTimeKind.Utc),
            Truck = new DriveInfoTruck { Brand = "Example", Name = "Longhaul" },
        },
        0);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ddtruck-simulation-" + Guid.NewGuid().ToString("N"));

    public DriveSimulationTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ForGame_NotInstalled_ShowsNoButton()
    {
        DriveSimulation.ForGame([], _folder, "ETS2").Shown.Should().BeFalse();
    }

    [Fact]
    public void ForGame_InstalledAndOff_SaysHowToTurnItOn()
    {
        File.WriteAllText(Path.Combine(_folder, NavigationDashInstall.PluginDll), "");

        var button = DriveSimulation.ForGame([], _folder, "ETS2");

        (button.Shown, button.Enabled).Should().Be((true, false));
        button.ToolTip.Should().Contain("installed but not running");
    }

    [Theory]
    [InlineData("2.3.14", "This version of Navigation Dash (2.3.14) cannot simulate a drive; it needs a newer one.")]
    [InlineData(null, "This version of Navigation Dash cannot simulate a drive; it needs a newer one.")]
    public void ForGame_VersionWithoutTheKey_NamesTheVersion(
        string? version,
        string reason)
    {
        DriveSimulation.ForGame([NavigationDash(null) with { Version = version }], _folder, "ETS2").Should().Be(new SimulateButton(true, false, reason));
    }

    [Theory]
    [InlineData("ETS2", "ets2")]
    [InlineData("ATS", "ats")]
    public void ForGame_AddOnHasAProblem_IsAskedForThatGameAndSaysIt(
        string game,
        string asked)
    {
        var dash = NavigationDash(_ => null, name => $"No map data for {name}.");

        DriveSimulation.ForGame([dash], _folder, game).Should().Be(new SimulateButton(true, false, $"No map data for {asked}."));
    }

    [Fact]
    public void ForGame_NothingInTheWay_IsReady()
    {
        DriveSimulation.ForGame([NavigationDash(_ => null)], _folder, "ETS2").Should().Be(Ready);
        DriveSimulation.ForGame([NavigationDash(_ => null, _ => null)], _folder, "ETS2").Should().Be(Ready);
        DriveSimulation.ForGame([NavigationDash(_ => null, _ => "")], _folder, "ETS2").Should().Be(Ready);
    }

    [Fact]
    public void ForGame_AddOnThrows_SaysSoOnTheButton()
    {
        var button = DriveSimulation.ForGame([NavigationDash(_ => null, _ => throw new NotSupportedException("boom"))], _folder, "ETS2");

        button.Enabled.Should().BeFalse();
        button.ToolTip.Should().Contain("boom");
    }

    [Fact]
    public void ForDrive_SomethingInTheWayOfTheGame_IsThat()
    {
        var game = new SimulateButton(true, false, "No map data.");

        DriveSimulation.ForDrive(game, recording: true, new DriveTripResult(Trip, null)).Should().Be(game);
        DriveSimulation.ForDrive(new SimulateButton(false, false, ""), recording: false, null).Shown.Should().BeFalse();
    }

    [Fact]
    public void ForDrive_DriveInTheWay_SaysWhy()
    {
        DriveSimulation.ForDrive(Ready, recording: true, null).Should().Be(new SimulateButton(true, false, "It is still being recorded."));
        DriveSimulation.ForDrive(Ready, recording: false, null).Enabled.Should().BeFalse();
        DriveSimulation.ForDrive(Ready, recording: false, new DriveTripResult(null, "Too short.")).Should().Be(new SimulateButton(true, false, "Too short."));
    }

    [Theory]
    [InlineData(false, "*16.1 km, from where it started to where it ended*")]
    [InlineData(true, "*16.1 km, from where its longest usable part without a jump started to where it ended*")]
    public void ForDrive_Trip_CanBeUsedAndSaysWhatItDoes(
        bool isPart,
        string tip)
    {
        var button = DriveSimulation.ForDrive(Ready, recording: false, new DriveTripResult(Trip with { IsPart = isPart }, null));

        (button.Shown, button.Enabled).Should().Be((true, true));
        button.ToolTip.Should().Match(tip);
    }

    [Fact]
    public void Start_Trip_GivesTheAddOnThePlacesByName()
    {
        IDictionary<string, object>? given = null;
        var dash = NavigationDash(values =>
        {
            given = values;
            return null;
        });

        var message = DriveSimulation.Start([dash], Drive, Trip);

        message.Should().Be("Navigation Dash's simulator is driving this trip.");
        given.Should().BeEquivalentTo(new Dictionary<string, object>
        {
            ["game"] = "ets2",
            ["title"] = "Example Longhaul, " + DriveList.Date(Drive),
            ["startX"] = -1200.5,
            ["startZ"] = 3400.25,
            ["startHeading"] = 0.75,
            ["endX"] = 8000.0,
            ["endZ"] = -9000.0,
        });
    }

    [Fact]
    public void Start_AddOnRefusesOrThrowsOrIsGone_SaysWhy()
    {
        DriveSimulation.Start([NavigationDash(_ => "No route.")], Drive, Trip).Should().Be("Navigation Dash did not start it: No route.");
        DriveSimulation.Start([NavigationDash(_ => throw new NotSupportedException("boom"))], Drive, Trip).Should().Be("Navigation Dash could not start it: boom");
        DriveSimulation.Start([], Drive, Trip).Should().Contain("not running any more");
    }

    private static AddOn NavigationDash(
        Func<IDictionary<string, object>, string?>? simulate,
        Func<string, string?>? problem = null) =>
        new(NavigationDashInstall.AddOnId, "Navigation Dash", "2.5.0", () => { }, new object(), SimulateDrive: simulate, SimulateProblem: problem);
}
