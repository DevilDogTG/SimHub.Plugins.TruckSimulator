using System.Text;
using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.Core.Tests.Drives;

/// <summary>
/// Plays made up at random, in which the engine of every row is known: what a drive says of its parts must hold. The player
/// changes between two engines, loads older saves, takes quick jobs, presses the button and sets the PC's clock.
/// </summary>
public class DriveRandomPlayTests
{
    private const int Plays = 6;

    [Theory]
    [InlineData(1, true, true)]
    [InlineData(2, true, false)]
    [InlineData(3, false, true)]
    [InlineData(4, false, false)]
    public void Parts_WhateverThePlayerDoes_HoldWhereTheySayTheyDo(
        int part,
        bool hasPlates,
        bool hasLoads)
    {
        var sure = 0;
        for (var seed = part * 1_000_000; seed < (part * 1_000_000) + Plays; seed++)
        {
            using var drive = new SimulatedDrive(options => options with { BlockSeconds = 3600, InfoSeconds = 3600 }); // the disk is slow
            var play = new Play(drive, new Random(seed), hasPlates, hasLoads);
            play.Run();
            foreach (var path in drive.InfoFiles())
            {
                var details = DriveInfoFile.Read(path)!; // every file here is one of ours
                var why = $"seed {seed}, the drive of {details.StartedAt:HH:mm:ss}, plays{play.Story}";
                var rows = play.RowsOf(drive.Lines(path));
                rows.Should().HaveCount((int)details.Rows, why);
                var truck = details.Truck!; // a drive always has its truck
                Holds(truck.Parts, rows, why);
                Holds(truck.PartsAtEnd, rows, why);
                if (truck.Parts?.Certainty == DriveInfoParts.Sure)
                {
                    sure++;
                    rows.FindIndex(row => !IsIn(truck.Parts.Proven, row.Time)).Should().Be(-1, why);
                }

                if (truck.PartsAtEnd?.Certainty == DriveInfoParts.Sure)
                {
                    IsIn(truck.PartsAtEnd.Proven, rows[^1].Time).Should().BeTrue(why);
                }
            }
        }

        sure.Should().BePositive("a test in which nothing is sure proves nothing");
    }

    private static void Holds(
        DriveInfoParts? parts,
        IReadOnlyList<(double Time, string Engine)> rows,
        string why)
    {
        if (parts is not null)
        {
            // Every save here has an engine.
            rows.Where(row => IsIn(parts.Proven, row.Time) && !parts.Engine!.EndsWith("/" + row.Engine + ".sii"))
                .Select(row => $"{row.Time} s: {row.Engine}, not {parts.Engine}")
                .FirstOrDefault().Should().BeNull(why);
        }
    }

    private static bool IsIn(
        List<double[]> proven,
        double time) => proven.Exists(range => time >= range[0] - 0.001 && time <= range[1] + 0.001);

    private sealed class Play(
        SimulatedDrive drive,
        Random random,
        bool hasPlates,
        bool hasLoads)
    {
        private const string Own = "AB 123 CD";
        private const string Company = "XY 999";

        private readonly Dictionary<double, string> _engines = [];
        private readonly List<(string Engine, int Gear)> _saves = [];
        private readonly StringBuilder _story = new();
        private (string Engine, int Gear) _own = ("first", 12);
        private int _sinceSave;

        public string Story => _story.ToString();

        public void Run()
        {
            if (random.Next(2) == 0)
            {
                Save(_own.Engine, Own);
                drive.Clock += 30;
            }

            for (var i = random.Next(4, 12); i > 0; i--)
            {
                Drive(random.Next(20, 400), Own);
                drive.Pause(random.Next(5, 30));
                Something();
                if (random.Next(5) == 0)
                {
                    _story.Append(" button");
                    drive.StartsNewDrive = true;
                }
            }

            Drive(random.Next(20, 400), Own);
            drive.GameRuns = false;
            if (random.Next(3) > 0)
            {
                drive.Clock += 1;
                Save(_own.Engine, Own);
            }

            drive.Silence(10);
        }

        // The times as a reader of the file sees them, and the engine by the place on the road: that comes only once.
        public List<(double Time, string Engine)> RowsOf(string[] lines) =>
            SimulatedDrive.Numbers(lines, DriveColumns.Time)
                .Zip(SimulatedDrive.Numbers(lines, DriveColumns.Y), (time, y) => (time, _engines[Math.Round(y)]))
                .ToList();

        private void Something()
        {
            switch (random.Next(7))
            {
                case 0:
                case 1:
                case 2:
                    _own = (random.Next(2) == 0 ? "first" : "second", random.Next(4) == 0 ? _own.Gear + 1 : _own.Gear);
                    _story.Append($" workshop:{_own.Engine}/{_own.Gear}");
                    break;
                case 3 when hasLoads && _saves.Count > 0:
                    _own = _saves[random.Next(_saves.Count)];
                    _story.Append($" load:{_own.Engine}/{_own.Gear}");
                    drive.GameTimestamp = (ulong)random.Next(1000, 9_000_000);
                    _sinceSave = 0;
                    break;
                case 4:
                    Save(_own.Engine, Own);
                    drive.Pause(10);
                    _story.Append(" quick job");
                    Drive(random.Next(20, 400), Company);
                    drive.Pause(10);
                    break;
                case 5:
                    drive.ClockSetBy += random.Next(-900, 900);
                    _story.Append($" clock:{drive.ClockSetBy}");
                    drive.Pause(10);
                    break;
                default:
                    Save(_own.Engine, Own);
                    drive.Pause(3);
                    break;
            }
        }

        private void Drive(
            int seconds,
            string plate)
        {
            var (engine, gear) = plate == Own ? _own : ("company", 12);
            var truck = SimulatedDrive.Longhaul with { LicensePlate = hasPlates ? plate : "", ForwardRatios = [gear, 1f] };
            var halfFilled = random.Next(5) == 0 ? 1 : 0;
            _story.Append($" {seconds}s:{engine}{(halfFilled > 0 ? "(half filled)" : "")}");
            for (var i = 0; i < seconds; i++)
            {
                drive.Truck = i < halfFilled ? new DriveTruck { Id = truck.Id } : truck;
                drive.Clock += 1 - SimulatedDrive.Step;
                drive.GameTimestamp += 950_000;
                var row = drive.NextRow();
                _engines.Add(Math.Round(drive.Y), engine);
                drive.Session.Add(row);
                drive.LastContact = drive.Clock;
                drive.Session.Tick(drive.Clock, drive.Clock);
                if (++_sinceSave >= 300)
                {
                    Save(engine, plate);
                }
            }
        }

        private void Save(
            string engine,
            string plate)
        {
            drive.Clock += 0.01;
            drive.Save(engine, plate);
            _sinceSave = 0;
            _story.Append(" save");
            if (plate == Own)
            {
                _saves.Add(_own);
            }
        }
    }
}
