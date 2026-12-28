using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Drives;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// One drive over the History tab (docs/adr/ADR-0018): its numbers, note, truck, load, recording and mods. It only shows; the tab
/// does what its buttons ask for.
/// </summary>
public partial class DrivePopup : UserControl
{
    private DriveEntry? _drive;

    /// <summary>
    /// Initializes a new instance of the <see cref="DrivePopup"/> class; <see cref="Show"/> gives it a drive.
    /// </summary>
    public DrivePopup() => InitializeComponent();

    /// <summary>Raised when it is to be closed.</summary>
    internal event Action? CloseAsked;

    /// <summary>Raised when the drive above (-1) or below (1) in the table is wanted.</summary>
    internal event Action<int>? StepAsked;

    /// <summary>Raised when the drive is to be locked, or unlocked when it is.</summary>
    internal event Action<DriveEntry>? LockAsked;

    /// <summary>Raised when the drive is to be deleted; the question is still to be asked.</summary>
    internal event Action<DriveEntry>? DeleteAsked;

    /// <summary>Raised when the drive's file is to be shown in its folder.</summary>
    internal event Action<DriveEntry>? ShowFileAsked;

    /// <summary>Raised when the drive is to be simulated in Navigation Dash.</summary>
    internal event Action<DriveEntry>? SimulateAsked;

    /// <summary>Raised when the note typed is to be saved.</summary>
    internal event Action<DriveEntry, string>? NoteTyped;

    private bool NoteChanged => _drive is { } drive && NoteBox.Text.Trim() != (drive.Info.Note ?? "");

    /// <summary>
    /// Shows a drive, or the same one as it is now: a note being typed stays.
    /// </summary>
    /// <param name="drive">The drive.</param>
    /// <param name="recording">Whether it is still being recorded.</param>
    /// <param name="mods">Its mods against those of the truck's drive before it.</param>
    /// <param name="above">Whether the table has a drive above it.</param>
    /// <param name="below">Whether the table has a drive below it.</param>
    internal void Show(
        DriveEntry drive,
        bool recording,
        DriveMods mods,
        bool above,
        bool below)
    {
        var typing = _drive?.InfoPath == drive.InfoPath && NoteChanged;
        if (_drive?.InfoPath != drive.InfoPath)
        {
            Say(null);
        }

        _drive = drive;
        if (!typing)
        {
            NoteBox.Text = drive.Info.Note ?? "";
        }

        SaveNoteButton.IsEnabled = NoteChanged;
        BackButton.IsEnabled = above;
        OnButton.IsEnabled = below;
        LockButton.Content = drive.Info.Locked ? "Unlock" : "Lock";
        DeleteButton.IsEnabled = !recording && !drive.Info.Locked;
        DeleteButton.ToolTip = recording ? "It is still being recorded." : drive.Info.Locked ? "It is locked." : "Asks first.";

        var details = drive.Info;
        TitleText.Text = $"{DriveList.Truck(drive)}, {DriveList.Date(drive)}";
        PlaceText.Text = DriveList.Place(drive);
        LengthText.Text = DriveText.Length(details.DrivingSeconds);
        DistanceText.Text = DriveText.Distance(details.DistanceKm);
        SpeedText.Text = details.TopSpeedKmh.ToString("0", CultureInfo.InvariantCulture) + " km/h";
        SizeText.Text = DriveText.Size(drive.SizeBytes);

        PartsList.ItemsSource = DriveList.PartRows(details.Truck?.Parts).Select(part => new KeyValuePair<string, string>(part.Part, part.Name)).ToList();
        PartsDoubtText.Text = DriveList.PartsDoubt(details);
        PartsDoubtText.Visibility = PartsDoubtText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var load = DriveList.Trailers(details).Concat(DriveList.Cargo(details)).ToList();
        LoadText.Text = load.Count > 0 ? string.Join("\n", load) : DriveList.Load(details);
        RecordingText.Text = string.Join("\n", Recording(details, recording));

        ModsCaption.Text = mods.Rows.Count > 0 ? $"Mods ({mods.Rows.Count})" : "Mods";
        ModsText.Text = mods.Summary;
        ModsList.ItemsSource = mods.Rows.Select(row => new ModRow(row)).ToList();
    }

    /// <summary>
    /// Shows whether the drive can be simulated now, and if not why.
    /// </summary>
    /// <param name="button">The button as it is now.</param>
    internal void ShowSimulate(SimulateButton button)
    {
        SimulateButton.Visibility = button.Shown ? Visibility.Visible : Visibility.Collapsed;
        SimulateButton.IsEnabled = button.Enabled;
        SimulateButton.ToolTip = button.ToolTip;
    }

    /// <summary>
    /// Says something under the note, where the page's own line is covered.
    /// </summary>
    /// <param name="message">The message, or <see langword="null"/> for none.</param>
    internal void Say(string? message)
    {
        MessageText.Text = message ?? "";
        MessageText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// Hands over a note that was typed and not saved. Call before another drive is shown or the pop-up is closed.
    /// </summary>
    internal void SaveTypedNote()
    {
        if (_drive is { } drive && NoteChanged)
        {
            NoteTyped?.Invoke(drive, NoteBox.Text);
        }
    }

    private static IEnumerable<string> Recording(
        DriveDetails details,
        bool recording)
    {
        yield return recording ? "Still being recorded" : DriveText.End(details.EndReason);
        yield return string.Format(
            CultureInfo.InvariantCulture,
            details.Dropped > 0 ? "{0} rows, {1} dropped" : "{0} rows",
            details.Rows,
            details.Dropped);
        if (details.Marks.Count > 0)
        {
            yield return $"{DriveText.Marks(details.Marks.Count)} at {DriveList.Marks(details)}";
        }

        yield return $"Game {details.GameVersion ?? "version not known"}, plugin {details.PluginVersion ?? "version not known"}";
        if (DriveList.ChangedOptions(details) is { Length: > 0 } changed)
        {
            yield return "Game options changed during or after the drive: " + changed;
        }
    }

    private void UserControl_PreviewKeyDown(
        object sender,
        KeyEventArgs e)
    {
        var typing = NoteBox.IsKeyboardFocusWithin;
        switch (e.Key)
        {
            case Key.Escape when typing && NoteChanged:
                NoteBox.Text = _drive?.Info.Note ?? "";
                break;
            case Key.Escape:
                CloseAsked?.Invoke();
                break;
            case Key.Enter when typing:
                SaveTypedNote();
                break;
            case Key.Left when !typing && BackButton.IsEnabled:
                StepAsked?.Invoke(-1);
                break;
            case Key.Right when !typing && OnButton.IsEnabled:
                StepAsked?.Invoke(1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Backdrop_MouseLeftButtonDown(
        object sender,
        MouseButtonEventArgs e)
    {
        if (e.OriginalSource == Backdrop)
        {
            CloseAsked?.Invoke();
        }
    }

    private void NoteBox_TextChanged(
        object sender,
        TextChangedEventArgs e) => SaveNoteButton.IsEnabled = NoteChanged;

    private void Back_Click(
        object sender,
        RoutedEventArgs e) => StepAsked?.Invoke(-1);

    private void On_Click(
        object sender,
        RoutedEventArgs e) => StepAsked?.Invoke(1);

    private void Close_Click(
        object sender,
        RoutedEventArgs e) => CloseAsked?.Invoke();

    private void SaveNote_Click(
        object sender,
        RoutedEventArgs e) => SaveTypedNote();

    private void Lock_Click(
        object sender,
        RoutedEventArgs e) => LockAsked?.Invoke(_drive!); // not null: the pop-up is only seen with a drive

    private void ShowFile_Click(
        object sender,
        RoutedEventArgs e) => ShowFileAsked?.Invoke(_drive!); // not null: the pop-up is only seen with a drive

    private void Simulate_Click(
        object sender,
        RoutedEventArgs e) => SimulateAsked?.Invoke(_drive!); // not null: the pop-up is only seen with a drive

    private void Delete_Click(
        object sender,
        RoutedEventArgs e) => DeleteAsked?.Invoke(_drive!); // not null: the pop-up is only seen with a drive

    /// <summary>
    /// A mod in the pop-up.
    /// </summary>
    /// <param name="row">The mod.</param>
    internal sealed class ModRow(DriveModRow row)
    {
        /// <summary>Gets the mod's name.</summary>
        public string Name => row.Name;

        /// <summary>Gets its version.</summary>
        public string Version => row.Version;

        /// <summary>Gets what changed since the drive before, or <see langword="null"/>.</summary>
        public string? Change => row.Change;

        /// <summary>Gets a value indicating whether something changed.</summary>
        public bool Changed => row.Change is not null;
    }
}
