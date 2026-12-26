using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// The History tab (docs/adr/ADR-0018): the switch and status of the drive history, the recorded drives with lock and delete, one
/// drive's details and note in a <see cref="DrivePopup"/> over it, and, folded away, the telemetry recording for tests. The disk
/// is read and written on pool threads only.
/// </summary>
public partial class HistoryTab : UserControl
{
    private static readonly TimeSpan RescanInterval = TimeSpan.FromSeconds(30);

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private SettingsPageModel? _model;
    private IReadOnlyList<DriveEntry> _drives = [];
    private IReadOnlyList<DriveEntry> _toDelete = [];
    private IReadOnlyList<HistoryRow> _rows = [];
    private string? _open; // the information file of the drive in the pop-up
    private string? _running;
    private string? _filledRunning;
    private DateTime _scannedAt = DateTime.MinValue;
    private bool _scanning;
    private bool _scanAgain;
    private bool _filling;
    private bool _filled;

    /// <summary>
    /// Initializes a new instance of the <see cref="HistoryTab"/> class; <see cref="Attach"/> gives it something to show.
    /// </summary>
    public HistoryTab()
    {
        InitializeComponent();
        _timer.Tick += (_, _) => Refresh();
        Popup.CloseAsked += ClosePopup;
        Popup.StepAsked += Step;
        Popup.LockAsked += drive => Lock([drive]);
        Popup.DeleteAsked += AskFor;
        Popup.ShowFileAsked += ShowFile;
        Popup.NoteTyped += SaveNote;
    }

    private HistoryPage? History => _model?.History;

    /// <summary>
    /// Gives the tab what it shows and controls.
    /// </summary>
    /// <param name="model">The page's model.</param>
    internal void Attach(SettingsPageModel model)
    {
        _model = model;
        DataContext = model;
    }

    /// <summary>
    /// Shows drives; the page calls it with what the disk has.
    /// </summary>
    /// <param name="drives">The drives, newest first.</param>
    /// <param name="running">The information file of the drive being recorded, or <see langword="null"/>.</param>
    internal void Show(
        IReadOnlyList<DriveEntry> drives,
        string? running)
    {
        // The same drives as before: the table stays as it is, and nothing moves away under the mouse.
        _running = running;
        if (_filled && running == _filledRunning && drives.SequenceEqual(_drives))
        {
            return;
        }

        _drives = drives;
        Fill();
    }

    private static void Start(string file) => Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });

    private static ScrollViewer? ScrollViewerIn(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? ScrollViewerIn(child)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    // The row an event in the table came from; null on a header, and on a button, which does something of its own.
    private static HistoryRow? RowAt(object source)
    {
        for (var at = source as Visual; at is not null and not ButtonBase; at = VisualTreeHelper.GetParent(at) as Visual)
        {
            if (at is DataGridRow row)
            {
                return row.Item as HistoryRow;
            }
        }

        return null;
    }

    private static DriveEntry DriveOf(object button) => ((HistoryRow)((FrameworkElement)button).DataContext).Drive;

    private void UserControl_Loaded(
        object sender,
        RoutedEventArgs e)
    {
        Refresh();
        Rescan();
        _timer.Start();
    }

    private void UserControl_Unloaded(
        object sender,
        RoutedEventArgs e) => _timer.Stop();

    // Twice a second while the tab is shown.
    private void Refresh()
    {
        if (_model is null || History is not { } history)
        {
            return;
        }

        var status = history.Status();
        RecordSwitch.IsChecked = history.Settings.DriveHistoryEnabled;
        StatusText.Text = DriveText.Status(status);
        FolderText.Text = history.Folder;
        FolderText.ToolTip = history.Folder;
        DefaultFolderButton.Visibility = string.IsNullOrWhiteSpace(history.Settings.DriveHistoryFolder) ? Visibility.Collapsed : Visibility.Visible;
        RefreshRecording();

        // A drive began or ended, or its numbers have moved on.
        if (status.InfoPath != _running || DateTime.UtcNow - _scannedAt > RescanInterval)
        {
            _running = status.InfoPath;
            Rescan();
        }
    }

    // Reads the folder on a pool thread; a wish that comes while it reads is done after it.
    private async void Rescan()
    {
        if (History is not { } history)
        {
            return;
        }

        if (_scanning)
        {
            _scanAgain = true;
            return;
        }

        _scanning = true;
        _scannedAt = DateTime.UtcNow;
        try
        {
            do
            {
                _scanAgain = false;
                var folder = history.Folder;
                var drives = await Task.Run(() => history.Store.List(folder));
                Show(drives, history.Status().InfoPath);
            }
            while (_scanAgain);
        }
        catch (Exception ex)
        {
            Say("The drives could not be read: " + ex.Message);
        }
        finally
        {
            _scanning = false;
        }
    }

    // Puts the drives in the table again, with the same ones picked.
    private void Fill()
    {
        var picked = new HashSet<string>(Picked().Select(drive => drive.InfoPath), StringComparer.OrdinalIgnoreCase);
        var inSight = RowsInSight();
        _filled = true;
        _filledRunning = _running;
        _rows = DriveList.Groups(_drives, FilterBox.Text)
            .Select(group => new HistoryGroup(group))
            .SelectMany(group => group.Drives.Select(drive => new HistoryRow(drive, group, DriveList.IsRecording(drive, _running))))
            .ToList();
        _filling = true;
        var view = new ListCollectionView(_rows.ToList());
        view.GroupDescriptions!.Add(new PropertyGroupDescription(nameof(HistoryRow.Group))); // a ListCollectionView can group
        DrivesGrid.ItemsSource = view;
        DrivesGrid.UnselectAll();
        foreach (var row in _rows.Where(row => picked.Contains(row.Drive.InfoPath)))
        {
            DrivesGrid.SelectedItems.Add(row);
        }

        _filling = false;
        var all = $"{DriveText.Count(_drives.Count)}, {DriveText.Size(_drives.Sum(drive => drive.SizeBytes))}";
        SummaryText.Text = _rows.Count == _drives.Count
            ? all
            : $"{DriveText.Count(_rows.Count)} of {all}";
        DrivesGrid.Visibility = _drives.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        HintText.Text = _drives.Count > 0
            ? "Show, a double click or Enter opens a drive. Ctrl or Shift picks several, to lock or delete them together."
            : "No drives yet. Switch Record every drive on and drive for more than a minute.";
        PutBackInSight(inSight);
        ShowPicked();
        ShowOpen();
    }

    // The drives in sight, top first, and how far down each stands; none while the table is at its top, where it stays.
    private List<(string InfoPath, double Top)> RowsInSight()
    {
        if (!DrivesGrid.IsVisible || ScrollViewerIn(DrivesGrid) is not { VerticalOffset: > 0 })
        {
            return [];
        }

        return _rows.Select((row, i) => (row.Drive.InfoPath, Row: DrivesGrid.ItemContainerGenerator.ContainerFromIndex(i) as DataGridRow))
            .Where(at => at.Row is { IsVisible: true })
            .Select(at => (at.InfoPath, Top: TopOf(at.Row!))) // not null: checked in the line above
            .Where(at => at.Top >= 0 && at.Top < DrivesGrid.ActualHeight)
            .ToList();
    }

    private double TopOf(DataGridRow row) => row.TranslatePoint(default, DrivesGrid).Y;

    // By a row and not by the distance scrolled: WPF guesses the height of rows it has not made yet, so a distance is another
    // place after the table was filled again.
    private void PutBackInSight(IReadOnlyList<(string InfoPath, double Top)> before)
    {
        var index = _rows.Select((row, i) => (row.Drive.InfoPath, i)).ToDictionary(at => at.InfoPath, at => at.i);
        if (before.FirstOrDefault(at => index.ContainsKey(at.InfoPath)) is not { InfoPath: { } path, Top: var top })
        {
            return;
        }

        DrivesGrid.UpdateLayout();
        DrivesGrid.ScrollIntoView(_rows[index[path]]);
        DrivesGrid.UpdateLayout();
        if (DrivesGrid.ItemContainerGenerator.ContainerFromIndex(index[path]) is DataGridRow row && ScrollViewerIn(DrivesGrid) is { } table)
        {
            table.ScrollToVerticalOffset(table.VerticalOffset + TopOf(row) - top);
        }
    }

    private IReadOnlyList<DriveEntry> Picked() => DrivesGrid.SelectedItems.OfType<HistoryRow>().Select(row => row.Drive).ToList();

    // One drive has its buttons on its row; several have them beside the filter, in place of the total.
    private void ShowPicked()
    {
        var picked = Picked();
        PickedPanel.Visibility = picked.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        SummaryText.Visibility = picked.Count > 1 ? Visibility.Collapsed : Visibility.Visible;
        PickedText.Text = $"{DriveText.Count(picked.Count)} picked, {DriveText.Size(picked.Sum(drive => drive.SizeBytes))}";
        LockPickedButton.Content = picked.All(drive => drive.Info.Locked) ? "Unlock" : "Lock";
    }

    private void Open(DriveEntry drive)
    {
        _open = drive.InfoPath;
        if (_rows.FirstOrDefault(row => row.Drive.InfoPath == _open) is { } row)
        {
            DrivesGrid.SelectedItem = row;
            DrivesGrid.ScrollIntoView(row);
        }

        ShowOpen();
        Popup.Visibility = Visibility.Visible;
        Popup.Focus();
    }

    // The drive in the pop-up as it is now; a drive that is gone closes it. One whose file was in use as the folder was read is not
    // gone: it is in the next list.
    private void ShowOpen()
    {
        if (_open is null)
        {
            return;
        }

        if (_drives.FirstOrDefault(drive => drive.InfoPath == _open) is not { } drive)
        {
            if (!File.Exists(_open))
            {
                HidePopup();
            }

            return;
        }

        var at = RowOfOpen();
        Popup.Show(
            drive,
            DriveList.IsRecording(drive, _running),
            DriveMods.Compare(drive.Info, DriveMods.Before(_drives, drive)),
            above: at > 0,
            below: at >= 0 && at < _rows.Count - 1);
    }

    private int RowOfOpen() => _rows.Select(row => row.Drive.InfoPath).ToList().IndexOf(_open!); // not null: only asked with a drive open

    private void Step(int by)
    {
        var to = RowOfOpen() + by;
        if (to >= 0 && to < _rows.Count)
        {
            Popup.SaveTypedNote();
            Open(_rows[to].Drive);
        }
    }

    private void ClosePopup()
    {
        Popup.SaveTypedNote();
        HidePopup();
    }

    private void HidePopup()
    {
        _open = null;
        Popup.Visibility = Visibility.Collapsed;
        DrivesGrid.Focus();
    }

    private void Say(string? message)
    {
        MessageText.Text = message ?? "";
        MessageText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        Popup.Say(message);
    }

    // Changes files on a pool thread, says what went wrong, and reads the folder again.
    private async void Change(Func<string?> work)
    {
        try
        {
            Say(await Task.Run(work));
        }
        catch (Exception ex)
        {
            Say(ex.Message);
        }

        Rescan();
    }

    private void AskFor(DriveEntry drive) => Ask($"{DriveList.Truck(drive)}, {DriveList.Date(drive)}", [drive]);

    private void Ask(
        string title,
        IReadOnlyList<DriveEntry> drives)
    {
        var (deletable, question) = DriveList.Deletion(drives, _running);
        _toDelete = deletable;
        Say(null);
        QuestionTitle.Text = title;
        ConfirmText.Text = question;
        ConfirmButton.Visibility = deletable.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.Content = deletable.Count > 0 ? "Cancel" : "Close";
        Question.Visibility = Visibility.Visible;
        CancelButton.Focus();
    }

    private void CloseQuestion()
    {
        _toDelete = [];
        Question.Visibility = Visibility.Collapsed;
        if (_open is null)
        {
            DrivesGrid.Focus();
        }
        else
        {
            Popup.Focus();
        }
    }

    private void Lock(IReadOnlyList<DriveEntry> drives)
    {
        var locked = !drives.All(drive => drive.Info.Locked);
        Change(() =>
        {
            foreach (var drive in drives)
            {
                DriveInfoFile.SetLocked(drive.InfoPath, locked);
            }

            return null;
        });
    }

    private void SaveNote(
        DriveEntry drive,
        string note) =>
        Change(() => DriveInfoFile.SetNote(drive.InfoPath, note) ? null : "The note could not be saved: the file is not a drive any more.");

    private void ShowFile(DriveEntry drive)
    {
        if (File.Exists(drive.InfoPath))
        {
            Process.Start("explorer.exe", $"/select,\"{drive.InfoPath}\"");
        }
    }

    private void RecordSwitch_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (History is not { } history)
        {
            return;
        }

        history.Settings.DriveHistoryEnabled = RecordSwitch.IsChecked == true;
        history.Log("drive history: switched " + (history.Settings.DriveHistoryEnabled ? "on, folder " + history.Folder : "off"));
        history.Save();
        Refresh();
    }

    private void OpenFolder_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (History is not { } history)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(history.Folder);
            Start(history.Folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            Say("The folder cannot be opened: " + ex.Message);
        }
    }

    private void ChangeFolder_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (History is not { } history)
        {
            return;
        }

        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Choose the folder for recorded drives. Drives already recorded stay where they are.",
            SelectedPath = Directory.Exists(history.Folder) ? history.Folder : "",
            ShowNewFolderButton = true,
        };
        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            UseFolder(dialog.SelectedPath);
        }
    }

    private void DefaultFolder_Click(
        object sender,
        RoutedEventArgs e) => UseFolder("");

    // A folder that cannot be written to would cost the next drive, so it is tried first.
    private void UseFolder(string folder)
    {
        if (History is not { } history)
        {
            return;
        }

        var dispatcher = Dispatcher;
        Change(() =>
        {
            if (folder.Length > 0)
            {
                var test = Path.Combine(folder, "ddtruck-" + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    File.WriteAllText(test, "");
                    File.Delete(test);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    return "This folder cannot be used: " + ex.Message;
                }
            }

            dispatcher.Invoke(() =>
            {
                history.Settings.DriveHistoryFolder = folder;
                history.Log("drive history: folder is now " + history.Folder);
                history.Save();
                Refresh();
            });
            history.Store.CloseUnfinished(history.Folder, DateTime.UtcNow);
            return null;
        });
    }

    private void FilterBox_TextChanged(
        object sender,
        TextChangedEventArgs e) => Fill();

    private void DrivesGrid_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (!_filling)
        {
            ShowPicked();
        }
    }

    private void DrivesGrid_MouseDoubleClick(
        object sender,
        MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && RowAt(e.OriginalSource) is { } row)
        {
            e.Handled = true;
            Open(row.Drive);
        }
    }

    private void DrivesGrid_PreviewKeyDown(
        object sender,
        KeyEventArgs e)
    {
        if (e.Key == Key.Enter && RowAt(e.OriginalSource) is { } row)
        {
            e.Handled = true;
            Open(row.Drive);
        }
    }

    // At the table's end the wheel goes on with the page, instead of stopping there.
    private void DrivesGrid_PreviewMouseWheel(
        object sender,
        MouseWheelEventArgs e)
    {
        if (ScrollViewerIn(DrivesGrid) is { } table
            && (e.Delta > 0 ? table.VerticalOffset <= 0 : table.VerticalOffset >= table.ScrollableHeight))
        {
            e.Handled = true;
            Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - e.Delta);
        }
    }

    // The table takes the height the rest of the page leaves, so a short page does not scroll twice.
    private void Scroller_SizeChanged(
        object sender,
        SizeChangedEventArgs e) => DrivesGrid.MaxHeight = Math.Max(320, e.NewSize.Height - 480);

    private void ShowRow_Click(
        object sender,
        RoutedEventArgs e) => Open(DriveOf(sender));

    private void LockRow_Click(
        object sender,
        RoutedEventArgs e) => Lock([DriveOf(sender)]);

    private void DeleteRow_Click(
        object sender,
        RoutedEventArgs e) => AskFor(DriveOf(sender));

    private void DeleteGroup_Click(
        object sender,
        RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is HistoryGroup group)
        {
            Ask($"{group.Truck}, {group.Place}", group.Drives);
        }
    }

    private void LockPicked_Click(
        object sender,
        RoutedEventArgs e) => Lock(Picked());

    private void DeletePicked_Click(
        object sender,
        RoutedEventArgs e) => Ask("The drives picked", Picked());

    private void ClearPicked_Click(
        object sender,
        RoutedEventArgs e) => DrivesGrid.UnselectAll();

    private void Question_PreviewKeyDown(
        object sender,
        KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseQuestion();
        }
    }

    private void Confirm_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (History is not { } history)
        {
            return;
        }

        var paths = _toDelete.Select(drive => drive.InfoPath).ToList();
        var folder = history.Folder;
        CloseQuestion();
        Say("Moving to the Recycle Bin...");
        Change(() => DriveList.Deleted(history.Store.Delete(folder, paths)));
    }

    private void Cancel_Click(
        object sender,
        RoutedEventArgs e) => CloseQuestion();

    private void RecordButton_Click(
        object sender,
        RoutedEventArgs e)
    {
        _model?.Recording.Toggle();
        RefreshRecording();
    }

    private void OpenRecordings_Click(
        object sender,
        RoutedEventArgs e)
    {
        if (_model is { } model)
        {
            Directory.CreateDirectory(model.RecordingsFolder);
            Start(model.RecordingsFolder);
        }
    }

    // Whether a telemetry recording is running, where it goes and how much it has written.
    private void RefreshRecording()
    {
        if (_model is not { Recording: { } recording } model)
        {
            return;
        }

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
            _ => $"Not recording. Recordings go to {model.RecordingsFolder} and only capture while ETS2 or ATS is running.",
        };
    }

    /// <summary>
    /// A truck's drives in the table.
    /// </summary>
    /// <param name="group">The drives.</param>
    internal sealed class HistoryGroup(DriveGroup group)
    {
        /// <summary>Gets the truck's name.</summary>
        public string Truck => group.Truck;

        /// <summary>Gets the game and profile.</summary>
        public string Place => group.Place;

        /// <summary>Gets the number and size of the drives.</summary>
        public string Summary { get; } = $"{DriveText.Count(group.Drives.Count)}, {DriveText.Size(group.SizeBytes)}";

        /// <summary>Gets the drives.</summary>
        public IReadOnlyList<DriveEntry> Drives => group.Drives;
    }

    /// <summary>
    /// A drive in the table.
    /// </summary>
    /// <param name="drive">The drive.</param>
    /// <param name="group">Its truck's drives.</param>
    /// <param name="recording">Whether it is still being recorded.</param>
    internal sealed class HistoryRow(
        DriveEntry drive,
        HistoryGroup group,
        bool recording)
    {
        /// <summary>Gets the drive.</summary>
        public DriveEntry Drive => drive;

        /// <summary>Gets its truck's drives.</summary>
        public HistoryGroup Group => group;

        /// <summary>Gets when it started.</summary>
        public string Date => DriveList.Date(drive);

        /// <summary>Gets how long was driven.</summary>
        public string Length => DriveText.Length(drive.Info.DrivingSeconds);

        /// <summary>Gets how far.</summary>
        public string Distance => DriveText.Distance(drive.Info.DistanceKm);

        /// <summary>Gets the trailers and cargo.</summary>
        public string Load => DriveList.Load(drive.Info);

        /// <summary>Gets the player's note.</summary>
        public string Note => drive.Info.Note ?? "";

        /// <summary>Gets the note for a tooltip; <see langword="null"/>, so no tooltip, without one.</summary>
        public string? NoteTip => drive.Info.Note;

        /// <summary>Gets the size of its files.</summary>
        public string Size => DriveText.Size(drive.SizeBytes);

        /// <summary>Gets a value indicating whether it is locked against deleting.</summary>
        public bool Locked => drive.Info.Locked;

        /// <summary>Gets a value indicating whether it is still being recorded.</summary>
        public bool Recording => recording;
    }
}
