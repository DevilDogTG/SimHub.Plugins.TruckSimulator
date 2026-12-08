using System;
using DevDogs.TruckSimulator.Core.AddOns;
using Newtonsoft.Json.Linq;

namespace DevDogs.TruckSimulator.Core.Updates;

/// <summary>
/// The plugin zip of a release.
/// </summary>
/// <param name="Name">The file name.</param>
/// <param name="DownloadUrl">Where to download it (a release asset in the packages repo).</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Sha256">Its SHA-256, as 64 lower-case hex digits, or <see langword="null"/> when none was given.</param>
public sealed record ReleaseAsset(
    string Name,
    Uri DownloadUrl,
    long Size,
    string? Sha256);

/// <summary>
/// A published release of the plugin.
/// </summary>
/// <param name="Version">The version.</param>
/// <param name="PageUrl">The release page (notes and downloads), or <see langword="null"/> when the channel gave none.</param>
/// <param name="Package">The plugin zip, or <see langword="null"/> when the release cannot be installed from the page.</param>
/// <param name="IsPreRelease">Whether it is a pre-release: its version has a pre-release part.</param>
/// <param name="NoPackageReason">Why <see cref="Package"/> is <see langword="null"/>, for the user, when the channel said.</param>
public sealed record ReleaseInfo(
    SemanticVersion Version,
    Uri? PageUrl,
    ReleaseAsset? Package,
    bool IsPreRelease,
    string? NoPackageReason = null);

/// <summary>
/// Reads the plugin's releases from its update channel in the family's packages repo (docs/adr/ADR-0011): the
/// <c>trucksimulator</c> entry of <see cref="PackageChannel"/>.
/// </summary>
public static class PluginReleases
{
    /// <summary>The plugin's package id in the packages repo.</summary>
    public const string ProductId = "trucksimulator";

    /// <summary>Gets the address of the plugin's channel file.</summary>
    public static Uri ChannelUrl { get; } = PackageChannel.Url(ProductId);

    /// <summary>
    /// The name of the plugin zip of a version, for example <c>DevDogs.TruckSimulator-1.6.0.zip</c>.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <returns>The file name.</returns>
    public static string PackageName(SemanticVersion version) => $"DevDogs.TruckSimulator-{version}.zip";

    /// <summary>
    /// The only address the plugin downloads a version from: the zip of that version's release in the packages repo,
    /// for example <c>.../releases/download/trucksimulator-v1.11.0/DevDogs.TruckSimulator-1.11.0.zip</c>.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <returns>The address.</returns>
    public static Uri PackageUrl(SemanticVersion version) =>
        new(PackageChannel.DownloadPrefix(ProductId, version) + PackageName(version));

    /// <summary>
    /// Reads the release a channel offers from the plugin's channel file.
    /// </summary>
    /// <param name="json">The channel file's text.</param>
    /// <param name="channel">Which releases to consider (<see cref="PackageChannel.Choose"/>).</param>
    /// <returns>The release, or <see langword="null"/> when the channel offers none.</returns>
    /// <exception cref="UpdateException">
    /// Not the plugin's channel file, a newer format, or an entry the channel reads without a usable version (a typo in
    /// the file must not look like "up to date").
    /// </exception>
    public static ReleaseInfo? FromChannel(string json, UpdateChannel channel)
    {
        var releases = PackageChannel.Parse(json, ProductId);
        var root = JObject.Parse(json);
        if (Unreadable(root, "stable", releases.Stable)
            || (channel == UpdateChannel.PreRelease && Unreadable(root, "beta", releases.Beta)))
        {
            throw new UpdateException("the update channel has an entry without a usable version");
        }

        return PackageChannel.Choose(releases, channel) is { } release ? ToRelease(release) : null;
    }

    /// <summary>
    /// The release page of a version in the packages repo: where the notice sends the user when the channel gave none.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <returns>The address.</returns>
    public static Uri ReleasePageUrl(SemanticVersion version) =>
        new($"https://github.com/{PackageChannel.Repository}/releases/tag/{ProductId}-v{version}");

    /// <summary>
    /// The release of a channel entry. Its zip is offered only at <see cref="PackageUrl"/>: the right tag and file name.
    /// </summary>
    /// <param name="release">The entry.</param>
    /// <returns>The release.</returns>
    public static ReleaseInfo ToRelease(PackageRelease release)
    {
        var expected = PackageUrl(release.Version);
        var page = release.PageUrl ?? ReleasePageUrl(release.Version);
        if (release.DownloadUrl is null)
        {
            return new ReleaseInfo(release.Version, page, null, release.Version.IsPreRelease, release.CannotInstallReason);
        }

        if (!string.Equals(release.DownloadUrl.AbsoluteUri, expected.AbsoluteUri, StringComparison.Ordinal))
        {
            return new ReleaseInfo(
                release.Version,
                page,
                null,
                release.Version.IsPreRelease,
                $"the channel points to a download that is not {PackageName(release.Version)}");
        }

        // The download always goes to the address built here, never the channel's own spelling of it.
        return new ReleaseInfo(
            release.Version,
            page,
            new ReleaseAsset(PackageName(release.Version), expected, release.Size, release.Sha256),
            release.Version.IsPreRelease);
    }

    /// <summary>Whether an entry is in the file but the channel could not read a version from it.</summary>
    private static bool Unreadable(JObject root, string name, PackageRelease? read) =>
        read is null && root[name] is { Type: not JTokenType.Null };
}
