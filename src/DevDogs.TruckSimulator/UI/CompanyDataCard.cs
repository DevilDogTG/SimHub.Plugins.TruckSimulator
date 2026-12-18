using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DevDogs.TruckSimulator.Core.Companies;
using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Telemetry;
using SimHub.Plugins.Styles;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// The Company data card in the Settings tab's Data builder section (docs/adr/ADR-0015): for ETS2 and ATS, the company
/// data the loaded profile's active mods give, and the list of sets built on this PC with Delete per set and Delete
/// unused. Sets are built automatically; there is no Build button.
/// </summary>
internal sealed class CompanyDataCard
{
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(3);
    private static readonly Brush NoticeBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xB7, 0x4D));

    private readonly CompanyData _data;
    private readonly Dictionary<TruckGame, GameBlock> _blocks = [];
    private readonly StackPanel _panel;
    private DateTime _refreshedAt = DateTime.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="CompanyDataCard"/> class and puts the card in the panel.
    /// </summary>
    /// <param name="panel">The Data builder section's panel.</param>
    /// <param name="model">The page's model.</param>
    public CompanyDataCard(
        StackPanel panel,
        SettingsPageModel model)
    {
        _panel = panel;
        _data = model.Companies;

        var content = new StackPanel();
        content.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            Text = "Company names and logos from the mods active in your loaded profile, such as DriveDogs: World or Real "
                + "Companies, as the game shows them: when two mods change the same company, the one higher in Mod Manager "
                + "wins. Built automatically for each mod, in about a second, and kept here; Navigation Dash and special "
                + "transport jobs use them. Delete what you no longer use: a mod still active is built again.",
        });
        foreach (var game in new[] { TruckGame.Ets2, TruckGame.Ats })
        {
            var block = new GameBlock(this, game);
            _blocks[game] = block;
            content.Children.Add(block.Root);
        }

        panel.Children.Add(new SHSubSection { Title = "Company data", Content = content });
    }

    /// <summary>
    /// Starts following the company data; call when the page is shown.
    /// </summary>
    public void Attach()
    {
        _data.Changed -= OnChanged;
        _data.Changed += OnChanged;
        Refresh();
    }

    /// <summary>
    /// Stops following the company data; call when the page is hidden.
    /// </summary>
    public void Detach() => _data.Changed -= OnChanged;

    /// <summary>
    /// Shows the data again when it is due (the page's timer).
    /// </summary>
    public void Tick()
    {
        if (DateTime.UtcNow - _refreshedAt >= RefreshEvery)
        {
            Refresh();
        }
    }

    private static string Size(long bytes) =>
        bytes >= 1024 * 1024
            ? (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.CurrentCulture) + " MB"
            : Math.Max(1, (bytes + 512) / 1024).ToString(CultureInfo.CurrentCulture) + " KB";

    private static string Status(CompanySetStatus status) => status switch
    {
        CompanySetStatus.InUse => "In use",
        CompanySetStatus.NotInUse => "Not in use",
        CompanySetStatus.ModNotFound => "Mod not found",
        _ => "Not checked yet",
    };

    private void Refresh()
    {
        _refreshedAt = DateTime.UtcNow;
        foreach (var block in _blocks.Values)
        {
            block.Refresh();
        }
    }

    /// <summary>
    /// Shows a change: raised on the thread that made it, so it hops to the page's.
    /// </summary>
    private void OnChanged(
        object? sender,
        TruckGame game) => _panel.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_blocks.TryGetValue(game, out var block))
            {
                block.Refresh();
            }
        }));

    /// <summary>
    /// One game's part of the card.
    /// </summary>
    private sealed class GameBlock
    {
        private readonly CompanyDataCard _card;
        private readonly TruckGame _game;
        private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        private readonly TextBlock _notice = new() { TextWrapping = TextWrapping.Wrap, Foreground = NoticeBrush, Margin = new Thickness(0, 2, 0, 0) };
        private readonly Grid _rows = new() { Margin = new Thickness(0, 6, 0, 0) };
        private readonly SHButtonSecondary _deleteUnused = new() { Content = "Delete unused", MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
        private string _shown = "";
        private string? _deleteProblem;

        /// <summary>
        /// Initializes a new instance of the <see cref="GameBlock"/> class.
        /// </summary>
        /// <param name="card">The card.</param>
        /// <param name="game">The game.</param>
        public GameBlock(
            CompanyDataCard card,
            TruckGame game)
        {
            _card = card;
            _game = game;
            Root.Children.Add(new TextBlock { Text = RadarDataText.GameName(game), FontWeight = FontWeights.SemiBold });
            Root.Children.Add(_status);
            Root.Children.Add(_notice);
            Root.Children.Add(_rows);
            Root.Children.Add(_deleteUnused);
            foreach (var width in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto })
            {
                _rows.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            }

            _deleteUnused.Click += (_, _) => Act(() => card._data.DeleteUnused(game));
        }

        /// <summary>Gets the block's root element.</summary>
        public StackPanel Root { get; } = new() { Margin = new Thickness(0, 12, 0, 0) };

        /// <summary>
        /// Shows the game's data and its stored sets.
        /// </summary>
        public void Refresh()
        {
            var view = _card._data.View(_game);
            _status.Text = view.State switch
            {
                CompanyDataState.None => "Not read yet: start the game and the loaded profile's mods are read.",
                CompanyDataState.Building => $"Building the company data of {view.Building}...",
                _ when view.Mods.Count == 0 => "No active mod changes companies: the game's own names and logos show.",
                _ => $"In use: {string.Join(", ", view.Mods)} ({view.Companies.Count} companies, {view.Companies.Count(c => c.Logo)} logos).",
            };
            var problem = string.Join(" ", new[] { _deleteProblem, view.Problem }.Where(p => p is not null));
            _notice.Text = problem;
            _notice.Visibility = problem.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

            IReadOnlyList<CompanySetEntry> entries;
            try
            {
                entries = _card._data.List(_game);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                entries = [];
                _notice.Text = $"The company data folder cannot be read: {ex.Message}";
                _notice.Visibility = Visibility.Visible;
            }

            // Rebuild the rows only when they changed, so a click is not lost to a refresh.
            var shown = string.Join("\n", entries.Select(e => e.ToString()));
            if (shown == _shown)
            {
                return;
            }

            _shown = shown;
            _rows.Children.Clear();
            _rows.RowDefinitions.Clear();
            if (entries.Count == 0)
            {
                _rows.RowDefinitions.Add(new RowDefinition());
                _rows.Children.Add(new TextBlock { Text = "Nothing built yet.", Opacity = 0.7 });
            }

            for (var i = 0; i < entries.Count; i++)
            {
                AddRow(i, entries[i]);
            }

            _deleteUnused.IsEnabled = entries.Any(e => e.Status is CompanySetStatus.NotInUse or CompanySetStatus.ModNotFound);
        }

        private void AddRow(
            int row,
            CompanySetEntry entry)
        {
            _rows.RowDefinitions.Add(new RowDefinition());
            var built = entry.BuiltAt is { } at ? at.ToLocalTime().ToString("d", CultureInfo.CurrentCulture) : "?";
            var text = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            text.Children.Add(new TextBlock
            {
                Text = entry.DisplayName + (entry.Version is { Length: > 0 } v ? " " + v : "") + (entry.Workshop ? " (Workshop)" : ""),
                TextWrapping = TextWrapping.Wrap,
            });
            text.Children.Add(new TextBlock
            {
                Text = $"{entry.Renamed} renamed, {entry.Added} added, {entry.Logos} logos · built {built} · {Size(entry.Bytes)}",
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
            });
            Place(text, row, 0);

            var status = new TextBlock
            {
                Text = Status(entry.Status),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(16, 0, 16, 0),
                Opacity = entry.Status == CompanySetStatus.InUse ? 1.0 : 0.7,
            };
            Place(status, row, 1);

            var delete = new SHButtonSecondary { Content = "Delete", MinWidth = 70, VerticalAlignment = VerticalAlignment.Center };
            delete.Click += (_, _) => Act(() => _card._data.Delete(_game, entry.Package));
            Place(delete, row, 2);
        }

        private void Place(
            UIElement element,
            int row,
            int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            _rows.Children.Add(element);
        }

        /// <summary>
        /// Deletes, then shows the result; a file in use or a locked folder is said, not thrown.
        /// </summary>
        private void Act(Action delete)
        {
            try
            {
                delete();
                _deleteProblem = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Kept until the next Delete, so the page's refresh does not wipe it.
                _deleteProblem = $"Not deleted: {ex.Message}";
            }

            _shown = "";
            Refresh();
        }
    }
}
