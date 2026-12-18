using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.GameFiles;

namespace DevDogs.TruckSimulator.Core.Companies;

/// <summary>
/// File stamps: what says a mod's file changed.
/// </summary>
public static class CompanyFiles
{
    /// <summary>
    /// A mod file's size and last write time (<c>&lt;size&gt;:&lt;ticks&gt;</c>), or a folder package's own time
    /// (<c>folder:&lt;ticks&gt;</c>, which sees only files added or removed at its top).
    /// </summary>
    /// <param name="path">The mod's file or folder.</param>
    /// <returns>The stamp; empty when it does not exist.</returns>
    public static string Stamp(string path)
    {
        if (File.Exists(path))
        {
            var file = new FileInfo(path);
            return file.Length.ToString(CultureInfo.InvariantCulture) + ":" + file.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
        }

        return Directory.Exists(path) ? "folder:" + Directory.GetLastWriteTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture) : "";
    }
}

/// <summary>
/// The game's own companies (base game and DLC archives), read once and shared by the mods built after it: names by
/// token, their logos' textures, and the archives mounted so a mod can be built over them.
/// </summary>
internal sealed class GameCompanies : IDisposable
{
    private readonly Dictionary<string, string?> _logoTextures = new(StringComparer.Ordinal);
    private readonly IReadOnlyList<IGameArchive> _gameArchives;
    private Dictionary<string, string>? _texts;

    private GameCompanies(MountStack stack)
    {
        Stack = stack;
        _gameArchives = stack.Archives.ToList(); // the game's own, before any mod is mounted on the stack
    }

    /// <summary>Gets the game's archives.</summary>
    public MountStack Stack { get; }

    /// <summary>Gets the game's company names by token.</summary>
    public IReadOnlyDictionary<string, string> Names { get; private set; } = new Dictionary<string, string>();

    /// <summary>
    /// Mounts the game's archives (every HashFS v2 <c>*.scs</c> in its folder, by name) and reads its companies.
    /// </summary>
    /// <param name="gameFolder">The game's folder.</param>
    /// <returns>The game's companies; dispose it to close the archives.</returns>
    /// <exception cref="IOException">The folder or an archive cannot be read.</exception>
    /// <exception cref="InvalidDataException">An archive is damaged.</exception>
    public static GameCompanies Open(string gameFolder)
    {
        var stack = new MountStack();
        try
        {
            foreach (var file in Directory.GetFiles(gameFolder, "*.scs")
                .Where(f => string.Equals(Path.GetExtension(f), ".scs", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
            {
                // The base game and DLC are all HashFS v2; another .scs there is a mod put in the game folder.
                if (HashFsV2Archive.IsHashFsV2(file))
                {
                    stack.Mount(HashFsV2Archive.Open(file));
                }
            }

            if (stack.Archives.Count == 0)
            {
                throw new IOException($"{gameFolder} holds no game archives.");
            }

            var game = new GameCompanies(stack);
            var written = CompanyReader.Included(stack);
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var unit in written)
            {
                var raw = unit.Value.Name;
                names[unit.Key] = (raw.Contains("@@") ? CompanyUnits.Resolve(raw, game.Texts()) : raw) is { Length: > 0 } name
                    ? name
                    : unit.Key;
            }

            game.Names = names;
            return game;
        }
        catch
        {
            stack.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The game's English texts (<c>@@key@@</c>), read when first needed: from the game's own archives only, also when a
    /// mod is mounted on the stack at the time.
    /// </summary>
    /// <returns>Text by key.</returns>
    public IReadOnlyDictionary<string, string> Texts()
    {
        if (_texts is null)
        {
            _texts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var archive in _gameArchives)
            {
                foreach (var text in CompanyUnits.Locale(archive))
                {
                    _texts[text.Key] = text.Value;
                }
            }
        }

        return _texts;
    }

    /// <summary>
    /// The texture the game's own <c>.mat</c> of a company's logo names.
    /// </summary>
    /// <param name="token">The company's token.</param>
    /// <returns>The <c>.tobj</c>'s path, or <see langword="null"/> when the game has no logo for it.</returns>
    public string? LogoTexture(string token)
    {
        if (!_logoTextures.TryGetValue(token, out var tobj))
        {
            var mat = CompanyReader.LogoMaterial(token);
            tobj = Stack.ReadFile(mat) is { } bytes ? CompanyReader.MaterialTexture(bytes) : null;
            _logoTextures[token] = tobj;
        }

        return tobj;
    }

    /// <inheritdoc />
    public void Dispose() => Stack.Dispose();
}

/// <summary>
/// Reads companies from game files: <c>company_permanent</c> units (<see cref="CompanyUnits"/>) and logos
/// (<c>material/ui/company/small/&lt;token&gt;.mat</c>, whose <c>texture</c> names a <c>.tobj</c>).
/// </summary>
internal static class CompanyReader
{
    /// <summary>The folder of company logos.</summary>
    public const string LogoFolder = "material/ui/company/small";

    private static readonly Regex DefinitionFile = new(
        @"^company(\..+)?\.sii$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex IncludePattern = new(
        "^\\s*@include\\s+\"(?<path>[^\"]+)\"",
        RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex TexturePattern = new(
        @"(?:source|texture)\s*:\s*""(?<path>[^""]+\.tobj)""",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// The <c>.mat</c> of a company's logo.
    /// </summary>
    /// <param name="token">The company's token.</param>
    /// <returns>The path.</returns>
    public static string LogoMaterial(string token) => $"{LogoFolder}/{token}.mat";

    /// <summary>
    /// The <c>.tobj</c> a logo's <c>.mat</c> names: absolute (<c>/material/...</c>) or beside the <c>.mat</c>.
    /// </summary>
    /// <param name="mat">The <c>.mat</c> file's bytes.</param>
    /// <returns>The path, or <see langword="null"/> when it names none.</returns>
    public static string? MaterialTexture(byte[] mat)
    {
        var text = SiiText.Read(mat) ?? "";
        if (TexturePattern.Match(text) is not { Success: true } match)
        {
            return null;
        }

        var path = match.Groups["path"].Value;
        return path.StartsWith("/", StringComparison.Ordinal) ? path.Substring(1) : LogoFolder + "/" + path;
    }

    /// <summary>
    /// The companies the game loads from the mounted archives, as the game finds them: every <c>def/company.sii</c> and
    /// <c>def/company.&lt;suffix&gt;.sii</c> (one per map DLC or mod), their own <c>company_permanent</c> units and the
    /// files they <c>@include</c> (relative to the including file, or absolute), each read from the archive that wins
    /// for it, the base <c>def/company.sii</c> first. A <c>.sui</c> no definition file includes is not loaded by the game
    /// and is left out (a mod's file for a company or a DLC file name the game no longer has). A later unit of the same
    /// company wins.
    /// </summary>
    /// <param name="stack">The archives.</param>
    /// <returns>The name as written and the archive of the file that defines it, by token.</returns>
    public static Dictionary<string, (string Name, IGameArchive? Owner)> Included(MountStack stack)
    {
        var units = new Dictionary<string, (string, IGameArchive?)>(StringComparer.Ordinal);
        var read = new HashSet<string>(StringComparer.Ordinal);
        // The base def/company.sii first, then the suffixed ones (DLC, mods) by name.
        foreach (var name in (stack.ListFiles("def") ?? [])
            .Where(n => DefinitionFile.IsMatch(n))
            .OrderBy(n => n == "company.sii" ? 0 : 1)
            .ThenBy(n => n, StringComparer.Ordinal))
        {
            Read(stack, "def/" + name, units, read, 0);
        }

        return units;
    }

    private static void Read(
        MountStack stack,
        string path,
        Dictionary<string, (string, IGameArchive?)> units,
        HashSet<string> read,
        int depth)
    {
        var owner = stack.Owner(path);
        if (depth > 8 || !read.Add(path) || owner?.ReadFile(path) is not { } bytes || SiiText.Read(bytes) is not { } text)
        {
            return;
        }

        void Parse(string part)
        {
            foreach (var (token, name) in CompanyUnits.Parse(part))
            {
                units[token] = (name, owner);
            }
        }

        var folder = path.Substring(0, path.LastIndexOf('/') + 1);
        var at = 0;
        foreach (Match include in IncludePattern.Matches(text))
        {
            Parse(text.Substring(at, include.Index - at));
            var target = include.Groups["path"].Value;
            Read(stack, GamePath.Normalize(target.StartsWith("/", StringComparison.Ordinal) ? target : folder + target), units, read, depth + 1);
            at = include.Index + include.Length;
        }

        Parse(text.Substring(at));
    }

}

/// <summary>
/// A mod's own description: its <c>manifest.sii</c> (<c>mod_package</c>).
/// </summary>
internal static class ModManifest
{
    private static readonly Regex Field = new(
        "^\\s*(?<field>display_name|package_version|author)\\s*:\\s*\"(?<value>(?:[^\"\\\\]|\\\\.)*)\"",
        RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Compiled);

    /// <summary>
    /// Reads a mod's manifest.
    /// </summary>
    /// <param name="mod">The mod.</param>
    /// <returns>Its display name, version and author; each <see langword="null"/> when not written.</returns>
    public static (string? DisplayName, string? Version, string? Author) Read(IGameArchive mod)
    {
        string? displayName = null, version = null, author = null;
        if (mod.ReadFile("manifest.sii") is { } bytes && SiiText.Read(bytes) is { } text)
        {
            foreach (Match match in Field.Matches(text))
            {
                var value = SiiText.Unescape(match.Groups["value"].Value).Trim();
                if (value.Length == 0)
                {
                    continue;
                }

                switch (match.Groups["field"].Value)
                {
                    case "display_name":
                        displayName ??= value;
                        break;
                    case "package_version":
                        version ??= value;
                        break;
                    default:
                        author ??= value;
                        break;
                }
            }
        }

        return (displayName, version, author);
    }
}

/// <summary>
/// Builds a mod's company set (docs/adr/ADR-0015): the mod mounted over the game alone; the set holds what the mod
/// defines or changes. A company's name is the mod's when the file that defines it, as the game loads it, is the mod's
/// (kept even when it is the game's name, to hide a lower mod's rename) or the game has no such company; its logo is the
/// mod's when the mod has the logo's <c>.mat</c> or the texture the winning <c>.mat</c> names.
/// </summary>
internal static class CompanySetBuilder
{
    /// <summary>
    /// Whether a mod can change companies: it has company definitions (<c>def/company*.sii</c>, files in
    /// <c>def/company/</c>; the <c>def/company/&lt;token&gt;/</c> cargo folders do not count) or company logos.
    /// </summary>
    /// <param name="mod">The mod.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    public static bool ChangesCompanies(IGameArchive mod) =>
        CompanyUnits.Files(mod.ListFiles).Any() || mod.ListFiles(CompanyReader.LogoFolder) is { Count: > 0 };

    /// <summary>
    /// Builds a mod's set.
    /// </summary>
    /// <param name="game">The game's companies; the mod is mounted on its archives while it is read, then taken off.</param>
    /// <param name="mod">The mod; the caller disposes it.</param>
    /// <param name="description">The mod's description for the set.</param>
    /// <param name="gameId">The game: <c>ets2</c> or <c>ats</c>.</param>
    /// <param name="gameVersion">The game's version, or <see langword="null"/>.</param>
    /// <param name="builtWith">What builds it.</param>
    /// <param name="warnings">Logos that could not be read.</param>
    /// <returns>The set and its logos (PNG by token).</returns>
    public static (CompanySet Set, Dictionary<string, byte[]> Logos) Build(
        GameCompanies game,
        IGameArchive mod,
        CompanySetMod description,
        string gameId,
        string? gameVersion,
        string builtWith,
        ICollection<string> warnings)
    {
        var set = new CompanySet
        {
            Game = gameId,
            GameVersion = gameVersion,
            BuiltAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            BuiltWith = builtWith,
            Mod = description,
        };
        var logos = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        game.Stack.Mount(mod);
        try
        {
            // Names: the companies the game loads with the mod mounted (a mod's file hides the game's of the same path; a
            // definition file of its own adds its units and includes). A @@key@@ is looked up in the mod's texts, then
            // the game's.
            var written = CompanyReader.Included(game.Stack);
            Dictionary<string, string>? texts = null;
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var unit in written)
            {
                var name = unit.Value.Name;
                if (name.Contains("@@"))
                {
                    if (texts is null)
                    {
                        texts = new Dictionary<string, string>(game.Texts().ToDictionary(t => t.Key, t => t.Value), StringComparer.Ordinal);
                        foreach (var text in CompanyUnits.Locale(mod))
                        {
                            texts[text.Key] = text.Value;
                        }
                    }

                    name = CompanyUnits.Resolve(name, texts) ?? "";
                }

                if (name.Length > 0)
                {
                    names[unit.Key] = name;
                }
            }

            var logoFiles = mod.ListFiles(CompanyReader.LogoFolder);
            var tokens = new SortedSet<string>(game.Names.Keys.Concat(written.Keys), StringComparer.Ordinal);
            foreach (var token in tokens)
            {
                // The mod's own file defines it: its name counts even when it is the game's, so a higher mod that
                // keeps a company's name hides a lower mod's rename, as the game shows it.
                var added = !game.Names.ContainsKey(token);
                var defined = written.TryGetValue(token, out var unit) && ReferenceEquals(unit.Owner, mod) && names.ContainsKey(token);
                var hasName = names.TryGetValue(token, out var name) && (defined || added);
                var renamed = hasName && (added || !string.Equals(name, game.Names[token], StringComparison.Ordinal));
                var png = logoFiles is { Count: > 0 } ? Logo(game, mod, token, warnings) : null;
                if (!hasName && !added && png is null)
                {
                    continue;
                }

                if (png is not null)
                {
                    logos[token] = png;
                }

                set.Companies.Add(new CompanySetCompany
                {
                    Token = token,
                    Name = hasName ? name : added ? token : null,
                    Renamed = renamed || added,
                    Added = added,
                    Logo = png is not null,
                });
            }
        }
        finally
        {
            game.Stack.Unmount();
        }

        return (set, logos);
    }

    /// <summary>
    /// A company's logo when the mod brings it: the mod has its <c>.mat</c>, or the texture the winning <c>.mat</c>
    /// names.
    /// </summary>
    private static byte[]? Logo(
        GameCompanies game,
        IGameArchive mod,
        string token,
        ICollection<string> warnings)
    {
        var mat = CompanyReader.LogoMaterial(token);
        string? tobj;
        if (mod.FileExists(mat))
        {
            tobj = mod.ReadFile(mat) is { } bytes ? CompanyReader.MaterialTexture(bytes) : null;
            if (tobj is null)
            {
                warnings.Add($"{mat}: no texture named.");
                return null;
            }
        }
        else
        {
            tobj = game.LogoTexture(token);
            if (tobj is null || !mod.TextureExists(tobj))
            {
                return null;
            }
        }

        try
        {
            var texture = game.Stack.ReadTexture(tobj);
            if (texture is null)
            {
                warnings.Add($"{tobj}: texture not found.");
                return null;
            }

            return TextureImage.ToPng(texture);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException)
        {
            warnings.Add($"{tobj}: {ex.Message}");
            return null;
        }
    }
}
