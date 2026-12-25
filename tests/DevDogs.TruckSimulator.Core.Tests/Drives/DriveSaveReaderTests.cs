using DevDogs.TruckSimulator.Core.Drives;
using DevDogs.TruckSimulator.Core.Tests.Jobs;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public sealed class DriveSaveReaderTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _profile = Directory.CreateTempSubdirectory("ddtruck-profile-").FullName;
    private readonly List<string> _log = [];
    private readonly DriveSaveReader _reader;

    public DriveSaveReaderTests() => _reader = new DriveSaveReader(_log.Add);

    public void Dispose() => Directory.Delete(_profile, recursive: true);

    [Fact]
    public void Read_SeveralSaves_TakesTheNewest()
    {
        Save("autosave", Noon, "old");
        Save("autosave_drive_1", Noon.AddMinutes(5), "new");
        Save("1", Noon.AddMinutes(-5), "older");

        var saved = _reader.Read(_profile, atOnce: true)!;

        saved.Slot.Should().Be("autosave_drive_1");
        saved.WrittenAt.Should().Be(Noon.AddMinutes(5));
        saved.Truck.Parts.Engine.Should().EndWith("/new.sii");
    }

    [Fact]
    public void Read_NewSaveWhileDriving_IsFoundWithinFiveCalls()
    {
        Save("autosave", Noon, "old");
        _reader.Read(_profile, atOnce: true);

        Save("autosave_drive", Noon.AddMinutes(5), "new");
        var engines = Enumerable.Range(0, 5).Select(_ => _reader.Read(_profile, atOnce: false)!.Truck.Parts.Engine).ToList();

        engines[0].Should().EndWith("/old.sii");
        engines[^1].Should().EndWith("/new.sii");
    }

    [Fact]
    public void Read_SaveCaughtHalfWritten_IsReadWhenItIsWhole()
    {
        var whole = MadeUpSave.WithTruck(engine: "new");
        Save("autosave", Noon, "old");
        var path = Write("autosave_drive", Noon.AddMinutes(5), whole[..(whole.Length / 2)]);

        _reader.Read(_profile, atOnce: true).Should().BeNull("the newest save has another truck perhaps, and the old one says nothing of now");
        File.WriteAllBytes(path, whole);

        _reader.Read(_profile, atOnce: true)!.Truck.Parts.Engine.Should().EndWith("/new.sii");
        _log.Should().BeEmpty();
    }

    [Fact]
    public void Read_SaveTheGameHasOpenForItself_IsReadLater()
    {
        var path = Save("autosave", Noon, "new");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Enumerable.Range(0, 10).Select(_ => _reader.Read(_profile, atOnce: true)).Should().OnlyContain(saved => saved == null);
        }

        _reader.Read(_profile, atOnce: true).Should().NotBeNull();
    }

    [Fact]
    public void Read_WhileTheGameWritesTheSave_IsNotInItsWay()
    {
        Save("autosave", Noon, "new");
        _reader.Read(_profile, atOnce: true);

        // Nothing is kept open: the game can replace and delete its saves.
        File.Move(Path.Combine(_profile, "save", "autosave", "game.sii"), Path.Combine(_profile, "moved"));
        Directory.Delete(Path.Combine(_profile, "save"), recursive: true);

        _reader.Read(_profile, atOnce: true).Should().BeNull();
    }

    [Fact]
    public void Read_SaveWrittenAgainWhileItIsRead_DoesNotGetTheOldTime()
    {
        var path = Save("autosave", Noon, "old");
        var isWrittenAgain = false;
        var reader = new DriveSaveReader(_log.Add, file =>
        {
            if (!isWrittenAgain)
            {
                isWrittenAgain = true;
                Save("autosave", Noon.AddMinutes(5), "new");
            }

            return File.ReadAllBytes(file);
        });

        reader.Read(_profile, atOnce: true).Should().BeNull();

        var saved = reader.Read(_profile, atOnce: true)!;
        (saved.WrittenAt, saved.Truck.Parts.Engine!.EndsWith("/new.sii")).Should().Be((Noon.AddMinutes(5), true)); // a save with a truck
        File.Exists(path).Should().BeTrue();
    }

    [Fact]
    public void Read_DamagedSave_IsTriedThreeTimesAndLoggedOnce()
    {
        Write("autosave", Noon, "ScsC and then nothing that decrypts, longer than the header of a save has to be, by far"u8.ToArray());

        Enumerable.Range(0, 10).Select(_ => _reader.Read(_profile, atOnce: true)).Should().OnlyContain(saved => saved == null);

        _log.Should().ContainSingle().Which.Should().Contain("save autosave").And.NotContain(_profile);
    }

    [Fact]
    public void Read_NoProfileOrNoSaves_IsNull()
    {
        _reader.Read(null, atOnce: true).Should().BeNull();
        _reader.Read(_profile, atOnce: true).Should().BeNull();
        _reader.Read(Path.Combine(_profile, "missing"), atOnce: true).Should().BeNull();
    }

    [Fact]
    public void Read_AnotherProfile_DoesNotGetTheFirstOnesTruck()
    {
        Save("autosave", Noon, "new");
        _reader.Read(_profile, atOnce: true).Should().NotBeNull();

        _reader.Read(Directory.CreateDirectory(Path.Combine(_profile, "other")).FullName, atOnce: false).Should().BeNull();
    }

    [Fact]
    public void Setup_ProfileWithASave_HasItsTruck()
    {
        Save("autosave", Noon, "new");

        new DriveSetupReader().Read(null, _profile, logToo: true).SavedTruck!.Truck.Model.Should().Be("example.longhaul"); // a save with a truck
    }

    private string Save(
        string slot,
        DateTime written,
        string engine) => Write(slot, written, MadeUpSave.WithTruck(engine: engine));

    private string Write(
        string slot,
        DateTime written,
        byte[] save)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_profile, "save", slot)).FullName, "game.sii");
        File.WriteAllBytes(path, save);
        File.SetLastWriteTimeUtc(path, written);
        return path;
    }
}
