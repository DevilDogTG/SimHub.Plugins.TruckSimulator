using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using DevDogs.TruckSimulator.Core.Updates;

namespace DevDogs.TruckSimulator.Core.AddOns;

/// <summary>
/// Whether Navigation Dash is on this PC, as this plugin's Settings tab sees it (docs/adr/ADR-0010).
/// </summary>
public enum NavigationDashPresence
{
    /// <summary>Running: it registered in the add-on slot (it shows its own updates block).</summary>
    Running,

    /// <summary>Its DLL is in the SimHub folder but it did not register: turned off in SimHub, or failed to load.</summary>
    Disabled,

    /// <summary>Not installed.</summary>
    Missing,
}

/// <summary>
/// The first install of Navigation Dash from this plugin's page (docs/adr/ADR-0010): what its package may hold and
/// putting it into the SimHub folder. Once installed, Navigation Dash updates itself (its own ADR-0010).
/// </summary>
public static class NavigationDashInstall
{
    /// <summary>Navigation Dash's package id in the packages repo.</summary>
    public const string PackageId = "navigationdash";

    /// <summary>Its id in the add-on slot; its other tabs have ids that start with this and a dot.</summary>
    public const string AddOnId = "navigationdash";

    /// <summary>The largest package this plugin downloads, in bytes (1.19.0-dev.2's is 2.9 MB).</summary>
    public const long MaxDownloadSize = 20 * 1024 * 1024;

    /// <summary>The largest file taken from the zip, in bytes.</summary>
    private const long MaxFileSize = 40 * 1024 * 1024;

    /// <summary>The start of every Navigation Dash file name.</summary>
    public const string Prefix = "DevDogs.TruckSimulator.NavigationDash";

    /// <summary>The Navigation Dash plugin DLL, the one SimHub loads.</summary>
    public const string PluginDll = Prefix + ".dll";

    /// <summary>
    /// The files the install may write: exactly Navigation Dash's release zip. A later Navigation Dash file is installed
    /// by Navigation Dash's own updater, not here.
    /// </summary>
    public static IReadOnlyList<string> AllowedFiles { get; } =
    [
        PluginDll,
        Prefix + ".Core.dll",
        Prefix + ".GameFiles.dll",
        Prefix + ".PackBuilder.exe",
        Prefix + ".INSTALL.txt",
        Prefix + ".LICENSE.txt",
    ];

    /// <summary>The files the zip must hold.</summary>
    public static IReadOnlyList<string> RequiredFiles { get; } =
    [
        PluginDll,
        Prefix + ".Core.dll",
        Prefix + ".GameFiles.dll",
        Prefix + ".PackBuilder.exe",
    ];

    /// <summary>
    /// Whether Navigation Dash is running, installed but not running, or missing.
    /// </summary>
    /// <param name="addOns">The add-ons in the slot now.</param>
    /// <param name="folder">The folder that holds this plugin's DLL (SimHub's folder).</param>
    /// <returns>The presence.</returns>
    public static NavigationDashPresence Presence(IEnumerable<AddOn> addOns, string folder)
    {
        if (addOns.Any(a => a.Id == AddOnId || a.Id.StartsWith(AddOnId + ".", StringComparison.Ordinal)))
        {
            return NavigationDashPresence.Running;
        }

        return File.Exists(Path.Combine(folder, PluginDll)) ? NavigationDashPresence.Disabled : NavigationDashPresence.Missing;
    }

    /// <summary>
    /// Checks a download against the size and SHA-256 the channel gave.
    /// </summary>
    /// <param name="content">The downloaded bytes.</param>
    /// <param name="release">The release.</param>
    /// <exception cref="UpdateException">It does not match.</exception>
    public static void Verify(byte[] content, PackageRelease release)
    {
        if (content.LongLength != release.Size)
        {
            throw new UpdateException($"the download has {content.LongLength:N0} bytes, the update channel says {release.Size:N0}");
        }

        using var sha = SHA256.Create();
        var hash = string.Concat(sha.ComputeHash(content).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        if (!string.Equals(hash, release.Sha256, StringComparison.Ordinal))
        {
            throw new UpdateException("the download does not match the update channel's checksum");
        }
    }

    /// <summary>
    /// Reads the files from Navigation Dash's zip: every entry at the root, named in <see cref="AllowedFiles"/>, at most
    /// once, every <see cref="RequiredFiles">required file</see> present.
    /// </summary>
    /// <param name="zip">The zip's bytes.</param>
    /// <returns>The files, named as in <see cref="AllowedFiles"/>.</returns>
    /// <exception cref="UpdateException">The zip is damaged or holds anything else.</exception>
    public static IReadOnlyList<PackageFile> Read(byte[] zip)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read);
            var files = new List<PackageFile>();
            foreach (var entry in archive.Entries)
            {
                var name = AllowedFiles.FirstOrDefault(f => string.Equals(f, entry.FullName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new UpdateException($"the zip holds {entry.FullName}, which this version does not install");
                if (files.Any(f => f.Name == name))
                {
                    throw new UpdateException($"the zip holds {name} twice");
                }

                if (entry.Length > MaxFileSize)
                {
                    throw new UpdateException($"{name} in the zip is larger than expected");
                }

                using var stream = entry.Open();
                using var content = new MemoryStream((int)entry.Length);
                stream.CopyTo(content);
                files.Add(new PackageFile(name, content.ToArray()));
            }

            var missing = RequiredFiles.Where(r => files.All(f => f.Name != r)).ToList();
            if (missing.Count > 0)
            {
                throw new UpdateException("the zip has no " + string.Join(" or ", missing));
            }

            return files;
        }
        catch (InvalidDataException ex)
        {
            throw new UpdateException("the zip is damaged", ex);
        }
    }

    /// <summary>
    /// Puts Navigation Dash's files into a folder that has none of them yet. Each file is written as
    /// <c>&lt;name&gt;.&lt;stamp&gt;.update-new</c> first and renamed when all are written; on any failure every file
    /// written is removed again.
    /// </summary>
    /// <param name="folder">The folder that holds this plugin's DLL (SimHub's folder).</param>
    /// <param name="files">The files.</param>
    /// <param name="stamp">Makes the temporary names unique.</param>
    /// <exception cref="UpdateException">The files could not be put in; the folder is as it was, unless the message says otherwise.</exception>
    public static void InstallFresh(string folder, IReadOnlyList<PackageFile> files, long stamp)
    {
        if (!File.Exists(Path.Combine(folder, UpdatePackage.PluginDll)))
        {
            throw new UpdateException($"this plugin's files are not in {folder}");
        }

        if (AllowedFiles.FirstOrDefault(name => File.Exists(Path.Combine(folder, name))) is { } existing)
        {
            throw new UpdateException($"{existing} is already in the SimHub folder; Navigation Dash updates itself from its own page");
        }

        var tag = "." + stamp.ToString(CultureInfo.InvariantCulture) + PluginFileSwap.NewSuffix;
        var written = new List<string>();
        try
        {
            foreach (var file in files)
            {
                var temporary = Path.Combine(folder, file.Name + tag);
                File.WriteAllBytes(temporary, file.Content);
                written.Add(temporary);
            }

            foreach (var file in files)
            {
                var target = Path.Combine(folder, file.Name);
                File.Move(Path.Combine(folder, file.Name + tag), target);
                written.Add(target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var problems = new List<string>();
            foreach (var path in written.Where(File.Exists))
            {
                try
                {
                    File.Delete(path);
                }
                catch (Exception undo) when (undo is IOException or UnauthorizedAccessException)
                {
                    problems.Add($"{Path.GetFileName(path)}: {undo.Message}");
                }
            }

            throw new UpdateException(
                problems.Count == 0
                    ? $"could not write to {folder} ({ex.Message})"
                    : $"could not write to {folder} ({ex.Message}), and could not remove {string.Join("; ", problems)}",
                ex);
        }
    }
}
