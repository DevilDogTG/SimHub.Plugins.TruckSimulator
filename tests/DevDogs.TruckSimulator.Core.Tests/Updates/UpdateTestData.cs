using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using DevDogs.TruckSimulator.Core.Updates;
using Newtonsoft.Json.Linq;

namespace DevDogs.TruckSimulator.Core.Tests.Updates;

/// <summary>Builds release JSON, zips and folders for the update tests.</summary>
internal static class UpdateTestData
{
    public static SemanticVersion SemVer(string text) =>
        SemanticVersion.TryParse(text, out var version) ? version! : throw new ArgumentException(text);

    /// <summary>A release zip as <c>New-ReleasePackage.ps1</c> writes it, with each file's content its own name.</summary>
    public static byte[] Zip(params string[] names) =>
        Zip(names.Select(n => (n, Encoding.UTF8.GetBytes("new " + n))).ToArray());

    public static byte[] Zip(params (string Name, byte[] Content)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(content, 0, content.Length);
            }
        }

        return stream.ToArray();
    }

    public static byte[] ReleaseZip() => Zip(UpdatePackage.AllowedFiles.ToArray());

    public static string Sha256(byte[] content) => Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    /// <summary>The JSON of <c>releases/latest</c> for a version, with its zip attached.</summary>
    public static string ReleaseJson(string tag, byte[]? zip = null, string? digest = "auto", bool draft = false, bool prerelease = false, string? assetName = null, string downloadHost = "github.com")
    {
        var version = tag.TrimStart('v');
        var name = assetName ?? $"DevDogs.TruckSimulator-{version}.zip";
        zip ??= ReleaseZip();
        var release = new JObject
        {
            ["tag_name"] = tag,
            ["draft"] = draft,
            ["prerelease"] = prerelease,
            ["html_url"] = $"https://github.com/{GitHubReleases.Repository}/releases/tag/{tag}",
            ["assets"] = new JArray
            {
                new JObject
                {
                    ["name"] = name,
                    ["size"] = zip.Length,
                    ["digest"] = digest == "auto" ? "sha256:" + Sha256(zip).ToUpperInvariant() : digest,
                    ["browser_download_url"] = $"https://{downloadHost}/{GitHubReleases.Repository}/releases/download/{tag}/{name}",
                },
            },
        };
        return release.ToString();
    }

    /// <summary>The JSON of the <c>releases</c> list, from releases made by <see cref="ReleaseJson"/>, in the given order.</summary>
    public static string ReleasesJson(params string[] releases) => new JArray(releases.Select(JObject.Parse)).ToString();

    /// <summary>A temporary folder holding the installed plugin files, each with "old &lt;name&gt;" as content.</summary>
    public static TempFolder PluginFolder()
    {
        var folder = new TempFolder();
        foreach (var name in UpdatePackage.AllowedFiles)
        {
            File.WriteAllText(Path.Combine(folder.Path, name), "old " + name);
        }

        return folder;
    }
}

/// <summary>A folder deleted when disposed.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ddtruck-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Read(string name) => File.ReadAllText(System.IO.Path.Combine(Path, name));

    public IReadOnlyList<string> Names() =>
        Directory.EnumerateFileSystemEntries(Path).Select(p => System.IO.Path.GetFileName(p)!).OrderBy(n => n, StringComparer.Ordinal).ToList();

    public void Dispose() => Directory.Delete(Path, recursive: true);
}

/// <summary>Answers HTTP requests from a function and records them.</summary>
internal sealed class FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    public static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Bytes(byte[] content) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(answer(request));
    }
}
