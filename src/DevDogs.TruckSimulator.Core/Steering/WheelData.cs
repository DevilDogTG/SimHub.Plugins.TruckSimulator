using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;

namespace DevDogs.TruckSimulator.Core.Steering;

/// <summary>
/// What the vehicle setup knows now, for tools that read it from another thread.
/// </summary>
/// <param name="VehicleId">The game's vehicle id; empty when not known.</param>
/// <param name="Class">What the vehicle is; <see cref="VehicleClass.Unknown"/> when both parts are off or not known.</param>
/// <param name="LockTarget">The steering lock asked for, in degrees; 0 when the lock part is off or not known.</param>
/// <param name="ForceFeedbackClass">Whose force feedback set is asked for; <see cref="VehicleClass.Unknown"/> when off.</param>
/// <param name="Game">The game whose set is used; <see cref="Telemetry.TruckGame.Unknown"/> when <paramref name="Class"/> is.</param>
public sealed record VehicleSetupState(
    string VehicleId,
    VehicleClass Class,
    int LockTarget,
    VehicleClass ForceFeedbackClass,
    Telemetry.TruckGame Game)
{
    /// <summary>Gets the state before anything is known.</summary>
    public static VehicleSetupState None { get; } =
        new("", VehicleClass.Unknown, 0, VehicleClass.Unknown, Telemetry.TruckGame.Unknown);
}

/// <summary>
/// The wheel data the plugin serves to tools on this PC (docs/adr/ADR-0016, wheel data for tools): one JSON object with
/// the time, the game, the vehicle and its class, the steering lock, and the AZOM plugin's values by AZOM's own names,
/// its settings and what the wheel base measures.
/// </summary>
public static class WheelData
{
    /// <summary>
    /// AZOM's settings served, by AZOM's names (SimHub property <c>MozaPlugin.AZOM.&lt;Name&gt;</c>, the units of AZOM's
    /// Base tab; -1 when the base does not support one).
    /// </summary>
    public static IReadOnlyList<string> AzomSettings { get; } =
    [
        "FfbStrength", "Torque", "Rotation", "Damper", "Friction", "Inertia", "Spring", "NaturalInertia",
        "GameDamper", "GameFriction", "GameInertia", "GameSpring", "SpeedDamping", "SpeedDampingPoint", "RoadSensitivity",
    ];

    /// <summary>
    /// AZOM's live values served: <c>CurrentTorque</c> / <c>CurrentTorqueRaw</c> (the motor's torque in Nm, unsigned /
    /// signed, which AZOM reads from the base 5 times a second), <c>MaxTorque</c> (the peak this game session),
    /// <c>TorqueLimit</c> (the base's rated Nm), <c>SteeringAngle</c> (degrees, from the wheel's own input) and
    /// <c>SteeringPosition</c> (0..100, 50 = centre), the temperatures (AZOM's unit setting), <c>BaseState</c> and
    /// <c>BaseConnected</c>.
    /// </summary>
    public static IReadOnlyList<string> AzomLive { get; } =
    [
        "BaseConnected", "CurrentTorque", "CurrentTorqueRaw", "MaxTorque", "TorqueLimit", "SteeringAngle", "SteeringPosition",
        "MotorTemp", "MosfetTemp", "McuTemp", "BaseState",
    ];

    /// <summary>
    /// Writes the wheel data as one JSON object.
    /// </summary>
    /// <param name="utcNow">The time, UTC.</param>
    /// <param name="game">The game running (<c>Ets2</c>, <c>Ats</c>), or <c>Unknown</c>.</param>
    /// <param name="state">The vehicle setup's state.</param>
    /// <param name="lockApplied">The base's lock as last read or written; <see langword="null"/> when not known.</param>
    /// <param name="azom">Reads one of AZOM's values by name; <see langword="null"/> when AZOM does not have it.</param>
    /// <returns>The JSON.</returns>
    public static string Json(
        DateTime utcNow,
        string game,
        VehicleSetupState state,
        int? lockApplied,
        Func<string, object?> azom)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        using (var json = new JsonTextWriter(text))
        {
            json.WriteStartObject();
            json.WritePropertyName("time");
            json.WriteValue(utcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
            json.WritePropertyName("unixMs");
            json.WriteValue((long)(utcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds);
            json.WritePropertyName("game");
            json.WriteValue(game);
            json.WritePropertyName("vehicleId");
            json.WriteValue(state.VehicleId);
            json.WritePropertyName("vehicleClass");
            json.WriteValue(ClassName(state.Class));
            json.WritePropertyName("lockTarget");
            json.WriteValue(state.LockTarget);
            json.WritePropertyName("lockApplied");
            json.WriteValue(lockApplied ?? 0);
            json.WritePropertyName("ffbSet");
            json.WriteValue(ClassName(state.ForceFeedbackClass));
            json.WritePropertyName("azom");
            json.WriteStartObject();
            foreach (var name in AzomLive)
            {
                WriteAzom(json, name, azom);
            }

            foreach (var name in AzomSettings)
            {
                WriteAzom(json, name, azom);
            }

            json.WriteEndObject();
            json.WriteEndObject();
        }

        return text.ToString();
    }

    private static string ClassName(VehicleClass vehicleClass) =>
        vehicleClass == VehicleClass.Unknown ? "" : vehicleClass.ToString();

    private static void WriteAzom(
        JsonTextWriter json,
        string name,
        Func<string, object?> azom)
    {
        object? value;
        try
        {
            value = azom(name);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException)
        {
            value = null;
        }

        json.WritePropertyName(name);
        switch (value)
        {
            case null:
                json.WriteNull();
                break;
            case bool flag:
                json.WriteValue(flag);
                break;
            case double real when double.IsNaN(real) || double.IsInfinity(real):
                json.WriteNull();
                break;
            case float single when float.IsNaN(single) || float.IsInfinity(single):
                json.WriteNull();
                break;
            case IConvertible number when IsNumber(number):
                json.WriteValue(Convert.ToDouble(number, CultureInfo.InvariantCulture) is var d && d == Math.Floor(d) && Math.Abs(d) < long.MaxValue
                    ? (object)(long)d
                    : Math.Round(d, 3));
                break;
            default:
                json.WriteValue(Convert.ToString(value, CultureInfo.InvariantCulture));
                break;
        }
    }

    private static bool IsNumber(IConvertible value) => value.GetTypeCode() switch
    {
        TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32
            or TypeCode.Int64 or TypeCode.UInt64 or TypeCode.Single or TypeCode.Double or TypeCode.Decimal => true,
        _ => false,
    };
}
