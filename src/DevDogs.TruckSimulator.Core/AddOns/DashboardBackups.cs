using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DevDogs.TruckSimulator.Core.AddOns;

/// <summary>
/// One old copy of a dashboard: the zip an update (or SimHub's own import) kept of the dashboard it replaced.
/// </summary>
/// <param name="Path">The zip.</param>
/// <param name="Time">When it was made, from its name (local time).</param>
/// <param name="Size">Its size, in bytes.</param>
public sealed record DashboardBackup(
    string Path,
    DateTime Time,
    long Size);

/// <summary>
/// What deleting old copies did.
/// </summary>
/// <param name="Deleted">How many are gone.</param>
/// <param name="Kept">How many could not be deleted.</param>
/// <param name="Error">Why the first of those could not be, or <see langword="null"/>.</param>
public sealed record DashboardBackupsDeleted(
    int Deleted,
    int Kept,
    string? Error);

/// <summary>
/// The old copies of a dashboard in SimHub's <c>DashTemplates</c> folder (docs/adr/ADR-0013, old copies): each update
/// keeps the dashboard it replaces as <c>&lt;Name&gt;_&lt;yyyyMMdd&gt;_&lt;HHmmss&gt;.zip</c>, with <c>_&lt;n&gt;</c> added when
/// that name is taken, the name SimHub gives its own backups too. Only files named exactly so are taken: never another
/// dashboard's zip, a look-alike name or a folder.
/// </summary>
public static class DashboardBackups
{
    /// <summary>
    /// Finds a dashboard's old copies.
    /// </summary>
    /// <param name="templates">SimHub's <c>DashTemplates</c> folder.</param>
    /// <param name="product">The dashboard.</param>
    /// <returns>The copies, newest first; none when the folder cannot be read.</returns>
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
                found.Add((new DashboardBackup(file.FullName, time, file.Length), n));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }

        return found.OrderByDescending(entry => entry.Backup.Time).ThenByDescending(entry => entry.N).Select(entry => entry.Backup).ToList();
    }

    /// <summary>
    /// Describes old copies in a few words, for the page: <c>None</c>, <c>1 zip, 659 KB</c>, <c>7 zips, 4.6 MB</c>.
    /// </summary>
    /// <param name="backups">The copies.</param>
    /// <returns>The line.</returns>
    public static string Summary(IReadOnlyCollection<DashboardBackup> backups)
    {
        if (backups.Count == 0)
        {
            return "None";
        }

        var zips = backups.Count == 1 ? "1 zip" : $"{backups.Count} zips";
        return zips + ", " + Size(backups.Sum(backup => backup.Size));
    }

    /// <summary>
    /// Deletes old copies, one by one; a copy that cannot be deleted is kept and the others still go.
    /// </summary>
    /// <param name="backups">The copies.</param>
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
