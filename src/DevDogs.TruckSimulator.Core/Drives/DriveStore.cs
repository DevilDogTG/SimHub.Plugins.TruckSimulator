using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// A drive in the history's folder.
/// </summary>
/// <param name="InfoPath">Its information file.</param>
/// <param name="Info">What the file says.</param>
/// <param name="SizeBytes">The size of both its files, and of a damaged copy kept beside them.</param>
public sealed record DriveEntry(
    string InfoPath,
    DriveDetails Info,
    long SizeBytes)
{
    /// <summary>Gets the profile's name, or <see langword="null"/> when it was not known.</summary>
    public string? Profile => Info.Profile?.Name;

    /// <summary>Gets the game's truck id.</summary>
    public string TruckId => Info.Truck?.Id ?? "";
}

/// <summary>
/// What deleting drives did.
/// </summary>
/// <param name="Deleted">The drives now in the Recycle Bin.</param>
/// <param name="Bytes">Their size.</param>
/// <param name="Kept">The drives left alone, each with the reason.</param>
public sealed record DriveDeletion(
    IReadOnlyList<string> Deleted,
    long Bytes,
    IReadOnlyList<(string InfoPath, string Reason)> Kept);

/// <summary>
/// The drives in the history's folder (docs/adr/ADR-0018): lists them, closes the ones a crash cut off, and deletes the ones
/// the player picks. The folder is the player's own choice and can hold anything, so a file is only ever touched when its
/// place, its name and what is in it are a drive's. Safe to use from any thread; everything here reads the disk, so not from
/// the page's.
/// </summary>
/// <param name="runningDrive">The information file of the drive being recorded, or <see langword="null"/>.</param>
/// <param name="recycle">Moves one file to the Recycle Bin; throws when it cannot.</param>
/// <param name="log">Receives a line for SimHub's log.</param>
public sealed class DriveStore(
    Func<string?> runningDrive,
    Action<string> recycle,
    Action<string> log)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, (DateTime Written, long InfoLength, long DataLength, DriveEntry Entry)> _known =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Lists the drives, newest first. A file that is not a drive's is not listed.
    /// </summary>
    /// <param name="root">The history's folder.</param>
    /// <returns>The drives; empty when there is no such folder.</returns>
    public IReadOnlyList<DriveEntry> List(string root)
    {
        lock (_gate)
        {
            var entries = new List<DriveEntry>();
            foreach (var infoPath in InfoFiles(root))
            {
                try
                {
                    if (Entry(infoPath) is { } entry)
                    {
                        entries.Add(entry);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Being replaced or deleted just now: the next listing shows what became of it.
                }
            }

            return entries.OrderByDescending(entry => entry.Info.StartedAt ?? DateTime.MinValue).ToList();
        }
    }

    /// <summary>
    /// Closes the drives a crash cut off, and gives a drive that lost its information file in it a new one.
    /// </summary>
    /// <param name="root">The history's folder.</param>
    /// <param name="startedBefore">Only drives started before this, UTC: a newer one may still be being recorded.</param>
    /// <returns>How many were closed.</returns>
    public int CloseUnfinished(
        string root,
        DateTime startedBefore)
    {
        var closed = 0;
        foreach (var infoPath in InfoFiles(root).Concat(LoneDataFiles(root)))
        {
            try
            {
                if (IsRunning(infoPath))
                {
                    continue;
                }

                var info = File.Exists(infoPath) ? DriveInfoFile.Read(infoPath) : null;
                if (info is { Complete: true } || (info is null ? DriveFolders.StartOf(infoPath) : info.StartedAt) >= startedBefore)
                {
                    continue;
                }

                if (info is not null && DriveRepair.Close(infoPath, DriveEnds.Interrupted) is { } repaired)
                {
                    closed++;
                    log($"drive history: closed a drive that was cut off, {repaired.Rows} rows: {infoPath}");
                }
                else if (info is null && DriveRepair.Rebuild(infoPath, DriveEnds.Interrupted) is { } rebuilt)
                {
                    closed++;
                    log($"drive history: the information file of a drive was damaged or missing and is made again from its {rebuilt.Rows} rows: {infoPath}");
                }
                else if (info is null)
                {
                    log($"drive history: damaged, or not a drive of this plugin; left as it is: {infoPath}");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log($"drive history: {infoPath} could not be closed: {ex.Message}");
            }
        }

        return closed;
    }

    /// <summary>
    /// Why a drive may not be deleted. Reads the files as they are now, not as they were listed.
    /// </summary>
    /// <param name="root">The history's folder.</param>
    /// <param name="infoPath">The drive's information file.</param>
    /// <returns>The reason, or <see langword="null"/> when it may be deleted.</returns>
    public string? WhyKept(
        string root,
        string infoPath)
    {
        if (!DriveFolders.IsInfoPath(root, infoPath))
        {
            return "not in the drive history's folder";
        }

        try
        {
            if (!File.Exists(infoPath))
            {
                return "not there any more";
            }

            var dataPath = DriveFolders.DataPath(infoPath);
            if (IsLink(infoPath) || IsLink(dataPath) || LinkedFolder(root, infoPath))
            {
                return "a link to another place";
            }

            if (DriveInfoFile.Read(infoPath) is not { } info)
            {
                return "not a drive of this plugin";
            }

            if (IsRunning(infoPath) || !info.Complete)
            {
                return "still being recorded";
            }

            if (info.Locked)
            {
                return "locked";
            }

            return IsDataFile(dataPath) ? null : "its data file is not one of this plugin";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Moves drives to the Recycle Bin, each only when nothing speaks against it at that moment. Folders stay.
    /// </summary>
    /// <param name="root">The history's folder.</param>
    /// <param name="infoPaths">The drives' information files.</param>
    /// <returns>What was deleted and what was not.</returns>
    public DriveDeletion Delete(
        string root,
        IEnumerable<string> infoPaths)
    {
        var deleted = new List<string>();
        var kept = new List<(string InfoPath, string Reason)>();
        long bytes = 0;
        foreach (var infoPath in infoPaths)
        {
            if (WhyKept(root, infoPath) is { } reason)
            {
                kept.Add((infoPath, reason));
                continue;
            }

            try
            {
                var dataPath = DriveFolders.DataPath(infoPath);
                var size = Length(infoPath) + DataLength(infoPath);

                // The information file last: without it the others would belong to nothing.
                foreach (var path in new[] { dataPath, dataPath + DriveFolders.DamagedExtension, infoPath + DriveFolders.DamagedExtension }.Where(File.Exists))
                {
                    recycle(path);
                }

                recycle(infoPath);
                deleted.Add(infoPath);
                bytes += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                kept.Add((infoPath, ex.Message));
            }
        }

        log($"drive history: {DriveText.Count(deleted.Count)} ({DriveText.Size(bytes)}) moved to the Recycle Bin, {kept.Count} kept"
            + string.Concat(kept.Select(drive => $"; {drive.InfoPath}: {drive.Reason}")));
        return new DriveDeletion(deleted, bytes, kept);
    }

    private static IEnumerable<string> InfoFiles(string root) =>
        TruckFolders(root)
            .SelectMany(folder => Files(folder, DriveFolders.InfoExtension))
            .Where(path => DriveFolders.IsInfoPath(root, path));

    // Where the information file of a data file without one belongs; also of a repaired data file not put in its place yet.
    private static IEnumerable<string> LoneDataFiles(string root) =>
        TruckFolders(root)
            .SelectMany(folder => Files(folder, DriveFolders.DataExtension)
                .Concat(Files(folder, DriveFolders.DataExtension + ".tmp").Select(path => path.Substring(0, path.Length - ".tmp".Length))))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(DriveFolders.InfoPath)
            .Where(path => DriveFolders.IsInfoPath(root, path) && !File.Exists(path));

    private static IEnumerable<string> TruckFolders(string root) =>
        string.IsNullOrWhiteSpace(root)
            ? []
            : new[] { "ETS2", "ATS" }.SelectMany(game => Folders(Path.Combine(root, game))).SelectMany(Folders);

    private static IEnumerable<string> Folders(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetDirectories(folder).Where(path => !IsLink(path)).ToList() : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static IEnumerable<string> Files(
        string folder,
        string extension)
    {
        try
        {
            return Directory.GetFiles(folder, "*" + extension).Where(path => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static long Length(string path) => new FileInfo(path) is { Exists: true } file ? file.Length : 0;

    private static long DataLength(string infoPath)
    {
        var dataPath = DriveFolders.DataPath(infoPath);
        return Length(dataPath) + Length(dataPath + DriveFolders.DamagedExtension);
    }

    private static bool IsLink(string path) =>
        (File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static bool LinkedFolder(
        string root,
        string infoPath)
    {
        // The three folders under the root; the root itself may be a link, that is the player's choice.
        var folder = Path.GetDirectoryName(Path.GetFullPath(infoPath));
        for (var level = 0; level < 3 && folder is not null; level++)
        {
            if (IsLink(folder))
            {
                return true;
            }

            folder = Path.GetDirectoryName(folder);
        }

        return false;
    }

    // Missing and empty are fine: a crash can leave that, and there is nothing in it to lose.
    private static bool IsDataFile(string dataPath)
    {
        if (Length(dataPath) == 0)
        {
            return true;
        }

        using var data = new FileStream(dataPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (DriveBlocks.Read(data) is not { } block)
        {
            return false;
        }

        var start = Encoding.UTF8.GetBytes(DriveColumns.Time.Name + "," + DriveColumns.Game.Name + ",");
        return block.Length >= start.Length && block.Take(start.Length).SequenceEqual(start);
    }

    private bool IsRunning(string infoPath) =>
        runningDrive() is { } running
        && string.Equals(Path.GetFullPath(running), Path.GetFullPath(infoPath), StringComparison.OrdinalIgnoreCase);

    private DriveEntry? Entry(string infoPath)
    {
        var file = new FileInfo(infoPath);
        var dataLength = DataLength(infoPath);
        if (_known.TryGetValue(infoPath, out var known)
            && known.Written == file.LastWriteTimeUtc
            && known.InfoLength == file.Length)
        {
            if (known.DataLength != dataLength)
            {
                known.Entry = known.Entry with { SizeBytes = file.Length + dataLength };
                known.DataLength = dataLength;
                _known[infoPath] = known;
            }

            return known.Entry;
        }

        var (written, length) = (file.LastWriteTimeUtc, file.Length);
        if (DriveInfoFile.Read(infoPath) is not { } info)
        {
            return null;
        }

        var entry = new DriveEntry(infoPath, info, length + dataLength);
        _known[infoPath] = (written, length, dataLength, entry);
        return entry;
    }
}
