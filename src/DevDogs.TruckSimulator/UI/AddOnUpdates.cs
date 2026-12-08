using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using DevDogs.TruckSimulator.Core.AddOns;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// The add-ons' part of the Settings tab, under UPDATES (docs/adr/ADR-0010): each add-on's own updates block (the
/// <c>createUpdates</c> key of its slot entry), and for Navigation Dash, while it does not run, the install card or a
/// hint to turn it on. Kept in step with the slot by the page's add-on refresh.
/// </summary>
internal sealed class AddOnUpdates
{
    /// <summary>Where players read about Navigation Dash and download it by hand.</summary>
    private const string NavigationDashPage = "https://github.com/" + PackageChannel.Repository + "/tree/main/products/navigationdash";

    private readonly StackPanel _panel;
    private readonly SettingsPageModel _model;
    private readonly Dictionary<string, (FrameworkElement Block, object Entry)> _blocks = new(StringComparer.Ordinal);
    private readonly Border _card;
    private readonly TextBlock _cardText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _install = new() { Content = "Install Navigation Dash", Padding = new Thickness(12, 4, 12, 4) };
    private readonly Button _notNow = new() { Content = "Not now", MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(12, 0, 0, 0) };
    private readonly Button _restart = new() { Content = "Restart SimHub", MinWidth = 90, Padding = new Thickness(12, 4, 12, 4) };
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 12, 0, 0) };
    private IReadOnlyList<AddOn> _addOns = [];
    private int _notRunningSyncs; // refreshes in a row that found Navigation Dash's DLL without its slot entry
    private string? _restartNotice;

    /// <summary>
    /// Initializes a new instance of the <see cref="AddOnUpdates"/> class.
    /// </summary>
    /// <param name="panel">The panel under the UPDATES rows.</param>
    /// <param name="model">The page's model.</param>
    public AddOnUpdates(StackPanel panel, SettingsPageModel model)
    {
        _panel = panel;
        _model = model;

        var link = new Hyperlink(new Run("About Navigation Dash"));
        link.Click += (_, _) => Open(NavigationDashPage);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(_install);
        buttons.Children.Add(_notNow);
        buttons.Children.Add(_restart);
        buttons.Children.Add(new TextBlock(link) { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = "Navigation Dash", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        content.Children.Add(_cardText);
        content.Children.Add(buttons);
        _card = new Border
        {
            Child = content,
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(10, 8, 10, 8),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0x29, 0x9B, 0xE6)),
            CornerRadius = new CornerRadius(3),
        };

        _install.Click += (_, _) => Install();
        _notNow.Click += (_, _) =>
        {
            _model.Settings.SuggestNavigationDash = false;
            Show();
        };
        _restart.Click += (_, _) =>
        {
            _restartNotice = _model.RestartSimHub()
                ? "Restarting SimHub..."
                : "This SimHub cannot be restarted by a plugin: right-click the SimHub icon next to the clock, choose Exit, then start SimHub again.";
            Show();
        };
    }

    /// <summary>Starts following the installer while the page is shown.</summary>
    public void Attach()
    {
        if (_model.NavigationDashInstaller is { } installer)
        {
            installer.StatusChanged -= OnInstallerChanged;
            installer.StatusChanged += OnInstallerChanged;
        }
    }

    /// <summary>Stops following the installer; it lives for the SimHub session, the page does not.</summary>
    public void Detach()
    {
        if (_model.NavigationDashInstaller is { } installer)
        {
            installer.StatusChanged -= OnInstallerChanged;
        }
    }

    /// <summary>
    /// Brings the blocks in step with the add-ons now in the slot: a block for each add-on that offers one (rebuilt when it
    /// registered again), and the Navigation Dash card or hint. Runs on the page's UI thread.
    /// </summary>
    /// <param name="addOns">The add-ons, from the tab refresh.</param>
    public void Sync(IReadOnlyList<AddOn> addOns)
    {
        _addOns = addOns;
        _notRunningSyncs = NavigationDashInstall.Presence(addOns, _model.PluginFolder) == NavigationDashPresence.Disabled ? _notRunningSyncs + 1 : 0;
        var offering = addOns.Where(a => a.CreateUpdates is not null).ToList();
        foreach (var id in _blocks.Keys.Where(id => offering.All(a => a.Id != id)).ToList())
        {
            _blocks.Remove(id);
        }

        foreach (var addOn in offering)
        {
            if (_blocks.TryGetValue(addOn.Id, out var shown) && ReferenceEquals(shown.Entry, addOn.Entry))
            {
                continue;
            }

            _blocks[addOn.Id] = (Build(addOn), addOn.Entry);
        }

        Show();
    }

    private void OnInstallerChanged(object? sender, EventArgs e) => _panel.Dispatcher.BeginInvoke(new Action(Show));

    /// <summary>Lays out the blocks and the Navigation Dash card for the current state.</summary>
    private void Show()
    {
        var wanted = new List<UIElement>(_blocks.OrderBy(b => b.Key, StringComparer.Ordinal).Select(b => (UIElement)b.Value.Block));
        if (NavigationDashElement() is { } element)
        {
            wanted.Add(element);
        }

        if (!_panel.Children.Cast<UIElement>().SequenceEqual(wanted))
        {
            _panel.Children.Clear();
            foreach (var child in wanted)
            {
                _panel.Children.Add(child);
            }
        }
    }

    /// <summary>The Navigation Dash card or hint, or <see langword="null"/> when there is nothing to show.</summary>
    private UIElement? NavigationDashElement()
    {
        var status = _model.NavigationDashInstaller?.Status;
        if (status is { Stage: not AddOnInstallStage.Idle })
        {
            ShowCard(status);
            return _card;
        }

        switch (NavigationDashInstall.Presence(_addOns, _model.PluginFolder))
        {
            case NavigationDashPresence.Missing when _model.Settings.SuggestNavigationDash && _model.NavigationDashInstaller is not null:
                ShowCard(status ?? new AddOnInstallStatus(AddOnInstallStage.Idle, null, null));
                return _card;
            // only after two refreshes in a row: a game switch leaves the slot empty for a moment
            case NavigationDashPresence.Disabled when _notRunningSyncs >= 2:
                _hint.Text = "Navigation Dash is installed but not running. Turn on \"DevDogs Navigation Dash\" under SimHub's Add/remove features, or restart SimHub if you just installed it.";
                return _hint;
            default:
                return null;
        }
    }

    private void ShowCard(AddOnInstallStatus status)
    {
        var name = status.Release is { } release
            ? " " + (release.Version.IsPreRelease ? "pre-release " : "") + release.Version
            : "";
        _cardText.Text = status.Stage switch
        {
            AddOnInstallStage.Installing => $"Installing Navigation Dash{name}...",
            AddOnInstallStage.Installed => _restartNotice ?? $"Navigation Dash{name} is installed. Restart SimHub, then choose yes when SimHub asks to enable \"DevDogs Navigation Dash\".",
            AddOnInstallStage.Failed => $"Could not install Navigation Dash: {(status.Error ?? "unknown error").TrimEnd('.')}. You can download it from its page instead.",
            _ => "Google-Maps-style navigation for ETS2 and ATS on a tablet on your network: its own routing over the game map, "
                + "turn-by-turn guidance with lane images, and a map that turns with the truck. A separate plugin; installs from "
                + "the DevDogs.TruckSimulator packages page on GitHub, then needs a SimHub restart.",
        };
        _install.Visibility = status.Stage is AddOnInstallStage.Idle or AddOnInstallStage.Failed ? Visibility.Visible : Visibility.Collapsed;
        _install.Content = status.Stage == AddOnInstallStage.Failed ? "Try again" : "Install Navigation Dash";
        _notNow.Visibility = status.Stage == AddOnInstallStage.Idle ? Visibility.Visible : Visibility.Collapsed;
        _restart.Visibility = status.Stage == AddOnInstallStage.Installed ? Visibility.Visible : Visibility.Collapsed;
        _restart.IsEnabled = _restartNotice is null;
    }

    private void Install()
    {
        if (_model.NavigationDashInstaller is not { } installer)
        {
            return;
        }

        var channel = _model.Settings.UpdateChannel;
        Task.Run(() => installer.InstallAsync(channel));
    }

    /// <summary>The add-on's updates block, or a line saying why it can't be shown.</summary>
    private static FrameworkElement Build(AddOn addOn)
    {
        if (addOn.CreateUpdates is not Func<Control> create)
        {
            return Message($"{addOn.Title} offers updates this version can't show.");
        }

        try
        {
            return create();
        }
        catch (Exception ex)
        {
            // another plugin's code: show its failure here instead of breaking this page
            return Message($"{addOn.Title}'s updates could not be shown: {ex.Message}");
        }
    }

    private static TextBlock Message(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, Margin = new Thickness(0, 12, 0, 0) };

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
