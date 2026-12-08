using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Telemetry;
using DevDogs.TruckSimulator.DataBuilder;
using DevDogs.TruckSimulator.GameData.Cameras;

namespace DevDogs.TruckSimulator.Core.Tests.Radar;

/// <summary>
/// The list each game uses: built (written here with the builder's own writer) ahead of built in.
/// </summary>
public sealed class CameraListsTests : IDisposable
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(2);

    private readonly DirectoryInfo _store = Directory.CreateTempSubdirectory("ddtruck-lists-");
    private readonly CameraDatabase _builtInEts2 = new(TruckGame.Ets2, "1.61.1.9", [new SpeedCamera("1", 1, 2, 3, "speed_camera_ch")]);
    private DateTime _now = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
    private int _builtInLoads;

    public CameraListsTests()
    {
        Lists = new CameraLists(_store.FullName, BuiltIn, () => _now, CheckEvery);
    }

    private CameraLists Lists { get; }

    public void Dispose() => _store.Delete(recursive: true);

    [Fact]
    public void For_NoBuiltList_IsTheBuiltInList()
    {
        Lists.For(TruckGame.Ets2).Should().BeSameAs(_builtInEts2);
        Lists.Describe(TruckGame.Ets2).Should().Be(new CameraListInfo(TruckGame.Ets2, CameraListSource.BuiltIn, "1.61.1.9", 1, 0, null, null));
    }

    [Fact]
    public void For_BuiltList_IsTheBuiltList()
    {
        WriteBuilt("ets2", "1.62.3.3", cameras: 3, traps: 1);

        var list = Lists.For(TruckGame.Ets2)!;

        list.IsBuilt.Should().BeTrue();
        list.GameVersion.Should().Be("1.62.3.3");
        list.Cameras.Should().HaveCount(4);
        Lists.Describe(TruckGame.Ets2).Should().Be(
            new CameraListInfo(TruckGame.Ets2, CameraListSource.Built, "1.62.3.3", 3, 1, "2026-12-08T13:44:02Z", null));
    }

    [Fact]
    public void For_StoreUnchanged_ReturnsTheSameListAndLoadsTheBuiltInOnce()
    {
        var first = Lists.For(TruckGame.Ets2);
        _now += CheckEvery * 3;

        Lists.For(TruckGame.Ets2).Should().BeSameAs(first);
        Lists.For(TruckGame.Ets2).Should().BeSameAs(first);
        _builtInLoads.Should().Be(1);
    }

    [Fact]
    public void For_BuildFinished_IsPickedUpAtTheNextCheck()
    {
        Lists.For(TruckGame.Ets2).Should().BeSameAs(_builtInEts2);
        WriteBuilt("ets2", "1.62.3.3", cameras: 2, traps: 0);

        Lists.For(TruckGame.Ets2).Should().BeSameAs(_builtInEts2, "the store is not due for a look yet");
        _now += CheckEvery;
        Lists.For(TruckGame.Ets2)!.IsBuilt.Should().BeTrue();
    }

    [Fact]
    public void Refresh_LooksAtTheStoreAtOnce()
    {
        Lists.For(TruckGame.Ets2);
        WriteBuilt("ets2", "1.62.3.3", cameras: 2, traps: 0);

        Lists.Refresh();

        Lists.For(TruckGame.Ets2)!.IsBuilt.Should().BeTrue();
    }

    [Fact]
    public void For_RebuiltList_IsTheNewOne()
    {
        WriteBuilt("ets2", "1.62.3.3", cameras: 2, traps: 0);
        var first = Lists.For(TruckGame.Ets2)!;
        WriteBuilt("ets2", "1.62.4.0", cameras: 5, traps: 0);
        _now += CheckEvery;

        var second = Lists.For(TruckGame.Ets2)!;

        second.Should().NotBeSameAs(first);
        second.GameVersion.Should().Be("1.62.4.0");
        second.Cameras.Should().HaveCount(5);
    }

    [Fact]
    public void For_BuiltListDeleted_GoesBackToTheBuiltInList()
    {
        WriteBuilt("ets2", "1.62.3.3", cameras: 2, traps: 0);
        Lists.For(TruckGame.Ets2)!.IsBuilt.Should().BeTrue();
        Directory.Delete(Path.Combine(_store.FullName, "ets2"), recursive: true);
        _now += CheckEvery;

        Lists.For(TruckGame.Ets2).Should().BeSameAs(_builtInEts2);
    }

    [Fact]
    public void Describe_UnreadableBuiltList_UsesTheBuiltInListAndSaysWhy()
    {
        WriteBuilt("ets2", "1.62.3.3", cameras: 2, traps: 0);
        File.WriteAllText(Path.Combine(_store.FullName, "ets2", "camera_db.meta.json"), "{ not json");

        var info = Lists.Describe(TruckGame.Ets2);

        info.Source.Should().Be(CameraListSource.BuiltIn);
        info.Problem.Should().StartWith("The camera list built from your game cannot be read");
        Lists.For(TruckGame.Ets2).Should().BeSameAs(_builtInEts2);
    }

    [Fact]
    public void Describe_BuiltListOfTheOtherGame_UsesTheBuiltInListAndSaysWhy()
    {
        WriteBuilt("ets2", "1.62.2.2", cameras: 2, traps: 0, game: "ats");

        var info = Lists.Describe(TruckGame.Ets2);

        info.Source.Should().Be(CameraListSource.BuiltIn);
        info.Problem.Should().Contain("is for 'ats', not Ets2");
    }

    [Fact]
    public void Describe_EmptyBuiltList_UsesTheBuiltInListAndSaysWhy()
    {
        WriteBuilt("ets2", "1.62.3.3", cameras: 0, traps: 0);

        var info = Lists.Describe(TruckGame.Ets2);

        info.Source.Should().Be(CameraListSource.BuiltIn);
        info.Problem.Should().Be("The camera list built from your game has no cameras.");
    }

    [Fact]
    public void For_GameWithoutAnyList_IsNull()
    {
        Lists.For(TruckGame.Unknown).Should().BeNull();
        Lists.GameFolder(TruckGame.Unknown).Should().BeNull();
        Lists.Describe(TruckGame.Unknown).Source.Should().Be(CameraListSource.None);
    }

    [Fact]
    public void For_EachGameItsOwnStoreFolder()
    {
        WriteBuilt("ats", "1.62.2.2", cameras: 1, traps: 2, game: "ats");

        Lists.For(TruckGame.Ats)!.Cameras.Should().HaveCount(3);
        Lists.For(TruckGame.Ets2).Should().BeSameAs(_builtInEts2);
        Lists.GameFolder(TruckGame.Ats).Should().Be(Path.Combine(_store.FullName, "ats"));
    }

    [Fact]
    public void DefaultStoreRoot_IsWhereTheBuilderWrites()
    {
        CameraLists.DefaultStoreRoot.Should().Be(RadarStore.DefaultRoot);
    }

    private CameraDatabase? BuiltIn(TruckGame game)
    {
        _builtInLoads++;
        return game == TruckGame.Ets2 ? _builtInEts2 : null;
    }

    /// <summary>
    /// Writes a built list the way the builder does: its writer, <c>source: built</c> and a build time.
    /// </summary>
    private void WriteBuilt(string folder, string version, int cameras, int traps, string? game = null)
    {
        var rows = Enumerable.Range(0, cameras).Select(i => new MapCamera((ulong)(i + 1), i, 0, i, "sign.cam", "cam", "sec+0000+0000", 90))
            .Concat(Enumerable.Range(0, traps).Select(i => new MapCamera((ulong)(100 + i), i, 0, i, "model.225", "police_sc", "sec+0000+0000", null, CameraKind.Trap)))
            .ToList();
        var meta = CameraDatabaseFile.Meta(game ?? folder, version, rows, CameraDatabaseFile.BuiltSource)
            .Append(new KeyValuePair<string, object>("built_at", "2026-12-08T13:44:02Z"))
            .ToList();
        CameraDatabaseFile.Write(Path.Combine(_store.FullName, folder), meta, rows);
    }
}
