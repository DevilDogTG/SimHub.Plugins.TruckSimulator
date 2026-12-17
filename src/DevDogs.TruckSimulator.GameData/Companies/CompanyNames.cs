using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using DevDogs.TruckSimulator.GameData.Files;

namespace DevDogs.TruckSimulator.GameData.Companies;

/// <summary>
/// Reads the companies' display names: the <c>company_permanent</c> units (<c>company.permanent.&lt;token&gt;</c>,
/// <c>name: "..."</c>) in <c>def/company/*.sui</c> and <c>def/company*.sii</c>. ETS2 1.62 has 289, ATS 1.62 222, none
/// localised; a name the game would localise (<c>@@key@@</c>) falls back to the token.
/// </summary>
public static class CompanyNames
{
    private static readonly Regex UnitPattern = new(
        @"company_permanent\s*:\s*company\.permanent\.(?<token>[a-z0-9_]+)\s*\{(?<body>[^}]*)\}",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex NamePattern = new(
        "^\\s*name\\s*:\\s*\"(?<name>[^\"]*)\"",
        RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Compiled);

    /// <summary>
    /// Reads every company's name.
    /// </summary>
    /// <param name="files">The game's files.</param>
    /// <returns>Name by company token; a later file (by name) wins.</returns>
    public static IReadOnlyDictionary<string, string> Read(IGameFiles files)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var paths = files.Files("def")
            .Where(n => n.StartsWith("company", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".sii", StringComparison.OrdinalIgnoreCase))
            .Select(n => "def/" + n)
            .Concat(files.Files("def/company")
                .Where(n => n.EndsWith(".sui", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".sii", StringComparison.OrdinalIgnoreCase))
                .Select(n => "def/company/" + n));
        foreach (var path in paths)
        {
            if (files.Read(path) is { } bytes)
            {
                foreach (var (token, name) in Parse(Encoding.UTF8.GetString(bytes)))
                {
                    names[token] = name;
                }
            }
        }

        return names;
    }

    /// <summary>
    /// Finds the <c>company_permanent</c> units in one file.
    /// </summary>
    /// <param name="sii">The file's text.</param>
    /// <returns>Each unit's token and name (the token when it has no name, or a localised one).</returns>
    internal static IEnumerable<(string Token, string Name)> Parse(string sii)
    {
        foreach (Match unit in UnitPattern.Matches(sii))
        {
            var token = unit.Groups["token"].Value;
            var name = NamePattern.Match(unit.Groups["body"].Value) is { Success: true } m ? m.Groups["name"].Value.Trim() : "";
            yield return (token, name.Length == 0 || name.Contains("@@") ? token : name);
        }
    }
}
