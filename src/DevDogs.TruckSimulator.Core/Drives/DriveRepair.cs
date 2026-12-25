using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Closes a drive that SimHub, Windows or the disk cut off or damaged (docs/adr/ADR-0018): the data file keeps every whole
/// block and nothing else, and the information file says what is really in it.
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

        var dataPath = DriveFolders.DataPath(infoPath);
        TakeUp(dataPath);
        var (rows, length) = RepairData(dataPath);
        Finish(info, rows, length, reason);
        DriveInfoFile.Write(infoPath, info);
        return info;
    }

    /// <summary>
    /// Makes the information file of a drive that lost it, from what is in its data file. What the data file does not say, as
    /// the mods and the game options, is not known any more. An unreadable information file with something in it is kept beside
    /// the new one.
    /// </summary>
    /// <param name="infoPath">Where the information file belongs: missing there, or not one of this format.</param>
    /// <param name="reason">Why the drive ended, one of <see cref="DriveEnds"/>.</param>
    /// <returns>The information written, or <see langword="null"/> when there is no data file with rows of this format.</returns>
    /// <exception cref="IOException">A file cannot be opened or written; a drive still being recorded is such a one.</exception>
    public static DriveDetails? Rebuild(
        string infoPath,
        string reason)
    {
        var dataPath = DriveFolders.DataPath(infoPath);
        TakeUp(dataPath);
        if (!File.Exists(dataPath) || !HasRows(dataPath))
        {
            return null;
        }

        var (rows, length) = RepairData(dataPath);
        if (rows.Count == 0)
        {
            return null;
        }

        // A crash between the old file's end and the new one's start leaves the new one under its first name, and whole.
        var temp = infoPath + ".tmp";
        var info = (File.Exists(temp) ? DriveInfoFile.Read(temp) : null) ?? new DriveDetails
        {
            Format = DriveDetails.FormatName,
            Version = DriveDetails.CurrentVersion,
            Game = rows.Game,
            Profile = new DriveInfoProfile { Name = ProfileFolder(infoPath) },
            StartedAt = DriveFolders.StartOf(infoPath),
            Truck = new DriveInfoTruck { Id = rows.TruckId },
            Trailers = rows.Trailers,
            Cargo = rows.Cargo,
            GameOptions = new SortedDictionary<string, string?>(
                DriveSurroundings.OptionNames.ToDictionary(name => name, _ => (string?)null),
                StringComparer.Ordinal),
        };
        Finish(info, rows, length, info.Complete ? info.EndReason ?? reason : reason);

        var damaged = infoPath + DriveFolders.DamagedExtension;
        if (File.Exists(infoPath) && !File.Exists(damaged) && File.ReadAllBytes(infoPath).Any(value => value != 0))
        {
            File.Move(infoPath, damaged);
        }

        DriveInfoFile.Write(infoPath, info);
        return info;
    }

    private static void Finish(
        DriveDetails info,
        RowReader rows,
        long length,
        string reason)
    {
        info.Rows = rows.Count;
        info.DrivingSeconds = Math.Round(rows.Stats.DrivingSeconds, 1);
        info.DistanceKm = Math.Round(rows.Stats.Metres / 1000, 3);
        info.TopSpeedKmh = Math.Round(rows.Stats.TopSpeedKmh, 1);
        info.Jumps = info.Jumps.Concat(rows.Jumps).Where(time => time <= rows.LastTime).Distinct().OrderBy(time => time).ToList();
        info.EndedAt = info.StartedAt?.AddSeconds(rows.LastTime);
        info.SizeBytes = length;
        info.EndReason = reason;
        info.Complete = true;
        foreach (var parts in new[] { info.Truck?.Parts, info.Truck?.PartsAtEnd })
        {
            // The information is older than the last rows: they can be from after a workshop.
            if (parts is { Certainty: DriveInfoParts.Sure } && !parts.Proven.Exists(range => range[0] <= rows.LastTime && rows.LastTime <= range[1]))
            {
                parts.Certainty = DriveInfoParts.Likely;
            }
        }
    }

    // The name in the information file is lost; the folder has it with the characters a folder can have.
    private static string? ProfileFolder(string infoPath)
    {
        var folder = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(infoPath) ?? ""));
        return folder is null or "" or DriveFolders.UnknownProfile ? null : folder;
    }

    // A crash between the two renames of a repair leaves no data file, but the repaired one under its first name, and that was
    // written whole before; or, where that was lost too, the damaged one.
    private static void TakeUp(string dataPath)
    {
        if (!File.Exists(dataPath)
            && new[] { dataPath + ".tmp", dataPath + DriveFolders.DamagedExtension }
                .FirstOrDefault(path => File.Exists(path) && HasRows(path)) is { } left)
        {
            File.Move(left, dataPath);
        }
    }

    private static bool HasRows(string dataPath)
    {
        using var data = new FileStream(dataPath, FileMode.Open, FileAccess.Read, FileShare.None);
        return DriveBlocks.Find(data, 0) >= 0;
    }

    /// <summary>
    /// Takes what is damaged out of a data file, so every reader gets to its end, and reads the rows that are left.
    /// </summary>
    /// <param name="dataPath">The data file; may be missing.</param>
    /// <returns>The rows and the file's length now. A file that is not one of this format stays as it is.</returns>
    private static (RowReader Rows, long Length) RepairData(string dataPath)
    {
        var rows = new RowReader();
        if (!File.Exists(dataPath))
        {
            return (rows, 0);
        }

        var temp = dataPath + ".tmp";
        long length;

        // Nobody else may have it open: the recorder keeps the file of a drive it is recording.
        using (var data = new FileStream(dataPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var whole = WholeParts(data, rows);
            if (rows.IsForeign || (whole.Count == 0 && !StartsWithBlock(data)))
            {
                return (new RowReader(), data.Length);
            }

            if (whole.Count == 1 && whole[0].Start == 0)
            {
                // The usual crash: only the end is missing.
                if (whole[0].End < data.Length)
                {
                    data.SetLength(whole[0].End);
                    data.Flush(flushToDisk: true);
                }

                return (rows, data.Length);
            }

            length = Copy(data, whole, temp, rows.MissingHeader);
        }

        // Damaged in the middle: a new file of the whole parts. The damaged one is kept, the first time it happens: it has the most.
        var damaged = dataPath + DriveFolders.DamagedExtension;
        WholeFile.Replace(temp, dataPath, File.Exists(damaged) ? null : damaged);
        return (rows, length);
    }

    private static List<(long Start, long End)> WholeParts(
        FileStream data,
        RowReader rows)
    {
        var parts = new List<(long Start, long End)>();
        for (long start = 0; start >= 0;)
        {
            var end = start;
            data.Position = start;
            while (DriveBlocks.Read(data) is { } block)
            {
                rows.Add(block);
                end = data.Position;
            }

            if (end > start)
            {
                parts.Add((start, end));
            }

            start = end < data.Length ? DriveBlocks.Find(data, end + 1) : -1;
        }

        return parts;
    }

    private static long Copy(
        FileStream data,
        List<(long Start, long End)> parts,
        string path,
        string? missingHeader)
    {
        using var copy = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        if (missingHeader is not null)
        {
            var header = Encoding.UTF8.GetBytes(missingHeader + "\n");
            DriveBlocks.Write(copy, header, header.Length);
        }

        var bytes = new byte[81920];
        foreach (var (start, end) in parts)
        {
            data.Position = start;
            for (var left = end - start; left > 0;)
            {
                var read = data.Read(bytes, 0, (int)Math.Min(bytes.Length, left));
                if (read == 0)
                {
                    throw new EndOfStreamException(data.Name + " got shorter while it was read.");
                }

                copy.Write(bytes, 0, read);
                left -= read;
            }
        }

        copy.Flush(flushToDisk: true);
        return copy.Length;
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
        private static readonly DriveColumn[] Wanted =
        [
            DriveColumns.Time, DriveColumns.SpeedKmh, DriveColumns.X, DriveColumns.Y, DriveColumns.Z,
            DriveColumns.Game, DriveColumns.TruckId, DriveColumns.CargoKg, DriveColumns.Trailers[0].Id,
        ];

        private Dictionary<DriveColumn, int>? _places; // where the wanted ones are in the file's own first line

        /// <summary>Gets the length, distance and top speed.</summary>
        public DriveStats Stats { get; } = new();

        /// <summary>Gets the jumps found.</summary>
        public List<double> Jumps { get; } = [];

        /// <summary>Gets the number of rows.</summary>
        public long Count { get; private set; }

        /// <summary>Gets the last row's time.</summary>
        public double LastTime { get; private set; }

        /// <summary>Gets the first line when the block with it is lost, and the rows are of today's columns or the first ones of them.</summary>
        public string? MissingHeader { get; private set; }

        /// <summary>Gets a value indicating whether nobody can tell the columns: the names are lost, or it is another table.</summary>
        public bool IsForeign { get; private set; }

        /// <summary>Gets the game in the first row.</summary>
        public string? Game { get; private set; }

        /// <summary>Gets the truck in the first row.</summary>
        public string? TruckId { get; private set; }

        /// <summary>Gets the first trailer, each time another one is coupled.</summary>
        public List<DriveInfoTrailer> Trailers { get; } = [];

        /// <summary>Gets the cargo's mass, each time it changes.</summary>
        public List<DriveInfoCargo> Cargo { get; } = [];

        /// <summary>
        /// Adds a block's rows; a block always ends with a whole line.
        /// </summary>
        /// <param name="block">The block's data.</param>
        public void Add(byte[] block)
        {
            using var reader = new StreamReader(new MemoryStream(block), Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                var cells = Cells(line);
                if (_places is null)
                {
                    var named = cells[0] == DriveColumns.Time.Name;
                    MissingHeader = !named && cells.Count >= DriveColumns.FirstCount && cells.Count <= DriveColumns.All.Count
                        ? string.Join(",", DriveColumns.All.Take(cells.Count).Select(column => column.Name))
                        : null;
                    IsForeign = !named && MissingHeader is null;
                    _places = Wanted.ToDictionary(column => column, column => named ? cells.IndexOf(column.Name) : column.Index);
                    if (named)
                    {
                        continue;
                    }
                }

                var time = Number(cells, DriveColumns.Time);
                if (double.IsNaN(time))
                {
                    continue;
                }

                var jumped = Stats.Add(
                    time,
                    Number(cells, DriveColumns.SpeedKmh),
                    Number(cells, DriveColumns.X),
                    Number(cells, DriveColumns.Y),
                    Number(cells, DriveColumns.Z),
                    afterPause: Count > 0 && time - LastTime > DriveStats.LongestStep);
                if (jumped)
                {
                    Jumps.Add(time);
                }

                Note(cells, time);
                Count++;
                LastTime = time;
            }
        }

        private void Note(
            List<string> cells,
            double time)
        {
            if (Count == 0)
            {
                Game = Text(cells, DriveColumns.Game);
                TruckId = Text(cells, DriveColumns.TruckId);
            }

            var mass = Number(cells, DriveColumns.CargoKg);
            if (!double.IsNaN(mass) && mass != (Cargo.LastOrDefault()?.MassKg ?? 0) && Cargo.Count < DriveWriter.LongestList)
            {
                Cargo.Add(new DriveInfoCargo { Time = time, MassKg = mass });
            }

            if (Text(cells, DriveColumns.Trailers[0].Id) is { } trailer
                && trailer != Trailers.LastOrDefault()?.Id
                && Trailers.Count < DriveWriter.LongestList)
            {
                Trailers.Add(new DriveInfoTrailer { Time = time, Number = 1, Id = trailer });
            }
        }

        private string? Cell(
            List<string> cells,
            DriveColumn column) =>
            _places!.TryGetValue(column, out var place) && place >= 0 && place < cells.Count ? cells[place] : null; // set with the first line

        private string? Text(
            List<string> cells,
            DriveColumn column) => Cell(cells, column) is { Length: > 0 } text ? text.Trim('"') : null;

        private double Number(
            List<string> cells,
            DriveColumn column) =>
            double.TryParse(Cell(cells, column), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.NaN;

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
