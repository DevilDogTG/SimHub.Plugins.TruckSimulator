using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Telemetry;
using Microsoft.Win32;
using SimHub.Plugins.Styles;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// The Radar data card in the Settings tab's Data builder section (docs/adr/ADR-0012): for ETS2 and ATS, the camera list the radar uses,
/// a notice when it is older than the game, and building the list from the installed game with progress and Cancel.
/// One build runs at a time (<see cref="RadarBuildRunner"/>, shared by every page instance).
/// </summary>
internal sealed class RadarDataCard
{
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(3);
    private static readonly Brush NoticeBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xB7, 0x4D));

    private readonly SettingsPageModel _model;
    private readonly Dictionary<TruckGame, GameBlock> _blocks = [];
    private readonly TextBlock _runtimeText = new() { TextWrapping = TextWrapping.Wrap, Foreground = NoticeBrush, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _builderText = new() { TextWrapping = TextWrapping.Wrap, Foreground = NoticeBrush, Margin = new Thickness(0, 8, 0, 0) };
    private DateTime _refreshedAt = DateTime.MinValue;
    private bool _canBuild;

    /// <summary>
    /// Initializes a new instance of the <see cref="RadarDataCard"/> class and puts the card in the panel.
    /// </summary>
    /// <param name="panel">The panel under the radar settings.</param>
    /// <param name="model">The page's model.</param>
    public RadarDataCard(
        StackPanel panel,
        SettingsPageModel model)
    {
        Panel = panel;
        _model = model;

        var download = new Hyperlink(new Run("Download the .NET 10 Runtime"));
        download.Click += (_, _) => Open(BuilderRuntime.DownloadUrl);
        _runtimeText.Inlines.Add(new Run(RadarDataText.RuntimeMissing + " "));
        _runtimeText.Inlines.Add(download);
        _runtimeText.Inlines.Add(new Run(" (\"Run desktop apps\" or \".NET Runtime\"); the radar works without it, on the built-in list."));
        _builderText.Text = RadarDataText.BuilderMissing + " Install this version from its release zip to build lists.";

        var content = new StackPanel();
        // every game's button column as wide as the widest one ("Build from my game" next to "Build again")
        Grid.SetIsSharedSizeScope(content, true);
        content.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            Text = "The radar can use a speed camera list built from your own game and its DLC instead of the one that comes "
                + "with the plugin. A build reads the game's files for a few seconds to a minute; build again after a game update.",
        });
        content.Children.Add(_runtimeText);
        content.Children.Add(_builderText);
        foreach (var game in new[] { TruckGame.Ets2, TruckGame.Ats })
        {
            var block = new GameBlock(this, game);
            _blocks[game] = block;
            content.Children.Add(block.Root);
        }

        panel.Children.Add(new SHSubSection { Title = "Speed-camera lists", Content = content });
    }

    /// <summary>Gets the panel the card is in.</summary>
    private StackPanel Panel { get; }

    /// <summary>Gets the runner.</summary>
    private RadarBuildRunner Builder => _model.RadarBuilder;

    /// <summary>
    /// Starts following the builder; call when the page is shown.
    /// </summary>
    public void Attach()
    {
        Builder.StatusChanged -= OnBuilderChanged;
        Builder.StatusChanged += OnBuilderChanged;
        Refresh(environment: true);
    }

    /// <summary>
    /// Stops following the builder; call when the page is hidden.
    /// </summary>
    public void Detach() => Builder.StatusChanged -= OnBuilderChanged;

    /// <summary>
    /// Refreshes the lists in use when it is due (the page's timer); the rest is read again only when the page is
    /// shown, a folder is picked or a build ends.
    /// </summary>
    public void Tick()
    {
        if (DateTime.UtcNow - _refreshedAt >= RefreshEvery)
        {
            Refresh(environment: false);
        }
    }

    /// <summary>
    /// Shows the lists in use and the build state.
    /// </summary>
    /// <param name="environment">
    /// Also read the runtime, the builder, the game folders and the game versions (registry, Steam's library file and
    /// the game logs): not on every tick, since this runs on the page's thread.
    /// </param>
    private void Refresh(bool environment)
    {
        _refreshedAt = DateTime.UtcNow;
        if (environment)
        {
            var runtime = RadarEnvironment.Runtime() is not null;
            var builder = File.Exists(Builder.BuilderPath);
            _runtimeText.Visibility = runtime ? Visibility.Collapsed : Visibility.Visible;
            _builderText.Visibility = builder ? Visibility.Collapsed : Visibility.Visible;
            _canBuild = runtime && builder;
        }

        foreach (var block in _blocks.Values)
        {
            block.Refresh(environment);
        }
    }

    /// <summary>
    /// Opens a web page or file in the PC's default program.
    /// </summary>
    /// <param name="target">The address or file.</param>
    private static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            // nothing to open it with
        }
    }

    /// <summary>
    /// Shows the builder's state: called on the build's thread, so it hops to the page's.
    /// </summary>
    /// <param name="sender">The runner.</param>
    /// <param name="e">Nothing.</param>
    private void OnBuilderChanged(
        object? sender,
        EventArgs e) => Panel.Dispatcher.BeginInvoke(new Action(() =>
        {
            var status = Builder.Status;
            if (status is { State: not RadarBuildState.Running })
            {
                // A finished build changes the list in use.
                Refresh(environment: true);
                return;
            }

            foreach (var block in _blocks.Values)
            {
                block.ShowBuild();
            }
        }));

    /// <summary>
    /// One game's part of the card.
    /// </summary>
    private sealed class GameBlock
    {
        private readonly RadarDataCard _card;
        private readonly TruckGame _game;
        private readonly TextBlock _list = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        private readonly TextBlock _notice = new() { TextWrapping = TextWrapping.Wrap, Foreground = NoticeBrush, Margin = new Thickness(0, 2, 0, 0) };
        private readonly TextBlock _folder = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 2, 0, 0) };
        private readonly Run _folderText = new();
        private readonly Hyperlink _choose = new(new Run("Choose the game folder"));
        private readonly SHButtonSecondary _build = new() { MinWidth = 90 };
        private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 1, Width = 200, Height = 12 };
        private readonly TextBlock _progressText = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
        private readonly StackPanel _progressRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        private readonly SHButtonSecondary _cancel = new() { Content = "Cancel", MinWidth = 90 };
        private readonly TextBlock _result = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        private readonly Run _resultText = new();
        private readonly Hyperlink _log = new(new Run("Open the build log"));
        private string? _gameFolder;
        private string? _gameVersion;
        private string? _pickProblem;

        /// <summary>
        /// Initializes a new instance of the <see cref="GameBlock"/> class.
        /// </summary>
        /// <param name="card">The card.</param>
        /// <param name="game">The game.</param>
        public GameBlock(
            RadarDataCard card,
            TruckGame game)
        {
            _card = card;
            _game = game;

            _folder.Inlines.Add(_folderText);
            _folder.Inlines.Add(new Run(" "));
            _folder.Inlines.Add(_choose);

            _progressRow.Children.Add(_progress);
            _progressRow.Children.Add(_progressText);

            // the game's text on the left; Build (Cancel while it builds) in a column of its own on the right
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = RadarDataText.GameName(game), FontWeight = FontWeights.SemiBold });
            text.Children.Add(_list);
            text.Children.Add(_notice);
            text.Children.Add(_folder);
            text.Children.Add(_progressRow);
            text.Children.Add(_result);

            var actions = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            actions.Children.Add(_build);
            actions.Children.Add(_cancel);
            Grid.SetColumn(actions, 1);

            Root = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "RadarBuild" });
            Root.Children.Add(text);
            Root.Children.Add(actions);

            _build.Click += (_, _) =>
            {
                if (_gameFolder is { } folder)
                {
                    card.Builder.Start(game, folder);
                }
            };
            _cancel.Click += (_, _) => card.Builder.Cancel();
            _choose.Click += (_, _) => Choose();
            _log.Click += (_, _) =>
            {
                if (card.Builder.LogFile(game) is { } log && File.Exists(log))
                {
                    Open(log);
                }
            };
        }

        /// <summary>Gets the block's root element.</summary>
        public Grid Root { get; }

        /// <summary>
        /// Shows the game's list, notice and folder, then the build state.
        /// </summary>
        /// <param name="environment">Also read the game's folder and the version it last ran.</param>
        public void Refresh(bool environment)
        {
            if (environment)
            {
                _gameFolder = RadarEnvironment.GameFolder(_card._model.Settings, _game);
                _gameVersion = RadarEnvironment.GameVersion(_game);
            }

            var info = _card._model.RadarLists.Describe(_game);
            _list.Text = RadarDataText.ListLine(info);
            var notice = RadarDataText.Notice(info, _gameVersion);
            _notice.Text = notice ?? "";
            _notice.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;

            _folderText.Text = _pickProblem
                ?? (_gameFolder is null ? "Not found in your Steam libraries." : $"Game folder: {_gameFolder}.");
            ((Run)_choose.Inlines.FirstInline).Text = _gameFolder is null ? "Choose the game folder" : "Choose another";
            _build.Content = info.Source == CameraListSource.Built ? "Build again" : "Build from my game";
            ShowBuild();
        }

        /// <summary>
        /// Shows the builder's state for this game.
        /// </summary>
        public void ShowBuild()
        {
            var status = _card.Builder.Status;
            var mine = status?.Game == _game;
            var running = status?.State == RadarBuildState.Running;
            _build.Visibility = mine && running ? Visibility.Collapsed : Visibility.Visible;
            _build.IsEnabled = !running && _card._canBuild && _gameFolder is not null;
            _progressRow.Visibility = mine && running ? Visibility.Visible : Visibility.Collapsed;
            _cancel.Visibility = _progressRow.Visibility;
            if (mine && running)
            {
                _progress.Value = status!.Fraction;
                _progressText.Text = status.Text;
            }

            var ended = mine && !running && status is not null;
            _result.Visibility = ended ? Visibility.Visible : Visibility.Collapsed;
            if (ended)
            {
                // The log link only after a failure: a Hyperlink cannot be hidden, so the line is put together again.
                _resultText.Text = status!.Text;
                _result.Foreground = status.State is RadarBuildState.Failed or RadarBuildState.Busy ? NoticeBrush : _list.Foreground;
                _result.Inlines.Clear();
                _result.Inlines.Add(_resultText);
                if (status.State == RadarBuildState.Failed)
                {
                    _result.Inlines.Add(new Run(" "));
                    _result.Inlines.Add(_log);
                }
            }
        }

        /// <summary>
        /// Lets the player pick the game's folder by its <c>version.scs</c>.
        /// </summary>
        private void Choose()
        {
            var name = RadarDataText.GameName(_game);
            var dialog = new OpenFileDialog
            {
                Title = $"Choose {name}'s version.scs, in the game's folder",
                Filter = "version.scs|version.scs",
                CheckFileExists = true,
            };
            if (dialog.ShowDialog(Window.GetWindow(Root)) != true)
            {
                return;
            }

            var folder = Path.GetDirectoryName(dialog.FileName) ?? "";
            if (SteamGames.IsGameFolder(folder, _game))
            {
                _pickProblem = null;
                if (_game == TruckGame.Ets2)
                {
                    _card._model.Settings.Ets2GameFolder = folder;
                }
                else
                {
                    _card._model.Settings.AtsGameFolder = folder;
                }
            }
            else
            {
                _pickProblem = RadarDataText.NotGameFolder(folder, _game);
            }

            Refresh(environment: true);
        }
    }
}
