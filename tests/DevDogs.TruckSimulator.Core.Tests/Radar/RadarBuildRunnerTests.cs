using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Radar;

/// <summary>
/// The runner with a fake builder that writes lines and exits as each test scripts it.
/// </summary>
public sealed class RadarBuildRunnerTests : IDisposable
{
    private const string BuiltList = "uid,x,y,z,unit,model,sector,facing,kind\n0000000000000001,1.0,2.0,3.0,sign.cam,cam,sec+0000+0000,90.0,camera\n0000000000000002,4.0,5.0,6.0,sign.cam,cam,sec+0000+0000,,camera\n";

    private readonly DirectoryInfo _store = Directory.CreateTempSubdirectory("ddtruck-runner-");
    private readonly FakeBuilderProcesses _processes = new();
    private readonly List<string> _log = [];

    public RadarBuildRunnerTests()
    {
        Lists = new CameraLists(_store.FullName, _ => null, () => DateTime.UtcNow, TimeSpan.FromHours(1));
        Runner = new RadarBuildRunner(_processes, @"C:\SimHub\DevDogs.TruckSimulator.DataBuilder.exe", Lists, _log.Add);
    }

    private CameraLists Lists { get; }

    private RadarBuildRunner Runner { get; }

    public void Dispose() => _store.Delete(recursive: true);

    [Fact]
    public async Task Start_BuildSucceeds_FollowsProgressAndUsesTheNewList()
    {
        var seen = new List<RadarBuildStatus>();
        Runner.StatusChanged += (_, _) => seen.Add(Runner.Status!);
        _processes.Script = (output, _) =>
        {
            output("DevDogs.TruckSimulator.DataBuilder 1.12.0");
            output("progress 0.00 Opening the game's archives");
            output("progress 0.37 Reading the map (402 of 1,148 sectors)");
            WriteList("ets2", "1.62.3.3");
            output("done 2 cameras, 0 traps -> store");
            return 0;
        };
        Lists.For(TruckGame.Ets2).Should().BeNull();

        Runner.Start(TruckGame.Ets2, @"D:\Steam\Euro Truck Simulator 2\").Should().BeTrue();
        await Runner.Pending!;

        Runner.Status.Should().Be(new RadarBuildStatus(TruckGame.Ets2, RadarBuildState.Done, 1, "Built from your game 1.62.3.3: 2 cameras."));
        seen.Should().Contain(new RadarBuildStatus(TruckGame.Ets2, RadarBuildState.Running, 0.37, "Reading the map (402 of 1,148 sectors)"));
        Lists.For(TruckGame.Ets2)!.IsBuilt.Should().BeTrue("the lists were refreshed at once, not at the next check an hour later");
        _processes.Arguments.Should().Be($"radar --game-folder \"D:\\Steam\\Euro Truck Simulator 2\\\\\" --out \"{_store.FullName}\"");
        File.ReadAllText(Runner.LogFile(TruckGame.Ets2)!).Should().Contain("progress 0.37 Reading the map").And.Contain("exit code 0");
        _log.Should().ContainSingle().Which.Should().StartWith("Radar data build for Ets2: Done.");
    }

    [Fact]
    public async Task Start_BuilderFails_ShowsItsErrorAndKeepsTheList()
    {
        _processes.Script = (output, error) =>
        {
            output("progress 0.10 Reading the models (1,800 of 18,177)");
            error("error: D:\\Game has no version.scs: not an ETS2 or ATS folder.");
            return 1;
        };

        Runner.Start(TruckGame.Ets2, @"D:\Game");
        await Runner.Pending!;

        Runner.Status!.State.Should().Be(RadarBuildState.Failed);
        Runner.Status.Text.Should().Be("The build failed: D:\\Game has no version.scs: not an ETS2 or ATS folder. The camera list in use did not change.");
        Runner.Status.Fraction.Should().Be(0.10);
    }

    [Fact]
    public async Task Start_AnotherBuildOfTheGameRuns_IsBusy()
    {
        _processes.Script = (_, error) =>
        {
            error("error: another build of the ets2 camera list is running.");
            return 3;
        };

        Runner.Start(TruckGame.Ets2, @"D:\Game");
        await Runner.Pending!;

        Runner.Status!.State.Should().Be(RadarBuildState.Busy);
    }

    [Fact]
    public async Task Start_BuilderCannotStart_Fails()
    {
        _processes.StartError = new IOException("The radar data builder could not be started: file not found");

        Runner.Start(TruckGame.Ats, @"D:\Game");
        await Runner.Pending!;

        Runner.Status.Should().Be(new RadarBuildStatus(TruckGame.Ats, RadarBuildState.Failed, 0, "The radar data builder could not be started: file not found"));
    }

    [Fact]
    public async Task Cancel_KillsTheBuilder()
    {
        using var killed = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        _processes.OnKill = killed.Set;
        _processes.Script = (output, _) =>
        {
            output("progress 0.50 Reading the map");
            started.Set();
            killed.Wait(TimeSpan.FromSeconds(10));
            return -1;
        };

        Runner.Start(TruckGame.Ets2, @"D:\Game");
        started.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).Should().BeTrue();
        Runner.Start(TruckGame.Ats, @"D:\Game").Should().BeFalse("one build at a time");
        Runner.Cancel();
        await Runner.Pending!;

        Runner.Status!.State.Should().Be(RadarBuildState.Cancelled);
        Runner.Status.Text.Should().Be("Cancelled. The camera list in use did not change.");
    }

    [Fact]
    public async Task Start_BuilderCrashes_ShowsTheFirstLineNotTheStackTrace()
    {
        _processes.Script = (_, error) =>
        {
            error("Unhandled exception. System.IO.IOException: The file exists.");
            error("   at DevDogs.TruckSimulator.DataBuilder.Program.Main(String[] args) in Program.cs:line 40");
            return -532462766;
        };

        Runner.Start(TruckGame.Ets2, @"D:\Game");
        var status = await Runner.Pending!;

        status.Text.Should().Be("The build failed: Unhandled exception. System.IO.IOException: The file exists. The camera list in use did not change.");
    }

    [Fact]
    public async Task Start_ErrorLineThenDetails_ShowsTheErrorLine()
    {
        _processes.Script = (_, error) =>
        {
            error("You must install or update .NET to run this application.");
            error("error: base.scs cannot be read.");
            error("https://aka.ms/dotnet-core-applaunch");
            return 1;
        };

        Runner.Start(TruckGame.Ets2, @"D:\Game");
        var status = await Runner.Pending!;

        status.Text.Should().Be("The build failed: base.scs cannot be read. The camera list in use did not change.");
    }

    [Fact]
    public async Task Cancel_AfterTheBuilderFinished_IsABuildNotACancel()
    {
        using var finished = new ManualResetEventSlim();
        using var cancelled = new ManualResetEventSlim();
        _processes.Script = (_, _) =>
        {
            WriteList("ets2", "1.62.3.3");
            finished.Set();
            cancelled.Wait(TimeSpan.FromSeconds(10));
            return 0;
        };

        Runner.Start(TruckGame.Ets2, @"D:\Game");
        finished.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).Should().BeTrue();
        Runner.Cancel();
        cancelled.Set();
        var status = await Runner.Pending!;

        status.State.Should().Be(RadarBuildState.Done, "the builder exited 0: its list is in place");
        Lists.For(TruckGame.Ets2)!.IsBuilt.Should().BeTrue();
    }

    [Fact]
    public async Task Start_UnexpectedError_EndsTheBuildAsFailed()
    {
        var runner = new RadarBuildRunner(new ThrowingProcesses(), @"C:\SimHub\DevDogs.TruckSimulator.DataBuilder.exe", Lists, _log.Add);

        runner.Start(TruckGame.Ets2, @"D:\Game").Should().BeTrue();
        var status = await runner.Pending!;

        status.Should().Be(new RadarBuildStatus(TruckGame.Ets2, RadarBuildState.Failed, 0, "not what the runner expects"));
        runner.Running.Should().BeFalse("a build never stays running after an error");
        runner.Start(TruckGame.Ets2, @"D:\Game").Should().BeTrue("the next build starts instead of joining a dead one");
        await runner.Pending!;
    }

    [Fact]
    public async Task Start_StatusHandlerThrows_TheBuildStillEnds()
    {
        Runner.StatusChanged += (_, _) =>
        {
            if (Runner.Status?.State == RadarBuildState.Running && Runner.Status.Fraction > 0)
            {
                throw new InvalidOperationException("a page's handler bug");
            }
        };
        _processes.Script = (output, _) =>
        {
            output("progress 0.50 Reading the map");
            output("progress 0.75 Reading the map");
            WriteList("ets2", "1.62.3.3");
            return 0;
        };

        Runner.Start(TruckGame.Ets2, @"D:\Game");
        var status = await Runner.Pending!;

        status.State.Should().Be(RadarBuildState.Done);
        File.ReadAllText(Runner.LogFile(TruckGame.Ets2)!).Should().Contain("exit code 0");
        _log.Should().Contain(line => line.Contains("a handler of the build's state failed: a page's handler bug"));
    }

    [Fact]
    public async Task StartOrJoin_WhileABuildRuns_GivesThatBuild()
    {
        using var release = new ManualResetEventSlim();
        _processes.Script = (_, _) =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return 1;
        };

        var first = Runner.StartOrJoin(TruckGame.Ats, @"D:\ATS")!;
        var second = Runner.StartOrJoin(TruckGame.Ets2, @"D:\ETS2")!;
        release.Set();
        var status = await first.Ended;

        first.Should().Be(new RadarBuild(TruckGame.Ats, true, first.Ended));
        second.Should().Be(new RadarBuild(TruckGame.Ats, false, first.Ended), "the ETS2 caller is given the running ATS build");
        status.Should().Be(Runner.Status, "the task ends with the build's last status");
        status.State.Should().Be(RadarBuildState.Failed);
        _processes.Starts.Should().Be(1);
        Runner.StartOrJoin(TruckGame.Unknown, @"D:\Game").Should().BeNull();
    }

    [Fact]
    public async Task Cancel_AnotherBuild_LeavesTheRunningOne()
    {
        using var release = new ManualResetEventSlim();
        var kills = 0;
        _processes.OnKill = () => Interlocked.Increment(ref kills);
        _processes.Script = (_, _) =>
        {
            release.Wait(TimeSpan.FromSeconds(10));
            return 0;
        };
        Runner.Start(TruckGame.Ats, @"D:\ATS");
        var earlier = Runner.Pending!;
        release.Set();
        await earlier;
        release.Reset();
        var running = Runner.StartOrJoin(TruckGame.Ets2, @"D:\ETS2")!;

        Runner.Cancel(earlier);
        release.Set();
        var status = await running.Ended;

        kills.Should().Be(0);
        status.State.Should().Be(RadarBuildState.Done);
    }

    [Fact]
    public void SystemBuilderProcesses_RunsAProcessAndReadsItsOutputErrorAndExitCode()
    {
        var output = new List<string>();
        var error = new List<string>();

        using var process = new SystemBuilderProcesses().Start("cmd.exe", "/c echo progress 0.50 Half& echo error: bad 1>&2& exit /b 3", output.Add, error.Add);
        var exitCode = process.WaitForExit();

        exitCode.Should().Be(3);
        output.Should().Equal("progress 0.50 Half");
        error.Should().Equal("error: bad ");
    }

    [Theory]
    [InlineData("progress 0.37 Reading the map", 0.37, "Reading the map")]
    [InlineData("progress 1.00 Done", 1.0, "Done")]
    [InlineData("progress 2 Over", 1.0, "Over")]
    public void Progress_ReadsFractionAndText(string line, double fraction, string text)
    {
        RadarBuildRunner.Progress(line).Should().Be((fraction, text));
    }

    [Theory]
    [InlineData("game ets2 1.62.3.3 117 archives")]
    [InlineData("progress x Reading")]
    public void Progress_OtherLines_AreNotProgress(string line)
    {
        RadarBuildRunner.Progress(line).Should().BeNull();
    }

    private void WriteList(string game, string version)
    {
        var folder = Path.Combine(_store.FullName, game);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "camera_db.csv"), BuiltList);
        File.WriteAllText(Path.Combine(folder, "camera_db.meta.json"), $$"""{"game":"{{game}}","game_version":"{{version}}","source":"built"}""");
    }

    private sealed class ThrowingProcesses : IBuilderProcesses
    {
        public IBuilderProcess Start(string fileName, string arguments, Action<string> output, Action<string> error) =>
            throw new InvalidOperationException("not what the runner expects");
    }
}
