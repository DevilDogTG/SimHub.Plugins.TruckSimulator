using System;
using DevDogs.TruckSimulator.Core.GameConfig;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Sections;

/// <summary>
/// Dashboard display preferences. Game-independent: updated even when no game is running.
/// </summary>
/// <param name="settings">Supplies the "Units" setting.</param>
/// <param name="fromProfile">
/// Returns the units read from the loaded profile's <c>config.cfg</c>, or <see langword="null"/> when unknown.
/// </param>
public sealed class DashboardSection(
    PluginSettings settings,
    Func<UnitOptions?> fromProfile) : ISection
{
    /// <summary>Property: whether dashboards should show metric units.</summary>
    public const string DisplayUnitMetric = "Dashboard.DisplayUnitMetric";

    /// <summary>Action: toggles between metric and imperial units until the units change or SimHub restarts.</summary>
    public const string SwitchDisplayUnit = "SwitchDisplayUnit";

    private bool _unitsMetric;
    private bool _switched;

    /// <summary>
    /// Gets a value indicating whether dashboards should show metric units: the length unit of the "Units" setting
    /// (the game's own on Auto-detect), the other way round after <see cref="SwitchDisplayUnit"/>.
    /// </summary>
    public bool Metric => _unitsMetric != _switched;

    /// <inheritdoc />
    public void Register(ISectionHost host)
    {
        Refresh();
        host.AddProperty(DisplayUnitMetric, Metric);
        host.AddAction(SwitchDisplayUnit, output =>
        {
            _switched = !_switched;
            Update(output);
        });
    }

    /// <summary>
    /// Publishes the current unit preference.
    /// </summary>
    /// <param name="output">Receives the property value.</param>
    public void Update(ISectionOutput output)
    {
        Refresh();
        output.SetProperty(DisplayUnitMetric, Metric);
    }

    /// <summary>
    /// Follows the "Units" setting. A switch made with <see cref="SwitchDisplayUnit"/> ends when the units change,
    /// so a new choice in the game or the setting is never shown the other way round.
    /// </summary>
    private void Refresh()
    {
        // Only the UK preset's currency depends on the game, not its length unit.
        var metric = !UnitsSetting.Resolve(settings.Units, fromProfile(), TruckGame.Unknown).Units.Miles;
        if (metric != _unitsMetric)
        {
            _unitsMetric = metric;
            _switched = false;
        }
    }
}
