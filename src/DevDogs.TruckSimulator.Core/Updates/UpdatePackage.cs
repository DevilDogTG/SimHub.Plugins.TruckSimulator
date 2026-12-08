using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

namespace DevDogs.TruckSimulator.Core.Updates;

/// <summary>
/// A file of the plugin, as it goes into the SimHub folder.
/// </summary>
/// <param name="Name">The file name, spelled as in <see cref="UpdatePackage.AllowedFiles"/>.</param>
/// <param name="Content">The bytes.</param>
public sealed record PackageFile(
    string Name,
    byte[] Content);

/// <summary>
/// An update that cannot be checked or installed; the message is shown on the plugin page.
/// </summary>
public sealed class UpdateException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="UpdateException"/> class.</summary>
    /// <param name="message">What went wrong, for the user.</param>
    public UpdateException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="UpdateException"/> class.</summary>
    /// <param name="message">What went wrong, for the user.</param>
    /// <param name="inner">The cause.</param>
    public UpdateException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>
/// What a release zip may hold, and reading it (docs/adr/ADR-0009, ADR-0011).
/// </summary>
public static class UpdatePackage
{
    /// <summary>The largest release zip the plugin downloads, in bytes.</summary>
    public const long MaxDownloadSize = 10 * 1024 * 1024;

    /// <summary>The largest file the plugin takes from a zip, in bytes.</summary>
    private const long MaxFileSize = 20 * 1024 * 1024;

    /// <summary>The plugin's DLL, the one SimHub loads.</summary>
    public const string PluginDll = "DevDogs.TruckSimulator.dll";

    /// <summary>The plugin's Core DLL.</summary>
    public const string CoreDll = "DevDogs.TruckSimulator.Core.dll";

    /// <summary>
    /// The radar data builder (docs/adr/ADR-0012), a .NET 10 program a later release adds to the zip. Allowed from
    /// 1.11.1 on, a release before the one that ships it, so that release installs from the page (ADR-0009).
    /// </summary>
    public const string DataBuilder = "DevDogs.TruckSimulator.DataBuilder.exe";

    /// <summary>
    /// The files an update may write into the SimHub folder. The <c>DevDogs.TruckSimulator.</c> prefix alone is not
    /// enough: Navigation Dash's files start with it too.
    /// </summary>
    public static IReadOnlyList<string> AllowedFiles { get; } =
    [
        PluginDll,
        CoreDll,
        DataBuilder,
        "DevDogs.TruckSimulator.INSTALL.txt",
        "DevDogs.TruckSimulator.LICENSE.txt",
    ];

    /// <summary>The files every update must hold.</summary>
    public static IReadOnlyList<string> RequiredFiles { get; } = [PluginDll, CoreDll];

    /// <summary>
    /// Why a release cannot be installed from the page, or <see langword="null"/> when it can.
    /// </summary>
    /// <param name="release">The release.</param>
    /// <returns>The reason, for the user.</returns>
    public static string? CannotInstallReason(ReleaseInfo release) => release.Package switch
    {
        null => release.NoPackageReason ?? $"the release has no {PluginReleases.PackageName(release.Version)}",
        { Sha256: null } => "the channel gives no checksum for the download",
        { Size: <= 0 or > MaxDownloadSize } => "the channel gives an unexpected size for the download",
        _ => null,
    };

    /// <summary>
    /// Checks a download against the size and SHA-256 the update channel gave for it.
    /// </summary>
    /// <param name="content">The downloaded bytes.</param>
    /// <param name="asset">The asset.</param>
    /// <exception cref="UpdateException">The download does not match.</exception>
    public static void Verify(byte[] content, ReleaseAsset asset)
    {
        if (content.LongLength != asset.Size)
        {
            throw new UpdateException($"the download has {content.LongLength:N0} bytes, the channel says {asset.Size:N0}");
        }

        using var sha = SHA256.Create();
        var hash = string.Concat(sha.ComputeHash(content).Select(b => b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));
        if (!string.Equals(hash, asset.Sha256, StringComparison.Ordinal))
        {
            throw new UpdateException("the download does not match the channel's checksum");
        }
    }

    /// <summary>
    /// Reads the plugin files from a release zip: every entry at the root, named in <see cref="AllowedFiles"/>, at most
    /// once, and both DLLs present.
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
}
