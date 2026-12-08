using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using DevDogs.TruckSimulator.Core.Updates;

namespace DevDogs.TruckSimulator.Core.AddOns;

/// <summary>
/// Where the install of Navigation Dash stands.
/// </summary>
public enum AddOnInstallStage
{
    /// <summary>Not started in this SimHub session.</summary>
    Idle,

    /// <summary>Reading its channel, downloading and installing.</summary>
    Installing,

    /// <summary>Installed; SimHub loads it after a restart.</summary>
    Installed,

    /// <summary>The install failed; the SimHub folder is as it was.</summary>
    Failed,
}

/// <summary>
/// A snapshot of the install.
/// </summary>
/// <param name="Stage">Where it stands.</param>
/// <param name="Release">The release being or been installed, once the channel was read.</param>
/// <param name="Error">What went wrong, for <see cref="AddOnInstallStage.Failed"/>.</param>
public sealed record AddOnInstallStatus(
    AddOnInstallStage Stage,
    PackageRelease? Release,
    string? Error);

/// <summary>
/// Installs Navigation Dash on the user's click, from its channel in the packages repo (docs/adr/ADR-0010). One
/// instance serves the SimHub session, so a page built again (or a game switch) cannot install twice.
/// </summary>
public sealed class NavigationDashInstaller
{
    private readonly HttpClient _http;
    private readonly string _folder;
    private readonly ProductInfoHeaderValue _userAgent;
    private readonly Func<long> _stamp;
    private readonly object _lock = new();
    private AddOnInstallStatus _status = new(AddOnInstallStage.Idle, null, null);

    /// <summary>
    /// Initializes a new instance of the <see cref="NavigationDashInstaller"/> class.
    /// </summary>
    /// <param name="http">The HTTP client; it must follow redirects.</param>
    /// <param name="folder">The folder that holds this plugin's DLL (SimHub's folder).</param>
    /// <param name="installed">This plugin's version, for the user agent.</param>
    /// <param name="stamp">Makes temporary file names unique; the time in ticks when <see langword="null"/>.</param>
    public NavigationDashInstaller(HttpClient http, string folder, SemanticVersion installed, Func<long>? stamp = null)
    {
        _http = http;
        _folder = folder;
        _userAgent = new ProductInfoHeaderValue("DevDogs.TruckSimulator", installed.ToString());
        _stamp = stamp ?? (() => DateTime.UtcNow.Ticks);
    }

    /// <summary>
    /// Creates the installer the plugin uses, with its own HTTP client.
    /// </summary>
    /// <param name="folder">The folder that holds this plugin's DLL (SimHub's folder).</param>
    /// <param name="installed">This plugin's version.</param>
    /// <returns>The installer.</returns>
    public static NavigationDashInstaller ForPackagesRepository(string folder, SemanticVersion installed) =>
        new(new HttpClient { Timeout = TimeSpan.FromSeconds(60) }, folder, installed);

    /// <summary>
    /// Raised after <see cref="Status"/> changes, on any thread.
    /// </summary>
    public event EventHandler? StatusChanged;

    /// <summary>
    /// Gets where the install stands.
    /// </summary>
    public AddOnInstallStatus Status
    {
        get
        {
            lock (_lock)
            {
                return _status;
            }
        }
    }

    /// <summary>
    /// Reads Navigation Dash's channel, downloads the release the channel offers, checks it and puts its files in place.
    /// Only from <see cref="AddOnInstallStage.Idle"/> or <see cref="AddOnInstallStage.Failed"/>.
    /// </summary>
    /// <param name="channel">This plugin's update channel: Pre-release also takes Navigation Dash's test builds.</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>A task that completes when the install is done or has failed.</returns>
    public async Task InstallAsync(UpdateChannel channel, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (_status.Stage is not (AddOnInstallStage.Idle or AddOnInstallStage.Failed))
            {
                return;
            }

            _status = new AddOnInstallStatus(AddOnInstallStage.Installing, null, null);
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
        PackageRelease? release = null;
        try
        {
            var json = await GetChannelAsync(cancellationToken).ConfigureAwait(false);
            release = PackageChannel.Choose(PackageChannel.Parse(json, NavigationDashInstall.PackageId), channel)
                ?? throw new UpdateException("no release of Navigation Dash is published yet");
            Set(new AddOnInstallStatus(AddOnInstallStage.Installing, release, null));
            if (release.DownloadUrl is null)
            {
                throw new UpdateException(release.CannotInstallReason ?? "the release cannot be installed from here");
            }

            var zip = await DownloadAsync(release.DownloadUrl, cancellationToken).ConfigureAwait(false);
            NavigationDashInstall.Verify(zip, release);
            NavigationDashInstall.InstallFresh(_folder, NavigationDashInstall.Read(zip), _stamp());
            Set(new AddOnInstallStatus(AddOnInstallStage.Installed, release, null));
        }
        catch (Exception ex)
        {
            Set(new AddOnInstallStatus(AddOnInstallStage.Failed, release, Describe(ex)));
        }
    }

    private async Task<string> GetChannelAsync(CancellationToken cancellationToken)
    {
        using var request = Request(PackageChannel.Url(NavigationDashInstall.PackageId), "application/json");
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new UpdateException("no release of Navigation Dash is published yet");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException($"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}");
        }

        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
    }

    private async Task<byte[]> DownloadAsync(Uri url, CancellationToken cancellationToken)
    {
        using var request = Request(url, "application/octet-stream");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException($"the download failed: {(int)response.StatusCode} {response.ReasonPhrase}");
        }

        using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var content = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (content.Length + read > NavigationDashInstall.MaxDownloadSize)
            {
                throw new UpdateException("the download is larger than expected");
            }

            content.Write(buffer, 0, read);
        }

        return content.ToArray();
    }

    private HttpRequestMessage Request(Uri url, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(_userAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        return request;
    }

    private static string Describe(Exception ex) => ex switch
    {
        UpdateException => ex.Message,
        TaskCanceledException => "GitHub did not answer in time",
        HttpRequestException => "could not reach GitHub (" + (ex.InnerException?.Message ?? ex.Message) + ")",
        IOException or UnauthorizedAccessException => ex.Message,
        _ => $"{ex.GetType().Name}: {ex.Message}",
    };

    private void Set(AddOnInstallStatus status)
    {
        lock (_lock)
        {
            _status = status;
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
