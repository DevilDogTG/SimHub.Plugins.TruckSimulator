using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Finds where drives started and ended (docs/adr/ADR-0019), and remembers it as long as the data file stays the same. A drive
/// without a jump is read at its two ends only; one with a jump (a teleport, a ferry, a save loaded) is read as a whole, for the
/// longest of its parts without one that a simulator can drive. Safe to use from any thread; it reads the disk, so not from the page's.
/// </summary>
public sealed class DriveTrips
{
    /// <summary>The shortest trip worth simulating, in metres.</summary>
    public const double ShortestMetres = 1000;

    /// <summary>The nearest an end may be to its start, in metres: a round trip has no way to find between the two.</summary>
    public const double NearestMetres = 200;

    private readonly object _gate = new();
    private readonly Dictionary<string, (long Length, DateTime Written, DriveTripResult Result)> _known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Finds a drive's trip.
    /// </summary>
    /// <param name="drive">The drive.</param>
    /// <returns>The trip, or why there is none.</returns>
    public DriveTripResult Find(DriveEntry drive)
    {
        if (!drive.Info.Complete)
        {
            return None("It is not finished yet.");
        }

        if (drive.Info.DistanceKm * 1000 < ShortestMetres)
        {
            return None("Too short to simulate: less than 1 km was driven.");
        }

        try
        {
            var file = new FileInfo(DriveFolders.DataPath(drive.InfoPath));
            if (!file.Exists)
            {
                return None("Its data file is missing.");
            }

            lock (_gate)
            {
                if (_known.TryGetValue(file.FullName, out var known) && known.Length == file.Length && known.Written == file.LastWriteTimeUtc)
                {
                    return known.Result;
                }
            }

            var result = Read(file.FullName, drive.Info);
            lock (_gate)
            {
                _known[file.FullName] = (file.Length, file.LastWriteTimeUtc, result);
            }

            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return None("Its data file cannot be read: " + ex.Message);
        }
    }

    private static DriveTripResult None(string problem) => new(null, problem);

    private static DriveTripResult Read(
        string dataPath,
        DriveDetails info)
    {
        using var data = new FileStream(dataPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var parts = new Parts(info.Jumps);
        var jumps = info.Jumps.Count > 0;
        if (!(jumps ? ReadAll(data, parts) : ReadEnds(data, parts)))
        {
            return None("Its data file is damaged.");
        }

        var trips = jumps ? parts.All : parts.Whole(info.DistanceKm * 1000);
        if (trips.Count == 0)
        {
            return None("It has no positions.");
        }

        var trip = trips
            .Where(part => part.Metres >= ShortestMetres && Apart(part) >= NearestMetres)
            .OrderByDescending(part => part.Metres)
            .FirstOrDefault();
        if (trip is not null)
        {
            return new DriveTripResult(trip, null);
        }

        if (trips.All(part => part.Metres < ShortestMetres))
        {
            return None("Too short to simulate: no part of it is 1 km long without a jump (a teleport, a ferry or a loaded save).");
        }

        return trips.Count == 1
            ? None("It ended where it started, so there is no way to find between the two.")
            : None("Between its jumps (a teleport, a ferry or a loaded save), each part is under 1 km long or ended where it started.");
    }

    // How far the end is from the start, in metres.
    private static double Apart(DriveTrip trip)
    {
        var (east, south) = (trip.EndX - trip.StartX, trip.EndY - trip.StartY);
        return Math.Sqrt((east * east) + (south * south));
    }

    private static bool ReadAll(
        FileStream data,
        Parts parts)
    {
        while (data.Position < data.Length)
        {
            if (DriveBlocks.Read(data) is not { } block)
            {
                return false;
            }

            parts.Add(block);
        }

        return true;
    }

    // The first blocks up to one with a position, and the last ones back to one.
    private static bool ReadEnds(
        FileStream data,
        Parts parts)
    {
        while (!parts.Started && data.Position < data.Length)
        {
            if (DriveBlocks.Read(data) is not { } block)
            {
                return false;
            }

            parts.AddEnd(block);
        }

        var later = new List<long>();
        while (data.Position < data.Length)
        {
            later.Add(data.Position);
            if (!DriveBlocks.Skip(data))
            {
                return false;
            }
        }

        foreach (var start in Enumerable.Reverse(later))
        {
            data.Position = start;
            if (DriveBlocks.Read(data) is not { } block)
            {
                return false;
            }

            if (parts.AddEnd(block))
            {
                break;
            }
        }

        return true;
    }

    /// <summary>
    /// The parts of a drive between its jumps.
    /// </summary>
    /// <param name="jumps">
    /// When the truck jumped, as the recorder noted it. It knew the game's pauses and clock, so the rows are not judged again: a gap
    /// in them can also be rows the disk was too slow for.
    /// </param>
    private sealed class Parts(IReadOnlyList<double> jumps)
    {
        // The recorder also notes a save loaded on the same spot, which leaves the way in one piece. Its other jumps are longer.
        private const double SameSpotMetres = 25;

        // Rows and jumps are written to the millisecond.
        private const double HalfMillisecond = 0.0005;

        private readonly DriveNumbers _numbers = new(
            DriveColumns.Time,
            DriveColumns.SpeedKmh,
            DriveColumns.X,
            DriveColumns.Y,
            DriveColumns.Z,
            DriveColumns.TruckHeading);

        private readonly List<DriveTrip> _done = [];
        private DriveTrip? _part;
        private double _height;
        private int _passed; // how many of the jumps the rows are past

        /// <summary>Gets a value indicating whether a row with a position was read.</summary>
        public bool Started => _part is not null;

        /// <summary>Gets the parts in the order they were driven; none without a position, one when nothing splits the drive.</summary>
        public IReadOnlyList<DriveTrip> All => _part is null ? [] : _done.Count == 0 ? [_part with { IsPart = false }] : [.. _done, _part];

        /// <summary>
        /// The whole drive as one part, from the blocks at its ends.
        /// </summary>
        /// <param name="metres">How far was driven.</param>
        /// <returns>The trip; none without a position.</returns>
        public IReadOnlyList<DriveTrip> Whole(double metres) => _part is null ? [] : [_part with { Metres = metres, IsPart = false }];

        /// <summary>
        /// Adds a block's rows, each block after the one before it.
        /// </summary>
        /// <param name="block">The block's data.</param>
        public void Add(byte[] block)
        {
            foreach (var row in Placed(block))
            {
                var moved = _part is { } part ? Distance(row[2] - part.EndX, row[3] - part.EndY, row[4] - _height) : 0;
                if (PassesJump(row[0]) && moved > SameSpotMetres)
                {
                    _done.Add(_part!); // not null: the truck moved
                    _part = null;
                    moved = 0;
                }

                MoveTo(row, (_part?.Metres ?? 0) + moved);
            }
        }

        /// <summary>
        /// Adds a block's rows for the start and the end only, wherever in the drive the block is.
        /// </summary>
        /// <param name="block">The block's data.</param>
        /// <returns>Whether one of its rows has a position.</returns>
        public bool AddEnd(byte[] block)
        {
            var any = false;
            foreach (var row in Placed(block))
            {
                any = true;
                MoveTo(row, 0);
            }

            return any;
        }

        private static double Distance(
            double east,
            double south,
            double up) => Math.Sqrt((east * east) + (south * south) + (up * up));

        // Whether there is a jump at this row, or at one without a position since the last call.
        private bool PassesJump(double time)
        {
            var before = _passed;
            while (_passed < jumps.Count && jumps[_passed] <= time + HalfMillisecond)
            {
                _passed++;
            }

            return _passed > before;
        }

        // The rows that say where the truck is; all zeros is SimHub not knowing it yet.
        private IEnumerable<double[]> Placed(byte[] block) => _numbers.Rows(block).Where(row =>
            !row.Any(double.IsNaN) && (row[2] != 0 || row[3] != 0 || row[4] != 0));

        private void MoveTo(
            double[] row,
            double metres)
        {
            _part = (_part ?? new DriveTrip(row[2], row[3], row[5], row[2], row[3], 0, IsPart: true)) with { EndX = row[2], EndY = row[3], Metres = metres };
            _height = row[4];
        }
    }
}
