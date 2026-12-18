using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DevDogs.TruckSimulator.Core.Radar;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Companies;

/// <summary>
/// The company data for Navigation Dash (docs/adr/ADR-0015): an AppDomain data slot holding BCL types only, as the radar
/// slot (docs/adr/ADR-0012), so neither plugin references the other's assembly. This plugin sets it; Navigation Dash
/// reads it and shows the names and logos the loaded profile's active mods give.
/// </summary>
public static class CompanySlot
{
    /// <summary>
    /// The AppDomain data slot: a read-only <see cref="IDictionary{TKey, TValue}"/> of string to object with
    /// <c>version</c> (string), <c>describe</c>, <c>companies</c> and <c>logo</c> (see <see cref="Create"/>). A breaking
    /// change needs a new name (<c>...Companies.v2</c>).
    /// </summary>
    public const string SlotName = "DevDogs.TruckSimulator.Companies.v1";

    private static readonly object Gate = new();

    /// <summary>
    /// Creates the slot's entry. Its delegates, with game ids <c>ets2</c> / <c>ats</c> (any case; another id is no game,
    /// with state <c>none</c> and no companies):
    /// <list type="bullet">
    /// <item><c>describe</c>: <c>Func&lt;string, IDictionary&lt;string, object&gt;&gt;</c>: <c>state</c> (string:
    /// <c>ready</c>, <c>building</c> or <c>none</c>), <c>stamp</c> (string; changes whenever the merged data changes;
    /// <c>game</c> when the mods change nothing), <c>mods</c> (<c>string[]</c>, the mods that change companies, load
    /// order, lowest priority first) and, when there is one, <c>problem</c> (string).</item>
    /// <item><c>companies</c>: <c>Func&lt;string, IReadOnlyList&lt;IDictionary&lt;string, object&gt;&gt;&gt;</c>: one
    /// entry per company the active mods define, add or bring a logo for: <c>token</c> (string), <c>name</c> (string,
    /// the name to show, which may be the game's when the top mod that defines the company keeps it; absent when the
    /// mods only bring its logo), <c>added</c> (bool: the game has no such company) and <c>logo</c> (bool).</item>
    /// <item><c>logo</c>: <c>Func&lt;string, string, byte[]?&gt;</c> (game, token): the logo the mods bring, as a PNG
    /// (8-bit RGBA, the game's size, usually 128 x 32; a copy the caller may keep), or null.</item>
    /// </list>
    /// Only what the mods change: the game's own names and logos are not in it. Null arguments throw
    /// <see cref="ArgumentNullException"/>.
    /// </summary>
    /// <param name="version">This plugin's version: <c>X.Y.Z</c>, or <c>X.Y.Z-dev.N</c> for a dev build.</param>
    /// <param name="data">The company data.</param>
    /// <returns>The entry.</returns>
    public static IDictionary<string, object> Create(
        string version,
        CompanyData data)
    {
        if (version is null)
        {
            throw new ArgumentNullException(nameof(version));
        }

        if (data is null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        return new ReadOnlyDictionary<string, object>(new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["version"] = version,
            ["describe"] = new Func<string, IDictionary<string, object>>(game => Describe(data, RadarSlot.Game(game, nameof(game)))),
            ["companies"] = new Func<string, IReadOnlyList<IDictionary<string, object>>>(game => Companies(data, RadarSlot.Game(game, nameof(game)))),
            ["logo"] = new Func<string, string, byte[]?>((game, token) => (byte[]?)data.Logo(
                RadarSlot.Game(game, nameof(game)),
                token ?? throw new ArgumentNullException(nameof(token)))?.Clone()),
        });
    }

    /// <summary>
    /// Puts an entry in the slot, in place of any other.
    /// </summary>
    /// <param name="entry">The entry, from <see cref="Create"/>.</param>
    public static void Register(IDictionary<string, object> entry)
    {
        lock (Gate)
        {
            AppDomain.CurrentDomain.SetData(SlotName, entry ?? throw new ArgumentNullException(nameof(entry)));
        }
    }

    /// <summary>
    /// Empties the slot while it still holds <paramref name="entry"/>, so the old plugin instance of a game switch cannot
    /// remove the new one's entry.
    /// </summary>
    /// <param name="entry">The entry this instance registered.</param>
    public static void Unregister(IDictionary<string, object>? entry)
    {
        lock (Gate)
        {
            if (entry is not null && ReferenceEquals(AppDomain.CurrentDomain.GetData(SlotName), entry))
            {
                AppDomain.CurrentDomain.SetData(SlotName, null);
            }
        }
    }

    /// <summary>
    /// <c>describe</c>'s answer.
    /// </summary>
    /// <param name="data">The company data.</param>
    /// <param name="game">The game.</param>
    /// <returns>The keys.</returns>
    internal static IDictionary<string, object> Describe(
        CompanyData data,
        TruckGame game)
    {
        var view = game == TruckGame.Unknown ? CompanyView.Empty : data.View(game);
        var result = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["state"] = view.State switch
            {
                CompanyDataState.Ready => "ready",
                CompanyDataState.Building => "building",
                _ => "none",
            },
            ["stamp"] = view.Stamp,
            ["mods"] = view.Mods.ToArray(),
        };
        if (view.Problem is { } problem)
        {
            result["problem"] = problem;
        }

        return result;
    }

    /// <summary>
    /// <c>companies</c>' answer.
    /// </summary>
    /// <param name="data">The company data.</param>
    /// <param name="game">The game.</param>
    /// <returns>The companies.</returns>
    internal static IReadOnlyList<IDictionary<string, object>> Companies(
        CompanyData data,
        TruckGame game)
    {
        if (game == TruckGame.Unknown)
        {
            return [];
        }

        return data.View(game).Companies
            .Select(company =>
            {
                IDictionary<string, object> entry = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["token"] = company.Token,
                    ["added"] = company.Added,
                    ["logo"] = company.Logo,
                };
                if (company.Name is { } name)
                {
                    entry["name"] = name;
                }

                return entry;
            })
            .ToList();
    }
}
