using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.Core.Jobs;

namespace DevDogs.TruckSimulator.Core.GameFiles;

/// <summary>
/// Reads the companies' display names from definition files: the <c>company_permanent</c> units
/// (<c>company.permanent.&lt;token&gt;</c>, <c>name: "..."</c>) in <c>def/company*.sii</c> and
/// <c>def/company/*.sui|sii</c>, as the game and a mod that renames companies have them (docs/adr/ADR-0014). A name may
/// be a localisation key (<c>@@key@@</c>), which <see cref="Resolve"/> looks up.
/// </summary>
internal static class CompanyUnits
{
    private static readonly Regex UnitPattern = new(
        @"company_permanent\s*:\s*company\.permanent\.(?<token>[a-z0-9_]+)\s*\{(?<body>[^}]*)\}",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex NamePattern = new(
        "^\\s*name\\s*:\\s*\"(?<name>[^\"]*)\"",
        RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex LocaleLine = new(
        "^\\s*(?<field>key|val)\\[\\d*\\]\\s*:\\s*\"(?<text>(?:[^\"\\\\]|\\\\.)*)\"",
        RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Compiled);

    private static readonly Regex Key = new("@@(?<key>[^@]+)@@", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// The company units of a definition file, with their names as written (trimmed; empty when a unit has none).
    /// </summary>
    /// <param name="sii">The file's text.</param>
    /// <returns>Token and name, in file order.</returns>
    public static IEnumerable<(string Token, string Name)> Parse(string sii)
    {
        foreach (Match unit in UnitPattern.Matches(sii ?? ""))
        {
            var name = NamePattern.Match(unit.Groups["body"].Value) is { Success: true } match
                ? SiiText.Unescape(match.Groups["name"].Value).Trim()
                : "";
            yield return (unit.Groups["token"].Value, name);
        }
    }

    /// <summary>
    /// The definition files that can hold company units: <c>def/company*.sii</c>, then <c>def/company/*.sui|sii</c>,
    /// each by name.
    /// </summary>
    /// <param name="files">Lists a folder's files, <see langword="null"/> when there is no such folder.</param>
    /// <returns>The files' paths.</returns>
    public static IEnumerable<string> Files(Func<string, IReadOnlyList<string>?> files) =>
        (files("def") ?? [])
            .Where(n => n.StartsWith("company", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".sii", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal)
            .Select(n => "def/" + n)
            .Concat((files("def/company") ?? [])
                .Where(n => n.EndsWith(".sui", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".sii", StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n, StringComparer.Ordinal)
                .Select(n => "def/company/" + n));

    /// <summary>
    /// An archive's English texts: <c>locale/en_us/local*.sii</c> (or <c>en_gb</c> when it has no American English),
    /// the <c>key[]</c> / <c>val[]</c> pairs of their <c>localization_db</c> units.
    /// </summary>
    /// <param name="archive">The archive (a mod).</param>
    /// <returns>Text by key; empty when the archive has none.</returns>
    public static Dictionary<string, string> Locale(IGameArchive archive)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var language in new[] { "en_us", "en_gb" })
        {
            var folder = "locale/" + language;
            foreach (var file in (archive.ListFiles(folder) ?? [])
                .Where(n => n.StartsWith("local", StringComparison.Ordinal) && n.EndsWith(".sii", StringComparison.Ordinal))
                .OrderBy(n => n, StringComparer.Ordinal))
            {
                if (archive.ReadFile(folder + "/" + file) is not { } bytes || SiiText.Read(bytes) is not { } text)
                {
                    continue;
                }

                var keys = new List<string>();
                var values = new List<string>();
                foreach (Match line in LocaleLine.Matches(text))
                {
                    (line.Groups["field"].Value == "key" ? keys : values).Add(SiiText.Unescape(line.Groups["text"].Value));
                }

                for (var i = 0; i < keys.Count && i < values.Count; i++)
                {
                    texts[keys[i]] = values[i];
                }
            }

            if (texts.Count > 0)
            {
                break;
            }
        }

        return texts;
    }

    /// <summary>
    /// A name with its <c>@@key@@</c> parts looked up.
    /// </summary>
    /// <param name="name">The name as written.</param>
    /// <param name="texts">The texts by key.</param>
    /// <returns>The name, or <see langword="null"/> when it is empty or a key is not found.</returns>
    public static string? Resolve(
        string name,
        IReadOnlyDictionary<string, string> texts)
    {
        var missing = false;
        var resolved = Key.Replace(name ?? "", match =>
        {
            if (texts.TryGetValue(match.Groups["key"].Value, out var text))
            {
                return text;
            }

            missing = true;
            return match.Value;
        }).Trim();
        return missing || resolved.Length == 0 ? null : resolved;
    }
}

/// <summary>
/// The text of a definition file.
/// </summary>
internal static class SiiText
{
    /// <summary>
    /// A <c>.sii</c> / <c>.sui</c> file's text: decrypted when it is <c>ScsC</c>; <see langword="null"/> for binary SII
    /// (<c>BSII</c>), which holds no definitions this reader needs.
    /// </summary>
    /// <param name="bytes">The file's bytes.</param>
    /// <returns>The text, or <see langword="null"/>.</returns>
    public static string? Read(byte[] bytes)
    {
        var plain = bytes.Length >= 4 && Encoding.ASCII.GetString(bytes, 0, 4) == "ScsC" ? SaveJobFile.Decrypt(bytes) : bytes;
        if (plain.Length >= 4 && Encoding.ASCII.GetString(plain, 0, 4) == "BSII")
        {
            return null;
        }

        var text = Encoding.UTF8.GetString(plain);
        return text.Length > 0 && text[0] == '\uFEFF' ? text.Substring(1) : text;
    }

    /// <summary>
    /// A quoted SII string's text: <c>\xNN</c> escapes (the game writes non-ASCII text as its UTF-8 bytes) decoded, and
    /// <c>\n</c>, <c>\t</c>, <c>\"</c>, <c>\\</c>.
    /// </summary>
    /// <param name="text">The text between the quotes.</param>
    /// <returns>The text.</returns>
    public static string Unescape(string text)
    {
        if (text.IndexOf('\\') < 0)
        {
            return text;
        }

        var output = new StringBuilder(text.Length);
        var bytes = new List<byte>();
        void Flush()
        {
            output.Append(Encoding.UTF8.GetString(bytes.ToArray()));
            bytes.Clear();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                var next = text[i + 1];
                if (next == 'x' && i + 3 < text.Length
                    && byte.TryParse(text.Substring(i + 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
                {
                    bytes.Add(value);
                    i += 3;
                    continue;
                }

                c = next switch { 'n' => '\n', 't' => '\t', _ => next };
                i++;
            }

            Flush();
            output.Append(c);
        }

        Flush();
        return output.ToString();
    }
}

/// <summary>
/// Reads files the game or Steam may be writing at the same time, without stopping them: opened with
/// <see cref="FileShare.ReadWrite"/> and <see cref="FileShare.Delete"/>, as <see cref="SaveJobFile"/> reads saves. A
/// file caught half-written then fails to parse and is read again later.
/// </summary>
internal static class SharedFile
{
    /// <summary>
    /// Reads a whole file.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Its bytes.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static byte[] ReadAllBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
