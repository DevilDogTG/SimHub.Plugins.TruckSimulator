using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Diagnostics;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Steering;
using DevDogs.TruckSimulator.Core.Updates;
using DevDogs.TruckSimulator.Telemetry;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// The plugin's page in SimHub: settings, the live telemetry view and recording controls.
/// Settings controls bind directly to the settings object the sections read, so changes apply
/// immediately.
/// </summary>
public partial class SettingsControl : UserControl
{
    /// <summary>This plugin's name in its notice on the bar above the tabs, which holds other plugins' notices too.</summary>
    private const string BarName = "Truck Simulator";

    /// <summary>The choices of the "Automatic high beams" setting, in display order.</summary>
    private static readonly SettingOption<AutoHighBeamMode>[] AutoHighBeamOptions =
    [
        new(AutoHighBeamMode.AutoDetect, "Auto-detect"),
        new(AutoHighBeamMode.AlwaysOn, "Always on"),
        new(AutoHighBeamMode.AlwaysOff, "Always off"),
    ];

    /// <summary>The choices of the "Units" setting, in display order.</summary>
    private static readonly SettingOption<UnitsMode>[] UnitsOptions =
    [
        new(UnitsMode.AutoDetect, "Auto-detect"),
        new(UnitsMode.Europe, "Europe (metric)"),
        new(UnitsMode.Uk, "UK"),
        new(UnitsMode.Usa, "USA"),
    ];

    /// <summary>The choices of the "Update channel" setting, in display order.</summary>
    private static readonly SettingOption<UpdateChannel>[] UpdateChannelOptions =
    [
        new(UpdateChannel.Stable, "Stable"),
        new(UpdateChannel.PreRelease, "Pre-release"),
    ];

    /// <summary>
    /// The text colour of the wheel base status while AZOM has the base connected: the green of the update notice frame.
    /// </summary>
    private static readonly SolidColorBrush ConnectedBrush = new(Color.FromRgb(0x51, 0xD3, 0x66));

    private readonly SettingsPageModel _model;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly ObservableCollection<LiveRow> _inputs = [];
    private readonly ObservableCollection<LiveRow> _outputs = [];
    private readonly Dictionary<string, LiveRow> _inputsByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LiveRow> _outputsByName = new(StringComparer.Ordinal);
    private int _recordingStatusCountdown;
    private readonly AddOnTabs _addOns;
    private readonly AddOnUpdates _addOnUpdates;
    private readonly AddOnNotices _addOnNotices;
    private readonly DashboardUpdates _dashboardUpdates;
    private readonly RadarDataCard _radarData;
    private readonly CompanyDataCard _companyData;
    private int _addOnCountdown;
    private int _wheelBaseCountdown;
    private long _airTanksShown = -1; // the memory's version the air tank row shows
    private bool _wheelBaseFailed;

    /// <summary>
    /// After Restart SimHub: <see langword="true"/> when SimHub is restarting, <see langword="false"/> when it cannot be
    /// asked to; <see langword="null"/> before.
    /// </summary>
    private bool? _restarting;

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsControl"/> class.
    /// </summary>
    /// <param name="model">What the page shows and controls.</param>
    internal SettingsControl(SettingsPageModel model)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        VersionText.Text = AddOnVersions.Line(model.Version, []);
        UpdatesBlock.Title = "Truck Simulator " + model.Version;

        AutoHighBeamBox.ItemsSource = AutoHighBeamOptions;
        UnitsBox.ItemsSource = UnitsOptions;
        UpdateChannelBox.ItemsSource = UpdateChannelOptions;
        InputsGrid.ItemsSource = _inputs;
        OutputsGrid.ItemsSource = _outputs;
        CollectionViewSource.GetDefaultView(_inputs).Filter = MatchesFilter;
        CollectionViewSource.GetDefaultView(_outputs).Filter = MatchesFilter;

        _addOns = new AddOnTabs(Tabs);
        _addOnUpdates = new AddOnUpdates(AddOnUpdatesPanel, model);
        _addOnNotices = new AddOnNotices(AddOnNoticesPanel, (Style)FindResource("UpdateNoticeFrame"));
        _dashboardUpdates = new DashboardUpdates(DashboardUpdatesPanel, DashboardNoticePanel, (Style)FindResource("UpdateNoticeFrame"), model);
        _radarData = new RadarDataCard(RadarDataPanel, model);
        _companyData = new CompanyDataCard(RadarDataPanel, model);
        _timer.Tick += (_, _) => OnTimer();
    }

    /// <summary>
    /// Starts the refresh timer while the page is shown.
    /// </summary>
    /// <param name="sender">The control.</param>
    /// <param name="e">The event data.</param>
    private void UserControl_Loaded(
        object sender,
        RoutedEventArgs e)
    {
        RefreshRecordingStatus();
        RefreshWheelBase();
        RefreshAirTanks();
        AtsCarsSummary.Text = WheelBaseStatus.AtsCarListSummary(_model.Settings.WheelAtsCarList);
        _addOnUpdates.Attach();
        _dashboardUpdates.Attach();
        SyncAddOns();
        _radarData.Attach();
        _companyData.Attach();
        _timer.Start();

        if (_model.Updater is { } updater)
        {
            updater.StatusChanged -= Updater_StatusChanged;
            updater.StatusChanged += Updater_StatusChanged;
            if (_model.Settings.CheckForUpdates && updater.Status.Stage == UpdateStage.Idle)
            {
                RunUpdate(() => updater.CheckAsync(_model.Settings.UpdateChannel, manual: false));
            }
        }

        // the dashboard follows this plugin's update settings (docs/adr/ADR-0013)
        _dashboardUpdates.CheckOnOpen();
        ShowUpdate();
    }

    /// <summary>
    /// Stops refreshing and stops live capture when the page is left; the live view is not persisted.
    /// </summary>
    /// <param name="sender">The control.</param>
    /// <param name="e">The event data.</param>
    private void UserControl_Unloaded(
        object sender,
        RoutedEventArgs e)
    {
        _timer.Stop();
        LiveSwitch.IsChecked = false;
        _addOnUpdates.Detach();
        _dashboardUpdates.Detach();
        _radarData.Detach();
        _companyData.Detach();

        // The updater lives for the whole SimHub session; this page does not.
        if (_model.Updater is { } updater)
        {
            updater.StatusChanged -= Updater_StatusChanged;
        }
    }

    /// <summary>
    /// Shows the updater's new status; it may change on any thread.
    /// </summary>
    /// <param name="sender">The updater.</param>
    /// <param name="e">The event data.</param>
    private void Updater_StatusChanged(
        object? sender,
        EventArgs e) => Dispatcher.BeginInvoke(new Action(ShowUpdate));

    /// <summary>
    /// Shows the update notice twice, with the buttons and link that fit it: under the version line, seen from every tab
    /// (docs/adr/ADR-0009), and in this plugin's block under UPDATES, as the add-ons show theirs (ADR-0010).
    /// </summary>
    private void ShowUpdate()
    {
        if (_model.Updater is not { } updater)
        {
            UpdatePanel.Visibility = Visibility.Collapsed;
            BlockUpdateText.Text = "Updates cannot be checked from here (this build's version or folder is unknown).";
            BlockNoticePanel.Visibility = Visibility.Visible;
            BlockButtons.Visibility = Visibility.Collapsed;
            CheckNowButton.IsEnabled = false;
            return;
        }

        var status = updater.Status;
        // the bar holds other plugins' notices too (ADR-0010), so there the text names this plugin; the block's title does
        var barText = NoticeText(status, BarName);
        var text = NoticeText(status, null);
        var shown = text is null ? Visibility.Collapsed : Visibility.Visible;
        UpdatePanel.Visibility = shown;
        BlockNoticePanel.Visibility = shown;
        UpdateText.Text = barText ?? "";
        BlockUpdateText.Text = text ?? "";

        var installable = status.Stage is (UpdateStage.Available or UpdateStage.InstallFailed) && status.CannotInstallReason is null;
        var install = installable ? Visibility.Visible : Visibility.Collapsed;
        var restart = status.Stage == UpdateStage.Installed ? Visibility.Visible : Visibility.Collapsed;
        InstallButton.Visibility = install;
        BlockInstallButton.Visibility = install;
        RestartButton.Visibility = restart;
        BlockRestartButton.Visibility = restart;
        RestartButton.IsEnabled = _restarting is null;
        BlockRestartButton.IsEnabled = _restarting is null;

        var showLink = status.Release?.PageUrl is not null
            && status.Stage is UpdateStage.Available or UpdateStage.Installing or UpdateStage.Installed or UpdateStage.InstallFailed;
        var link = showLink ? Visibility.Visible : Visibility.Collapsed;
        var linkText = status.Stage == UpdateStage.InstallFailed || status.CannotInstallReason is not null ? "Release page" : "What's new";
        ReleaseLinkBlock.Visibility = link;
        BlockReleaseLinkBlock.Visibility = link;
        ReleaseLinkText.Text = linkText;
        BlockReleaseLinkText.Text = linkText;
        BlockButtons.Visibility = installable || showLink || status.Stage == UpdateStage.Installed ? Visibility.Visible : Visibility.Collapsed;

        CheckNowButton.IsEnabled = status.Stage is not (UpdateStage.Checking or UpdateStage.Installing or UpdateStage.Installed);
    }

    /// <summary>
    /// Reads the update channel now, whatever the setting says, for this plugin and the dashboard (docs/adr/ADR-0013).
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The event data.</param>
    private void CheckNowButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_model.Updater is { } updater)
        {
            RunUpdate(() => updater.CheckAsync(_model.Settings.UpdateChannel, manual: true));
        }

        _dashboardUpdates.CheckNow();
    }

    /// <summary>
    /// Checks again on the new channel when this session already has a result from the other one, so the notice always
    /// matches the setting. Before any check nothing runs: Check now (or the next automatic check) uses the new channel.
    /// </summary>
    /// <param name="sender">The channel box.</param>
    /// <param name="e">The event data.</param>
    private void UpdateChannelBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (IsLoaded && UpdateChannelBox.SelectedValue is UpdateChannel selected)
        {
            _dashboardUpdates.ChannelChanged(selected);
        }

        if (IsLoaded
            && _model.Updater is { } updater
            && UpdateChannelBox.SelectedValue is UpdateChannel channel
            && updater.Status is { Stage: UpdateStage.UpToDate or UpdateStage.Available or UpdateStage.CheckFailed or UpdateStage.InstallFailed } status
            && status.Channel != channel)
        {
            RunUpdate(() => updater.CheckAsync(channel, manual: true));
        }
    }

    /// <summary>
    /// Downloads and installs the newer release.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The event data.</param>
    private void InstallButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_model.Updater is { } updater)
        {
            RunUpdate(() => updater.InstallAsync());
        }
    }

    /// <summary>
    /// Restarts SimHub so it loads the installed release, or says how to when this SimHub cannot be asked.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The event data.</param>
    private void RestartButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        _restarting = _model.RestartSimHub();
        ShowUpdate();
    }

    /// <summary>
    /// The update notice, or <see langword="null"/> when there is nothing to say; after Restart SimHub, what happened.
    /// </summary>
    /// <param name="status">The update status.</param>
    /// <param name="product">The plugin's name where the notice must name it (the bar), or <see langword="null"/>.</param>
    /// <returns>The text.</returns>
    private string? NoticeText(
        UpdateStatus status,
        string? product)
    {
        if (status.Stage != UpdateStage.Installed || _restarting is not { } restarting)
        {
            return UpdateNotice.Text(status, product);
        }

        var name = status.Release is { } release ? UpdateNotice.Name(release, product) : (product ?? "the new version");
        return restarting
            ? "Restarting SimHub..."
            : $"This SimHub cannot be restarted by a plugin. To start using {name}, right-click the SimHub icon next to the clock, choose Exit, then start SimHub again.";
    }

    /// <summary>
    /// Opens the release page (notes and downloads) in the browser.
    /// </summary>
    /// <param name="sender">The link.</param>
    /// <param name="e">The event data.</param>
    private void ReleaseLink_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_model.Updater?.Status.Release?.PageUrl is not { } page)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // no browser registered: nothing to do
        }
    }

    /// <summary>
    /// Runs an update step without blocking the page; the updater reports expected failures in its status, anything
    /// else goes to SimHub's log.
    /// </summary>
    /// <param name="step">The step.</param>
    private static async void RunUpdate(Func<Task> step)
    {
        try
        {
            await step().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            SimHub.Logging.Current.Error("DevDogs.TruckSimulator: update failed", ex);
        }
    }

    /// <summary>
    /// Refreshes the live view (5 times a second) while its tab is open and switched on, and the
    /// recording status twice a second.
    /// </summary>
    private void OnTimer()
    {
        if (LiveTab.IsSelected && LiveSwitch.IsChecked == true)
        {
            RefreshLive();
        }

        if (--_recordingStatusCountdown <= 0)
        {
            _recordingStatusCountdown = 2;
            RefreshRecordingStatus();
        }

        if (--_addOnCountdown <= 0)
        {
            _addOnCountdown = 10; // every 2 s: an add-on can register after the page was built
            SyncAddOns();
        }

        if (--_wheelBaseCountdown <= 0)
        {
            _wheelBaseCountdown = 5; // once a second
            RefreshWheelBase();
            RefreshAirTanks();
        }

        _radarData.Tick();
        _companyData.Tick();
    }

    /// <summary>
    /// Shows AZOM's and the wheel base's status beside "Control through" and marks the column of the set in use "now"
    /// (docs/adr/ADR-0016). Logs a failure once instead of throwing into SimHub's dispatcher.
    /// </summary>
    private void RefreshWheelBase()
    {
        WheelBaseStatus status;
        try
        {
            status = _model.WheelBase();
        }
        catch (Exception ex)
        {
            if (!_wheelBaseFailed)
            {
                _wheelBaseFailed = true;
                SimHub.Logging.Current.Warn("DevDogs.TruckSimulator: wheel base status: " + ex.Message);
            }

            return;
        }

        WheelBaseStatusText.Text = status.Text;
        if (status.Connected)
        {
            WheelBaseStatusText.Foreground = ConnectedBrush;
            WheelBaseStatusText.Opacity = 1;
        }
        else
        {
            WheelBaseStatusText.ClearValue(TextBlock.ForegroundProperty);
            WheelBaseStatusText.Opacity = 0.7;
        }

        MarkNow(Ets2TrucksHeader, "ETS2 trucks", status.Column == WheelBaseStatus.Ets2TrucksColumn);
        MarkNow(AtsTrucksHeader, "ATS trucks", status.Column == WheelBaseStatus.AtsTrucksColumn);
        MarkNow(AtsCarsHeader, "ATS cars", status.Column == WheelBaseStatus.AtsCarsColumn);
    }

    /// <summary>
    /// Marks a column header of the wheel base table as the set in use, or not.
    /// </summary>
    /// <param name="header">The header.</param>
    /// <param name="name">The column's name.</param>
    /// <param name="now"><see langword="true"/> when the column's set is in use.</param>
    private static void MarkNow(
        TextBlock header,
        string name,
        bool now)
    {
        header.Text = now ? name + " · now" : name;
        header.Opacity = now ? 1 : 0.7;
        header.FontWeight = now ? FontWeights.SemiBold : FontWeights.Normal;
    }

    /// <summary>
    /// Shows how many air tanks are learned, with every value in the tooltip (docs/adr/ADR-0017), when they changed.
    /// </summary>
    private void RefreshAirTanks()
    {
        var memory = _model.AirTanks;
        var version = memory.Version;
        if (version == _airTanksShown)
        {
            return;
        }

        _airTanksShown = version;
        AirTanksSummary.Text = AirTankText.Summary(memory);
        AirTanksSummary.ToolTip = AirTankText.Details(memory);
        ForgetAirTanksButton.IsEnabled = memory.Entries().Count > 0;
    }

    /// <summary>
    /// Forgets every learned air tank: each model starts again from the game's tank.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The event data.</param>
    private void ForgetAirTanksButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        _model.ForgetAirTanks();
        RefreshAirTanks();
    }

    /// <summary>
    /// Opens or closes the ATS car list box; the summary line stays.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The event data.</param>
    private void AtsCarsEditButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        var open = AtsCarsBox.Visibility != Visibility.Visible;
        AtsCarsBox.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        AtsCarsEditButton.Content = open ? "Done" : "Edit list";
        if (open)
        {
            AtsCarsBox.Focus();
            AtsCarsBox.CaretIndex = AtsCarsBox.Text.Length;
        }
    }

    /// <summary>
    /// Keeps the ATS car list's summary in step with the box while it is edited.
    /// </summary>
    /// <param name="sender">The box.</param>
    /// <param name="e">The event data.</param>
    private void AtsCarsBox_TextChanged(
        object sender,
        TextChangedEventArgs e) =>
        AtsCarsSummary.Text = WheelBaseStatus.AtsCarListSummary(AtsCarsBox.Text);

    /// <summary>
    /// Brings the add-on tabs in step with the slot and names the add-ons, with their versions, on the version line.
    /// </summary>
    private void SyncAddOns()
    {
        var addOns = _addOns.Sync();
        _addOnUpdates.Sync(addOns);
        _addOnNotices.Sync(addOns);
        _dashboardUpdates.Sync();
        var line = AddOnVersions.Line(_model.Version, addOns);
        if (VersionText.Text != line)
        {
            VersionText.Text = line;
        }
    }

    /// <summary>
    /// Turns live capture on or off.
    /// </summary>
    /// <param name="sender">The switch.</param>
    /// <param name="e">The event data.</param>
    private void LiveSwitch_Changed(
        object sender,
        RoutedEventArgs e)
    {
        var on = LiveSwitch.IsChecked == true;
        _model.Monitor.Enabled = on;
        LiveStatusText.Text = on ? "Waiting for the next update..." : "Live values are off.";

        if (on)
        {
            _inputs.Clear();
            _outputs.Clear();
            _inputsByName.Clear();
            _outputsByName.Clear();
            EventsList.Items.Clear();
        }
    }

    /// <summary>
    /// Re-applies the name filter.
    /// </summary>
    /// <param name="sender">The filter box.</param>
    /// <param name="e">The event data.</param>
    private void FilterBox_TextChanged(
        object sender,
        TextChangedEventArgs e)
    {
        CollectionViewSource.GetDefaultView(_inputs).Refresh();
        CollectionViewSource.GetDefaultView(_outputs).Refresh();
    }

    /// <summary>
    /// Whether a row matches the filter text, by name or source.
    /// </summary>
    /// <param name="item">The row.</param>
    /// <returns><see langword="true"/> when the row should be shown.</returns>
    private bool MatchesFilter(object item)
    {
        var filter = FilterBox.Text.Trim();
        return filter.Length == 0
            || item is LiveRow row
                && (row.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                    || row.Source.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    /// <summary>
    /// Shows the latest captured values.
    /// </summary>
    private void RefreshLive()
    {
        var view = _model.Monitor.Capture();

        LiveStatusText.Text = DescribeStatus(view);

        if (view.Telemetry is not null)
        {
            foreach (var field in SnapshotFields.Flatten(view.Telemetry))
            {
                Row(_inputs, _inputsByName, field.Key, TelemetryReader.Sources.TryGetValue(field.Key, out var source) ? source : "")
                    .Update(field.Value);
            }
        }

        foreach (var output in view.Outputs)
        {
            Row(_outputs, _outputsByName, _model.PropertyPrefix + output.Key, "").Update(output.Value);
        }

        var events = view.Events
            .Select(e => e.At.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + "  " + _model.PropertyPrefix + e.Name)
            .ToList();
        if (!events.SequenceEqual(EventsList.Items.Cast<string>()))
        {
            EventsList.Items.Clear();
            events.ForEach(e => EventsList.Items.Add(e));
        }
    }

    /// <summary>
    /// Describes the game state, and any failing sections, in one line.
    /// </summary>
    /// <param name="view">The captured values.</param>
    /// <returns>The status text.</returns>
    private static string DescribeStatus(LiveTelemetryView view)
    {
        var status = view.Status switch
        {
            null => "Waiting for the next update...",
            { GameRunning: false } => "No game running.",
            { HasTelemetry: false } => $"{view.Status.Game}: running, but no ETS2/ATS telemetry this update.",
            { Paused: true } => $"{view.Status.Game}: paused.",
            _ => $"{view.Status.Game}: running.",
        };

        return view.FailingSections.Count == 0
            ? status
            : status + " Failing sections (see SimHub log): " + string.Join(", ", view.FailingSections);
    }

    /// <summary>
    /// Finds a row by name, adding it when new.
    /// </summary>
    /// <param name="rows">The grid's rows.</param>
    /// <param name="byName">The rows by name.</param>
    /// <param name="name">The row name.</param>
    /// <param name="source">The row's source, used when the row is created.</param>
    /// <returns>The row.</returns>
    private static LiveRow Row(
        ObservableCollection<LiveRow> rows,
        Dictionary<string, LiveRow> byName,
        string name,
        string source)
    {
        if (!byName.TryGetValue(name, out var row))
        {
            row = new LiveRow(name, source);
            byName[name] = row;
            rows.Add(row);
        }

        return row;
    }

    /// <summary>
    /// Copies the selected input's SimHub source to the clipboard.
    /// </summary>
    /// <param name="sender">The menu item.</param>
    /// <param name="e">The event data.</param>
    private void CopyInputSource_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (InputsGrid.SelectedItem is LiveRow { Source.Length: > 0 } row)
        {
            Clipboard.SetText(row.Source);
        }
    }

    /// <summary>
    /// Copies the selected output's full property name to the clipboard.
    /// </summary>
    /// <param name="sender">The menu item.</param>
    /// <param name="e">The event data.</param>
    private void CopyOutputName_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (OutputsGrid.SelectedItem is LiveRow row)
        {
            Clipboard.SetText(row.Name);
        }
    }

    /// <summary>
    /// Starts or stops recording.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The event data.</param>
    private void RecordButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        _model.Recording.Toggle();
        RefreshRecordingStatus();
    }

    /// <summary>
    /// Opens the recordings folder in Explorer.
    /// </summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The event data.</param>
    private void OpenFolderButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        Directory.CreateDirectory(_model.RecordingsFolder);
        Process.Start(new ProcessStartInfo(_model.RecordingsFolder) { UseShellExecute = true });
    }

    /// <summary>
    /// Shows whether a recording is running, where it goes and how much it has written.
    /// </summary>
    private void RefreshRecordingStatus()
    {
        var recording = _model.Recording;
        var recorder = recording.Recorder;
        RecordButton.Content = recording.IsRecording ? "Stop recording" : "Start recording";

        RecordingStatus.Text = recording switch
        {
            { IsWaitingForData: true } => "Waiting for ETS2 or ATS data; the file is created when the first update arrives.",
            _ when recorder.IsRecording => $"Recording {recorder.RecordedTicks:N0} updates to {recording.Location}"
                + (recorder.DroppedTicks > 0 ? $" ({recorder.DroppedTicks:N0} dropped)" : ""),
            { StartError: { } startError } => $"Could not create the recording file: {startError.Message}",
            _ when recorder.LastError is { } error => $"Recording stopped: {error.Message}",
            _ when recording.Location.Length > 0 => $"Last recording: {recorder.RecordedTicks:N0} updates in {recording.Location}",
            _ => $"Not recording. Recordings go to {_model.RecordingsFolder} and only capture while ETS2 or ATS is running.",
        };
    }
}
