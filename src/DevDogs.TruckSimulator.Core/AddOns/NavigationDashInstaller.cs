using System;
using System.Net.Http;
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
    private readonly PackageClient _client;
    private readonly string _folder;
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
        _client = new PackageClient(http, installed);
        _folder = folder;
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
            var json = await _client.GetChannelAsync(NavigationDashInstall.PackageId, "Navigation Dash", cancellationToken).ConfigureAwait(false);
            release = PackageChannel.Choose(PackageChannel.Parse(json, NavigationDashInstall.PackageId), channel)
                ?? throw new UpdateException("no release of Navigation Dash is published yet");
            Set(new AddOnInstallStatus(AddOnInstallStage.Installing, release, null));
            if (release.DownloadUrl is null)
            {
                throw new UpdateException(release.CannotInstallReason ?? "the release cannot be installed from here");
            }

            var zip = await _client.DownloadAsync(release.DownloadUrl, cancellationToken).ConfigureAwait(false);
            NavigationDashInstall.Verify(zip, release);
            NavigationDashInstall.InstallFresh(_folder, NavigationDashInstall.Read(zip), _stamp());
            Set(new AddOnInstallStatus(AddOnInstallStage.Installed, release, null));
        }
        catch (Exception ex)
        {
            Set(new AddOnInstallStatus(AddOnInstallStage.Failed, release, PackageClient.Describe(ex)));
        }
    }

    private void Set(AddOnInstallStatus status)
    {
        lock (_lock)
        {
            _status = status;
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}
