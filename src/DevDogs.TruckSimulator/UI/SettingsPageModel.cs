using System;
using System.ComponentModel;
using System.Globalization;
using DevDogs.TruckSimulator.Core;
using DevDogs.TruckSimulator.Core.AddOns;
using DevDogs.TruckSimulator.Core.Air;
using DevDogs.TruckSimulator.Core.Companies;
using DevDogs.TruckSimulator.Core.Diagnostics;
using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Sections;
using DevDogs.TruckSimulator.Core.Steering;
using DevDogs.TruckSimulator.Core.Telemetry;
using DevDogs.TruckSimulator.Core.Updates;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// Everything the plugin page needs from the plugin.
/// </summary>
/// <param name="Settings">The user settings to edit.</param>
/// <param name="Recording">The telemetry recording section to control.</param>
/// <param name="RecordingsFolder">The folder recordings are written to.</param>
/// <param name="Monitor">The live telemetry capture.</param>
/// <param name="PropertyPrefix">The prefix SimHub puts before this plugin's names, for example <c>DDTruckPlugin.</c>.</param>
/// <param name="Version">The plugin version to show.</param>
/// <param name="Updater">The update check and install; <see langword="null"/> when the version cannot be compared.</param>
/// <param name="RestartSimHub">Asks SimHub to restart; <see langword="false"/> when this SimHub cannot be asked.</param>
/// <param name="PluginFolder">The folder that holds this plugin's DLL (SimHub's folder).</param>
/// <param name="NavigationDashInstaller">Installs Navigation Dash; <see langword="null"/> when it cannot be offered.</param>
/// <param name="RadarLists">The camera list each game uses (docs/adr/ADR-0012).</param>
/// <param name="RadarBuilder">Runs the radar data builder.</param>
/// <param name="DashboardUpdater">Installs and updates the Trucker Information dashboard; <see langword="null"/> when it cannot be offered.</param>
/// <param name="Companies">The company data from the loaded profile's active mods (docs/adr/ADR-0015).</param>
/// <param name="WheelBase">Tells what AZOM, the wheel base and the vehicle setup are doing now (docs/adr/ADR-0016).</param>
/// <param name="AirTanks">Each truck model's learned full air pressure, to list, edit and forget (docs/adr/ADR-0017).</param>
/// <param name="History">The drive history, for the History tab (docs/adr/ADR-0018).</param>
internal sealed record SettingsPageModel(
    PluginSettings Settings,
    RecordingSection Recording,
    string RecordingsFolder,
    LiveTelemetryMonitor Monitor,
    string PropertyPrefix,
    string Version,
    Updater? Updater,
    Func<bool> RestartSimHub,
    string PluginFolder,
    NavigationDashInstaller? NavigationDashInstaller,
    CameraLists RadarLists,
    RadarBuildRunner RadarBuilder,
    DashboardUpdater? DashboardUpdater,
    CompanyData Companies,
    Func<WheelBaseStatus> WheelBase,
    AirTankPage AirTanks,
    HistoryPage History);

/// <summary>
/// What the Air pressure rows of the plugin page need from the plugin (docs/adr/ADR-0017). Each change is saved soon.
/// </summary>
/// <param name="Memory">The learned values.</param>
/// <param name="Set">Sets a model's full pressure, in psi, as typed on the page: a correction that play can still change.</param>
/// <param name="Forget">Forgets one model's value: it has the game's tank again and learns again.</param>
/// <param name="ForgetAll">Forgets every learned value.</param>
/// <param name="InPsi">Tells whether a game's rows are in psi rather than bar (<see cref="AirTankUnits"/>).</param>
/// <param name="Driven">The model driven now; <see langword="null"/> when none (no game, no air, no id).</param>
internal sealed record AirTankPage(
    AirTankMemory Memory,
    Action<TruckGame, string, double> Set,
    Action<TruckGame, string> Forget,
    Action ForgetAll,
    Func<TruckGame, bool> InPsi,
    Func<AirTank?> Driven);

/// <summary>
/// One choice of a setting shown in a drop-down.
/// </summary>
/// <typeparam name="T">The setting's value type.</typeparam>
/// <param name="Value">The value stored in the settings.</param>
/// <param name="Label">The text shown.</param>
internal sealed record SettingOption<T>(
    T Value,
    string Label);

/// <summary>
/// One row of the live telemetry tab. Rows are created once per name and updated in place, so the
/// grids keep their scroll position and selection while values change.
/// </summary>
/// <param name="name">The field or property name.</param>
/// <param name="source">Where the value comes from; empty when not applicable.</param>
internal sealed class LiveRow(
    string name,
    string source) : INotifyPropertyChanged
{
    private string _value = "";

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets the field or property name.</summary>
    public string Name { get; } = name;

    /// <summary>Gets where the value comes from.</summary>
    public string Source { get; } = source;

    /// <summary>Gets the formatted current value.</summary>
    public string Value
    {
        get => _value;
        private set
        {
            if (_value != value)
            {
                _value = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
            }
        }
    }

    /// <summary>
    /// Shows a new value.
    /// </summary>
    /// <param name="value">The raw value.</param>
    public void Update(object? value) => Value = Format(value);

    /// <summary>
    /// Formats a value for display: numbers to three decimals, culture-independent.
    /// </summary>
    /// <param name="value">The raw value.</param>
    /// <returns>The display text.</returns>
    internal static string Format(object? value) => value switch
    {
        null => "",
        float f => f.ToString("0.###", CultureInfo.InvariantCulture),
        double d => d.ToString("0.###", CultureInfo.InvariantCulture),
        TimeSpan t => t.ToString("c", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };
}
