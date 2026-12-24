using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Air;

public class AirTankSaverTests
{
    private static readonly DateTime Start = new(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Tick_NothingChanged_WritesNothing()
    {
        var (_, saver, writes, _) = Create();

        saver.Tick(Start);
        saver.SaveSoon(Start);
        saver.Flush();

        writes.Should().BeEmpty();
    }

    [Fact]
    public void Tick_Change_WritesAtMostOncePerInterval()
    {
        var (memory, saver, writes, _) = Create();

        memory.Set(TruckGame.Ets2, "man.tgx", 150);
        saver.Tick(Start);
        memory.Set(TruckGame.Ets2, "man.tgx", 155);
        saver.Tick(Start.AddSeconds(5));
        writes.Should().HaveCount(1);

        saver.Tick(Start.AddSeconds(10));

        writes.Should().HaveCount(2);
        AirTankMemory.FromJson(writes[1]).Learned(TruckGame.Ets2, "man.tgx").Should().Be(155);
    }

    [Fact]
    public void SaveSoon_Change_WritesWithinTheInterval()
    {
        var (memory, saver, writes, _) = Create();
        memory.Set(TruckGame.Ats, "peterbilt.579", 123.28);
        saver.Tick(Start);
        memory.Forget();

        saver.SaveSoon(Start.AddSeconds(1));

        writes.Should().HaveCount(2);
        AirTankMemory.FromJson(writes[1]).Entries().Should().BeEmpty();
    }

    [Fact]
    public void Flush_Change_WritesOnTheCallersThread()
    {
        var memory = new AirTankMemory();
        var writes = new List<string>();
        var saver = new AirTankSaver(memory, writes.Add, _ => { }, TimeSpan.FromSeconds(10), _ => { });
        memory.Set(TruckGame.Ets2, "man.tgx", 166.8);

        saver.Tick(Start); // the background never runs here
        saver.Flush();

        writes.Should().ContainSingle();
    }

    [Fact]
    public void Write_Failure_IsLoggedOnceAndTriedAgain()
    {
        var memory = new AirTankMemory();
        var fail = true;
        var writes = new List<string>();
        var log = new List<string>();
        var saver = new AirTankSaver(
            memory,
            json =>
            {
                if (fail)
                {
                    throw new IOException("disk full");
                }

                writes.Add(json);
            },
            run => run(),
            TimeSpan.FromSeconds(10),
            log.Add);
        memory.Set(TruckGame.Ets2, "man.tgx", 166.8);

        saver.Tick(Start);
        saver.Tick(Start.AddSeconds(10));
        fail = false;
        saver.Tick(Start.AddSeconds(20));

        log.Should().ContainSingle().Which.Should().Contain("disk full");
        writes.Should().ContainSingle();
    }

    [Fact]
    public void SaveSoon_AfterAFailedWrite_WaitsForTheInterval()
    {
        var memory = new AirTankMemory();
        var attempts = 0;
        var saver = new AirTankSaver(
            memory,
            _ =>
            {
                attempts++;
                throw new IOException("locked");
            },
            run => run(),
            TimeSpan.FromSeconds(10),
            _ => { });
        memory.Set(TruckGame.Ets2, "man.tgx", 166.8);

        for (var update = 0; update < 60; update++)
        {
            saver.SaveSoon(Start.AddMilliseconds(update * 16));
        }

        attempts.Should().Be(1);
        saver.SaveSoon(Start.AddSeconds(10));
        attempts.Should().Be(2);
    }

    [Fact]
    public void LoadAndWriteFile_RoundTripThroughTheFile()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ddtruck-air-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(folder, "sub", AirTankSaver.FileName);
        try
        {
            var memory = new AirTankMemory();
            memory.Set(TruckGame.Ets2, "man.tgx_euro6", 166.79);
            AirTankSaver.WriteFile(path, memory.Snapshot().Json);
            memory.Set(TruckGame.Ats, "peterbilt.579", 123.28);
            AirTankSaver.WriteFile(path, memory.Snapshot().Json);

            var read = AirTankSaver.Load(path, _ => { });

            read.Entries().Should().Equal(memory.Entries());
            File.Exists(path + ".tmp").Should().BeFalse();
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void WriteFile_FileInUse_ThrowsAndKeepsTheOldOne()
    {
        var folder = Directory.CreateTempSubdirectory("ddtruck-air-").FullName;
        var path = Path.Combine(folder, AirTankSaver.FileName);
        try
        {
            AirTankSaver.WriteFile(path, "old");
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var write = () => AirTankSaver.WriteFile(path, "new");
                write.Should().Throw<IOException>();
                File.ReadAllText(path).Should().Be("old");
            }

            AirTankSaver.WriteFile(path, "new");

            File.ReadAllBytes(path).Should().Equal("new"u8.ToArray(), "it has no byte order mark");
            Directory.GetFiles(folder).Should().ContainSingle();
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Replace_NewFileGone_KeepsTheOldOne()
    {
        // A virus scanner can take the new file away between writing it and putting it in place.
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "old");

            var replace = () => WholeFile.Replace(path + ".tmp", path, null);

            replace.Should().Throw<IOException>();
            File.ReadAllText(path).Should().Be("old");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_MissingFile_IsEmpty()
    {
        var log = new List<string>();

        var memory = AirTankSaver.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json"), log.Add);

        memory.Entries().Should().BeEmpty();
        log.Should().BeEmpty();
    }

    [Fact]
    public void Load_DamagedFile_IsEmptyAndLogged()
    {
        var path = Path.Combine(Path.GetTempPath(), "ddtruck-air-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{ \"ets2\": ");
        var log = new List<string>();
        try
        {
            var memory = AirTankSaver.Load(path, log.Add);

            memory.Entries().Should().BeEmpty();
            log.Should().ContainSingle().Which.Should().Contain("starting empty");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static (AirTankMemory Memory, AirTankSaver Saver, List<string> Writes, List<string> Log) Create()
    {
        var memory = new AirTankMemory();
        var writes = new List<string>();
        var log = new List<string>();
        var saver = new AirTankSaver(memory, writes.Add, run => run(), TimeSpan.FromSeconds(10), log.Add);
        return (memory, saver, writes, log);
    }
}
