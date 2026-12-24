using DevDogs.TruckSimulator.Core.Drives;
using Newtonsoft.Json.Linq;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

public sealed class DriveInfoFileTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "ddtruck-info-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void Write_Details_UsesTheFormatsNamesAndUtcTimes()
    {
        DriveInfoFile.Write(_path, Details());

        var json = File.ReadAllText(_path);
        JObject.Parse(json).Properties().Select(property => property.Name).Should().Contain(
        [
            "format", "version", "pluginVersion", "game", "gameVersion", "profile", "startedAt", "endedAt", "endReason", "complete",
            "rows", "drivingSeconds", "distanceKm", "topSpeedKmh", "truck", "trailers", "cargo", "mods", "gameOptions", "jumps",
            "note", "locked", "sizeBytes",
        ]);
        json.Should().Contain("\"startedAt\": \"2026-12-24T18:30:00Z\"").And.Contain("\"endedAt\": null").And.Contain("\"mods\": null");
    }

    [Fact]
    public void SetNoteAndLock_FileOfANewerVersion_KeepsWhatItDoesNotKnow()
    {
        DriveInfoFile.Write(_path, Details());
        File.WriteAllText(_path, File.ReadAllText(_path).Replace("\"version\": 1,", "\"version\": 2,\n  \"later\": { \"at\": \"2026-12-24T18:30:00.1234567+07:00\" },"));

        DriveInfoFile.SetNote(_path, "  ทดสอบ \"springs\"  ").Should().BeTrue();
        DriveInfoFile.SetLocked(_path, true).Should().BeTrue();

        File.ReadAllText(_path).Should().Contain("2026-12-24T18:30:00.1234567+07:00").And.Contain("\"startedAt\": \"2026-12-24T18:30:00Z\"");
        var details = DriveInfoFile.Read(_path)!; // just written
        details.Note.Should().Be("ทดสอบ \"springs\"");
        details.Locked.Should().BeTrue();
    }

    [Fact]
    public void SetNote_Empty_TakesItAway()
    {
        DriveInfoFile.Write(_path, Details());
        DriveInfoFile.SetNote(_path, "something");

        DriveInfoFile.SetNote(_path, " ");

        DriveInfoFile.Read(_path)!.Note.Should().BeNull(); // just written
    }

    [Fact]
    public void Write_NoteSetWhileRecording_IsNotUndone()
    {
        var details = Details();
        DriveInfoFile.Write(_path, details);
        DriveInfoFile.SetNote(_path, "rough road");
        DriveInfoFile.SetLocked(_path, true);

        details.Rows = 5000;
        DriveInfoFile.Write(_path, details);

        var read = DriveInfoFile.Read(_path)!; // just written
        read.Rows.Should().Be(5000);
        read.Note.Should().Be("rough road");
        read.Locked.Should().BeTrue();
    }

    [Fact]
    public void SetNote_NotADrive_ChangesNothing()
    {
        File.WriteAllText(_path, "{ \"note\": \"mine\" }");

        DriveInfoFile.SetNote(_path, "ours").Should().BeFalse();

        File.ReadAllText(_path).Should().Be("{ \"note\": \"mine\" }");
    }

    private static DriveDetails Details() => new()
    {
        Format = DriveDetails.FormatName,
        Version = DriveDetails.CurrentVersion,
        Game = "ETS2",
        StartedAt = SimulatedDrive.Start,
    };
}
