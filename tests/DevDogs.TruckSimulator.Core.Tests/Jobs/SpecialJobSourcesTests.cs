using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Jobs;

/// <summary>Tests for <see cref="SpecialJobSources"/>.</summary>
public sealed class SpecialJobSourcesTests : IDisposable
{
    private static readonly Depot Stokes = new("stokes", "Stokes", "plymouth", -59664.54, -7822.62);
    private static readonly Depot Omak = new("sc_frm", "Sunshine Crops", "omak", 1, 2);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ddts-sources-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];

    private string FilePath => Path.Combine(_folder, SpecialJobSources.FileName);

    /// <inheritdoc />
    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    [Fact]
    public void Load_AfterSave_EachGamesLastJob()
    {
        var sources = SpecialJobSources.Load(FilePath, _log.Add);
        sources.Remember(TruckGame.Ets2, "older", null);
        sources.Remember(TruckGame.Ets2, "job-1", Stokes);
        sources.Remember(TruckGame.Ats, "job-1", Omak);
        sources.Save();

        var read = SpecialJobSources.Load(FilePath, _log.Add);

        read.TryGet(TruckGame.Ets2, "job-1", out var ets2).Should().BeTrue();
        ets2.Should().Be(Stokes);
        read.TryGet(TruckGame.Ats, "job-1", out var ats).Should().BeTrue();
        ats.Should().Be(Omak);
        read.TryGet(TruckGame.Ets2, "older", out _).Should().BeFalse("only the game's last job is kept");
        _log.Should().BeEmpty();
    }

    [Fact]
    public void Load_SourceNotFoundAtTheStart_RememberedAsNotKnown()
    {
        var sources = SpecialJobSources.Load(FilePath, _log.Add);
        sources.Remember(TruckGame.Ets2, "job-1", null);
        sources.Save();

        SpecialJobSources.Load(FilePath, _log.Add).TryGet(TruckGame.Ets2, "job-1", out var source).Should().BeTrue();

        source.Should().BeNull();
    }

    [Fact]
    public void Load_NoFile_Empty()
    {
        SpecialJobSources.Load(FilePath, _log.Add).TryGet(TruckGame.Ets2, "job-1", out _).Should().BeFalse();

        _log.Should().BeEmpty();
    }

    [Theory]
    [InlineData("{ \"Ets2\": { \"Key\": \"job-1\"", 1)]
    [InlineData("[1, 2]", 1)]
    [InlineData("{ \"NoSuchGame\": { \"Key\": \"job-1\" } }", 1)]
    [InlineData("", 0)]
    [InlineData("{ \"Ets2\": null }", 0)]
    [InlineData("{ \"Ets2\": { \"Source\": null } }", 0)]
    [InlineData("{ \"Ets2\": { \"Key\": \"job-1\", \"Source\": { \"City\": \"plymouth\" } } }", 0)]
    public void Load_DamagedFile_EmptyAndUsable(
        string json,
        int logged)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, json);

        var sources = SpecialJobSources.Load(FilePath, _log.Add);

        sources.TryGet(TruckGame.Ets2, "job-1", out _).Should().BeFalse();
        _log.Should().HaveCount(logged);
        sources.Remember(TruckGame.Ets2, "job-1", Stokes);
        sources.Save();
        SpecialJobSources.Load(FilePath, _log.Add).TryGet(TruckGame.Ets2, "job-1", out _).Should().BeTrue();
    }

    [Fact]
    public void Save_FileCannotBeWritten_LoggedAndStillRemembered()
    {
        Directory.CreateDirectory(FilePath); // a folder where the file should be
        var sources = SpecialJobSources.Load(FilePath, _log.Add);
        sources.Remember(TruckGame.Ets2, "job-1", Stokes);

        sources.Save();

        _log.Should().ContainSingle().Which.Should().Contain("could not write");
        sources.TryGet(TruckGame.Ets2, "job-1", out var source).Should().BeTrue();
        source.Should().Be(Stokes);
    }
}
