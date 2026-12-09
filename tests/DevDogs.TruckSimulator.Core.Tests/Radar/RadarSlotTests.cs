using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Radar;

/// <summary>
/// The Navigation Dash slot, used as Navigation Dash would: through its BCL delegates only, with a fake builder.
/// </summary>
public sealed class RadarSlotTests : IDisposable
{
    private const string BuiltInCsv = "uid,x,y,z,unit,model,sector,facing,kind\n00000000000000aa,1.0,2.0,3.0,sign.cam,cam,sec+0000+0000,90.0,camera\n";
    private const string BuiltInMeta = """{"game":"ets2","game_version":"1.61.1.9","source":"DataTools"}""";
    private const string BuiltCsv = "uid,x,y,z,unit,model,sector,facing,kind\n0000000000000001,1.0,2.0,3.0,sign.cam,cam,sec+0000+0000,90.0,camera\n0000000000000002,4.0,5.0,6.0,sign.cam,cam,sec+0000+0000,,camera\n0000000000000003,7.0,8.0,9.0,police.trap,police_sc,sec+0000+0000,,trap\n";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ddtruck-slot-");
    private readonly FakeBuilderProcesses _processes = new();
    private bool _runtimeInstalled = true;

    public RadarSlotTests()
    {
        var builder = Path.Combine(_root.FullName, "DevDogs.TruckSimulator.DataBuilder.exe");
        File.WriteAllText(builder, "");
        Lists = new CameraLists(
            Path.Combine(_root.FullName, "radar"),
            game => game == TruckGame.Ets2 ? CameraDatabase.Parse(game, new CameraListFiles(BuiltInMeta, BuiltInCsv)) : null,
            () => DateTime.UtcNow,
            TimeSpan.FromHours(1));
        Runner = new RadarBuildRunner(_processes, builder, Lists, _ => { });
        Ets2Folder = GameFolder("Euro Truck Simulator 2", "eurotrucks2.exe");
        AtsFolder = GameFolder("American Truck Simulator", "amtrucks.exe");
        Entry = RadarSlot.Create("1.12.0", Lists, Runner, () => _runtimeInstalled);
    }

    private CameraLists Lists { get; }

    private RadarBuildRunner Runner { get; }

    private string Ets2Folder { get; }

    private string AtsFolder { get; }

    private IDictionary<string, object> Entry { get; }

    private Func<string, IDictionary<string, object>> Describe => (Func<string, IDictionary<string, object>>)Entry["describe"];

    private Func<string, string, string?> Export => (Func<string, string, string?>)Entry["export"];

    private Func<string, string, Action<double, string>?, CancellationToken, Task<IDictionary<string, object>>> Build =>
        (Func<string, string, Action<double, string>?, CancellationToken, Task<IDictionary<string, object>>>)Entry["build"];

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void Create_HoldsTheVersionAndTheThreeDelegates_ReadOnly()
    {
        Entry.Keys.Should().BeEquivalentTo("version", "describe", "export", "build");
        Entry["version"].Should().Be("1.12.0");
        Entry.IsReadOnly.Should().BeTrue();
        RadarSlot.SlotName.Should().Be("DevDogs.TruckSimulator.Radar.v1");
    }

    [Fact]
    public void Register_PutsTheEntryInTheAppDomain_AndUnregisterRemovesOnlyThatEntry()
    {
        var newer = RadarSlot.Create("1.12.0", Lists, Runner, () => true);
        try
        {
            RadarSlot.Register(Entry);
            AppDomain.CurrentDomain.GetData(RadarSlot.SlotName).Should().BeSameAs(Entry);

            RadarSlot.Register(newer);
            RadarSlot.Unregister(Entry);
            AppDomain.CurrentDomain.GetData(RadarSlot.SlotName).Should().BeSameAs(newer, "the old instance of a game switch must not remove the new one's entry");

            RadarSlot.Unregister(newer);
            AppDomain.CurrentDomain.GetData(RadarSlot.SlotName).Should().BeNull();
        }
        finally
        {
            AppDomain.CurrentDomain.SetData(RadarSlot.SlotName, null);
        }
    }

    [Fact]
    public void Describe_NoBuiltList_IsTheBuiltInList()
    {
        Describe("ets2").Should().BeEquivalentTo(new Dictionary<string, object>
        {
            ["source"] = "built-in",
            ["gameVersion"] = "1.61.1.9",
            ["cameras"] = 1,
            ["traps"] = 0,
        });
    }

    [Fact]
    public void Describe_BuiltList_SaysWhenItWasBuilt_AnyCaseOfTheId()
    {
        WriteBuilt("ets2", "1.62.3.3");

        Describe("ETS2").Should().BeEquivalentTo(new Dictionary<string, object>
        {
            ["source"] = "built",
            ["gameVersion"] = "1.62.3.3",
            ["cameras"] = 2,
            ["traps"] = 1,
            ["builtAt"] = "2026-12-09T03:33:49Z",
        });
    }

    [Fact]
    public void Describe_UnreadableBuiltList_IsTheBuiltInListWithTheProblem()
    {
        WriteBuilt("ets2", "1.62.3.3", meta: "{ not json");

        var answer = Describe("ets2");

        answer["source"].Should().Be("built-in");
        ((string)answer["problem"]).Should().StartWith("The camera list built from your game cannot be read:");
    }

    [Theory]
    [InlineData("ats")]
    [InlineData("euro")]
    [InlineData("")]
    public void Describe_GameWithoutAnyList_IsNone(string game)
    {
        Describe(game).Should().BeEquivalentTo(new Dictionary<string, object>
        {
            ["source"] = "none",
            ["gameVersion"] = "",
            ["cameras"] = 0,
            ["traps"] = 0,
        });
    }

    [Fact]
    public void Export_BuiltList_WritesTheStoreFilesByteForByte()
    {
        WriteBuilt("ets2", "1.62.3.3");
        var target = Path.Combine(_root.FullName, "cameras");

        var csv = Export("ets2", target);

        csv.Should().Be(Path.Combine(target, "ets2", "camera_db.csv"));
        File.ReadAllBytes(csv!).Should().Equal(File.ReadAllBytes(Path.Combine(Lists.StoreRoot, "ets2", "camera_db.csv")));
        File.ReadAllBytes(Path.Combine(target, "ets2", "camera_db.meta.json"))
            .Should().Equal(File.ReadAllBytes(Path.Combine(Lists.StoreRoot, "ets2", "camera_db.meta.json")));
    }

    [Fact]
    public void Export_BuiltInList_WritesItsText_OverAnOlderExport()
    {
        var target = Path.Combine(_root.FullName, "cameras");
        Directory.CreateDirectory(Path.Combine(target, "ets2"));
        File.WriteAllText(Path.Combine(target, "ets2", "camera_db.csv"), "an older, longer export that must not leave a tail behind");

        var csv = Export("ets2", target);

        File.ReadAllText(csv!).Should().Be(BuiltInCsv);
        File.ReadAllText(Path.Combine(target, "ets2", "camera_db.meta.json")).Should().Be(BuiltInMeta);
        File.ReadAllBytes(csv!).Take(3).Should().NotEqual(new byte[] { 0xEF, 0xBB, 0xBF }, "no byte order mark");
    }

    [Fact]
    public void Export_GameWithoutAnyList_WritesNothing()
    {
        var target = Path.Combine(_root.FullName, "cameras");

        Export("ats", target).Should().BeNull();
        Directory.Exists(target).Should().BeFalse();
    }

    [Fact]
    public void Delegates_NullArguments_Throw()
    {
        FluentActions.Invoking(() => Describe(null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => Export("ets2", null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => { _ = Build("ets2", null!, null, CancellationToken.None); })
            .Should().Throw<ArgumentNullException>("at the call, not in the task");
    }

    [Fact]
    public async Task Build_Succeeds_ReportsProgressAndTheNewList()
    {
        var progress = new List<(double, string)>();
        _processes.Script = (output, _) =>
        {
            output("progress 0.37 Reading the map (402 of 1,148 sectors)");
            WriteBuilt("ets2", "1.62.3.3");
            return 0;
        };

        var answer = await Build("ets2", Ets2Folder, (fraction, text) => progress.Add((fraction, text)), CancellationToken.None);

        answer["state"].Should().Be(RadarSlot.Done);
        answer["text"].Should().Be("Built from your game 1.62.3.3: 2 cameras, 1 speed trap.");
        answer["source"].Should().Be("built");
        answer["gameVersion"].Should().Be("1.62.3.3");
        progress.Should().Contain((0.37, "Reading the map (402 of 1,148 sectors)"));
        _processes.Arguments.Should().StartWith($"radar --game-folder \"{Ets2Folder}\"");
    }

    [Fact]
    public async Task Build_BuilderFails_IsFailedWithItsError_AndTheListInUseStays()
    {
        _processes.Script = (_, error) =>
        {
            error("error: base.scs cannot be read.");
            return 1;
        };

        var answer = await Build("ets2", Ets2Folder, null, CancellationToken.None);

        answer["state"].Should().Be(RadarSlot.Failed);
        answer["text"].Should().Be("The build failed: base.scs cannot be read. The camera list in use did not change.");
        answer["source"].Should().Be("built-in");
    }

    [Fact]
    public async Task Build_BuilderMissing_FailsWithoutStarting()
    {
        File.Delete(Runner.BuilderPath);

        var answer = await Build("ets2", Ets2Folder, null, CancellationToken.None);

        answer["state"].Should().Be(RadarSlot.Failed);
        answer["text"].Should().Be(RadarDataText.BuilderMissing);
        _processes.Starts.Should().Be(0);
    }

    [Fact]
    public async Task Build_RuntimeMissing_FailsWithoutStarting()
    {
        _runtimeInstalled = false;

        var answer = await Build("ets2", Ets2Folder, null, CancellationToken.None);

        answer["state"].Should().Be(RadarSlot.Failed);
        answer["text"].Should().Be(RadarDataText.RuntimeMissing);
        _processes.Starts.Should().Be(0);
    }

    [Fact]
    public async Task Build_FolderOfTheOtherGame_FailsWithoutStarting()
    {
        var answer = await Build("ets2", AtsFolder, null, CancellationToken.None);

        answer["state"].Should().Be(RadarSlot.Failed);
        answer["text"].Should().Be($"{AtsFolder} is not Euro Truck Simulator 2's folder (no bin\\win_x64\\eurotrucks2.exe).");
        _processes.Starts.Should().Be(0);
    }

    [Fact]
    public async Task Build_NoGame_FailsWithoutStarting()
    {
        var answer = await Build("euro", Ets2Folder, null, CancellationToken.None);

        answer["state"].Should().Be(RadarSlot.Failed);
        answer["text"].Should().Be("'euro' is not a game: use ets2 or ats.");
        answer["source"].Should().Be("none");
        _processes.Starts.Should().Be(0);
    }

    [Fact]
    public async Task Build_GameAlreadyBuilding_JoinsThatBuild()
    {
        using var release = new ManualResetEventSlim();
        using var reading = new ManualResetEventSlim();
        _processes.Script = (output, _) =>
        {
            output("progress 0.50 Reading the map (574 of 1,148 sectors)");
            reading.Set();
            release.Wait(Wait);
            WriteBuilt("ets2", "1.62.3.3");
            return 0;
        };
        Runner.Start(TruckGame.Ets2, Ets2Folder).Should().BeTrue("the player started a build on the plugin page");
        reading.Wait(Wait, TestContext.Current.CancellationToken).Should().BeTrue();
        var progress = new List<(double, string)>();

        var joined = Build("ets2", Ets2Folder, (fraction, text) => progress.Add((fraction, text)), CancellationToken.None);
        joined.IsCompleted.Should().BeFalse();
        release.Set();
        var answer = await joined;

        answer["state"].Should().Be(RadarSlot.Done);
        _processes.Starts.Should().Be(1, "the slot joined the running build instead of starting another");
        progress.Should().StartWith((0.50, "Reading the map (574 of 1,148 sectors)"), "a caller that joins sees where the build is at once");
    }

    [Fact]
    public async Task Build_OtherGameBuilding_WaitsForIt_ThenBuilds()
    {
        using var release = new ManualResetEventSlim();
        using var reading = new ManualResetEventSlim();
        var run = 0;
        _processes.Script = (_, _) =>
        {
            if (Interlocked.Increment(ref run) == 1)
            {
                reading.Set();
                release.Wait(Wait);
                return 0;
            }

            WriteBuilt("ets2", "1.62.3.3");
            return 0;
        };
        Runner.Start(TruckGame.Ats, AtsFolder).Should().BeTrue();
        reading.Wait(Wait, TestContext.Current.CancellationToken).Should().BeTrue();

        var waiting = Build("ets2", Ets2Folder, null, CancellationToken.None);
        waiting.IsCompleted.Should().BeFalse();
        _processes.Starts.Should().Be(1);
        release.Set();
        var answer = await waiting;

        answer["state"].Should().Be(RadarSlot.Done);
        answer["source"].Should().Be("built");
        _processes.Starts.Should().Be(2);
        _processes.Arguments.Should().StartWith($"radar --game-folder \"{Ets2Folder}\"");
    }

    [Fact]
    public async Task Build_CancelledAfterItStartedTheBuild_KillsTheBuilder()
    {
        using var killed = new ManualResetEventSlim();
        using var reading = new ManualResetEventSlim();
        _processes.OnKill = killed.Set;
        _processes.Script = (_, _) =>
        {
            reading.Set();
            killed.Wait(Wait);
            return -1;
        };
        using var cancel = new CancellationTokenSource();

        var building = Build("ets2", Ets2Folder, null, cancel.Token);
        reading.Wait(Wait, TestContext.Current.CancellationToken).Should().BeTrue();
        await cancel.CancelAsync();
        var answer = await building;

        killed.IsSet.Should().BeTrue();
        answer["state"].Should().Be(RadarSlot.Cancelled);
        answer["text"].Should().Be("Cancelled. The camera list in use did not change.");
        answer["source"].Should().Be("built-in");
        Runner.Running.Should().BeFalse();
    }

    [Fact]
    public async Task Build_CancelledWhileJoined_StopsWaitingAndLeavesTheBuildRunning()
    {
        using var release = new ManualResetEventSlim();
        using var reading = new ManualResetEventSlim();
        var kills = 0;
        _processes.OnKill = () => Interlocked.Increment(ref kills);
        _processes.Script = (_, _) =>
        {
            reading.Set();
            release.Wait(Wait);
            WriteBuilt("ets2", "1.62.3.3");
            return 0;
        };
        Runner.Start(TruckGame.Ets2, Ets2Folder).Should().BeTrue();
        reading.Wait(Wait, TestContext.Current.CancellationToken).Should().BeTrue();
        using var cancel = new CancellationTokenSource();

        var joined = Build("ets2", Ets2Folder, null, cancel.Token);
        await cancel.CancelAsync();
        var answer = await joined;

        answer["state"].Should().Be(RadarSlot.Cancelled);
        answer["text"].Should().Be("Stopped waiting for the running build, which goes on.");
        Runner.Running.Should().BeTrue();
        kills.Should().Be(0);
        release.Set();
        (await Runner.Pending!).State.Should().Be(RadarBuildState.Done);
    }

    [Fact]
    public async Task Build_ProgressCallbackThrows_TheBuildStillEnds()
    {
        _processes.Script = (output, _) =>
        {
            output("progress 0.37 Reading the map");
            WriteBuilt("ets2", "1.62.3.3");
            return 0;
        };

        var answer = await Build("ets2", Ets2Folder, (_, _) => throw new InvalidOperationException("the caller's bug"), CancellationToken.None);

        answer["state"].Should().Be(RadarSlot.Done);
        File.ReadAllText(Runner.LogFile(TruckGame.Ets2)!).Should().Contain("exit code 0");
    }

    private string GameFolder(string name, string exe)
    {
        var folder = Path.Combine(_root.FullName, name);
        Directory.CreateDirectory(Path.Combine(folder, "bin", "win_x64"));
        File.WriteAllText(Path.Combine(folder, "version.scs"), "");
        File.WriteAllText(Path.Combine(folder, "bin", "win_x64", exe), "");
        return folder;
    }

    private void WriteBuilt(string game, string version, string? meta = null)
    {
        var folder = Path.Combine(Lists.StoreRoot, game);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "camera_db.csv"), BuiltCsv);
        File.WriteAllText(
            Path.Combine(folder, "camera_db.meta.json"),
            meta ?? $$"""{"game":"{{game}}","game_version":"{{version}}","source":"built","built_at":"2026-12-09T03:33:49Z"}""");
    }
}
