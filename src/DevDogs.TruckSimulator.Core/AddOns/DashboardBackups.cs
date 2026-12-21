using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.Updates;

namespace DevDogs.TruckSimulator.Core.AddOns;

/// <summary>
/// One backup of a dashboard: the zip an update, a restore or SimHub's own import kept of the dashboard it replaced.
/// </summary>
/// <param name="Path">The zip.</param>
/// <param name="Time">When it was made, from its name (local time).</param>
/// <param name="Size">Its size, in bytes.</param>
/// <param name="Version">The <c>DashboardVersion</c> in the zip's own metadata; <see langword="null"/> when it has none or cannot be read.</param>
public sealed record DashboardBackup(
    string Path,
    DateTime Time,
    long Size,
    SemanticVersion? Version);

/// <summary>
/// What deleting backups did.
/// </summary>
/// <param name="Deleted">How many are gone.</param>
/// <param name="Kept">How many could not be deleted.</param>
/// <param name="Error">Why the first of those could not be, or <see langword="null"/>.</param>
public sealed record DashboardBackupsDeleted(
    int Deleted,
    int Kept,
    string? Error);

/// <summary>
/// The backups of a dashboard in SimHub's <c>DashTemplates</c> folder (docs/adr/ADR-0013, backups): each update and
/// restore keeps the dashboard it replaces as <c>&lt;Name&gt;_&lt;yyyyMMdd&gt;_&lt;HHmmss&gt;.zip</c>, with <c>_&lt;n&gt;</c> added when
/// that name is taken, the name SimHub gives its own backups too. Only files named exactly so are taken: never another
/// dashboard's zip, a look-alike name or a folder.
/// </summary>
public static class DashboardBackups
{
    /// <summary>The largest metadata file read for a backup's version, in bytes.</summary>
    private const long MaxMetadataSize = 1024 * 1024;

    /// <summary>
    /// Finds a dashboard's backups, with the version each holds.
    /// </summary>
    /// <param name="templates">SimHub's <c>DashTemplates</c> folder.</param>
    /// <param name="product">The dashboard.</param>
    /// <returns>The backups, newest first; none when the folder cannot be read.</returns>
    public static IReadOnlyList<DashboardBackup> Find(
        string templates,
        DashboardProduct product)
    {
        var name = new Regex(
            "^" + Regex.Escape(product.Name) + @"_(?<stamp>\d{8}_\d{6})(?:_(?<n>\d{1,4}))?\.zip$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var found = new List<(DashboardBackup Backup, int N)>();
        try
        {
            if (!Directory.Exists(templates))
            {
                return [];
            }

            // every file, not a search pattern: the name's case may differ, and a pattern's case rule depends on the system
            foreach (var file in new DirectoryInfo(templates).EnumerateFiles())
            {
                var match = name.Match(file.Name);
                if (!match.Success
                    || !DateTime.TryParseExact(match.Groups["stamp"].Value, "yyyyMMdd_HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                {
                    continue;
                }

                var n = match.Groups["n"].Success ? int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture) : 1;
                found.Add((new DashboardBackup(file.FullName, time, file.Length, ReadVersion(file.FullName, product)), n));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }

        return found.OrderByDescending(entry => entry.Backup.Time).ThenByDescending(entry => entry.N).Select(entry => entry.Backup).ToList();
    }

    /// <summary>
    /// Describes backups in a few words, for the page: <c>None</c>, <c>1 backup, 660 KB</c>, <c>8 backups, 5.2 MB</c>.
    /// </summary>
    /// <param name="backups">The backups.</param>
    /// <returns>The line.</returns>
    public static string Summary(IReadOnlyCollection<DashboardBackup> backups)
    {
        if (backups.Count == 0)
        {
            return "None";
        }

        var count = backups.Count == 1 ? "1 backup" : $"{backups.Count} backups";
        return count + ", " + Size(backups.Sum(backup => backup.Size));
    }

    /// <summary>
    /// Formats when a backup was made, the same in every language: <c>21 Dec 2026 15:51</c>.
    /// </summary>
    /// <param name="time">The time.</param>
    /// <returns>The text.</returns>
    public static string When(DateTime time) => time.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Deletes backups, one by one; a backup that cannot be deleted is kept and the others still go.
    /// </summary>
    /// <param name="backups">The backups.</param>
    /// <param name="delete">Deletes one file (the plugin moves it to the Recycle Bin).</param>
    /// <returns>What was done.</returns>
    public static DashboardBackupsDeleted Delete(
        IEnumerable<DashboardBackup> backups,
        Action<string> delete)
    {
        var deleted = 0;
        var kept = 0;
        string? error = null;
        foreach (var backup in backups)
        {
            try
            {
                delete(backup.Path);
                deleted++;
            }
            catch (FileNotFoundException)
            {
                deleted++; // gone already
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or System.Security.SecurityException)
            {
                kept++;
                error ??= System.IO.Path.GetFileName(backup.Path) + ": " + ex.Message;
            }
        }

        return new DashboardBackupsDeleted(deleted, kept, error);
    }

    /// <summary>
    /// Reads the version in a backup's own metadata; <see langword="null"/> when there is none or it cannot be read.
    /// </summary>
    private static SemanticVersion? ReadVersion(string zip, DashboardProduct product)
    {
        try
        {
            // ZipArchive over a stream, as the rest of the plugin (ZipFile is another assembly on .NET Framework); the stream
            // has its own using: a damaged zip throws in ZipArchive's constructor, and the file must not stay open
            using var stream = File.OpenRead(zip);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            var entry = archive.Entries.FirstOrDefault(e => string.Equals(e.FullName, product.MetadataName, StringComparison.OrdinalIgnoreCase));
            if (entry is null || entry.Length > MaxMetadataSize)
            {
                return null;
            }

            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            return DashboardInstall.ReadVersion(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Formats a size as Windows Explorer does, in binary units: <c>659 KB</c>, <c>4.6 MB</c>.
    /// </summary>
    /// <param name="bytes">The size, in bytes.</param>
    /// <returns>The text.</returns>
    public static string Size(long bytes) => bytes switch
    {
        < 1024 * 1024 => ((long)Math.Ceiling(bytes / 1024.0)).ToString(CultureInfo.InvariantCulture) + " KB",
        < 1024L * 1024 * 1024 => (bytes / (1024.0 * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
        _ => (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " GB",
    };
}
