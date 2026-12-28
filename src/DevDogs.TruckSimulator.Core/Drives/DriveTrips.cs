using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Finds where drives started and ended (docs/adr/ADR-0019), and remembers it as long as the data file stays the same. A drive
/// without a jump is read at its two ends only; one with a jump (a teleport, a ferry, a save loaded) is read as a whole, for its
/// longest part without one. Safe to use from any thread; it reads the disk, so not from the page's.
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
        var parts = new Parts();
        var jumps = info.Jumps.Count > 0;
        if (!(jumps ? ReadAll(data, parts) : ReadEnds(data, parts)))
        {
            return None("Its data file is damaged.");
        }

        var trip = jumps ? parts.Longest : parts.Whole(info.DistanceKm * 1000);
        if (trip is null)
        {
            return None("It has no positions.");
        }

        if (trip.Metres < ShortestMetres)
        {
            return None("Too short to simulate: no part of it is 1 km long without a jump (a teleport, a ferry or a loaded save).");
        }

        var (east, south) = (trip.EndX - trip.StartX, trip.EndY - trip.StartY);
        return Math.Sqrt((east * east) + (south * south)) < NearestMetres
            ? None("It ended where it started, so there is no way to find between the two.")
            : new DriveTripResult(trip, null);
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
    private sealed class Parts
    {
        private readonly DriveNumbers _numbers = new(
            DriveColumns.Time,
            DriveColumns.SpeedKmh,
            DriveColumns.X,
            DriveColumns.Y,
            DriveColumns.Z,
            DriveColumns.TruckHeading);

        private readonly DriveStats _stats = new();
        private DriveTrip? _longest;
        private DriveTrip? _part;
        private double _before; // the metres driven before this part
        private double _time;

        /// <summary>Gets a value indicating whether a row with a position was read.</summary>
        public bool Started => _part is not null;

        /// <summary>Gets the longest part, or <see langword="null"/> without a position.</summary>
        public DriveTrip? Longest => _longest is { } longest && longest.Metres >= _part!.Metres ? longest : _part; // not null: a part before it is there

        /// <summary>
        /// The whole drive as one part, from the blocks at its ends.
        /// </summary>
        /// <param name="metres">How far was driven.</param>
        /// <returns>The trip, or <see langword="null"/> without a position.</returns>
        public DriveTrip? Whole(double metres) => _part is null ? null : _part with { Metres = metres, IsPart = false };

        /// <summary>
        /// Adds a block's rows, each block after the one before it.
        /// </summary>
        /// <param name="block">The block's data.</param>
        public void Add(byte[] block)
        {
            foreach (var row in Placed(block))
            {
                var jumped = _stats.Add(row[0], row[1], row[2], row[3], row[4], afterPause: Started && row[0] - _time > DriveStats.LongestStep);
                _time = row[0];
                if (jumped)
                {
                    _longest = Longest;
                    _before = _stats.Metres;
                    _part = null;
                }

                MoveTo(row, _stats.Metres - _before);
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

        // The rows that say where the truck is; all zeros is SimHub not knowing it yet.
        private IEnumerable<double[]> Placed(byte[] block) => _numbers.Rows(block).Where(row =>
            !row.Any(double.IsNaN) && (row[2] != 0 || row[3] != 0 || row[4] != 0));

        private void MoveTo(
            double[] row,
            double metres) =>
            _part = (_part ?? new DriveTrip(row[2], row[3], row[5], row[2], row[3], 0, IsPart: true)) with { EndX = row[2], EndY = row[3], Metres = metres };
    }
}
