using System;
using System.Collections.Generic;
using System.Linq;
using DevDogs.TruckSimulator.Core.GameFiles;
using DevDogs.TruckSimulator.GameData.Files;

namespace DevDogs.TruckSimulator.GameData.Companies;

/// <summary>
/// Reads the companies' display names: the <c>company_permanent</c> units (<c>company.permanent.&lt;token&gt;</c>,
/// <c>name: "..."</c>) in <c>def/company/*.sui</c> and <c>def/company*.sii</c>, by Core's <see cref="CompanyUnits"/>.
/// ETS2 1.62 has 289, ATS 1.62 222, none localised; a name the game would localise (<c>@@key@@</c>) falls back to the
/// token. A mod's names replace these in the plugin (docs/adr/ADR-0014).
/// </summary>
public static class CompanyNames
{
    /// <summary>
    /// Reads every company's name.
    /// </summary>
    /// <param name="files">The game's files.</param>
    /// <returns>Name by company token; a later file (by name) wins.</returns>
    public static IReadOnlyDictionary<string, string> Read(IGameFiles files)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in CompanyUnits.Files(files.Files))
        {
            if (files.Read(path) is { } bytes && SiiText.Read(bytes) is { } text)
            {
                foreach (var (token, name) in Parse(text))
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
    internal static IEnumerable<(string Token, string Name)> Parse(string sii) =>
        CompanyUnits.Parse(sii).Select(unit => (unit.Token, unit.Name.Length == 0 || unit.Name.Contains("@@") ? unit.Token : unit.Name));
}
