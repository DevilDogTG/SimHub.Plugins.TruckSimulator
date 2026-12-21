using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.Updates;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DevDogs.TruckSimulator.Core.AddOns;

/// <summary>
/// A SimHub dashboard of the DevDogs.TruckSimulator family that this plugin installs and keeps up to date
/// (docs/adr/ADR-0013).
/// </summary>
/// <param name="PackageId">Its package id in the packages repo, for example <c>truckerinformation</c>.</param>
/// <param name="Name">Its folder in SimHub's <c>DashTemplates</c>, and the name of its <c>.djson</c>.</param>
public sealed record DashboardProduct(
    string PackageId,
    string Name)
{
    /// <summary>Gets the Trucker Information dashboard.</summary>
    public static DashboardProduct TruckerInformation { get; } = new("truckerinformation", "Trucker Information");

    /// <summary>Gets the dashboard file's name.</summary>
    public string DjsonName => Name + ".djson";

    /// <summary>Gets the name of the file that holds the dashboard's version (<c>DashboardVersion</c>).</summary>
    public string MetadataName => Name + ".djson.metadata";
}

/// <summary>
/// Whether a dashboard is in SimHub's <c>DashTemplates</c> folder.
/// </summary>
public enum DashboardPresenceKind
{
    /// <summary>Not installed.</summary>
    Missing,

    /// <summary>Installed: its folder is there.</summary>
    Installed,

    /// <summary>Its folder links to another folder (a developer's copy): never written to from here.</summary>
    Linked,
}

/// <summary>
/// A dashboard's presence and installed version.
/// </summary>
/// <param name="Kind">Whether it is there.</param>
/// <param name="Version">Its <c>DashboardVersion</c>, or <see langword="null"/> when missing or unreadable.</param>
public sealed record DashboardPresence(
    DashboardPresenceKind Kind,
    SemanticVersion? Version)
{
    /// <summary>Gets the presence of a dashboard that is not installed.</summary>
    public static DashboardPresence Missing { get; } = new(DashboardPresenceKind.Missing, null);
}

/// <summary>
/// What an install did besides putting the dashboard in place.
/// </summary>
/// <param name="Backup">The zip that holds the replaced dashboard, or <see langword="null"/> on a first install.</param>
/// <param name="FontsAdded">The fonts copied to SimHub's <c>DashFonts</c>; SimHub loads them after a restart.</param>
/// <param name="FontsError">Why some fonts could not be copied, or <see langword="null"/>.</param>
public sealed record DashboardInstallResult(
    string? Backup,
    IReadOnlyList<string> FontsAdded,
    string? FontsError);

/// <summary>
/// Installing and updating a dashboard in SimHub's <c>DashTemplates</c> folder from its <c>.simhubdash</c> package
/// (docs/adr/ADR-0013).
/// </summary>
public static class DashboardInstall
{
    /// <summary>SimHub's dashboards folder, in its install folder.</summary>
    public const string TemplatesFolderName = "DashTemplates";

    /// <summary>SimHub's folder of dashboard fonts, in its install folder; it loads them when it starts.</summary>
    public const string FontsFolderName = "DashFonts";

    /// <summary>The folder in a dashboard that carries its fonts.</summary>
    public const string FontsSubfolder = "_SHFonts";

    /// <summary>The largest file taken from a package, in bytes.</summary>
    private const long MaxFileSize = 40 * 1024 * 1024;

    /// <summary>The most bytes taken from a package in all.</summary>
    private const long MaxTotalSize = 100 * 1024 * 1024;

    /// <summary>The most files taken from a package.</summary>
    private const int MaxFiles = 2000;

    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars().Concat([':', '\\', '/']).Distinct().ToArray();

    /// <summary>
    /// Whether a dashboard is installed, and its version.
    /// </summary>
    /// <param name="templates">SimHub's <c>DashTemplates</c> folder.</param>
    /// <param name="product">The dashboard.</param>
    /// <returns>The presence.</returns>
    public static DashboardPresence Presence(string templates, DashboardProduct product)
    {
        var folder = Path.Combine(templates, product.Name);
        if (!Directory.Exists(folder))
        {
            return DashboardPresence.Missing;
        }

        SemanticVersion? version = null;
        try
        {
            var metadata = Path.Combine(folder, product.MetadataName);
            if (File.Exists(metadata))
            {
                version = ReadVersion(File.ReadAllText(metadata));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // being written (SimHub's editor saving it): the version is unknown for now
        }

        return new DashboardPresence(IsLink(folder) ? DashboardPresenceKind.Linked : DashboardPresenceKind.Installed, version);
    }

    /// <summary>
    /// Reads <c>DashboardVersion</c> from a dashboard's <c>.djson.metadata</c>.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <returns>The version, or <see langword="null"/> when the file has none that is X.Y.Z.</returns>
    public static SemanticVersion? ReadVersion(string json)
    {
        try
        {
            var token = JObject.Parse(json.TrimStart('﻿'))["DashboardVersion"];
            var text = token?.Type == JTokenType.String ? (string?)token : null;
            return SemanticVersion.TryParse(text, out var version) ? version : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads a dashboard package: every entry inside the dashboard's own folder (<c>&lt;Name&gt;/</c>), with a plain
    /// relative path, at most once; the <c>.djson</c> and <c>.djson.metadata</c> present; the metadata's
    /// <c>DashboardVersion</c> the version the channel gave.
    /// </summary>
    /// <param name="zip">The package's bytes.</param>
    /// <param name="product">The dashboard.</param>
    /// <param name="version">The version the channel gave.</param>
    /// <returns>The files, named by their path inside the dashboard's folder with <c>/</c> between folders.</returns>
    /// <exception cref="UpdateException">The package is damaged, holds anything else, or is another version.</exception>
    public static IReadOnlyList<PackageFile> Read(byte[] zip, DashboardProduct product, SemanticVersion version)
    {
        var files = ReadFiles(zip, product, product.Name + "/", "package");
        var metadata = files.FirstOrDefault(f => string.Equals(f.Name, product.MetadataName, StringComparison.OrdinalIgnoreCase))
            ?? throw new UpdateException($"the package has no {product.MetadataName}");
        var packaged = ReadVersion(Encoding.UTF8.GetString(metadata.Content))
            ?? throw new UpdateException("the package does not say which version it is");
        if (packaged.CompareTo(version) != 0)
        {
            throw new UpdateException($"the package is version {packaged}, the update channel says {version}");
        }

        return files;
    }

    /// <summary>
    /// Reads a backup of a dashboard (docs/adr/ADR-0013, backups): its files at the zip's root, as this plugin's and
    /// SimHub's own backups hold them, with the same checks as a package (plain paths, each once, size limits) and the
    /// <c>.djson</c> present. Its version is not checked: a backup may hold the player's own edits.
    /// </summary>
    /// <param name="zip">The backup's bytes.</param>
    /// <param name="product">The dashboard.</param>
    /// <returns>The files, for <see cref="Install"/>.</returns>
    /// <exception cref="UpdateException">The backup is damaged or holds no dashboard.</exception>
    public static IReadOnlyList<PackageFile> ReadBackup(byte[] zip, DashboardProduct product) =>
        ReadFiles(zip, product, "", "backup");

    /// <summary>
    /// Reads a zip's files under <paramref name="root"/>: plain relative paths, each once, within the size limits, the
    /// <c>.djson</c> present.
    /// </summary>
    private static IReadOnlyList<PackageFile> ReadFiles(byte[] zip, DashboardProduct product, string root, string what)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read);
            var files = new List<PackageFile>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in archive.Entries)
            {
                var path = entry.FullName.Replace('\\', '/');
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    throw new UpdateException($"the {what} holds {entry.FullName}, outside the {product.Name} folder");
                }

                var relative = path.Substring(root.Length);
                if (relative.Length == 0 || relative.EndsWith("/", StringComparison.Ordinal))
                {
                    continue; // a folder entry
                }

                if (!IsPlainPath(relative))
                {
                    throw new UpdateException($"the {what} holds {entry.FullName}, which is not a plain file name");
                }

                if (!names.Add(relative))
                {
                    throw new UpdateException($"the {what} holds {relative} twice");
                }

                if (files.Count == MaxFiles)
                {
                    throw new UpdateException($"the {what} holds more files than expected");
                }

                var content = ReadEntry(entry, relative, what);
                total += content.LongLength;
                if (total > MaxTotalSize)
                {
                    throw new UpdateException($"the {what} is larger than expected");
                }

                files.Add(new PackageFile(relative, content));
            }

            if (files.FirstOrDefault(f => string.Equals(f.Name, product.DjsonName, StringComparison.OrdinalIgnoreCase)) is null)
            {
                throw new UpdateException($"the {what} has no {product.DjsonName}");
            }

            return files;
        }
        catch (InvalidDataException ex)
        {
            throw new UpdateException($"the {what} is damaged", ex);
        }
    }

    /// <summary>
    /// Puts a dashboard into SimHub's <c>DashTemplates</c> folder, replacing the installed one. The files are written to
    /// <c>&lt;Name&gt;.&lt;stamp&gt;.update-new</c> first (SimHub does not list that folder); an installed dashboard is
    /// kept as <c>&lt;Name&gt;_&lt;yyyyMMdd_HHmmss&gt;.zip</c> (SimHub's own backup name), moved aside and the new folder
    /// moved in; any failure before that leaves the installed one as it was. Then each new file's write time is set, so
    /// SimHub reads the dashboard again, and fonts SimHub does not have yet are copied to <c>DashFonts</c>.
    /// </summary>
    /// <param name="templates">SimHub's <c>DashTemplates</c> folder.</param>
    /// <param name="fonts">SimHub's <c>DashFonts</c> folder.</param>
    /// <param name="product">The dashboard.</param>
    /// <param name="files">The files from <see cref="Read"/>.</param>
    /// <param name="now">The local time, for the backup's name.</param>
    /// <param name="stamp">Makes the temporary folder names unique.</param>
    /// <returns>What else the install did.</returns>
    /// <exception cref="UpdateException">The dashboard could not be put in place; the installed one is as it was, unless the message says otherwise.</exception>
    public static DashboardInstallResult Install(
        string templates,
        string fonts,
        DashboardProduct product,
        IReadOnlyList<PackageFile> files,
        DateTime now,
        long stamp)
    {
        if (!Directory.Exists(templates))
        {
            throw new UpdateException($"SimHub's dashboard folder {templates} was not found");
        }

        var target = Path.Combine(templates, product.Name);
        if (IsLink(target))
        {
            throw new UpdateException($"{target} links to another folder, so it is not changed from here");
        }

        RemoveLeftovers(templates, product);
        var tag = "." + stamp.ToString(CultureInfo.InvariantCulture);
        var staging = target + tag + ".update-new";
        var aside = target + tag + ".update-old";

        try
        {
            foreach (var file in files)
            {
                var path = Path.Combine(staging, file.Name.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, file.Content);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(staging);
            throw new UpdateException($"could not write to {templates} ({ex.Message})", ex);
        }

        string? backup = null;
        var replacing = Directory.Exists(target);
        if (replacing)
        {
            try
            {
                backup = Backup(templates, target, product, now);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TryDelete(staging);
                throw new UpdateException($"could not keep a copy of the installed dashboard ({ex.Message})", ex);
            }

            try
            {
                Directory.Move(target, aside);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // nothing replaced, so the copy is not needed
                TryDeleteFile(backup);
                TryDelete(staging);
                throw new UpdateException(
                    $"could not replace the installed dashboard ({ex.Message}); if Dash Studio has it open, close it and try again", ex);
            }
        }

        try
        {
            Directory.Move(staging, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            string? undo = null;
            if (replacing)
            {
                try
                {
                    Directory.Move(aside, target);
                }
                catch (Exception undoEx) when (undoEx is IOException or UnauthorizedAccessException)
                {
                    undo = undoEx.Message;
                }
            }

            TryDelete(staging);
            throw new UpdateException(
                undo is null
                    ? $"could not put the new dashboard in place ({ex.Message})"
                    : $"could not put the new dashboard in place ({ex.Message}), and could not put the installed one back: it is in {aside} ({undo})",
                ex);
        }

        if (replacing)
        {
            TryDelete(aside);
        }

        Touch(target);
        var (added, fontsError) = CopyFonts(fonts, files);
        return new DashboardInstallResult(backup, added, fontsError);
    }

    /// <summary>
    /// Deletes the folders an interrupted install left: <c>&lt;Name&gt;.&lt;stamp&gt;.update-new</c> and
    /// <c>.update-old</c>. A folder that cannot be deleted now stays for the next time.
    /// </summary>
    /// <param name="templates">SimHub's <c>DashTemplates</c> folder.</param>
    /// <param name="product">The dashboard.</param>
    /// <returns>How many folders were deleted.</returns>
    public static int RemoveLeftovers(string templates, DashboardProduct product)
    {
        if (!Directory.Exists(templates))
        {
            return 0;
        }

        var pattern = new Regex("^" + Regex.Escape(product.Name) + @"\.\d+\.update-(new|old)$", RegexOptions.CultureInvariant);
        var removed = 0;
        foreach (var path in Directory.EnumerateDirectories(templates, product.Name + ".*.update-*"))
        {
            if (pattern.IsMatch(Path.GetFileName(path)) && !IsLink(path) && TryDelete(path))
            {
                removed++;
            }
        }

        return removed;
    }

    /// <summary>Whether a folder is a link (a junction or a symbolic link) to another folder.</summary>
    private static bool IsLink(string folder)
    {
        try
        {
            return Directory.Exists(folder) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Whether a relative path is plain: folder and file names only, nothing that climbs or names a drive.</summary>
    private static bool IsPlainPath(string relative) =>
        relative.Split('/').All(part =>
            part.Length > 0
            && part != "."
            && part != ".."
            && part.IndexOfAny(InvalidNameChars) < 0
            && !part.EndsWith(".", StringComparison.Ordinal)
            && !part.EndsWith(" ", StringComparison.Ordinal));

    /// <summary>Reads one entry, refusing one larger than <see cref="MaxFileSize"/> whatever its header says.</summary>
    private static byte[] ReadEntry(ZipArchiveEntry entry, string name, string what)
    {
        if (entry.Length > MaxFileSize)
        {
            throw new UpdateException($"{name} in the {what} is larger than expected");
        }

        using var stream = entry.Open();
        using var content = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (content.Length + read > MaxFileSize)
            {
                throw new UpdateException($"{name} in the {what} is larger than expected");
            }

            content.Write(buffer, 0, read);
        }

        return content.ToArray();
    }

    /// <summary>Zips the installed dashboard next to it, its files at the zip's root as SimHub's own backups are.</summary>
    private static string Backup(string templates, string folder, DashboardProduct product, DateTime now)
    {
        var name = product.Name + "_" + now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(templates, name + ".zip");
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(templates, name + "_" + i.ToString(CultureInfo.InvariantCulture) + ".zip");
        }

        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
            var root = folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                var entry = archive.CreateEntry(file.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/'), CompressionLevel.Optimal);
                using var source = File.OpenRead(file);
                using var target = entry.Open();
                source.CopyTo(target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteFile(path);
            throw;
        }

        return path;
    }

    /// <summary>
    /// Sets the write time of every file in the folder: a folder moved into place raises no file event, so SimHub would
    /// keep showing the dashboard it had read (seen in SimHub 9.13.11).
    /// </summary>
    private static void Touch(string folder)
    {
        var time = DateTime.UtcNow;
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.SetLastWriteTimeUtc(file, time);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // SimHub reads it when it next starts
            }
        }
    }

    /// <summary>Copies the dashboard's fonts that SimHub does not have yet into <c>DashFonts</c>; never replaces one.</summary>
    private static (IReadOnlyList<string> Added, string? Error) CopyFonts(string fonts, IReadOnlyList<PackageFile> files)
    {
        var added = new List<string>();
        var problems = new List<string>();
        foreach (var file in files)
        {
            var parts = file.Name.Split('/');
            var extension = Path.GetExtension(file.Name);
            if (parts.Length != 2
                || !string.Equals(parts[0], FontsSubfolder, StringComparison.OrdinalIgnoreCase)
                || !(string.Equals(extension, ".ttf", StringComparison.OrdinalIgnoreCase) || string.Equals(extension, ".otf", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var path = Path.Combine(fonts, parts[1]);
            try
            {
                if (File.Exists(path))
                {
                    continue;
                }

                Directory.CreateDirectory(fonts);
                File.WriteAllBytes(path + ".update-new", file.Content);
                File.Move(path + ".update-new", path);
                added.Add(parts[1]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TryDeleteFile(path + ".update-new");
                problems.Add($"{parts[1]}: {ex.Message}");
            }
        }

        return (added, problems.Count == 0 ? null : string.Join("; ", problems));
    }

    private static bool TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // left behind; harmless
        }
    }
}
