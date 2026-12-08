using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DevDogs.TruckSimulator.Core.Updates;

/// <summary>
/// A file attached to a GitHub release.
/// </summary>
/// <param name="Name">The file name.</param>
/// <param name="DownloadUrl">Where to download it (on <c>https://github.com</c>).</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Sha256">The SHA-256 GitHub computed for it, as 64 lower-case hex digits, or <see langword="null"/> when none.</param>
public sealed record ReleaseAsset(
    string Name,
    Uri DownloadUrl,
    long Size,
    string? Sha256);

/// <summary>
/// A published release of the plugin.
/// </summary>
/// <param name="Version">The version, from the tag.</param>
/// <param name="PageUrl">The release page (notes and downloads), or <see langword="null"/> when GitHub gave none.</param>
/// <param name="Package">The plugin zip, or <see langword="null"/> when the release has none.</param>
/// <param name="IsPreRelease">Whether it is a pre-release: GitHub marks it as one or its version has a pre-release part.</param>
public sealed record ReleaseInfo(
    SemanticVersion Version,
    Uri? PageUrl,
    ReleaseAsset? Package,
    bool IsPreRelease);

/// <summary>
/// Reads the plugin's releases from the GitHub API (docs/adr/ADR-0009).
/// </summary>
public static class GitHubReleases
{
    /// <summary>The repository the plugin is released from.</summary>
    public const string Repository = "DevilDogTG/SimHub.Plugins.TruckSimulator";

    private static readonly Regex Digest = new("^sha256:(?<hex>[0-9a-fA-F]{64})$", RegexOptions.CultureInvariant);

    /// <summary>
    /// The API address of a repository's newest release that is not a draft or a pre-release.
    /// </summary>
    /// <param name="repository">The repository, <c>owner/name</c>.</param>
    /// <returns>The address.</returns>
    public static Uri LatestReleaseUrl(string repository) => new("https://api.github.com/repos/" + repository + "/releases/latest");

    /// <summary>
    /// The API address of a repository's 30 newest releases, pre-releases included, newest first by creation.
    /// </summary>
    /// <param name="repository">The repository, <c>owner/name</c>.</param>
    /// <returns>The address.</returns>
    public static Uri ReleasesUrl(string repository) => new("https://api.github.com/repos/" + repository + "/releases?per_page=30");

    /// <summary>
    /// The name of the plugin zip of a version, for example <c>DevDogs.TruckSimulator-1.6.0.zip</c>.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <returns>The file name.</returns>
    public static string PackageName(SemanticVersion version) => $"DevDogs.TruckSimulator-{version}.zip";

    /// <summary>
    /// Reads the release of the Stable channel from the API's JSON.
    /// </summary>
    /// <param name="json">The body of <c>GET /repos/{owner}/{repo}/releases/latest</c>.</param>
    /// <returns>
    /// The release, or <see langword="null"/> when it is a draft, its tag is not a version, or it is a pre-release
    /// (GitHub marks it as one or its tag has a pre-release part).
    /// </returns>
    /// <exception cref="UpdateException">The text is not a release.</exception>
    public static ReleaseInfo? Parse(string json)
    {
        JObject release;
        try
        {
            release = JObject.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new UpdateException("GitHub sent something that is not a release.", ex);
        }

        return Read(release) is { IsPreRelease: false } stable ? stable : null;
    }

    /// <summary>
    /// Reads the releases of the Pre-release channel from the API's JSON.
    /// </summary>
    /// <param name="json">The body of <c>GET /repos/{owner}/{repo}/releases</c>.</param>
    /// <returns>The releases and pre-releases, in the order GitHub sent them, without drafts and tags that are not versions.</returns>
    /// <exception cref="UpdateException">The text is not a list of releases.</exception>
    public static IReadOnlyList<ReleaseInfo> ParseList(string json)
    {
        JArray releases;
        try
        {
            releases = JArray.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new UpdateException("GitHub sent something that is not a list of releases.", ex);
        }

        return releases.OfType<JObject>().Select(Read).OfType<ReleaseInfo>().ToList();
    }

    /// <summary>
    /// The release with the highest version: what the Pre-release channel offers, pre-release or not.
    /// </summary>
    /// <param name="releases">The releases.</param>
    /// <returns>The release, or <see langword="null"/> when there is none.</returns>
    public static ReleaseInfo? Highest(IEnumerable<ReleaseInfo> releases) =>
        releases.Aggregate((ReleaseInfo?)null, (best, r) => best is null || r.Version.CompareTo(best.Version) > 0 ? r : best);

    /// <summary>Reads a release; <see langword="null"/> for a draft or a tag that is not a version.</summary>
    private static ReleaseInfo? Read(JObject release)
    {
        if (release.Value<bool?>("draft") == true
            || !SemanticVersion.TryParse(release.Value<string>("tag_name"), out var version))
        {
            return null;
        }

        var packageName = PackageName(version!);
        var package = (release["assets"] as JArray ?? new JArray())
            .OfType<JObject>()
            .Where(a => string.Equals(a.Value<string>("name"), packageName, StringComparison.OrdinalIgnoreCase))
            .Select(ReadAsset)
            .FirstOrDefault(a => a is not null);

        return new ReleaseInfo(
            version!,
            GitHubUrl(release.Value<string>("html_url")),
            package,
            release.Value<bool?>("prerelease") == true || version!.IsPreRelease);
    }

    /// <summary>Reads an asset; <see langword="null"/> when its download address is not on github.com.</summary>
    private static ReleaseAsset? ReadAsset(JObject asset)
    {
        var url = GitHubUrl(asset.Value<string>("browser_download_url"));
        if (url is null)
        {
            return null;
        }

        var digest = Digest.Match(asset.Value<string>("digest") ?? "");
        return new ReleaseAsset(
            asset.Value<string>("name")!,
            url,
            asset.Value<long?>("size") ?? -1,
            digest.Success ? digest.Groups["hex"].Value.ToLowerInvariant() : null);
    }

    /// <summary>An https address on github.com, or <see langword="null"/> for anything else.</summary>
    private static Uri? GitHubUrl(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var url)
        && url.Scheme == Uri.UriSchemeHttps
        && string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            ? url
            : null;
}
