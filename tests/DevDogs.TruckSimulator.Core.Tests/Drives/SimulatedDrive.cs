using System.Globalization;
using System.IO.Compression;
using System.Text;
using DevDogs.TruckSimulator.Core.Drives;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

/// <summary>
/// A made-up truck driving north at a steady speed, that gives a session the rows SimHub would. Folder and files go when
/// it is disposed.
/// </summary>
internal sealed class SimulatedDrive : IDisposable
{
    public const double Step = 1.0 / DriveRecorder.RowsPerSecond;

    public static readonly DateTime Start = new(2026, 12, 24, 18, 30, 0, DateTimeKind.Utc);

    public static readonly DriveTruck Longhaul = new()
    {
        Id = "vehicle.example.longhaul",
        Brand = "Example",
        Name = "Longhaul",
        WheelCount = 6,
        WheelRadius = [0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f],
        WheelPowered = [false, false, true, true, false, false],
        WheelSteerable = [true, true, false, false, false, false],
        WheelLiftable = [false, false, false, false, true, true],
        ForwardRatios = [11.32f, 1f],
        ReverseRatios = [-10.4f],
        DifferentialRatio = 2.59f,
        RetarderSteps = 5,
        RpmMax = 2300,
    };

    public static readonly DriveTrailer Box = new(1, "trailer.example.box", "Example", "curtainside", "single", 6);

    public static readonly DriveProfile Profile1 = new("Test Driver", ProfileStorage.SteamCloud, null);

    public SimulatedDrive(Func<DriveOptions, DriveOptions>? change = null)
    {
        Root = Path.Combine(Path.GetTempPath(), "ddtruck-drives-" + Guid.NewGuid().ToString("N"));
        var options = new DriveOptions
        {
            PluginVersion = "9.9.9-test",
            Root = () => Root,
            Setup = (_, _, _) => Setup,
            GameRuns = _ => GameRuns,
            Now = () => Start.AddSeconds(Clock - 1000 + ClockSetBy),
            Log = Log.Add,
        };
        Session = new DriveSession(change?.Invoke(options) ?? options);
    }

    public string Root { get; }

    public DriveSession Session { get; }

    public List<string> Log { get; } = [];

    public bool GameRuns { get; set; } = true;

    public double Clock { get; set; } = 1000;

    public double LastContact { get; set; } = 1000;

    /// <summary>How far somebody has set the PC's clock forward, or back when negative; the rows' clock does not change.</summary>
    public double ClockSetBy { get; set; }

    public double SpeedKmh { get; set; } = 72;

    public double X { get; set; } = 500;

    public double Y { get; set; } = -2000;

    public double Heading { get; set; }

    public ulong GameTimestamp { get; set; } = 5_000_000;

    public TruckGame Game { get; set; } = TruckGame.Ets2;

    public DriveProfile? Profile { get; set; } = Profile1;

    public DriveTruck Truck { get; set; } = Longhaul;

    public IReadOnlyList<DriveTrailer> Trailers { get; set; } = [];

    public DriveCargo? Cargo { get; set; }

    public DriveWear? Wear { get; set; }

    public IReadOnlyList<string>? Substances { get; set; }

    /// <summary>What the game runs with now.</summary>
    public DriveSetup Setup { get; set; } = new(
        "1.62.4.2",
        [new DriveInfoMod { File = "example_mod", Name = "Example mod", Version = "1.2" }],
        new Dictionary<string, string?> { ["g_abs"] = "1", ["g_brake_intensity"] = "1.00" });

    /// <summary>Set on the next row only, as the recorder does.</summary>
    public bool AfterPause { get; set; }

    /// <summary>Set on the next row only, as the recorder does.</summary>
    public bool StartsNewDrive { get; set; }

    public static DriveRow Fill(DriveRow row)
    {
        row.Set(DriveColumns.Game, "ETS2");
        row.Set(DriveColumns.TruckId, Longhaul.Id);
        row.Set(DriveColumns.Gear, "12");
        row.Set(DriveColumns.Rpm, 1234.56);
        row.Set(DriveColumns.MotorBrake, false);
        row.Set(DriveColumns.CruiseOn, true);
        row.SetWheels(DriveColumns.TruckSuspension, [0.01f, -0.02f, 0f, 0f, 0f, 0f, 9f], 6);
        row.SetWheels(DriveColumns.TruckOnGround, [true, true, true, true, false, false], 6);
        return row;
    }

    /// <summary>Drives for a time, a row every 1/20 s.</summary>
    public SimulatedDrive Drive(double seconds)
    {
        for (var i = 0; i < Math.Round(seconds / Step); i++)
        {
            Session.Add(NextRow());
            LastContact = Clock;
            Session.Tick(Clock, LastContact);
        }

        return this;
    }

    /// <summary>The game is paused: SimHub still has contact, but there are no rows.</summary>
    public SimulatedDrive Pause(double seconds)
    {
        Wait(seconds, contact: true);
        return this;
    }

    /// <summary>SimHub reports no running game: a loading screen, or the game is gone.</summary>
    public SimulatedDrive Silence(double seconds)
    {
        Wait(seconds, contact: false);
        return this;
    }

    public DriveRow NextRow()
    {
        Clock += Step;
        GameTimestamp += 50_000;
        Y -= SpeedKmh / 3.6 * Step;
        var row = Fill(new DriveRow
        {
            Clock = Clock,
            Utc = Start.AddSeconds(Clock - 1000 + ClockSetBy),
            Game = Game,
            Profile = Profile,
            Truck = Truck,
            Trailers = Trailers,
            Cargo = Cargo,
            Wear = Wear,
            Substances = Substances,
            GameTimestamp = GameTimestamp,
            AfterPause = AfterPause,
            StartsNewDrive = StartsNewDrive,
        });
        row.Set(DriveColumns.SpeedKmh, SpeedKmh);
        row.Set(DriveColumns.X, X);
        row.Set(DriveColumns.Y, Y);
        row.Set(DriveColumns.Z, 40);
        row.Set(DriveColumns.TruckHeading, Heading);
        (AfterPause, StartsNewDrive) = (false, false);
        return row;
    }

    /// <summary>The player sets an option in the game.</summary>
    public void SetOption(
        string name,
        string? value) => Setup = Setup with { Options = new Dictionary<string, string?>(Setup.Options.ToDictionary(o => o.Key, o => o.Value)) { [name] = value } };

    /// <summary>The truck in a save written this long after <see cref="Start"/>.</summary>
    public static DriveSavedTruck SavedTruck(
        double time,
        string model = "example.longhaul",
        string plate = "AB 123 CD|exampleland",
        string engine = "example_500")
    {
        var folder = $"/def/vehicle/truck/{model}/";
        return new DriveSavedTruck(
            "autosave_drive",
            Start.AddSeconds(time),
            new SaveTruck(
                model,
                plate,
                12345,
                new SaveTruckParts(
                    folder + "chassis/4x2.sii",
                    folder + "cabin/high.sii",
                    folder + "engine/" + engine + ".sii",
                    folder + "transmission/example_12.sii",
                    [new SaveTyre("/def/vehicle/f_tire/example.sii", 0), new SaveTyre("/def/vehicle/r_tire/example.sii", 0)])));
    }

    /// <summary>The game writes a save now.</summary>
    public void Save(
        string engine = "example_500",
        string plate = "AB 123 CD|exampleland",
        string model = "example.longhaul") => Setup = Setup with { SavedTruck = SavedTruck(Clock - 1000 + ClockSetBy, model, plate, engine) };

    /// <summary>The information files written, by name.</summary>
    public string[] InfoFiles() => Directory.Exists(Root)
        ? Directory.GetFiles(Root, "*.json", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal).ToArray()
        : [];

    public DriveDetails[] Infos() => InfoFiles().Select(path => DriveInfoFile.Read(path)!).ToArray(); // every file here is one of ours

    public string[] Lines(string infoPath) => LinesOf(DriveFolders.DataPath(infoPath));

    public static string[] LinesOf(string dataPath)
    {
        using var file = new FileStream(dataPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>One column of a data file, without its name.</summary>
    public static string[] Column(
        string[] lines,
        DriveColumn column) => lines.Skip(1).Select(line => line.Split(',')[column.Index]).ToArray();

    public static double[] Numbers(
        string[] lines,
        DriveColumn column) => Column(lines, column).Select(cell => double.Parse(cell, CultureInfo.InvariantCulture)).ToArray();

    public void Dispose()
    {
        Session.End(DriveEnds.SimHubClosed, Clock);
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }

    private void Wait(
        double seconds,
        bool contact)
    {
        for (var i = 0; i < Math.Round(seconds * 2); i++)
        {
            Clock += 0.5;
            LastContact = contact ? Clock : LastContact;
            Session.Tick(Clock, LastContact);
        }

        AfterPause = true;
    }
}
