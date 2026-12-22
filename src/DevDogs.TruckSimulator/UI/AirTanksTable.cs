using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using DevDogs.TruckSimulator.Core;
using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Telemetry;
using SimHub.Plugins.Styles;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// The Air pressure rows on the Settings tab (docs/adr/ADR-0017, table): how many tanks are learned, Show / Hide for a
/// table of every learned truck model with Edit and Forget, and Forget all. Each game's rows are in its pressure unit
/// (<see cref="AirTankUnits"/>). An edit is a correction: play can still raise or lower it.
/// </summary>
internal sealed class AirTanksTable
{
    private readonly TextBlock _summary;
    private readonly Button _toggle;
    private readonly Button _forgetAll;
    private readonly PluginSettings _settings;
    private readonly AirTankPage _page;
    private readonly Grid _table = new() { Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _message = new() { Margin = new Thickness(0, 4, 0, 4), TextWrapping = TextWrapping.Wrap };
    private string _shown = ""; // what the table shows, so it is built again only when that changes
    private Editing? _editing;

    /// <summary>
    /// Initializes a new instance of the <see cref="AirTanksTable"/> class.
    /// </summary>
    /// <param name="summary">The row's count of learned tanks.</param>
    /// <param name="toggle">The row's Show / Hide button.</param>
    /// <param name="forgetAll">The row's Forget all button.</param>
    /// <param name="host">Where the table goes, under the row.</param>
    /// <param name="model">What the page shows and controls.</param>
    public AirTanksTable(
        TextBlock summary,
        Button toggle,
        Button forgetAll,
        Panel host,
        SettingsPageModel model)
    {
        _summary = summary;
        _toggle = toggle;
        _forgetAll = forgetAll;
        _settings = model.Settings;
        _page = model.AirTanks;

        _summary.ToolTip = AirTankText.Hint;
        _toggle.Click += (_, _) =>
        {
            _settings.AirTanksShown = !_settings.AirTanksShown;
            StopEditing();
            Refresh();
        };
        _forgetAll.Click += (_, _) =>
        {
            StopEditing();
            _page.ForgetAll();
            Refresh();
        };
        host.Children.Add(_table);
        host.Children.Add(_message);
        foreach (var width in new[] { 60.0, 188, 200 })
        {
            _table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        }

        _table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
    }

    /// <summary>
    /// Shows what is learned now. Call when the page opens and about once a second: play learns while the page is open.
    /// The table is built again only when what it shows changed, and not while a value is being typed.
    /// </summary>
    public void Refresh()
    {
        var entries = _page.Memory.Entries();
        var any = entries.Count > 0;
        var shown = any && _settings.AirTanksShown;
        _summary.Text = AirTankText.Summary(_page.Memory);
        _toggle.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _toggle.Content = shown ? "Hide" : "Show";
        _forgetAll.IsEnabled = any;
        _table.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown)
        {
            StopEditing();
        }

        _message.Visibility = _message.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!shown || _editing is not null)
        {
            return;
        }

        var driven = _page.Driven();
        var ets2Psi = _page.InPsi(TruckGame.Ets2);
        var atsPsi = _page.InPsi(TruckGame.Ats);
        var key = string.Join(";", entries) + "|" + driven?.Game + driven?.Model + "|" + ets2Psi + atsPsi;
        if (key != _shown)
        {
            _shown = key;
            Build(entries, driven);
        }
    }

    /// <summary>
    /// Lays out the table: a header, then one row per learned model (ETS2 first, each game by model) with Edit and Forget;
    /// the row being edited has a box, Save and Cancel, and the others' buttons wait.
    /// </summary>
    private void Build(
        IReadOnlyList<AirTank> entries,
        AirTank? driven)
    {
        _table.Children.Clear();
        _table.RowDefinitions.Clear();
        AddRow(28);
        Cell("Game", 0, 0.7);
        Cell("Truck model", 1, 0.7);
        Cell("Full pressure", 2, 0.7);

        foreach (var tank in entries)
        {
            AddRow(36);
            var inPsi = _page.InPsi(tank.Game);
            var now = driven is { } truck && truck.Game == tank.Game && string.Equals(truck.Model, tank.Model, StringComparison.Ordinal);
            Cell(AirTankText.Game(tank.Game), 0, 1);
            var model = Cell(now ? tank.Model + " · now" : tank.Model, 1, 1);
            model.ToolTip = now ? tank.Model + ": the truck you drive now" : tank.Model;
            model.FontWeight = now ? FontWeights.SemiBold : FontWeights.Normal;

            if (_editing is { } editing && editing.Game == tank.Game && string.Equals(editing.Model, tank.Model, StringComparison.Ordinal))
            {
                AddEditor(editing);
                continue;
            }

            Cell(AirTankText.Pressure(tank.Psi, inPsi), 2, 1);
            var edit = Secondary("Edit");
            edit.IsEnabled = _editing is null;
            edit.ToolTip = "Types this model's full pressure in place of the learned one. Play can still change it: a higher reading raises it, a fill that stops lower lowers it.";
            edit.Click += (_, _) => StartEditing(tank, inPsi);
            var forget = new Hyperlink(new Run("Forget"))
            {
                IsEnabled = _editing is null,
                ToolTip = "Forgets this model's value: it has the game's tank again and learns again as its tank fills.",
            };
            forget.Click += (_, _) =>
            {
                _page.Forget(tank.Game, tank.Model);
                Refresh();
            };
            Actions(edit, forget);
        }
    }

    /// <summary>Puts the edit box, its unit, Save and Cancel in the last row.</summary>
    private void AddEditor(Editing editing)
    {
        var box = editing.Box;
        (box.Parent as Panel)?.Children.Remove(box); // a box from an earlier build of the table
        var cell = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        cell.Children.Add(box);
        cell.Children.Add(new TextBlock
        {
            Text = editing.InPsi ? "psi" : "bar",
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        Place(cell, 2);

        var save = new SHButtonPrimary { Content = "Save", MinWidth = 70, Margin = new Thickness(0, 0, 12, 0) };
        save.Click += (_, _) => Save();
        var cancel = new Hyperlink(new Run("Cancel"));
        cancel.Click += (_, _) =>
        {
            StopEditing();
            Refresh();
        };
        Actions(save, cancel);
    }

    /// <summary>Opens a row's edit box, filled with its value in the row's unit.</summary>
    private void StartEditing(
        AirTank tank,
        bool inPsi)
    {
        var box = new TextBox
        {
            Text = AirTankText.EditText(tank.Psi, inPsi),
            Width = 70,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = inPsi ? "The full pressure in psi. Enter saves, Esc cancels." : "The full pressure in bar. Enter saves, Esc cancels.",
        };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Save();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                StopEditing();
                Refresh();
            }
        };
        box.Loaded += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };

        _editing = new Editing(tank.Game, tank.Model, inPsi, box);
        _message.Text = "";
        Build(_page.Memory.Entries(), _page.Driven());
        Refresh();
    }

    /// <summary>Saves the typed value, or says what the box takes and keeps it open.</summary>
    private void Save()
    {
        if (_editing is not { } editing)
        {
            return;
        }

        if (!AirTankText.TryParse(editing.Box.Text, editing.InPsi, out var psi))
        {
            _message.Text = AirTankText.Range(editing.InPsi);
            _message.Visibility = Visibility.Visible;
            editing.Box.Focus();
            editing.Box.SelectAll();
            return;
        }

        _page.Set(editing.Game, editing.Model, psi);
        StopEditing();
        Refresh();
    }

    /// <summary>Closes the edit box, if one is open, and builds the table again at the next refresh.</summary>
    private void StopEditing()
    {
        _editing = null;
        _message.Text = "";
        _shown = "";
    }

    private void Actions(
        Button button,
        Hyperlink link)
    {
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(button);
        actions.Children.Add(new TextBlock(link) { VerticalAlignment = VerticalAlignment.Center });
        Place(actions, 3);
    }

    private void AddRow(double height) => _table.RowDefinitions.Add(new RowDefinition { Height = new GridLength(height) });

    private TextBlock Cell(
        string text,
        int column,
        double opacity)
    {
        var cell = new TextBlock
        {
            Text = text,
            Opacity = opacity,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 12, 0),
        };
        Place(cell, column);
        return cell;
    }

    private void Place(
        UIElement element,
        int column)
    {
        Grid.SetRow(element, _table.RowDefinitions.Count - 1);
        Grid.SetColumn(element, column);
        _table.Children.Add(element);
    }

    private static SHButtonSecondary Secondary(string text) => new() { Content = text, MinWidth = 70, Margin = new Thickness(0, 0, 12, 0) };

    /// <summary>The row being edited and its box.</summary>
    private sealed record Editing(
        TruckGame Game,
        string Model,
        bool InPsi,
        TextBox Box);
}
