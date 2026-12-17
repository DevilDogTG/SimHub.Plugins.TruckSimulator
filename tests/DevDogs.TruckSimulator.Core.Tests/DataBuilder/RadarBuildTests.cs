using System.Text;
using DevDogs.TruckSimulator.Core.Tests.GameData;
using DevDogs.TruckSimulator.DataBuilder;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static DevDogs.TruckSimulator.Core.Tests.GameData.GameFixtures;

namespace DevDogs.TruckSimulator.Core.Tests.DataBuilder;

/// <summary>
/// The radar data builder end to end, on a small game written as HashFS v2 archives: a base archive with one camera
/// and a DLC archive with another.
/// </summary>
public sealed class RadarBuildTests : IDisposable
{
    private static readonly DateTime BuiltAt = new(2026, 12, 8, 13, 44, 2, DateTimeKind.Utc);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ddtruck-builder-");
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public RadarBuildTests()
    {
        GameFolder = Path.Combine(_root.FullName, "Euro Truck Simulator 2");
        StoreRoot = Path.Combine(_root.FullName, "store");
        Directory.CreateDirectory(GameFolder);
    }

    private string GameFolder { get; }

    private string StoreRoot { get; }

    private string ListFolder => Path.Combine(StoreRoot, "ets2");

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void Run_Game_WritesTheListWithBuiltMetadata()
    {
        WriteGame();

        var exit = Run();

        exit.Should().Be(RadarBuild.Done, _error.ToString());

        // The model's locator enforces 180 degrees from its node (plain hookup); the base camera's node faces 90.
        File.ReadAllText(Path.Combine(ListFolder, "camera_db.csv")).Should().Be(
            "uid,x,y,z,unit,model,sector,facing,kind\n"
            + "00000000000000a1,100.0,5.0,200.0,sign.cam_1,cam,sec+0000+0000,270.0,camera\n"
            + "00000000000000a2,4100.0,5.0,200.0,sign.cam_1,cam,sec+0001+0000,,camera\n");
        using var metaReader = new JsonTextReader(new StringReader(File.ReadAllText(Path.Combine(ListFolder, "camera_db.meta.json"))))
        {
            DateParseHandling = DateParseHandling.None,
        };
        var meta = JObject.Load(metaReader);
        meta["game"]!.Value<string>().Should().Be("ets2");
        meta["game_version"]!.Value<string>().Should().Be("1.62.3.3");
        meta["cameras"]!.Value<int>().Should().Be(2);
        meta["source"]!.Value<string>().Should().Be("built");
        meta["builder"]!.Value<string>().Should().Be("DevDogs.TruckSimulator.DataBuilder 9.9.9-test");
        meta["built_at"]!.Value<string>().Should().Be("2026-12-08T13:44:02Z");
        meta["game_folder"]!.Value<string>().Should().Be(GameFolder);
        meta["archives"]!.Values<string>().Should().Equal("base.scs", "dlc_east.scs", "version.scs");
        Directory.GetFileSystemEntries(Path.Combine(StoreRoot, ".building")).Should().BeEmpty("no build folder or lock is left");
    }

    [Fact]
    public void Run_Game_ReportsTheGameProgressAndResult()
    {
        WriteGame();

        Run();

        var lines = _output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        lines.Should().Contain("game ets2 1.62.3.3 3 archives");
        lines.Should().StartWith("progress 0.00 Opening the game's archives");
        lines.Where(l => l.StartsWith("progress ", StringComparison.Ordinal)).Should().HaveCountGreaterThan(5).And.EndWith("progress 1.00 Done");
        lines.Should().EndWith($"done 2 cameras, 0 traps, 0 depots -> {ListFolder}");
    }

    [Fact]
    public void Run_ListAlreadyBuilt_ReplacesIt()
    {
        WriteGame();
        Directory.CreateDirectory(ListFolder);
        File.WriteAllText(Path.Combine(ListFolder, "camera_db.csv"), "old");
        File.WriteAllText(Path.Combine(ListFolder, "notes.txt"), "an old file");

        Run().Should().Be(RadarBuild.Done);

        Directory.GetFiles(ListFolder).Select(Path.GetFileName).Should().BeEquivalentTo("camera_db.csv", "camera_db.meta.json");
        File.ReadAllText(Path.Combine(ListFolder, "camera_db.csv")).Should().StartWith("uid,");
    }

    [Fact]
    public void Run_LeftoverOfAKilledBuild_IsRemoved()
    {
        WriteGame();
        var leftover = Path.Combine(StoreRoot, ".building", "ets2-12345");
        Directory.CreateDirectory(leftover);
        File.WriteAllText(Path.Combine(leftover, "camera_db.csv"), "half");
        var otherGame = Path.Combine(StoreRoot, ".building", "ats-12345");
        Directory.CreateDirectory(otherGame);

        Run().Should().Be(RadarBuild.Done);

        Directory.Exists(leftover).Should().BeFalse();
        Directory.Exists(otherGame).Should().BeTrue("only this game's leftovers are removed");
    }

    [Fact]
    public void Run_AnotherBuildOfTheGameRunning_IsBusyAndChangesNothing()
    {
        WriteGame();
        using var running = new RadarStore(StoreRoot).Lock("ets2");

        var exit = Run();

        exit.Should().Be(RadarBuild.Busy);
        _error.ToString().Should().Contain("another build of the ets2 camera list is running");
        Directory.Exists(ListFolder).Should().BeFalse();
    }

    [Fact]
    public void Run_NotAGameFolder_FailsAndKeepsTheList()
    {
        Directory.CreateDirectory(ListFolder);
        File.WriteAllText(Path.Combine(ListFolder, "camera_db.csv"), "kept");

        var exit = Run();

        exit.Should().Be(RadarBuild.Failed);
        _error.ToString().Should().StartWith("error: ").And.Contain("version.scs");
        File.ReadAllText(Path.Combine(ListFolder, "camera_db.csv")).Should().Be("kept");
    }

    [Fact]
    public void Run_GameWithoutCameras_FailsAndKeepsTheList()
    {
        WriteVersion();
        WriteArchive("base.scs", ("unit/hookup/speed_camera.sii", Hookups()), ("def/world/sign.sii", SignSii()));
        Directory.CreateDirectory(ListFolder);
        File.WriteAllText(Path.Combine(ListFolder, "camera_db.csv"), "kept");

        var exit = Run();

        exit.Should().Be(RadarBuild.Failed);
        _error.ToString().Should().Contain("no speed camera models found");
        File.ReadAllText(Path.Combine(ListFolder, "camera_db.csv")).Should().Be("kept");
        Directory.GetDirectories(Path.Combine(StoreRoot, ".building")).Should().BeEmpty();
    }

    [Fact]
    public void RemoveLeftovers_BuildKilledMidSwap_PutsThePreviousListBack()
    {
        // Killed between moving the list aside and moving the new one in: no list, the previous one in .building.
        var aside = Path.Combine(StoreRoot, ".building", "ets2-4242-old");
        Directory.CreateDirectory(aside);
        File.WriteAllText(Path.Combine(aside, "camera_db.csv"), "previous");
        var half = Path.Combine(StoreRoot, ".building", "ets2-4242");
        Directory.CreateDirectory(half);
        File.WriteAllText(Path.Combine(half, "camera_db.csv"), "new, not swapped in");

        new RadarStore(StoreRoot).RemoveLeftovers("ets2");

        File.ReadAllText(Path.Combine(ListFolder, "camera_db.csv")).Should().Be("previous");
        Directory.GetDirectories(Path.Combine(StoreRoot, ".building")).Should().BeEmpty();
    }

    [Fact]
    public void RemoveLeftovers_ListInPlace_DeletesAnOldCopyAside()
    {
        Directory.CreateDirectory(ListFolder);
        File.WriteAllText(Path.Combine(ListFolder, "camera_db.csv"), "current");
        var aside = Path.Combine(StoreRoot, ".building", "ets2-4242-old");
        Directory.CreateDirectory(aside);
        File.WriteAllText(Path.Combine(aside, "camera_db.csv"), "older, still open when its build ended");

        new RadarStore(StoreRoot).RemoveLeftovers("ets2");

        File.ReadAllText(Path.Combine(ListFolder, "camera_db.csv")).Should().Be("current");
        Directory.Exists(aside).Should().BeFalse();
    }

    [Fact]
    public void Run_ScsThatIsNotAGameArchive_IsLeftOutWithANote()
    {
        WriteGame();
        File.WriteAllBytes(Path.Combine(GameFolder, "zz_mod.scs"), Text("PK\u0003\u0004 a zip mod put in the game folder........................"));

        Run().Should().Be(RadarBuild.Done, _error.ToString());

        _output.ToString().Should().Contain("note: zz_mod.scs is not a HashFS v2 archive (not the base game or a DLC): left out.");
    }

    [Fact]
    public async Task Install_OldListOpenForAWhile_WaitsAndReplacesIt()
    {
        var cancel = TestContext.Current.CancellationToken;
        var store = new RadarStore(StoreRoot);
        Directory.CreateDirectory(ListFolder);
        var old = Path.Combine(ListFolder, "camera_db.csv");
        File.WriteAllText(old, "old");
        var build = store.NewBuildFolder("ets2");
        File.WriteAllText(Path.Combine(build, "camera_db.csv"), "new");

        // The plugin reading the old list: open without delete sharing, so the folder cannot move until it closes.
        var reader = new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.Read);
        var closer = Task.Run(
            async () =>
            {
                await Task.Delay(300, cancel);
                await reader.DisposeAsync();
            },
            cancel);

        store.Install("ets2", build);
        await closer;

        File.ReadAllText(old).Should().Be("new");
    }

    [Theory]
    [InlineData("radar --game-folder C:\\Games\\ETS2", "C:\\Games\\ETS2", null)]
    [InlineData("radar --game-folder G --out S", "G", "S")]
    public void Options_RadarCommand_ReadsTheFolders(string commandLine, string gameFolder, string? store)
    {
        var options = Program.Options(commandLine.Split(' '))!;

        options["game-folder"].Should().Be(gameFolder);
        options.GetValueOrDefault("out").Should().Be(store);
    }

    [Theory]
    [InlineData("")]
    [InlineData("maps --game-folder G")]
    [InlineData("radar --game-folder")]
    [InlineData("radar --other x")]
    public void Options_OtherCommandLines_AreRefused(string commandLine)
    {
        Program.Options(commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Should().BeNull();
    }

    [Fact]
    public void ProgressLines_WriteStepsAlwaysAndProgressOncePerPercent()
    {
        var output = new StringWriter();
        var progress = new ProgressLines(output);

        progress.Step(0, "Opening");
        progress.Report(0.004, "Reading (1)");
        progress.Report(0.011, "Reading (2)");
        progress.Report(0.019, "Reading (3)");
        progress.Step(0.019, "Writing");
        progress.Report(0.22 + 0.76, "Exactly 98");

        output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Should().Equal(
            "progress 0.00 Opening", "progress 0.01 Reading (2)", "progress 0.01 Writing", "progress 0.98 Exactly 98");
    }

    private static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] Hookups() => Text("SiiNunit\n{\nspeed_camera: speedcam.20\n{\n}\n}\n");

    private static byte[] SignSii() => Text("SiiNunit\n{\nsign_model : sign.cam_1\n{\n\tmodel_desc: \"/model/sign/cam.pmd\"\n}\n}\n");

    private int Run() => RadarBuild.Run(GameFolder, new RadarStore(StoreRoot), _output, _error, "9.9.9-test", () => BuiltAt);

    /// <summary>
    /// ETS2 1.62.3.3: <c>base.scs</c> with a camera model and one sector whose camera node faces 90 degrees, and
    /// <c>dlc_east.scs</c> with a second sector whose camera has no node record.
    /// </summary>
    private void WriteGame()
    {
        WriteVersion();
        const ulong node = 0x1111_2222_3333_4444;
        WriteArchive(
            "base.scs",
            ("unit/hookup/speed_camera.sii", Hookups()),
            ("def/world/sign.sii", SignSii()),
            ("model/sign/cam.pmg", Pmg(0, ("speedcam", "speedcam.20", 1f, 0f))),
            ("map/europe/sec+0000+0000.aux", Concat(new byte[5], SignItem(0xA1, "cam_1", 100, 5, 200, node))),
            ("map/europe/sec+0000+0000.base", NodeRecord(node, 100, 5, 200, MathF.Cos(-MathF.PI / 4), MathF.Sin(-MathF.PI / 4))));
        WriteArchive(
            "dlc_east.scs",
            ("map/europe/sec+0001+0000.aux", SignItem(0xA2, "cam_1", 4100, 5, 200, 0x9999)));
    }

    private void WriteVersion() =>
        WriteArchive("version.scs", ("version.sii", Text("SiiNunit\n{\nfs_pack_set : _nameless.1 {\n application: eut2\n version: \"1.62.3.3\"\n}\n}\n")));

    private void WriteArchive(string name, params (string Path, byte[] Data)[] files) =>
        HashFsV2Writer.Write(Path.Combine(GameFolder, name), files.ToDictionary(f => f.Path, f => (f.Data, true)));
}
