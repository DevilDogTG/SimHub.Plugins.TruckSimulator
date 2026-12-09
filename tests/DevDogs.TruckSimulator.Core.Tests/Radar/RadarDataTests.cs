using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Radar;

public sealed class RadarEnvironmentTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ddtruck-env-");

    public void Dispose() => _root.Delete(recursive: true);

    [Theory]
    [InlineData("00:00:00.266 : [ufs] Loaded pack set version 1.62.3.3 created at 1794574191", "1.62.3.3")]
    [InlineData("00:00:04.491 : Euro Truck Simulator 2 init ver.1.62.3.3s (rev. 7173c707daa0)", "1.62.3.3")]
    [InlineData("00:00:02.605 : American Truck Simulator init ver.1.62.2.2s (rev. 7173c707daa0)", "1.62.2.2")]
    [InlineData("00:00:00.000 : [sys] running on x86_64 / Windows 11 x64 (version 10.0.26300)", null)]
    public void GameLogVersion_FromLine_ReadsThePackSetOrInitVersion(string line, string? expected)
    {
        GameLogVersion.FromLine(line).Should().Be(expected);
    }

    [Fact]
    public void GameLogVersion_Read_LogTheGameStillWrites_ReadsTheFirstVersion()
    {
        var log = Path.Combine(_root.FullName, "game.log.txt");
        using var game = new FileStream(log, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        using var writer = new StreamWriter(game) { AutoFlush = true };
        writer.WriteLine("************ : log created on : Monday December 07 2026 @ 17:41:08");
        writer.WriteLine("00:00:00.266 : [ufs] Loaded pack set version 1.62.3.3 created at 1794574191");
        writer.WriteLine("00:00:04.491 : Euro Truck Simulator 2 init ver.1.62.4.0s (rev. 7173c707daa0)");

        GameLogVersion.Read(log).Should().Be("1.62.3.3");
        GameLogVersion.Read(Path.Combine(_root.FullName, "none.txt")).Should().BeNull();
    }

    [Fact]
    public void SteamGames_Libraries_SteamFirstThenTheVdfsPathsOnce()
    {
        const string vdf = """
            "libraryfolders"
            {
            	"0" { "path"		"C:\\Program Files (x86)\\Steam" "apps" { "228980" "0" } }
            	"1" { "path"		"D:\\SteamLibrary" "apps" { "227300" "0" } }
            }
            """;

        SteamGames.Libraries(@"C:\Program Files (x86)\Steam", vdf).Should().Equal(@"C:\Program Files (x86)\Steam", @"D:\SteamLibrary");
    }

    [Fact]
    public void SteamGames_FindGame_TheLibraryThatHasTheGameAndItsExecutable()
    {
        var steam = Path.Combine(_root.FullName, "Steam");
        var library = Path.Combine(_root.FullName, "Library");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), $"\"path\" \"{library.Replace(@"\", @"\\")}\"");
        var ets2 = Game(library, "Euro Truck Simulator 2", "eurotrucks2.exe");
        Game(steam, "American Truck Simulator", exe: null);

        SteamGames.FindGame(steam, TruckGame.Ets2).Should().Be(ets2);
        SteamGames.FindGame(steam, TruckGame.Ats).Should().BeNull("its folder has no amtrucks.exe");
        SteamGames.FindGame(null, TruckGame.Ets2).Should().BeNull();
        SteamGames.IsGameFolder(ets2, TruckGame.Ats).Should().BeFalse();
    }

    [Theory]
    [InlineData(new[] { "8.0.22", "10.0.9", "10.0.15", "11.0.0", "11.0.0-preview.1" }, "10.0.15")]
    [InlineData(new[] { "11.0.1", "11.0.0", "8.0.34" }, "11.0.1")]
    [InlineData(new[] { "9.0.1", "10.0.0-rc.2" }, null)]
    public void BuilderRuntime_Pick_TheLowestReleasedMajorMinorFrom10_ItsNewestPatch(string[] folders, string? expected)
    {
        BuilderRuntime.Pick(folders)?.ToString().Should().Be(expected);
        if (expected is null)
        {
            BuilderRuntime.Pick(folders).Should().BeNull();
        }
    }

    [Fact]
    public void BuilderRuntime_Find_LooksInEveryRoot()
    {
        var x64 = Path.Combine(_root.FullName, "dotnet");
        Directory.CreateDirectory(Path.Combine(x64, "shared", "Microsoft.NETCore.App", "10.0.15"));

        BuilderRuntime.Find([null, "", Path.Combine(_root.FullName, "missing"), x64]).Should().Be(new Version(10, 0, 15));
        BuilderRuntime.Find([Path.Combine(_root.FullName, "missing")]).Should().BeNull();
    }

    [Theory]
    [InlineData(@"D:\x64", @"D:\root", @"C:\registered", @"C:\Program Files\dotnet", @"D:\x64")]
    [InlineData(null, @"D:\root", @"C:\registered", @"C:\Program Files\dotnet", @"D:\root")]
    [InlineData("", " ", @"C:\registered", @"C:\Program Files\dotnet", @"C:\registered")]
    [InlineData(null, null, null, @"C:\Program Files\dotnet", @"C:\Program Files\dotnet")]
    public void BuilderRuntime_HostRoot_TheOneFolderTheAppHostUses(string? x64, string? root, string? registered, string defaultRoot, string expected)
    {
        BuilderRuntime.HostRoot(x64, root, registered, defaultRoot).Should().Be(expected);
    }

    [Fact]
    public void BuilderRuntime_DotnetRootWithoutTheRuntime_IsNoRuntime_EvenWhenProgramFilesHasIt()
    {
        var programFiles = Path.Combine(_root.FullName, "dotnet");
        Directory.CreateDirectory(Path.Combine(programFiles, "shared", "Microsoft.NETCore.App", "10.0.15"));
        var dotnetRoot = Path.Combine(_root.FullName, "old-dotnet");
        Directory.CreateDirectory(Path.Combine(dotnetRoot, "shared", "Microsoft.NETCore.App", "8.0.22"));

        BuilderRuntime.Find([BuilderRuntime.HostRoot(null, dotnetRoot, null, programFiles)])
            .Should().BeNull("the app host takes DOTNET_ROOT alone and does not look in Program Files");
    }

    [Theory]
    [InlineData(@"D:\SteamLibrary\steamapps\common\Euro Truck Simulator 2", @"""D:\SteamLibrary\steamapps\common\Euro Truck Simulator 2""")]
    [InlineData(@"C:\folder\", @"""C:\folder\\""")]
    [InlineData(@"a""b", @"""a\""b""")]
    [InlineData(@"a\""b", @"""a\\\""b""")]
    public void CommandLine_Quote_ReadsBackUnchanged(string argument, string expected)
    {
        CommandLine.Quote(argument).Should().Be(expected);
    }

    private static string Game(string library, string name, string? exe)
    {
        var folder = Path.Combine(library, "steamapps", "common", name);
        Directory.CreateDirectory(Path.Combine(folder, "bin", "win_x64"));
        File.WriteAllText(Path.Combine(folder, "version.scs"), "");
        if (exe is not null)
        {
            File.WriteAllText(Path.Combine(folder, "bin", "win_x64", exe), "");
        }

        return folder;
    }
}

public class RadarDataTextTests
{
    [Theory]
    [InlineData(709, 0, "709 cameras")]
    [InlineData(5, 16, "5 cameras, 16 speed traps")]
    [InlineData(1, 1, "1 camera, 1 speed trap")]
    [InlineData(0, 0, "0 cameras")]
    public void Counts_SingularForOne(int cameras, int traps, string expected)
    {
        RadarDataText.Counts(cameras, traps).Should().Be(expected);
    }

    [Fact]
    public void NotGameFolder_NamesTheGameAndItsExecutable()
    {
        RadarDataText.NotGameFolder(@"D:\Games\ATS", TruckGame.Ets2)
            .Should().Be(@"D:\Games\ATS is not Euro Truck Simulator 2's folder (no bin\win_x64\eurotrucks2.exe).");
    }

    [Fact]
    public void ListLine_SaysWhichListAndHowManyCameras()
    {
        RadarDataText.ListLine(new CameraListInfo(TruckGame.Ets2, CameraListSource.BuiltIn, "1.61.1.9", 707, 0, null, null))
            .Should().Be("Using the built-in list for game 1.61.1.9: 707 cameras.");
        RadarDataText.ListLine(new CameraListInfo(TruckGame.Ats, CameraListSource.Built, "1.62.2.2", 5, 16, null, null))
            .Should().Be("Using the list built from your game 1.62.2.2: 5 cameras, 16 speed traps.");
        RadarDataText.ListLine(new CameraListInfo(TruckGame.Ets2, CameraListSource.Built, "1.62.3.3", 1709, 0, "2026-12-08T13:44:02Z", null))
            .Should().StartWith("Using the list built from your game 1.62.3.3 on ").And.EndWith(" 2026: 1,709 cameras.");
        RadarDataText.ListLine(new CameraListInfo(TruckGame.Unknown, CameraListSource.None, "", 0, 0, null, null))
            .Should().Be("No camera list for this game.");
    }

    [Fact]
    public void Notice_ListOlderThanTheGame_SaysBuild()
    {
        var builtIn = new CameraListInfo(TruckGame.Ets2, CameraListSource.BuiltIn, "1.61.1.9", 707, 0, null, null);
        var built = builtIn with { Source = CameraListSource.Built, GameVersion = "1.62.3.3" };

        RadarDataText.Notice(builtIn, "1.62.3.3").Should().StartWith("Your game is 1.62.3.3, the built-in list is for 1.61.1.9. Build the list");
        RadarDataText.Notice(built, "1.62.4.0").Should().StartWith("Your game is 1.62.4.0, the list was built from 1.62.3.3. Build it again");
        RadarDataText.Notice(built, "1.62.3.3").Should().BeNull();
        RadarDataText.Notice(builtIn, null).Should().BeNull("the game's version is unknown");
        RadarDataText.Notice(builtIn with { Problem = "The camera list built from your game has no cameras." }, null)
            .Should().Be("The camera list built from your game has no cameras. Build it again.");
    }
}
