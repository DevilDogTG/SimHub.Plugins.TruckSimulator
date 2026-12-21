using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Updates;
using SimHub.Plugins.Styles;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// The Trucker Information dashboard on the Settings tab (docs/adr/ADR-0013): under UPDATES its block in the one look
/// of every update block (ADR-0010), with its backups to restore or delete, the install card while it is missing, or
/// a line when its folder is linked; its news on the bar above the tabs. It follows this plugin's check and channel
/// settings.
/// </summary>
internal sealed class DashboardUpdates
{
    /// <summary>Where players read about the dashboard and download it by hand.</summary>
    private const string AboutPage = "https://github.com/" + PackageChannel.Repository + "/tree/main/products/truckerinformation";

    private readonly StackPanel _panel;
    private readonly StackPanel _barPanel;
    private readonly SettingsPageModel _model;
    private readonly string _name;

    private readonly SHSubSection _block;
    private readonly FrameworkElement _blockNotice;
    private readonly TextBlock _blockText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Panel _blockButtons;
    private readonly SHButtonPrimary _blockInstall = Primary("Install");
    private readonly SHButtonSecondary _blockRestart = Secondary("Restart SimHub");
    private readonly TextBlock _blockLink;
    private readonly Run _blockLinkText = new("What's new");
    private readonly TextBlock _backupsText = new() { Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
    private readonly SHButtonSecondary _backupsToggle = Secondary("Show");
    private readonly SHButtonSecondary _backupsDeleteAll = Secondary("Delete all");
    private readonly Grid _backupsTable = new() { Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _backupsMessage = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly StackPanel _backupsPanel = new();
    private IReadOnlyList<DashboardBackup> _backups = [];

    private readonly SHSubSection _card;
    private readonly TextBlock _cardText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly SHButtonPrimary _cardInstall;
    private readonly SHButtonSecondary _notNow = Secondary("Not now");

    private readonly SHSubSection _linked;
    private readonly TextBlock _linkedText = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.7 };

    private readonly Border _bar;
    private readonly TextBlock _barText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly SHButtonPrimary _barInstall = Primary("Install");
    private readonly SHButtonSecondary _barRestart = Secondary("Restart SimHub");
    private readonly TextBlock _barLink;
    private readonly Run _barLinkText = new("What's new");

    private DashboardPresence _presence = DashboardPresence.Missing;

    /// <summary>
    /// After Restart SimHub: <see langword="true"/> when SimHub is restarting, <see langword="false"/> when it cannot be
    /// asked to; <see langword="null"/> before.
    /// </summary>
    private bool? _restarting;

    /// <summary>
    /// Initializes a new instance of the <see cref="DashboardUpdates"/> class.
    /// </summary>
    /// <param name="panel">The panel under UPDATES, after the add-ons.</param>
    /// <param name="barPanel">The panel on the bar above the tabs, after the add-ons' notices.</param>
    /// <param name="frame">The style of a notice on the bar (<c>UpdateNoticeFrame</c>).</param>
    /// <param name="model">The page's model.</param>
    public DashboardUpdates(StackPanel panel, StackPanel barPanel, Style frame, SettingsPageModel model)
    {
        _panel = panel;
        _barPanel = barPanel;
        _model = model;
        _name = model.DashboardUpdater?.Product.Name ?? DashboardProduct.TruckerInformation.Name;
        _cardInstall = Primary("Install " + _name);

        // the block: two rows on the left (it has no settings of its own), the notice in a column on its right (ADR-0010)
        var rows = new Grid { VerticalAlignment = VerticalAlignment.Top };
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(248) });
        // the value column widens past 200 px when the Backups row needs it, as SystemInfo's System Monitor block
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 200 });
        rows.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        rows.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        rows.Children.Add(new TextBlock { Text = "Update settings", VerticalAlignment = VerticalAlignment.Center });
        var same = new TextBlock
        {
            Text = "Same as Truck Simulator",
            Opacity = 0.7,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Checked when Truck Simulator checks (when this page opens, or Check now), on its update channel. "
                + "An update replaces the dashboard's folder in SimHub; the copy you had is kept as a zip next to it.",
        };
        Grid.SetColumn(same, 1);
        rows.Children.Add(same);

        // backups (ADR-0013): the zips updates and restores keep; a table to restore or delete each, Delete all
        var backupsLabel = new TextBlock
        {
            Text = "Backups",
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Each update or restore keeps the dashboard you had as a zip next to it in SimHub's DashTemplates folder ("
                + _name + "_<date>_<time>.zip). Restore puts one back (the one you have is kept as a backup first); "
                + "Delete and Delete all move them to the Recycle Bin. The installed dashboard stays.",
        };
        Grid.SetRow(backupsLabel, 1);
        rows.Children.Add(backupsLabel);
        _backupsToggle.Margin = new Thickness(12, 0, 0, 0);
        _backupsToggle.MinWidth = 70;
        _backupsDeleteAll.Margin = new Thickness(8, 0, 0, 0);
        var backups = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        backups.Children.Add(_backupsText);
        backups.Children.Add(_backupsToggle);
        backups.Children.Add(_backupsDeleteAll);
        Grid.SetRow(backups, 1);
        Grid.SetColumn(backups, 1);
        rows.Children.Add(backups);

        _blockLink = LinkBlock(_blockLinkText);
        _blockButtons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        _blockButtons.Children.Add(_blockInstall);
        _blockButtons.Children.Add(_blockRestart);
        _blockButtons.Children.Add(_blockLink);
        var notice = new StackPanel { Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        notice.Children.Add(_blockText);
        notice.Children.Add(_blockButtons);
        Grid.SetColumn(notice, 1);
        _blockNotice = notice;
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(rows);
        content.Children.Add(notice);
        _backupsPanel.Children.Add(_backupsTable);
        _backupsPanel.Children.Add(_backupsMessage);
        var block = new StackPanel();
        block.Children.Add(content);
        block.Children.Add(_backupsPanel);
        _block = new SHSubSection { Title = _name, Content = block };

        // the install card, as Navigation Dash's
        var about = new Hyperlink(new Run("About " + _name));
        about.Click += (_, _) => Open(AboutPage);
        var cardButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        cardButtons.Children.Add(_cardInstall);
        cardButtons.Children.Add(_notNow);
        cardButtons.Children.Add(new TextBlock(about) { VerticalAlignment = VerticalAlignment.Center });
        var card = new StackPanel();
        card.Children.Add(_cardText);
        card.Children.Add(cardButtons);
        _card = new SHSubSection { Title = _name, Content = card };

        _linked = new SHSubSection { Title = _name, Content = _linkedText };

        // the bar: the layout of this plugin's notice (ADR-0010)
        _barLink = LinkBlock(_barLinkText);
        _barLink.Margin = new Thickness(0, 2, 0, 0);
        var barButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _barInstall.Margin = new Thickness(12, 0, 0, 0);
        _barRestart.Margin = new Thickness(12, 0, 0, 0);
        barButtons.Children.Add(_barInstall);
        barButtons.Children.Add(_barRestart);
        DockPanel.SetDock(barButtons, Dock.Right);
        var barText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        barText.Children.Add(_barText);
        barText.Children.Add(_barLink);
        var bar = new DockPanel();
        bar.Children.Add(barButtons);
        bar.Children.Add(barText);
        _bar = new Border { Style = frame, Child = bar, Visibility = Visibility.Collapsed };
        _barPanel.Children.Add(_bar);

        _blockInstall.Click += (_, _) => Install();
        _barInstall.Click += (_, _) => Install();
        _cardInstall.Click += (_, _) => Install();
        _blockRestart.Click += (_, _) => Restart();
        _backupsToggle.Click += (_, _) =>
        {
            _model.Settings.TruckerInformationBackupsShown = !_model.Settings.TruckerInformationBackupsShown;
            Show();
        };
        _backupsDeleteAll.Click += (_, _) => DeleteBackups(_backups);
        _barRestart.Click += (_, _) => Restart();
        _notNow.Click += (_, _) =>
        {
            _model.Settings.SuggestTruckerInformation = false;
            Show();
        };
    }

    /// <summary>Starts following the updater while the page is shown.</summary>
    public void Attach()
    {
        if (_model.DashboardUpdater is { } updater)
        {
            updater.StatusChanged -= OnStatusChanged;
            updater.StatusChanged += OnStatusChanged;
        }

        Sync();
    }

    /// <summary>Stops following the updater; it lives for the SimHub session, the page does not.</summary>
    public void Detach()
    {
        if (_model.DashboardUpdater is { } updater)
        {
            updater.StatusChanged -= OnStatusChanged;
        }
    }

    /// <summary>
    /// Reads the dashboard's folder again (the user may install, remove or edit it while the page is open) and shows the
    /// result. Runs on the page's UI thread.
    /// </summary>
    public void Sync()
    {
        if (_model.DashboardUpdater is { } updater)
        {
            _presence = updater.Presence();
            _backups = DashboardBackups.Find(updater.TemplatesFolder, updater.Product);
            _backupsMessage.Text = "";
        }

        Show();
    }

    /// <summary>
    /// The check when the page opens, with this plugin's (docs/adr/ADR-0009): once per SimHub session, when the setting is
    /// on; not for a linked folder, nor for a missing dashboard the user said "Not now" to.
    /// </summary>
    public void CheckOnOpen()
    {
        if (_model.Settings.CheckForUpdates && _model.DashboardUpdater is { Status.Stage: UpdateStage.Idle })
        {
            Check(manual: false);
        }
    }

    /// <summary>The check Check now asks for.</summary>
    public void CheckNow() => Check(manual: true);

    /// <summary>
    /// Checks again on the new channel when this session already has a result from the other one, as this plugin's block
    /// does.
    /// </summary>
    /// <param name="channel">The new channel.</param>
    public void ChannelChanged(UpdateChannel channel)
    {
        if (_model.DashboardUpdater?.Status is { Stage: UpdateStage.UpToDate or UpdateStage.Available or UpdateStage.CheckFailed or UpdateStage.InstallFailed } status
            && status.Channel != channel)
        {
            Check(manual: true);
        }
    }

    private void Check(bool manual)
    {
        _presence = _model.DashboardUpdater?.Presence() ?? DashboardPresence.Missing;
        if (_model.DashboardUpdater is not { } updater
            || _presence.Kind == DashboardPresenceKind.Linked
            || _presence.Kind == DashboardPresenceKind.Missing && !_model.Settings.SuggestTruckerInformation)
        {
            return;
        }

        var channel = _model.Settings.UpdateChannel;
        RunStep(() => updater.CheckAsync(channel, manual));
    }

    private void Install()
    {
        if (_model.DashboardUpdater is { } updater)
        {
            var channel = _model.Settings.UpdateChannel;
            RunStep(() => updater.InstallAsync(channel));
        }
    }

    /// <summary>
    /// Moves backups to the Recycle Bin (ADR-0013, backups); a backup Windows cannot move stays, and why shows on a line
    /// under the table and in SimHub's log.
    /// </summary>
    /// <param name="backups">The backups: one row's, or all.</param>
    private void DeleteBackups(IReadOnlyList<DashboardBackup> backups)
    {
        if (_model.DashboardUpdater is null || backups.Count == 0)
        {
            return;
        }

        var result = DashboardBackups.Delete(backups, RecycleBin.Send);
        var line = $"DevDogs.TruckSimulator: {_name}: {result.Deleted} backups moved to the Recycle Bin";
        if (result.Kept > 0)
        {
            SimHub.Logging.Current.Warn($"{line}; {result.Kept} kept ({result.Error})");
        }
        else
        {
            SimHub.Logging.Current.Info(line);
        }

        Sync();
        if (result.Error is { } error)
        {
            _backupsMessage.Text = $"Could not move {result.Kept} of {backups.Count} to the Recycle Bin: {error.TrimEnd('.')}.";
        }
    }

    /// <summary>
    /// Puts a backup back in place of the installed dashboard, off the UI thread (ADR-0013, backups); the block's notice
    /// says how it went.
    /// </summary>
    /// <param name="backup">The backup.</param>
    private void RestoreBackup(DashboardBackup backup)
    {
        if (_model.DashboardUpdater is { } updater)
        {
            RunStep(() => Task.Run(() => updater.Restore(backup)));
        }
    }

    private void Restart()
    {
        _restarting = _model.RestartSimHub();
        Show();
    }

    private void OnStatusChanged(object? sender, EventArgs e) => _panel.Dispatcher.BeginInvoke(new Action(Sync));

    /// <summary>Lays out the block, card or line under UPDATES and the notice on the bar for the current state.</summary>
    private void Show()
    {
        var status = _model.DashboardUpdater?.Status;
        var current = status is not null && DashboardNotice.IsCurrent(status, _presence);
        UIElement? element = _presence.Kind switch
        {
            _ when _model.DashboardUpdater is null => null,
            DashboardPresenceKind.Linked => ShowLinked(),
            DashboardPresenceKind.Installed => ShowBlock(current ? status : null),
            _ when status is { Stage: UpdateStage.Installing or UpdateStage.InstallFailed } || _model.Settings.SuggestTruckerInformation => ShowCard(status!),
            _ => null,
        };

        if (_panel.Children.Count != (element is null ? 0 : 1) || element is not null && !ReferenceEquals(_panel.Children[0], element))
        {
            _panel.Children.Clear();
            if (element is not null)
            {
                _panel.Children.Add(element);
            }
        }

        ShowBar(current && status is not null && DashboardNotice.OnBar(status) ? status : null);
    }

    private UIElement ShowLinked()
    {
        _linked.Title = Title();
        _linkedText.Text = "SimHub's folder for this dashboard links to another folder (a development copy), so it is not installed or updated from here.";
        return _linked;
    }

    private UIElement ShowBlock(DashboardStatus? status)
    {
        _block.Title = Title();
        ShowBackups();
        var text = status is null ? null : Text(status, null);
        _blockNotice.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        _blockText.Text = text ?? "";
        var buttons = Buttons(status, _blockInstall, _blockRestart, _blockLink, _blockLinkText);
        _blockButtons.Visibility = buttons ? Visibility.Visible : Visibility.Collapsed;
        return _block;
    }

    /// <summary>
    /// Lays out the Backups row and, when shown, the table: one row per backup, newest first, with Restore and Delete;
    /// every button greyed while a check, an install or a restore runs (an install writes a new backup).
    /// </summary>
    private void ShowBackups()
    {
        var any = _backups.Count > 0;
        var shown = any && _model.Settings.TruckerInformationBackupsShown;
        var idle = _model.DashboardUpdater?.Status.Stage is not (UpdateStage.Checking or UpdateStage.Installing);
        _backupsText.Text = DashboardBackups.Summary(_backups);
        _backupsToggle.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _backupsToggle.Content = shown ? "Hide" : "Show";
        _backupsDeleteAll.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _backupsDeleteAll.IsEnabled = idle;
        _backupsTable.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        _backupsMessage.Visibility = _backupsMessage.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        _backupsTable.Children.Clear();
        _backupsTable.RowDefinitions.Clear();
        if (!shown)
        {
            return;
        }

        if (_backupsTable.ColumnDefinitions.Count == 0)
        {
            foreach (var width in new[] { 248.0, 180, 100 })
            {
                _backupsTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
            }

            _backupsTable.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        AddCells(28, 0.7, "Version", "Backed up", "Size", "");
        foreach (var backup in _backups)
        {
            var version = backup.Version?.ToString() ?? "unknown";
            if (backup.Version is not null && string.Equals(version, _presence.Version?.ToString(), StringComparison.Ordinal))
            {
                version += " (the installed version)";
            }

            AddCells(36, 1, version, DashboardBackups.When(backup.Time), DashboardBackups.Size(backup.Size), "");

            var restore = Secondary("Restore");
            restore.MinWidth = 80;
            restore.IsEnabled = idle;
            restore.ToolTip = "Puts this backup in place of the installed dashboard; the one you have is kept as a backup first.";
            restore.Click += (_, _) => RestoreBackup(backup);
            var delete = new Hyperlink(new Run("Delete")) { IsEnabled = idle, ToolTip = "Moves this backup to the Recycle Bin." };
            delete.Click += (_, _) => DeleteBackups([backup]);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            actions.Children.Add(restore);
            actions.Children.Add(new TextBlock(delete) { VerticalAlignment = VerticalAlignment.Center });
            Grid.SetRow(actions, _backupsTable.RowDefinitions.Count - 1);
            Grid.SetColumn(actions, 3);
            _backupsTable.Children.Add(actions);
        }
    }

    /// <summary>Adds a row of text cells to the backups table.</summary>
    private void AddCells(double height, double opacity, params string[] cells)
    {
        _backupsTable.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });
        for (var column = 0; column < cells.Length; column++)
        {
            if (cells[column].Length == 0)
            {
                continue;
            }

            var cell = new TextBlock { Text = cells[column], Opacity = opacity, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(cell, _backupsTable.RowDefinitions.Count - 1);
            Grid.SetColumn(cell, column);
            _backupsTable.Children.Add(cell);
        }
    }

    private UIElement ShowCard(DashboardStatus status)
    {
        var name = status.Release is { } release ? $"{_name} {(release.Version.IsPreRelease ? "pre-release " : "")}{release.Version}" : _name;
        _cardText.Text = status.Stage switch
        {
            UpdateStage.Installing => $"Installing {name}...",
            UpdateStage.InstallFailed => $"Could not install {_name}: {(status.Error ?? "unknown error").TrimEnd('.')}. You can download it from its page instead.",
            _ => "A SimHub dashboard made for this plugin: truck, job, fuel, air and lights at a glance for ETS2 and ATS, in the "
                + "game's own units and currency. Installs into SimHub's dashboards from the DevDogs.TruckSimulator packages "
                + "page on GitHub; no restart needed.",
        };
        _cardInstall.Visibility = status.Stage == UpdateStage.Installing ? Visibility.Collapsed : Visibility.Visible;
        _cardInstall.Content = status.Stage == UpdateStage.InstallFailed ? "Try again" : "Install " + _name;
        _notNow.Visibility = status.Stage is UpdateStage.Installing or UpdateStage.InstallFailed ? Visibility.Collapsed : Visibility.Visible;
        return _card;
    }

    private void ShowBar(DashboardStatus? status)
    {
        if (status is null)
        {
            _bar.Visibility = Visibility.Collapsed;
            return;
        }

        _barText.Text = Text(status, _name) ?? "";
        Buttons(status, _barInstall, _barRestart, _barLink, _barLinkText);
        _bar.Visibility = Visibility.Visible;
    }

    /// <summary>Shows the buttons and link that fit a status; returns whether any shows.</summary>
    private bool Buttons(DashboardStatus? status, Button install, Button restart, TextBlock link, Run linkText)
    {
        var installable = status is { Stage: UpdateStage.InstallFailed, Restored: null }
            || status is { Stage: UpdateStage.Available, Release.DownloadUrl: not null };
        install.Visibility = installable ? Visibility.Visible : Visibility.Collapsed;

        var needsRestart = status is not null && DashboardNotice.NeedsRestart(status);
        restart.Visibility = needsRestart ? Visibility.Visible : Visibility.Collapsed;
        restart.IsEnabled = _restarting is null;

        var page = status?.Release?.PageUrl;
        var showLink = page is not null && status!.Stage is UpdateStage.Available or UpdateStage.Installing or UpdateStage.Installed or UpdateStage.InstallFailed;
        link.Visibility = showLink ? Visibility.Visible : Visibility.Collapsed;
        link.Tag = page;
        linkText.Text = status?.Stage == UpdateStage.InstallFailed || status?.Release?.CannotInstallReason is not null ? "Release page" : "What's new";
        return installable || needsRestart || showLink;
    }

    /// <summary>The notice; after Restart SimHub, what happened.</summary>
    private string? Text(DashboardStatus status, string? product)
    {
        if (!DashboardNotice.NeedsRestart(status) || _restarting is not { } restarting)
        {
            return DashboardNotice.Text(status, product);
        }

        return restarting
            ? "Restarting SimHub..."
            : "This SimHub cannot be restarted by a plugin. To load the dashboard's fonts, right-click the SimHub icon next to the clock, choose Exit, then start SimHub again.";
    }

    /// <summary>The block's title: the dashboard's name and installed version, as the other blocks.</summary>
    private string Title() => _presence.Version is { } version ? $"{_name} {version}" : _name;

    private static TextBlock LinkBlock(Run text)
    {
        var block = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var link = new Hyperlink(text);
        link.Click += (_, _) =>
        {
            if (block.Tag is Uri page)
            {
                Open(page.AbsoluteUri);
            }
        };
        block.Inlines.Add(link);
        return block;
    }

    private static SHButtonPrimary Primary(string text) => new() { Content = text, MinWidth = 90, Margin = new Thickness(0, 0, 12, 0) };

    private static SHButtonSecondary Secondary(string text) => new() { Content = text, MinWidth = 90, Margin = new Thickness(0, 0, 12, 0) };

    /// <summary>Runs a check or install off the UI thread; the updater reports expected failures in its status.</summary>
    private static void RunStep(Func<Task> step) => Task.Run(async () =>
    {
        try
        {
            await step().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SimHub.Logging.Current.Error("DevDogs.TruckSimulator: dashboard update failed", ex);
        }
    });

    private static void Open(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // no browser registered: nothing to do
        }
    }
}
