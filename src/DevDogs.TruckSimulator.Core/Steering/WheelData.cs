using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DevDogs.TruckSimulator.Core.Telemetry;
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
/// the time, the game, the vehicle and its class, the steering lock, the AZOM plugin's values by AZOM's own names, its
/// settings and what the wheel base measures, and the truck's cab and the driver's head from the game (1.20.0).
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
    /// Gets the keys of the <c>cabin</c> object, in order: the cab's offset on the chassis (metres, degrees), its angular
    /// velocity (degrees per second) and its angular acceleration (degrees per second²).
    /// </summary>
    public static IReadOnlyList<string> CabinKeys { get; } =
    [
        "x", "y", "z", "heading", "pitch", "roll",
        "angularVelocityX", "angularVelocityY", "angularVelocityZ",
        "angularAccelerationX", "angularAccelerationY", "angularAccelerationZ",
    ];

    /// <summary>Gets the keys of the <c>head</c> object, in order: the driver's head offset in the cab (metres, degrees).</summary>
    public static IReadOnlyList<string> HeadKeys { get; } = ["x", "y", "z", "heading", "pitch", "roll"];

    /// <summary>
    /// Writes the wheel data as one JSON object.
    /// </summary>
    /// <param name="utcNow">The time, UTC.</param>
    /// <param name="game">The game running (<c>Ets2</c>, <c>Ats</c>), or <c>Unknown</c>.</param>
    /// <param name="state">The vehicle setup's state.</param>
    /// <param name="lockApplied">The base's lock as last read or written; <see langword="null"/> when not known.</param>
    /// <param name="azom">Reads one of AZOM's values by name; <see langword="null"/> when AZOM does not have it.</param>
    /// <param name="cab">
    /// The cab and head from the game's last update; <see langword="null"/> when no game runs. Each value missing is
    /// written as <c>null</c>, every key always there.
    /// </param>
    /// <returns>The JSON.</returns>
    public static string Json(
        DateTime utcNow,
        string game,
        VehicleSetupState state,
        int? lockApplied,
        Func<string, object?> azom,
        CabMotion? cab = null)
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

            json.WritePropertyName("cabin");
            json.WriteStartObject();
            WritePlacement(json, cab?.Cabin);
            WriteVector(json, "angularVelocity", cab?.CabinAngularVelocity);
            WriteVector(json, "angularAcceleration", cab?.CabinAngularAcceleration);
            json.WriteEndObject();

            json.WritePropertyName("head");
            json.WriteStartObject();
            WritePlacement(json, cab?.Head);
            json.WriteEndObject();

            json.WriteEndObject();
        }

        return text.ToString();
    }

    private static void WritePlacement(
        JsonTextWriter json,
        CabPlacement? placement)
    {
        WriteNumber(json, "x", placement?.X);
        WriteNumber(json, "y", placement?.Y);
        WriteNumber(json, "z", placement?.Z);
        WriteNumber(json, "heading", placement?.Heading);
        WriteNumber(json, "pitch", placement?.Pitch);
        WriteNumber(json, "roll", placement?.Roll);
    }

    private static void WriteVector(
        JsonTextWriter json,
        string name,
        CabVector? vector)
    {
        WriteNumber(json, name + "X", vector?.X);
        WriteNumber(json, name + "Y", vector?.Y);
        WriteNumber(json, name + "Z", vector?.Z);
    }

    /// <summary>
    /// Writes a cab or head value to 5 decimals (0.01 mm, 0.00001°): enough for a cab that moves millimetres, without the
    /// float's noise in the last digits. Missing, NaN or infinite is <c>null</c>.
    /// </summary>
    private static void WriteNumber(
        JsonTextWriter json,
        string name,
        double? value)
    {
        json.WritePropertyName(name);
        if (value is { } number && !double.IsNaN(number) && !double.IsInfinity(number))
        {
            json.WriteValue(Math.Round(number, 5));
        }
        else
        {
            json.WriteNull();
        }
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
