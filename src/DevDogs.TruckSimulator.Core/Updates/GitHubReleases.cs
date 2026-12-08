using System;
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
public sealed record ReleaseInfo(
    SemanticVersion Version,
    Uri? PageUrl,
    ReleaseAsset? Package);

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
    /// The name of the plugin zip of a version, for example <c>DevDogs.TruckSimulator-1.6.0.zip</c>.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <returns>The file name.</returns>
    public static string PackageName(SemanticVersion version) => $"DevDogs.TruckSimulator-{version}.zip";

    /// <summary>
    /// Reads a release from the API's JSON.
    /// </summary>
    /// <param name="json">The body of <c>GET /repos/{owner}/{repo}/releases/latest</c>.</param>
    /// <returns>The release, or <see langword="null"/> when it is a draft or a pre-release or its tag is not a version.</returns>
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

        if (release.Value<bool?>("draft") == true
            || release.Value<bool?>("prerelease") == true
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

        return new ReleaseInfo(version!, GitHubUrl(release.Value<string>("html_url")), package);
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
