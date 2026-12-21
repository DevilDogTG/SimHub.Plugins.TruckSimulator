using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DevDogs.TruckSimulator.Core.Updates;

namespace DevDogs.TruckSimulator.Core.AddOns;

/// <summary>
/// A snapshot of a dashboard's check or install.
/// </summary>
/// <param name="Stage">Where it stands (<see cref="UpdateStage.Installed"/>: in place, SimHub shows it already).</param>
/// <param name="Presence">The dashboard as the last check or install found it.</param>
/// <param name="Release">The release a check offered, or the one being or been installed.</param>
/// <param name="Error">What went wrong, for <see cref="UpdateStage.CheckFailed"/> and <see cref="UpdateStage.InstallFailed"/>.</param>
/// <param name="Manual">Whether the user asked for the last check (failures and "up to date" are only shown then).</param>
/// <param name="Channel">The channel of the last check or install.</param>
/// <param name="Result">What the install did besides putting the dashboard in place.</param>
public sealed record DashboardStatus(
    UpdateStage Stage,
    DashboardPresence Presence,
    PackageRelease? Release,
    string? Error,
    bool Manual,
    UpdateChannel Channel,
    DashboardInstallResult? Result)
{
    /// <summary>Gets a value indicating whether the release was or would be a first install.</summary>
    public bool IsFirstInstall => Presence.Kind == DashboardPresenceKind.Missing;

    /// <summary>
    /// Gets the backup a restore puts back (docs/adr/ADR-0013, backups); <see langword="null"/> for a check, or an install
    /// from the channel.
    /// </summary>
    public DashboardBackup? Restored { get; init; }
}

/// <summary>
/// Checks a dashboard's channel in the packages repo and installs it, first install and updates alike
/// (docs/adr/ADR-0013): a dashboard runs no code, so it cannot update itself. One instance serves the SimHub session, so
/// a page built again (or a game switch) cannot install twice.
/// </summary>
public sealed class DashboardUpdater
{
    /// <summary>The largest backup zip read for a restore, in bytes (the unpacked files have their own limits).</summary>
    private const long MaxBackupSize = 100 * 1024 * 1024;

    private readonly PackageClient _client;
    private readonly string _templates;
    private readonly string _fonts;
    private readonly Func<long> _stamp;
    private readonly Func<DateTime> _now;
    private readonly object _lock = new();
    private DashboardStatus _status;

    /// <summary>
    /// Initializes a new instance of the <see cref="DashboardUpdater"/> class.
    /// </summary>
    /// <param name="http">The HTTP client; it must follow redirects.</param>
    /// <param name="product">The dashboard.</param>
    /// <param name="simHubFolder">SimHub's install folder, which holds <c>DashTemplates</c> and <c>DashFonts</c>.</param>
    /// <param name="installed">This plugin's version, for the user agent.</param>
    /// <param name="stamp">Makes temporary folder names unique; the time in ticks when <see langword="null"/>.</param>
    /// <param name="now">The local time, for the backup's name; the clock when <see langword="null"/>.</param>
    public DashboardUpdater(
        HttpClient http,
        DashboardProduct product,
        string simHubFolder,
        SemanticVersion installed,
        Func<long>? stamp = null,
        Func<DateTime>? now = null)
    {
        _client = new PackageClient(http, installed);
        Product = product;
        _templates = Path.Combine(simHubFolder, DashboardInstall.TemplatesFolderName);
        _fonts = Path.Combine(simHubFolder, DashboardInstall.FontsFolderName);
        _stamp = stamp ?? (() => DateTime.UtcNow.Ticks);
        _now = now ?? (() => DateTime.Now);
        _status = new DashboardStatus(UpdateStage.Idle, DashboardPresence.Missing, null, null, false, UpdateChannel.Stable, null);
    }

    /// <summary>
    /// Raised after <see cref="Status"/> changes, on any thread.
    /// </summary>
    public event EventHandler? StatusChanged;

    /// <summary>Gets the dashboard.</summary>
    public DashboardProduct Product { get; }

    /// <summary>Gets SimHub's <c>DashTemplates</c> folder.</summary>
    public string TemplatesFolder => _templates;

    /// <summary>
    /// Gets where the check or install stands.
    /// </summary>
    public DashboardStatus Status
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
    /// Creates the updater the plugin uses, with its own HTTP client.
    /// </summary>
    /// <param name="product">The dashboard.</param>
    /// <param name="simHubFolder">SimHub's install folder.</param>
    /// <param name="installed">This plugin's version.</param>
    /// <returns>The updater.</returns>
    public static DashboardUpdater ForPackagesRepository(DashboardProduct product, string simHubFolder, SemanticVersion installed) =>
        new(new HttpClient { Timeout = TimeSpan.FromSeconds(60) }, product, simHubFolder, installed);

    /// <summary>
    /// Reads the dashboard's folder now: whether it is installed, linked, and which version.
    /// </summary>
    /// <returns>The presence.</returns>
    public DashboardPresence Presence() => DashboardInstall.Presence(_templates, Product);

    /// <summary>
    /// Reads the dashboard's channel for the release a channel offers: an install when the dashboard is missing, an update
    /// when the release is newer than the installed version (or that version is unknown). Does nothing while a check or an
    /// install runs; does not read the channel of a linked dashboard.
    /// </summary>
    /// <param name="channel">Which releases to consider (this plugin's setting).</param>
    /// <param name="manual">Whether the user asked for it.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when the check is done.</returns>
    public async Task CheckAsync(UpdateChannel channel, bool manual, CancellationToken cancellationToken = default)
    {
        var presence = Presence();
        if (!TryMove(
                s => s.Stage is not (UpdateStage.Checking or UpdateStage.Installing),
                s => s with { Stage = UpdateStage.Checking, Presence = presence, Release = null, Error = null, Manual = manual, Channel = channel, Result = null, Restored = null }))
        {
            return;
        }

        if (presence.Kind == DashboardPresenceKind.Linked)
        {
            Set(s => s with { Stage = UpdateStage.UpToDate });
            return;
        }

        try
        {
            var release = await OfferedAsync(channel, cancellationToken).ConfigureAwait(false);
            var newer = presence.Kind == DashboardPresenceKind.Missing
                || presence.Version is null
                || release.Version.CompareTo(presence.Version) > 0;
            Set(s => newer ? s with { Stage = UpdateStage.Available, Release = release } : s with { Stage = UpdateStage.UpToDate });
        }
        catch (Exception ex)
        {
            // Any failure ends the check: a stage left at Checking would keep the page's buttons off for the session.
            Set(s => s with { Stage = UpdateStage.CheckFailed, Error = PackageClient.Describe(ex) });
        }
    }

    /// <summary>
    /// Installs the release a check offered on this channel, or, without one, the release the channel offers now; then the
    /// dashboard is in SimHub's <c>DashTemplates</c> (docs/adr/ADR-0013). Does nothing while a check or an install runs.
    /// </summary>
    /// <param name="channel">Which releases to consider (this plugin's setting).</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>A task that completes when the install is done or has failed.</returns>
    public async Task InstallAsync(UpdateChannel channel, CancellationToken cancellationToken = default)
    {
        PackageRelease? release = null;
        var presence = Presence();
        if (!TryMove(
                s => s.Stage is not (UpdateStage.Checking or UpdateStage.Installing),
                s =>
                {
                    release = s.Stage is UpdateStage.Available or UpdateStage.InstallFailed && s.Channel == channel && s.Restored is null ? s.Release : null;
                    return s with { Stage = UpdateStage.Installing, Presence = presence, Release = release, Error = null, Channel = channel, Result = null, Restored = null };
                }))
        {
            return;
        }

        try
        {
            if (presence.Kind == DashboardPresenceKind.Linked)
            {
                throw new UpdateException("its folder links to another folder, so it is not changed from here");
            }

            if (release is null)
            {
                release = await OfferedAsync(channel, cancellationToken).ConfigureAwait(false);
                var offered = release;
                Set(s => s with { Release = offered });
            }

            if (release.DownloadUrl is null)
            {
                throw new UpdateException(release.CannotInstallReason ?? "the release cannot be installed from here");
            }

            var package = await _client.DownloadAsync(release.DownloadUrl, cancellationToken).ConfigureAwait(false);
            PackageChannel.Verify(package, release);
            var files = DashboardInstall.Read(package, Product, release.Version);
            var result = DashboardInstall.Install(_templates, _fonts, Product, files, _now(), _stamp());
            Set(s => s with { Stage = UpdateStage.Installed, Result = result });
        }
        catch (Exception ex)
        {
            // Any failure ends the install; DashboardInstall has already put the installed dashboard back.
            Set(s => s with { Stage = UpdateStage.InstallFailed, Error = PackageClient.Describe(ex) });
        }
    }

    /// <summary>
    /// Puts a backup back in place of the installed dashboard (docs/adr/ADR-0013, backups), through the install's own steps:
    /// the installed dashboard is kept as a new backup first, so a restore can be undone with the next one. Runs on the
    /// caller's thread; does nothing while a check or an install runs. The status says how it went, with
    /// <see cref="DashboardStatus.Restored"/> set.
    /// </summary>
    /// <param name="backup">The backup, from <see cref="DashboardBackups.Find"/>.</param>
    public void Restore(DashboardBackup backup)
    {
        var presence = Presence();
        if (!TryMove(
                s => s.Stage is not (UpdateStage.Checking or UpdateStage.Installing),
                s => s with { Stage = UpdateStage.Installing, Presence = presence, Release = null, Error = null, Result = null, Restored = backup }))
        {
            return;
        }

        try
        {
            if (presence.Kind == DashboardPresenceKind.Linked)
            {
                throw new UpdateException("its folder links to another folder, so it is not changed from here");
            }

            var file = new FileInfo(backup.Path);
            if (!file.Exists)
            {
                throw new UpdateException($"{file.Name} is no longer in SimHub's DashTemplates folder");
            }

            if (file.Length > MaxBackupSize)
            {
                throw new UpdateException($"{file.Name} is larger than a dashboard backup should be");
            }

            var files = DashboardInstall.ReadBackup(File.ReadAllBytes(file.FullName), Product);
            var result = DashboardInstall.Install(_templates, _fonts, Product, files, _now(), _stamp());
            Set(s => s with { Stage = UpdateStage.Installed, Result = result });
        }
        catch (Exception ex)
        {
            // Any failure ends the restore; DashboardInstall has already put the installed dashboard back.
            Set(s => s with { Stage = UpdateStage.InstallFailed, Error = PackageClient.Describe(ex) });
        }
    }

    /// <summary>The release the channel offers.</summary>
    private async Task<PackageRelease> OfferedAsync(UpdateChannel channel, CancellationToken cancellationToken)
    {
        var json = await _client.GetChannelAsync(Product.PackageId, Product.Name, cancellationToken).ConfigureAwait(false);
        return PackageChannel.Choose(PackageChannel.Parse(json, Product.PackageId), channel)
            ?? throw new UpdateException($"no release of {Product.Name} is published yet");
    }

    /// <summary>Changes the status when <paramref name="allowed"/> holds, then raises <see cref="StatusChanged"/>.</summary>
    private bool TryMove(Func<DashboardStatus, bool> allowed, Func<DashboardStatus, DashboardStatus> next)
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

    private void Set(Func<DashboardStatus, DashboardStatus> next) => TryMove(_ => true, next);
}
