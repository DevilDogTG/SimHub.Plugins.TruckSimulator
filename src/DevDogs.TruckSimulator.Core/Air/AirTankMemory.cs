using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DevDogs.TruckSimulator.Core.Telemetry;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DevDogs.TruckSimulator.Core.Air;

/// <summary>
/// One truck model's learned full air pressure.
/// </summary>
/// <param name="Game">The game.</param>
/// <param name="Model">The model, as <see cref="AirTankMemory.Model"/> writes it, for example <c>man.tgx_euro6</c>.</param>
/// <param name="Psi">The full air pressure, in psi.</param>
public sealed record AirTank(
    TruckGame Game,
    string Model,
    double Psi);

/// <summary>
/// The full air pressure of each truck model, per game, as learned in play (docs/adr/ADR-0017). The SCS telemetry has
/// no air tank maximum, so a model never learned has the game's own default tank (<see cref="DefaultPsi"/>). Safe to use
/// from several threads: SimHub's data thread learns, the plugin page reads and forgets, a pool thread saves.
/// </summary>
public sealed class AirTankMemory
{
    /// <summary>ETS2's default air tank, 10 bar, in psi (game data 1.62: every truck chassis without its own value).</summary>
    public const double Ets2DefaultPsi = 145.04;

    /// <summary>ATS's air tank, 8.5 bar, in psi (game data 1.62: every truck chassis).</summary>
    public const double AtsDefaultPsi = 123.28;

    /// <summary>Readings at or above this, in psi, are glitches and never learned (as the Trucker Information dashboard).</summary>
    public const double GlitchPsi = 250;

    private const int FileVersion = 1;
    private const string VehiclePrefix = "vehicle.";

    private readonly object _gate = new();
    private readonly Dictionary<string, double> _ets2 = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _ats = new(StringComparer.Ordinal);
    private long _version;

    /// <summary>Gets a number that changes whenever a value is set or forgotten, for the saver.</summary>
    public long Version
    {
        get
        {
            lock (_gate)
            {
                return _version;
            }
        }
    }

    /// <summary>
    /// Gets the game's own air tank, the value of a model never learned.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>ATS: <see cref="AtsDefaultPsi"/>; any other game: <see cref="Ets2DefaultPsi"/>.</returns>
    public static double DefaultPsi(TruckGame game) => game == TruckGame.Ats ? AtsDefaultPsi : Ets2DefaultPsi;

    /// <summary>
    /// Writes a game's vehicle id as a model key: lower case, without the <c>vehicle.</c> prefix the game puts before it,
    /// as <see cref="Steering.VehicleClassifier"/> does, so <c>vehicle.scania.r_2016</c> and <c>scania.r_2016</c> are one model.
    /// </summary>
    /// <param name="vehicleId">The game's vehicle id.</param>
    /// <returns>The model key; empty when unknown.</returns>
    public static string Model(string? vehicleId)
    {
        var name = (vehicleId ?? "").Trim().ToLowerInvariant();
        return name.StartsWith(VehiclePrefix, StringComparison.Ordinal) ? name.Substring(VehiclePrefix.Length) : name;
    }

    /// <summary>
    /// Tells whether a pressure can be a tank's: above 0 and below <see cref="GlitchPsi"/>.
    /// </summary>
    /// <param name="psi">The pressure, in psi.</param>
    /// <returns><see langword="true"/> when it can.</returns>
    public static bool IsPlausible(double psi) => psi > 0 && psi < GlitchPsi;

    /// <summary>
    /// Reads a memory from its JSON file text.
    /// </summary>
    /// <param name="json">The text.</param>
    /// <returns>The memory; values that are not plausible pressures are left out.</returns>
    /// <exception cref="JsonException">The text is not a JSON object.</exception>
    public static AirTankMemory FromJson(string json)
    {
        var root = JObject.Parse(json);
        var memory = new AirTankMemory();
        Read(root["ets2"], memory._ets2);
        Read(root["ats"], memory._ats);
        return memory;
    }

    /// <summary>
    /// Gets a model's learned full pressure.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="vehicleId">The game's vehicle id, with or without <c>vehicle.</c>.</param>
    /// <returns>The pressure in psi; <see langword="null"/> when not learned.</returns>
    public double? Learned(
        TruckGame game,
        string? vehicleId)
    {
        var model = Model(vehicleId);
        lock (_gate)
        {
            return For(game) is { } values && values.TryGetValue(model, out var psi) ? psi : null;
        }
    }

    /// <summary>
    /// Gets a model's full pressure: learned, else the game's default.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="vehicleId">The game's vehicle id.</param>
    /// <returns>The pressure in psi.</returns>
    public double TankMax(
        TruckGame game,
        string? vehicleId) => Learned(game, vehicleId) ?? DefaultPsi(game);

    /// <summary>
    /// Sets a model's full pressure, rounded to 0.01 psi.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="vehicleId">The game's vehicle id.</param>
    /// <param name="psi">The full pressure, in psi.</param>
    /// <returns><see langword="true"/> when the stored value changed; <see langword="false"/> for an unknown game, an empty id or a pressure that is not plausible.</returns>
    public bool Set(
        TruckGame game,
        string? vehicleId,
        double psi)
    {
        var model = Model(vehicleId);
        if (model.Length == 0 || !IsPlausible(psi))
        {
            return false;
        }

        var rounded = Math.Round(psi, 2, MidpointRounding.AwayFromZero);
        lock (_gate)
        {
            if (For(game) is not { } values || (values.TryGetValue(model, out var old) && old == rounded))
            {
                return false;
            }

            values[model] = rounded;
            _version++;
            return true;
        }
    }

    /// <summary>
    /// Forgets every learned value of both games.
    /// </summary>
    /// <returns><see langword="true"/> when there was anything to forget.</returns>
    public bool Forget()
    {
        lock (_gate)
        {
            if (_ets2.Count == 0 && _ats.Count == 0)
            {
                return false;
            }

            _ets2.Clear();
            _ats.Clear();
            _version++;
            return true;
        }
    }

    /// <summary>
    /// Forgets one model's learned value: it has the game's default tank again, and learns again as its tank fills.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="vehicleId">The game's vehicle id, with or without <c>vehicle.</c>.</param>
    /// <returns><see langword="true"/> when the model had a value.</returns>
    public bool Forget(
        TruckGame game,
        string? vehicleId)
    {
        var model = Model(vehicleId);
        lock (_gate)
        {
            if (For(game) is not { } values || !values.Remove(model))
            {
                return false;
            }

            _version++;
            return true;
        }
    }

    /// <summary>
    /// Counts a game's learned models.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The count; 0 for an unknown game.</returns>
    public int Count(TruckGame game)
    {
        lock (_gate)
        {
            return For(game)?.Count ?? 0;
        }
    }

    /// <summary>
    /// Lists every learned value, ETS2 first, each game's by model.
    /// </summary>
    /// <returns>The values.</returns>
    public IReadOnlyList<AirTank> Entries()
    {
        lock (_gate)
        {
            return _ets2.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => new AirTank(TruckGame.Ets2, entry.Key, entry.Value))
                .Concat(_ats.OrderBy(entry => entry.Key, StringComparer.Ordinal).Select(entry => new AirTank(TruckGame.Ats, entry.Key, entry.Value)))
                .ToList();
        }
    }

    /// <summary>
    /// Writes the memory as its JSON file text, with the <see cref="Version"/> it holds.
    /// </summary>
    /// <returns>The text and the version.</returns>
    public (string Json, long Version) Snapshot()
    {
        lock (_gate)
        {
            var root = new JObject
            {
                ["version"] = FileVersion,
                ["ets2"] = Write(_ets2),
                ["ats"] = Write(_ats),
            };
            return (root.ToString(Formatting.Indented), _version);
        }
    }

    private static JObject Write(Dictionary<string, double> values)
    {
        var json = new JObject();
        foreach (var entry in values.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            json[entry.Key] = entry.Value;
        }

        return json;
    }

    private static void Read(
        JToken? token,
        Dictionary<string, double> values)
    {
        if (token is not JObject game)
        {
            return;
        }

        foreach (var property in game.Properties())
        {
            var model = Model(property.Name);
            if (model.Length > 0
                && property.Value.Type is JTokenType.Float or JTokenType.Integer
                && double.TryParse(property.Value.ToString(Formatting.None), NumberStyles.Float, CultureInfo.InvariantCulture, out var psi)
                && IsPlausible(psi))
            {
                values[model] = Math.Round(psi, 2, MidpointRounding.AwayFromZero);
            }
        }
    }

    private Dictionary<string, double>? For(TruckGame game) => game switch
    {
        TruckGame.Ets2 => _ets2,
        TruckGame.Ats => _ats,
        _ => null,
    };
}
