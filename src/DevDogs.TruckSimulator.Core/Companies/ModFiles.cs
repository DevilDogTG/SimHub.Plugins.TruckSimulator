using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.Jobs;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Companies;

/// <summary>
/// Finds a mod given by a tool (docs/adr/ADR-0015, "Mods given one by one"): a file, a folder, a Workshop item or a
/// package name, as <see cref="CompanyData.RefreshMods"/> takes them.
/// </summary>
internal static class ModFiles
{
    private static readonly Regex ActiveWorkshopMod = new(
        @"Active workshop mod ID (?<id>\d+) \(name: (?<name>.*?), version: (?<version>.*?), author:",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// The mods installed for a game, as <see cref="Resolve"/> takes them: the <c>.scs</c> / <c>.zip</c> files of the
    /// game's <c>mod</c> folder, then the Workshop items (folders) of the game's Steam library, each by name.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="documents">The user's Documents folder.</param>
    /// <param name="workshopFolder">The game's Workshop items' folder, or <see langword="null"/>.</param>
    /// <returns>The mods' paths.</returns>
    public static IReadOnlyList<string> Installed(
        TruckGame game,
        string documents,
        string? workshopFolder)
    {
        var mods = new List<string>();
        if (ModLocator.LocalFolder(game, documents) is { } local && Directory.Exists(local))
        {
            mods.AddRange(Directory.GetFiles(local)
                .Where(f => f.EndsWith(".scs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
        }

        if (workshopFolder is not null && Directory.Exists(workshopFolder))
        {
            mods.AddRange(Directory.GetDirectories(workshopFolder)
                .Where(d => WorkshopId(d) is not null)
                .OrderBy(d => d, StringComparer.OrdinalIgnoreCase));
        }

        return mods;
    }

    /// <summary>
    /// The names and versions the game logged for the Workshop mods active in its last run
    /// (<c>[mods] Active workshop mod ID &lt;id&gt; (name: ..., version: ..., author: ...)</c>): many Workshop items'
    /// manifests have no name of their own.
    /// </summary>
    /// <param name="gameLog">The game's <c>game.log.txt</c>.</param>
    /// <returns>Name and version by item id; empty when there is no log.</returns>
    public static Dictionary<ulong, (string Name, string Version)> WorkshopNames(string gameLog)
    {
        var names = new Dictionary<ulong, (string, string)>();
        try
        {
            if (!File.Exists(gameLog))
            {
                return names;
            }

            using var reader = new StreamReader(new FileStream(gameLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            while (reader.ReadLine() is { } line)
            {
                if (line.IndexOf("Active workshop mod ID", StringComparison.Ordinal) >= 0
                    && ActiveWorkshopMod.Match(line) is { Success: true } match
                    && ulong.TryParse(match.Groups["id"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                {
                    names[id] = (match.Groups["name"].Value.Trim(), match.Groups["version"].Value.Trim());
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // no names
        }

        return names;
    }

    /// <summary>
    /// Finds a mod.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="mod">A <c>.scs</c> / <c>.zip</c> file, a mod folder, a Workshop item's folder (or a file or package
    /// folder in one), a Workshop item's id, or a package name as <c>profile.sii</c> writes it.</param>
    /// <param name="documents">The user's Documents folder (the game's <c>mod</c> folder is in it).</param>
    /// <param name="gameFolder">Finds the game's folder (its Steam library holds the Workshop items).</param>
    /// <param name="gameVersion">Finds the game's version (a Workshop item's package for it).</param>
    /// <returns>The mod as the store names it (a Workshop item's package is <c>mod_workshop_package.&lt;id&gt;</c>, so two
    /// items' <c>universal.zip</c> stay apart), its path, or why there is none. Never throws.</returns>
    public static (ActiveMod Mod, string? Path, string? Problem) Resolve(
        TruckGame game,
        string mod,
        string documents,
        Func<string?> gameFolder,
        Func<string?> gameVersion)
    {
        var text = (mod ?? "").Trim();
        try
        {
            if (text.Length == 0)
            {
                return (new ActiveMod("", ""), null, "no mod given");
            }

            if (File.Exists(text) || Directory.Exists(text))
            {
                var full = Path.GetFullPath(text).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var name = Path.GetFileName(full);
                if (Directory.Exists(full) && WorkshopId(full) is { } item)
                {
                    // A Workshop item's folder: its package for the game's version, as the game chooses it.
                    var active = Workshop(item);
                    var (path, problem) = ModLocator.Locate(active, null, Path.GetDirectoryName(full), gameVersion());
                    return (active, path, problem);
                }

                // A file or package folder inside a Workshop item is that item; anything else is a local mod.
                return Path.GetDirectoryName(full) is { } parent && WorkshopId(parent) is { } owner
                    ? (Workshop(owner), full, null)
                    : (new ActiveMod(File.Exists(full) ? Path.GetFileNameWithoutExtension(full) : name, ""), full, null);
            }

            if (ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                var active = Workshop(id);
                var (path, problem) = ModLocator.Locate(active, null, ModLocator.WorkshopFolder(game, gameFolder()), gameVersion());
                return (active, path, problem);
            }

            if (text.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, ':']) >= 0
                || text.EndsWith(".scs", StringComparison.OrdinalIgnoreCase)
                || text.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return (new ActiveMod(Path.GetFileNameWithoutExtension(text), ""), null, $"{text}: no such file or folder");
            }

            var package = new ActiveMod(text, "");
            var workshop = package.WorkshopId is not null ? ModLocator.WorkshopFolder(game, gameFolder()) : null;
            var (found, why) = ModLocator.Locate(
                package,
                ModLocator.LocalFolder(game, documents),
                workshop,
                package.WorkshopId is not null ? gameVersion() : null);
            return (package, found, why);
        }
        catch (Exception ex)
        {
            return (new ActiveMod(text, ""), null, ex.Message);
        }
    }

    private static ActiveMod Workshop(ulong id) =>
        new(ActiveMod.WorkshopPrefix + id.ToString("X16", CultureInfo.InvariantCulture), "Workshop item " + id.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// A Workshop item's id when a folder is one: named by a number, holding <c>versions.sii</c>.
    /// </summary>
    private static ulong? WorkshopId(string folder) =>
        ulong.TryParse(Path.GetFileName(folder), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
        && File.Exists(Path.Combine(folder, "versions.sii"))
            ? id
            : null;
}
