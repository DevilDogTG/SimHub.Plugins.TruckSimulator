using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Jobs;

/// <summary>
/// A company's depot: the company, its name, the city and where it is.
/// </summary>
/// <param name="Company">The company token, for example <c>cont_port</c>.</param>
/// <param name="Name">The company's name, for example <c>Container port</c>.</param>
/// <param name="City">The city token.</param>
/// <param name="X">World X, in metres.</param>
/// <param name="Z">World Z, in metres.</param>
public sealed record Depot(
    string Company,
    string Name,
    string City,
    double X,
    double Z);

/// <summary>
/// Every company depot of one game, by city (<c>depots.csv</c>: <c>company,city,x,z,name</c>; docs/adr/ADR-0014).
/// </summary>
public sealed class DepotList
{
    private readonly Dictionary<string, List<Depot>> _byCity = new(StringComparer.Ordinal);

    private DepotList()
    {
    }

    /// <summary>Gets the number of depots.</summary>
    public int Count { get; private set; }

    /// <summary>
    /// Reads a list. Lines that do not parse are left out.
    /// </summary>
    /// <param name="reader">The list's text, header first.</param>
    /// <returns>The list.</returns>
    public static DepotList Parse(TextReader reader)
    {
        var list = new DepotList();
        var header = true;
        while (reader.ReadLine() is { } line)
        {
            if (header)
            {
                header = false;
                continue;
            }

            var parts = line.Split([','], 5);
            if (parts.Length < 4
                || parts[0].Length == 0
                || parts[1].Length == 0
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                || !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
            {
                continue;
            }

            var name = parts.Length > 4 && parts[4].Trim().Length > 0 ? parts[4].Trim() : parts[0];
            if (!list._byCity.TryGetValue(parts[1], out var depots))
            {
                list._byCity[parts[1]] = depots = [];
            }

            depots.Add(new Depot(parts[0], name, parts[1], x, z));
            list.Count++;
        }

        return list;
    }

    /// <summary>
    /// The depot of a city nearest a point, within a distance.
    /// </summary>
    /// <param name="city">The city token.</param>
    /// <param name="x">The point's world X.</param>
    /// <param name="z">The point's world Z.</param>
    /// <param name="maxMetres">How far the depot may be.</param>
    /// <returns>The depot, or <see langword="null"/> when none of the city's is that near.</returns>
    public Depot? Nearest(
        string city,
        double x,
        double z,
        double maxMetres)
    {
        if (!_byCity.TryGetValue(city, out var depots))
        {
            return null;
        }

        Depot? best = null;
        var bestDistance = maxMetres;
        foreach (var depot in depots)
        {
            var distance = Math.Sqrt(((depot.X - x) * (depot.X - x)) + ((depot.Z - z) * (depot.Z - z)));
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                best = depot;
            }
        }

        return best;
    }

    /// <summary>
    /// The list that comes with the plugin for a game.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The list, or <see langword="null"/> for a game without one.</returns>
    public static DepotList? LoadEmbedded(TruckGame game)
    {
        var folder = game switch
        {
            TruckGame.Ets2 => "ets2",
            TruckGame.Ats => "ats",
            _ => null,
        };
        if (folder is null)
        {
            return null;
        }

        using var stream = typeof(DepotList).Assembly.GetManifestResourceStream($"DevDogs.TruckSimulator.Jobs/{folder}/depots.csv");
        return stream is null ? null : Parse(new StreamReader(stream));
    }
}

/// <summary>
/// The depot list to use for each game: the one the radar data builder built from the player's game (beside its
/// camera list), else the one that comes with the plugin. Re-reads a built list when its file changes. Thread-safe.
/// </summary>
/// <param name="builtFolder">The game's built-list folder (the camera list's), or <see langword="null"/>.</param>
/// <param name="builtIn">Loads the list that comes with the plugin, usually <see cref="DepotList.LoadEmbedded"/>.</param>
public sealed class DepotLists(
    Func<TruckGame, string?> builtFolder,
    Func<TruckGame, DepotList?> builtIn)
{
    /// <summary>The built list's file name, beside the camera list.</summary>
    public const string FileName = "depots.csv";

    private readonly object _gate = new();
    private readonly Dictionary<TruckGame, (string Path, DateTime Written, long Length, DepotList List)> _built = [];
    private readonly Dictionary<TruckGame, DepotList?> _builtIn = [];

    /// <summary>
    /// Gets a game's depot list.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>The list, or <see langword="null"/> when there is none.</returns>
    public DepotList? For(TruckGame game)
    {
        lock (_gate)
        {
            if (Built(game) is { } built)
            {
                return built;
            }

            if (!_builtIn.TryGetValue(game, out var list))
            {
                _builtIn[game] = list = builtIn(game);
            }

            return list;
        }
    }

    private DepotList? Built(TruckGame game)
    {
        if (builtFolder(game) is not { } folder)
        {
            return null;
        }

        try
        {
            var file = new FileInfo(Path.Combine(folder, FileName));
            if (!file.Exists)
            {
                _built.Remove(game);
                return null;
            }

            if (_built.TryGetValue(game, out var cached)
                && cached.Path == file.FullName && cached.Written == file.LastWriteTimeUtc && cached.Length == file.Length)
            {
                return cached.List;
            }

            using var reader = new StreamReader(new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            var list = DepotList.Parse(reader);
            if (list.Count == 0)
            {
                return null;
            }

            _built[game] = (file.FullName, file.LastWriteTimeUtc, file.Length, list);
            return list;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return _built.TryGetValue(game, out var cached) ? cached.List : null;
        }
    }
}
