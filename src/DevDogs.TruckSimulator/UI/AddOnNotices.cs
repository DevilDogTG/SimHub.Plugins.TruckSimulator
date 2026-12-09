using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using DevDogs.TruckSimulator.Core.AddOns;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// The add-ons' update notices on the bar above the page's tabs, under this plugin's own (docs/adr/ADR-0010,
/// <c>createNotice</c>): each add-on's control in the same frame as this plugin's notice, shown only while the control
/// is. Kept in step with the slot by the page's add-on refresh.
/// </summary>
internal sealed class AddOnNotices
{
    private readonly StackPanel _panel;
    private readonly Style _frameStyle;
    // per add-on id: its framed notice, or null when this registration's notice could not be built (not asked again
    // until the add-on registers again)
    private readonly Dictionary<string, (FrameworkElement? Frame, object Entry)> _frames = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a new instance of the <see cref="AddOnNotices"/> class.
    /// </summary>
    /// <param name="panel">The panel under this plugin's update notice.</param>
    /// <param name="frameStyle">The frame of this plugin's notice (<c>UpdateNoticeFrame</c> in the page's XAML).</param>
    public AddOnNotices(StackPanel panel, Style frameStyle)
    {
        _panel = panel;
        _frameStyle = frameStyle;
    }

    /// <summary>
    /// Brings the notices in step with the add-ons now in the slot: one for each add-on that offers one, built again when
    /// it registered again. Runs on the page's UI thread.
    /// </summary>
    /// <param name="addOns">The add-ons, from the tab refresh.</param>
    public void Sync(IReadOnlyList<AddOn> addOns)
    {
        var offering = addOns.Where(a => a.CreateNotice is not null).ToList();
        foreach (var id in _frames.Keys.Where(id => offering.All(a => a.Id != id)).ToList())
        {
            _frames.Remove(id);
        }

        foreach (var addOn in offering)
        {
            if (_frames.TryGetValue(addOn.Id, out var shown) && ReferenceEquals(shown.Entry, addOn.Entry))
            {
                continue;
            }

            _frames[addOn.Id] = (Build(addOn), addOn.Entry);
        }

        var wanted = _frames
            .Where(f => f.Value.Frame is not null)
            .OrderBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => (UIElement)f.Value.Frame!)
            .ToList();
        if (!_panel.Children.Cast<UIElement>().SequenceEqual(wanted))
        {
            _panel.Children.Clear();
            foreach (var frame in wanted)
            {
                _panel.Children.Add(frame);
            }
        }
    }

    /// <summary>
    /// The add-on's notice in its frame, or <see langword="null"/> when it can't be built: nothing is shown on the bar
    /// then (the add-on's block under UPDATES still has its notice, or the reason it can't be shown), and the reason
    /// goes to SimHub's log once for this registration.
    /// </summary>
    private FrameworkElement? Build(AddOn addOn)
    {
        if (addOn.CreateNotice is not Func<Control> create)
        {
            return Skip(addOn, "its createNotice is not a Func<Control>");
        }

        try
        {
            if (create() is not { } notice)
            {
                return Skip(addOn, "its createNotice returned nothing");
            }

            // the frame shows only while the add-on's control does: it collapses itself when it has nothing to say
            var frame = new Border { Style = _frameStyle, Child = notice };
            frame.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(UIElement.Visibility)) { Source = notice });
            return frame;
        }
        catch (Exception ex)
        {
            // another plugin's code (or a control it already placed elsewhere): leave the bar as it is instead of
            // breaking this page
            return Skip(addOn, ex.Message);
        }
    }

    private static FrameworkElement? Skip(AddOn addOn, string reason)
    {
        SimHub.Logging.Current?.Warn($"DevDogs.TruckSimulator: {addOn.Title}'s update notice is not shown on the bar: {reason}");
        return null;
    }
}
