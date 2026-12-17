using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DevDogs.TruckSimulator.GameData.Companies;

/// <summary>
/// The depot list's file, <c>depots.csv</c>: a header, then one depot per line, <c>company,city,x,z,name</c>. The name
/// is last, so it may hold commas; the other fields are tokens and numbers (docs/adr/ADR-0014).
/// </summary>
public static class DepotListFile
{
    /// <summary>The file's name, beside the camera list in a built list's folder.</summary>
    public const string FileName = "depots.csv";

    /// <summary>The header line.</summary>
    public const string Header = "company,city,x,z,name";

    /// <summary>
    /// Writes the list into a folder.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="depots">The depots.</param>
    /// <param name="names">Company names by token; a company without one is named by its token.</param>
    public static void Write(
        string folder,
        IReadOnlyList<MapDepot> depots,
        IReadOnlyDictionary<string, string> names)
    {
        using var writer = new StreamWriter(Path.Combine(folder, FileName), false, new UTF8Encoding(false)) { NewLine = "\n" };
        Write(writer, depots, names);
    }

    /// <summary>
    /// Writes the list.
    /// </summary>
    /// <param name="writer">Where to write.</param>
    /// <param name="depots">The depots.</param>
    /// <param name="names">Company names by token; a company without one is named by its token.</param>
    public static void Write(
        TextWriter writer,
        IReadOnlyList<MapDepot> depots,
        IReadOnlyDictionary<string, string> names)
    {
        writer.WriteLine(Header);
        foreach (var depot in depots)
        {
            var name = names.TryGetValue(depot.Company, out var known) ? known : depot.Company;
            writer.WriteLine(MapDepots.CsvLine(depot) + "," + name.Replace('\r', ' ').Replace('\n', ' '));
        }
    }
}
