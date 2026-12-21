using System;
using System.Globalization;
using DevDogs.TruckSimulator.Core.Steering;
using SimHub.Plugins;

namespace DevDogs.TruckSimulator;

/// <summary>
/// Reads and steps the MOZA wheel base's force feedback settings through the AZOM plugin's own SimHub properties
/// (<c>MozaPlugin.AZOM.&lt;Name&gt;</c>, in the Base tab's units, -1 when not supported) and step actions
/// (<c>MozaPlugin.AZOM.&lt;Name&gt;Up</c> / <c>Down</c> / <c>UpCoarse</c> / <c>DownCoarse</c>), as AZOM's own control dash
/// does (docs/adr/ADR-0016). A step does what AZOM's slider does: writes the base and saves AZOM's profile.
/// </summary>
/// <param name="pluginManager">The SimHub plugin manager.</param>
internal sealed class AzomForceFeedbackControl(PluginManager pluginManager) : IForceFeedbackControl
{
    /// <summary>
    /// The prefix SimHub gives AZOM's properties and actions: its plugin type's name, <c>MozaPlugin</c>, then the
    /// <c>AZOM.</c> AZOM puts before each name.
    /// </summary>
    internal const string Prefix = "MozaPlugin.AZOM.";

    /// <inheritdoc />
    public bool Available => Connected == true;

    /// <summary>
    /// Gets AZOM's <c>BaseConnected</c>: whether the wheel base is connected; <see langword="null"/> when AZOM is not in
    /// SimHub.
    /// </summary>
    public bool? Connected => pluginManager.GetPropertyValue(Prefix + "BaseConnected") as bool?;

    /// <inheritdoc />
    public int? Read(string setting)
    {
        var value = pluginManager.GetPropertyValue(Prefix + setting);
        if (value is null or bool)
        {
            return null;
        }

        try
        {
            var number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            return number < 0 || double.IsNaN(number) ? null : (int)Math.Round(number);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public void Step(
        string setting,
        bool up,
        bool coarse) =>
        // preventEvents, as AZOM's control dash buttons do: a step is not a button press of the player's.
        pluginManager.TriggerAction(Prefix + setting + (up ? "Up" : "Down") + (coarse ? "Coarse" : ""), true);
}
