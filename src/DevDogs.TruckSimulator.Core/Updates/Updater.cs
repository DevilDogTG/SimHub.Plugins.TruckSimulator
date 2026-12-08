using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace DevDogs.TruckSimulator.Core.Updates;

/// <summary>
/// Where the update of the plugin stands.
/// </summary>
public enum UpdateStage
{
    /// <summary>Not checked yet in this SimHub session.</summary>
    Idle,

    /// <summary>Asking GitHub for the newest release.</summary>
    Checking,

    /// <summary>No newer release.</summary>
    UpToDate,

    /// <summary>The check failed.</summary>
    CheckFailed,

    /// <summary>A newer release exists.</summary>
    Available,

    /// <summary>Downloading and installing the newer release.</summary>
    Installing,

    /// <summary>The newer release is installed; SimHub runs it after a restart.</summary>
    Installed,

    /// <summary>The install failed; the plugin files are as they were.</summary>
    InstallFailed,
}

/// <summary>
/// A snapshot of the update.
/// </summary>
/// <param name="Stage">Where it stands.</param>
/// <param name="Installed">The running version.</param>
/// <param name="Release">The newest release, once a check found one that is newer.</param>
/// <param name="Error">What went wrong, for <see cref="UpdateStage.CheckFailed"/> and <see cref="UpdateStage.InstallFailed"/>.</param>
/// <param name="Manual">Whether the user asked for the last check (failures and "up to date" are only shown then).</param>
/// <param name="Channel">The channel of the last check.</param>
public sealed record UpdateStatus(
    UpdateStage Stage,
    SemanticVersion Installed,
    ReleaseInfo? Release,
    string? Error,
    bool Manual,
    UpdateChannel Channel = UpdateChannel.Stable)
{
    /// <summary>Gets a value indicating whether the newer release is a new major version (renamed or removed properties).</summary>
    public bool IsBreaking => Release is not null && Release.Version.Major > Installed.Major;

    /// <summary>Gets why the newer release cannot be installed from the page, or <see langword="null"/> when it can.</summary>
    public string? CannotInstallReason => Release is null ? null : UpdatePackage.CannotInstallReason(Release);
}

/// <summary>
/// Checks GitHub for a newer release of the plugin and installs it on request (docs/adr/ADR-0009). One instance serves
/// the whole SimHub session: the plugin instance a game switch creates must see the same state.
/// </summary>
public sealed class Updater
{
    private readonly HttpClient _http;
    private readonly Uri _latestReleaseUrl;
    private readonly Uri _releasesUrl;
    private readonly string _pluginFolder;
    private readonly ProductInfoHeaderValue _userAgent;
    private readonly Func<long> _stamp;
    private readonly object _lock = new();
    private UpdateStatus _status;

    /// <summary>
    /// Initializes a new instance of the <see cref="Updater"/> class.
    /// </summary>
    /// <param name="http">The HTTP client; it must follow redirects (GitHub's downloads redirect to its file storage).</param>
    /// <param name="repository">The repository to read releases from, <c>owner/name</c>.</param>
    /// <param name="installed">The running version.</param>
    /// <param name="pluginFolder">The folder that holds the plugin DLL (SimHub's folder).</param>
    /// <param name="stamp">Makes each install's temporary file names unique; the time in ticks when <see langword="null"/>.</param>
    public Updater(HttpClient http, string repository, SemanticVersion installed, string pluginFolder, Func<long>? stamp = null)
    {
        _http = http;
        _latestReleaseUrl = GitHubReleases.LatestReleaseUrl(repository);
        _releasesUrl = GitHubReleases.ReleasesUrl(repository);
        _pluginFolder = pluginFolder;
        _userAgent = new ProductInfoHeaderValue("DevDogs.TruckSimulator", installed.ToString());
        _stamp = stamp ?? (() => DateTime.UtcNow.Ticks);
        _status = new UpdateStatus(UpdateStage.Idle, installed, null, null, false);
    }

    /// <summary>
    /// Creates the updater the plugin uses: releases of <see cref="GitHubReleases.Repository"/>, with its own HTTP client.
    /// </summary>
    /// <param name="installed">The running version.</param>
    /// <param name="pluginFolder">The folder that holds the plugin DLL (SimHub's folder).</param>
    /// <returns>The updater.</returns>
    public static Updater ForGitHub(SemanticVersion installed, string pluginFolder) =>
        new(new HttpClient { Timeout = TimeSpan.FromSeconds(60) }, GitHubReleases.Repository, installed, pluginFolder);

    /// <summary>
    /// Raised after <see cref="Status"/> changes, on any thread.
    /// </summary>
    public event EventHandler? StatusChanged;

    /// <summary>
    /// Gets where the update stands.
    /// </summary>
    public UpdateStatus Status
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
    /// Asks GitHub for the newest release of a channel. Does nothing while a check or an install runs, or once an install
    /// is done. Only a version above the running one is offered, on either channel.
    /// </summary>
    /// <param name="channel">Which releases to consider.</param>
    /// <param name="manual">Whether the user asked for it.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when the check is done.</returns>
    public async Task CheckAsync(UpdateChannel channel, bool manual, CancellationToken cancellationToken = default)
    {
        if (!TryMove(s => s.Stage is not (UpdateStage.Checking or UpdateStage.Installing or UpdateStage.Installed),
                s => s with { Stage = UpdateStage.Checking, Error = null, Manual = manual, Channel = channel }))
        {
            return;
        }

        try
        {
            var release = await NewestReleaseAsync(channel, cancellationToken).ConfigureAwait(false);
            Set(s => release is not null && release.Version.CompareTo(s.Installed) > 0
                ? s with { Stage = UpdateStage.Available, Release = release }
                : s with { Stage = UpdateStage.UpToDate, Release = null });
        }
        catch (Exception ex)
        {
            // Any failure ends the check: a stage left at Checking would keep the page's buttons off for the session.
            Set(s => s with { Stage = UpdateStage.CheckFailed, Error = Describe(ex) });
        }
    }

    /// <summary>
    /// Downloads the newer release, checks it and puts its files in place. Only from <see cref="UpdateStage.Available"/>
    /// or <see cref="UpdateStage.InstallFailed"/> with a release that can be installed.
    /// </summary>
    /// <param name="cancellationToken">Cancels the download.</param>
    /// <returns>A task that completes when the install is done or has failed.</returns>
    public async Task InstallAsync(CancellationToken cancellationToken = default)
    {
        ReleaseInfo? release = null;
        if (!TryMove(s => s.Stage is (UpdateStage.Available or UpdateStage.InstallFailed) && s.CannotInstallReason is null,
                s =>
                {
                    release = s.Release;
                    return s with { Stage = UpdateStage.Installing, Error = null };
                }))
        {
            return;
        }

        try
        {
            var asset = release!.Package!;
            var zip = await DownloadAsync(asset, cancellationToken).ConfigureAwait(false);
            UpdatePackage.Verify(zip, asset);
            var files = UpdatePackage.Read(zip);
            PluginFileSwap.Install(_pluginFolder, files, _stamp());
            Set(s => s with { Stage = UpdateStage.Installed });
        }
        catch (Exception ex)
        {
            // Any failure ends the install; PluginFileSwap has already put the folder back.
            Set(s => s with { Stage = UpdateStage.InstallFailed, Error = Describe(ex) });
        }
    }

    /// <summary>
    /// The release a channel offers: on Stable GitHub's latest release that is not a pre-release, on Pre-release the
    /// highest version of the newest releases. <see langword="null"/> when there is none.
    /// </summary>
    private async Task<ReleaseInfo?> NewestReleaseAsync(UpdateChannel channel, CancellationToken cancellationToken)
    {
        if (channel == UpdateChannel.PreRelease)
        {
            var list = await GetJsonAsync(_releasesUrl, cancellationToken).ConfigureAwait(false);
            return list is null ? null : GitHubReleases.Highest(GitHubReleases.ParseList(list));
        }

        var latest = await GetJsonAsync(_latestReleaseUrl, cancellationToken).ConfigureAwait(false);
        return latest is null ? null : GitHubReleases.Parse(latest);
    }

    /// <summary>Gets an API answer; <see langword="null"/> for 404 (no published release yet).</summary>
    private async Task<string?> GetJsonAsync(Uri url, CancellationToken cancellationToken)
    {
        using var request = Request(url, "application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null; // no published release yet
        }

        if (response.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)429)
        {
            throw new UpdateException("GitHub refused the request (too many checks from this network); try again later");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new UpdateException($"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}");
        }

        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
    }

    /// <summary>Downloads an asset, refusing anything larger than it should be.</summary>
    private async Task<byte[]> DownloadAsync(ReleaseAsset asset, CancellationToken cancellationToken)
    {
        using var request = Request(asset.DownloadUrl, "application/octet-stream");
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
            if (content.Length + read > UpdatePackage.MaxDownloadSize)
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

    /// <summary>Changes the status when <paramref name="allowed"/> holds, then raises <see cref="StatusChanged"/>.</summary>
    private bool TryMove(Func<UpdateStatus, bool> allowed, Func<UpdateStatus, UpdateStatus> next)
    {
        lock (_lock)
        {
            if (!allowed(_status))
            {
                return false;
            }

            _status = next(_status);
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void Set(Func<UpdateStatus, UpdateStatus> next) => TryMove(_ => true, next);
}
