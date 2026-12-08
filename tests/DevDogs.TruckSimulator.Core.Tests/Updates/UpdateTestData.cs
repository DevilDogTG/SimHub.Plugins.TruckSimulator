using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using DevDogs.TruckSimulator.Core.Updates;
using Newtonsoft.Json.Linq;

namespace DevDogs.TruckSimulator.Core.Tests.Updates;

/// <summary>Builds channel files, zips and folders for the update tests.</summary>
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

    /// <summary>
    /// A channel file entry for a version (<c>CHANNELS.md</c> of the packages repo), with its zip at
    /// <see cref="PluginReleases.PackageUrl"/>.
    /// </summary>
    public static JObject Entry(string version, byte[]? zip = null, string? sha256 = "auto", string? url = null, long? size = null)
    {
        zip ??= ReleaseZip();
        var semver = SemVer(version);
        var entry = new JObject
        {
            ["version"] = version,
            ["tag"] = $"{PluginReleases.ProductId}-v{version}",
            ["url"] = url ?? PluginReleases.PackageUrl(semver).AbsoluteUri,
            ["size"] = size ?? zip.Length,
            ["notes"] = $"https://github.com/DevilDogTG/Packages.DevDogs.TruckSimulator/releases/tag/{PluginReleases.ProductId}-v{version}",
            ["published"] = "2026-12-08",
        };
        if (sha256 is not null)
        {
            entry["sha256"] = sha256 == "auto" ? Sha256(zip) : sha256;
        }

        return entry;
    }

    /// <summary>The plugin's channel file with a <c>stable</c> and a <c>beta</c> entry (either may be null).</summary>
    public static string ChannelJson(JObject? stable, JObject? beta = null, string product = PluginReleases.ProductId, int schema = 1) =>
        new JObject
        {
            ["schema"] = schema,
            ["product"] = product,
            ["stable"] = stable ?? (JToken)JValue.CreateNull(),
            ["beta"] = beta ?? (JToken)JValue.CreateNull(),
        }.ToString();

    /// <summary>The plugin's channel file with only a <c>stable</c> entry for a version.</summary>
    public static string StableChannel(string stableVersion, byte[]? zip = null) => ChannelJson(Entry(stableVersion, zip));

    /// <summary>The release a channel offers, read as the updater reads it.</summary>
    public static ReleaseInfo Release(string version, UpdateChannel channel = UpdateChannel.Stable) =>
        PluginReleases.FromChannel(
            SemVer(version).IsPreRelease ? ChannelJson(null, Entry(version)) : StableChannel(version),
            SemVer(version).IsPreRelease ? UpdateChannel.PreRelease : channel)!;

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
