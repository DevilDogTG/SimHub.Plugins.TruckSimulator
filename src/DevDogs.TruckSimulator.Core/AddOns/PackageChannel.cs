using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.Updates;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DevDogs.TruckSimulator.Core.AddOns;

/// <summary>
/// A release of a product as its channel file describes it.
/// </summary>
/// <param name="Version">The version.</param>
/// <param name="PageUrl">The release page, or <see langword="null"/> when the channel gave none in the packages repo.</param>
/// <param name="DownloadUrl">The package, or <see langword="null"/> when it cannot be installed from the page.</param>
/// <param name="Size">The package's size in bytes.</param>
/// <param name="Sha256">The package's SHA-256, 64 lower-case hex digits.</param>
/// <param name="CannotInstallReason">Why <see cref="DownloadUrl"/> is <see langword="null"/>, for the user.</param>
public sealed record PackageRelease(
    SemanticVersion Version,
    Uri? PageUrl,
    Uri? DownloadUrl,
    long Size,
    string Sha256,
    string? CannotInstallReason);

/// <summary>
/// The two entries of a channel file: the newest release and the newest pre-release.
/// </summary>
/// <param name="Stable">The newest release, or <see langword="null"/>.</param>
/// <param name="Beta">The newest pre-release, or <see langword="null"/>.</param>
public sealed record PackageReleases(
    PackageRelease? Stable,
    PackageRelease? Beta);

/// <summary>
/// Reads a product's <c>channel.json</c> in the public packages repo of the DevDogs.TruckSimulator family
/// (docs/adr/ADR-0010; format: that repo's <c>CHANNELS.md</c>, schema 1).
/// </summary>
public static class PackageChannel
{
    /// <summary>The repository that holds the family's release files.</summary>
    public const string Repository = "DevilDogTG/Packages.DevDogs.TruckSimulator";

    /// <summary>The newest <c>schema</c> this version reads.</summary>
    public const int Schema = 1;

    private static readonly Regex Hex = new("^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant);

    /// <summary>
    /// The address of a product's channel file (raw.githubusercontent.com: no sign-in, no API rate limit, cached for up
    /// to about five minutes).
    /// </summary>
    /// <param name="productId">The package id, for example <c>navigationdash</c>.</param>
    /// <returns>The address.</returns>
    public static Uri Url(string productId) => new($"https://raw.githubusercontent.com/{Repository}/main/products/{productId}/channel.json");

    /// <summary>
    /// The start of every package address a product's channel may give: its own release assets in the packages repo.
    /// </summary>
    /// <param name="productId">The package id.</param>
    /// <param name="version">The release's version.</param>
    /// <returns>The prefix.</returns>
    public static string DownloadPrefix(string productId, SemanticVersion version) =>
        $"https://github.com/{Repository}/releases/download/{productId}-v{version}/";

    /// <summary>
    /// Reads a channel file. Unknown fields are ignored; an entry without a usable version counts as absent; an entry whose
    /// package is unusable is kept without a download address, so the page can link its release page.
    /// </summary>
    /// <param name="json">The file's text.</param>
    /// <param name="productId">The product it must be for.</param>
    /// <returns>The two entries.</returns>
    /// <exception cref="UpdateException">Not a channel file of that product, or a newer format.</exception>
    public static PackageReleases Parse(string json, string productId)
    {
        JObject root;
        try
        {
            root = JObject.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new UpdateException("the update channel is damaged", ex);
        }

        var schema = root.Value<int?>("schema") ?? throw new UpdateException("the update channel has no schema");
        if (schema > Schema)
        {
            throw new UpdateException("the update channel uses a newer format than this version reads");
        }

        if (!string.Equals(root.Value<string>("product"), productId, StringComparison.Ordinal))
        {
            throw new UpdateException($"the update channel is not {productId}'s");
        }

        return new PackageReleases(Entry(root["stable"], productId), Entry(root["beta"], productId));
    }

    /// <summary>
    /// The release a channel offers: on Stable the <c>stable</c> entry unless its version is a pre-release; on Pre-release
    /// the higher version of <c>stable</c> and <c>beta</c>. <see langword="null"/> when there is none.
    /// </summary>
    /// <param name="releases">The entries.</param>
    /// <param name="channel">The channel.</param>
    /// <returns>The release, or <see langword="null"/>.</returns>
    public static PackageRelease? Choose(PackageReleases releases, UpdateChannel channel)
    {
        if (channel == UpdateChannel.Stable)
        {
            return releases.Stable is { Version.IsPreRelease: false } stable ? stable : null;
        }

        if (releases.Stable is null)
        {
            return releases.Beta;
        }

        return releases.Beta is { } beta && beta.Version.CompareTo(releases.Stable.Version) > 0 ? beta : releases.Stable;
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

    /// <summary>Reads one entry; <see langword="null"/> when it is missing or has no usable version.</summary>
    private static PackageRelease? Entry(JToken? token, string productId)
    {
        if (token is not JObject entry || !SemanticVersion.TryParse(entry.Value<string>("version"), out var parsed))
        {
            return null;
        }

        var version = parsed!;
        var page = Uri.TryCreate(entry.Value<string>("notes"), UriKind.Absolute, out var notes)
            && notes.AbsoluteUri.StartsWith($"https://github.com/{Repository}/", StringComparison.Ordinal)
            ? notes
            : null;
        var sha = entry.Value<string>("sha256") ?? "";
        var size = entry["size"]?.Type == JTokenType.Integer ? entry.Value<long>("size") : 0;

        string? reason = null;
        var prefix = DownloadPrefix(productId, version);
        if (!Uri.TryCreate(entry.Value<string>("url"), UriKind.Absolute, out var download)
            || !download.AbsoluteUri.StartsWith(prefix, StringComparison.Ordinal)
            || download.AbsoluteUri.Substring(prefix.Length) is var file && (file.Length == 0 || file.IndexOfAny(['/', '%', '?', '#']) >= 0))
        {
            reason = "the channel points to a download outside the product's releases";
        }
        else if (!Hex.IsMatch(sha))
        {
            reason = "the channel gives no checksum for the download";
        }
        else if (size <= 0 || size > NavigationDashInstall.MaxDownloadSize)
        {
            reason = "the channel gives an unexpected size for the download";
        }

        return new PackageRelease(
            version,
            page,
            reason is null ? download : null,
            size,
            sha.ToLower(CultureInfo.InvariantCulture),
            reason);
    }
}
