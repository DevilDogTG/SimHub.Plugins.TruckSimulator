using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Closes a drive that SimHub, Windows or the disk cut off (docs/adr/ADR-0018): the data file ends after its last whole
/// block, and the information file says what is really in it.
/// </summary>
public static class DriveRepair
{
    /// <summary>
    /// Closes a drive from what is in its data file.
    /// </summary>
    /// <param name="infoPath">The information file, of this format.</param>
    /// <param name="reason">Why the drive ended, one of <see cref="DriveEnds"/>.</param>
    /// <returns>The information written, or <see langword="null"/> when the file is not one of this format.</returns>
    /// <exception cref="IOException">A file cannot be opened or written; a drive still being recorded is such a one.</exception>
    public static DriveDetails? Close(
        string infoPath,
        string reason)
    {
        if (DriveInfoFile.Read(infoPath) is not { } info)
        {
            return null;
        }

        var rows = new RowReader();
        long length = 0;
        var dataPath = DriveFolders.DataPath(infoPath);
        if (File.Exists(dataPath))
        {
            // Nobody else may have it open: the recorder keeps the file of a drive it is recording.
            using var data = new FileStream(dataPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            while (DriveBlocks.Read(data) is { } block)
            {
                rows.Add(block);
                length = data.Position;
            }

            if (length < data.Length && (length > 0 || StartsWithBlock(data)))
            {
                data.SetLength(length);
            }
        }

        info.Rows = rows.Count;
        info.DrivingSeconds = Math.Round(rows.Stats.DrivingSeconds, 1);
        info.DistanceKm = Math.Round(rows.Stats.Metres / 1000, 3);
        info.TopSpeedKmh = Math.Round(rows.Stats.TopSpeedKmh, 1);
        info.Jumps = info.Jumps.Concat(rows.Jumps).Where(time => time <= rows.LastTime).Distinct().OrderBy(time => time).ToList();
        info.EndedAt = info.StartedAt?.AddSeconds(rows.LastTime);
        info.SizeBytes = length;
        info.EndReason = reason;
        info.Complete = true;
        DriveInfoFile.Write(infoPath, info);
        return info;
    }

    private static bool StartsWithBlock(FileStream data)
    {
        var header = new byte[DriveBlocks.HeaderLength];
        data.Position = 0;
        return data.Read(header, 0, header.Length) == header.Length && DriveBlocks.IsHeader(header);
    }

    /// <summary>
    /// Counts the rows and adds up what the information file says of them.
    /// </summary>
    private sealed class RowReader
    {
        private int[]? _columns; // time, speed, x, y, z: their places in the file's own first line

        /// <summary>Gets the length, distance and top speed.</summary>
        public DriveStats Stats { get; } = new();

        /// <summary>Gets the jumps found.</summary>
        public List<double> Jumps { get; } = [];

        /// <summary>Gets the number of rows.</summary>
        public long Count { get; private set; }

        /// <summary>Gets the last row's time.</summary>
        public double LastTime { get; private set; }

        /// <summary>
        /// Adds a block's rows; a block always ends with a whole line.
        /// </summary>
        /// <param name="block">The block's data.</param>
        public void Add(byte[] block)
        {
            using var reader = new StreamReader(new MemoryStream(block), Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                if (_columns is null)
                {
                    var names = line.Split(',');
                    _columns = new[] { DriveColumns.Time, DriveColumns.SpeedKmh, DriveColumns.X, DriveColumns.Y, DriveColumns.Z }
                        .Select(column => Array.IndexOf(names, column.Name))
                        .ToArray();
                    continue;
                }

                var cells = Cells(line);
                var time = Number(cells, _columns[0]);
                if (double.IsNaN(time))
                {
                    continue;
                }

                var jumped = Stats.Add(
                    time,
                    Number(cells, _columns[1]),
                    Number(cells, _columns[2]),
                    Number(cells, _columns[3]),
                    Number(cells, _columns[4]),
                    afterPause: Count > 0 && time - LastTime > DriveStats.LongestStep);
                if (jumped)
                {
                    Jumps.Add(time);
                }

                Count++;
                LastTime = time;
            }
        }

        private static double Number(
            List<string> cells,
            int column) =>
            column >= 0
            && column < cells.Count
            && double.TryParse(cells[column], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                ? value
                : double.NaN;

        private static List<string> Cells(string line)
        {
            var cells = new List<string>();
            var start = 0;
            var quoted = false;
            for (var i = 0; i < line.Length; i++)
            {
                if (line[i] == '"')
                {
                    quoted = !quoted;
                }
                else if (line[i] == ',' && !quoted)
                {
                    cells.Add(line.Substring(start, i - start));
                    start = i + 1;
                }
            }

            cells.Add(line.Substring(start));
            return cells;
        }
    }
}
