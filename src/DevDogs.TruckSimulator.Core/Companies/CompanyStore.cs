using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DevDogs.TruckSimulator.Core.GameFiles;
using DevDogs.TruckSimulator.Core.Telemetry;

namespace DevDogs.TruckSimulator.Core.Companies;

/// <summary>
/// The company sets built on this PC (docs/adr/ADR-0015): <c>&lt;root&gt;\&lt;game&gt;\&lt;package&gt;\</c> with
/// <c>company-set.json</c> and <c>logos.bin</c>. One set per mod package; the player deletes old or unused ones.
/// </summary>
public sealed class CompanyStore
{
    /// <summary>The set's file name.</summary>
    public const string SetFile = "company-set.json";

    /// <summary>The logos' file name.</summary>
    public const string LogosFile = "logos.bin";

    private readonly object _gate = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CompanyStore"/> class.
    /// </summary>
    /// <param name="root">The store's folder, usually <see cref="DefaultRoot"/>.</param>
    public CompanyStore(string root) => Root = root ?? throw new ArgumentNullException(nameof(root));

    /// <summary>Gets the default store: <c>%LOCALAPPDATA%\DevDogs\TruckSimulator\companies</c>.</summary>
    public static string DefaultRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevDogs", "TruckSimulator", "companies");

    /// <summary>Gets the store's folder.</summary>
    public string Root { get; }

    /// <summary>
    /// The game's folder name in the store.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns><c>ets2</c> or <c>ats</c>; <see langword="null"/> for another game.</returns>
    public static string? GameId(TruckGame game) => game switch
    {
        TruckGame.Ets2 => "ets2",
        TruckGame.Ats => "ats",
        _ => null,
    };

    /// <summary>
    /// Whether a package name can be a folder of the store (no path characters, not <c>.</c> or <c>..</c>).
    /// </summary>
    /// <param name="package">The package.</param>
    /// <returns><see langword="true"/> when it can.</returns>
    public static bool IsStorable(string package) =>
        !string.IsNullOrWhiteSpace(package)
        && package != "."
        && package != ".."
        && package.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    /// <summary>
    /// Reads a stored set.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="package">The mod's package.</param>
    /// <returns>The set, or <see langword="null"/> when there is none or it cannot be read.</returns>
    public CompanySet? Read(
        TruckGame game,
        string package)
    {
        if (Folder(game, package) is not { } folder)
        {
            return null;
        }

        lock (_gate)
        {
            try
            {
                var file = Path.Combine(folder, SetFile);
                return File.Exists(file) ? CompanySet.Parse(Encoding.UTF8.GetString(SharedFile.ReadAllBytes(file))) : null;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                return null; // built again
            }
        }
    }

    /// <summary>
    /// Reads a stored set's logos.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="package">The mod's package.</param>
    /// <returns>PNG by token; empty when there are none or they cannot be read.</returns>
    public Dictionary<string, byte[]> ReadLogos(
        TruckGame game,
        string package)
    {
        if (Folder(game, package) is { } folder)
        {
            lock (_gate)
            {
                try
                {
                    var file = Path.Combine(folder, LogosFile);
                    if (File.Exists(file))
                    {
                        return CompanyLogos.Read(SharedFile.ReadAllBytes(file));
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    // no logos
                }
            }
        }

        return new Dictionary<string, byte[]>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Stores a set in place of the package's old one. The logos are written first, the set last, so a set on disk
    /// always has its logos.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="set">The set.</param>
    /// <param name="logos">Its logos.</param>
    /// <exception cref="IOException">The files cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder is not writable.</exception>
    public void Write(
        TruckGame game,
        CompanySet set,
        IReadOnlyDictionary<string, byte[]> logos)
    {
        var folder = Folder(game, set.Mod.Package)
            ?? throw new IOException($"'{set.Mod.Package}' cannot be stored.");
        lock (_gate)
        {
            Directory.CreateDirectory(folder);
            Replace(Path.Combine(folder, LogosFile), CompanyLogos.Write(logos));
            Replace(Path.Combine(folder, SetFile), Encoding.UTF8.GetBytes(set.ToJson()));
        }
    }

    /// <summary>
    /// The stored sets of a game.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <returns>Each readable set with its folder's size in bytes, by package.</returns>
    public IReadOnlyList<(CompanySet Set, long Bytes)> List(TruckGame game)
    {
        if (GameId(game) is not { } id)
        {
            return [];
        }

        var folder = Path.Combine(Root, id);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var sets = new List<(CompanySet, long)>();
        foreach (var package in Directory.GetDirectories(folder).Select(Path.GetFileName).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            if (package is not null && Read(game, package) is { } set)
            {
                long bytes;
                try
                {
                    bytes = new DirectoryInfo(Path.Combine(folder, package)).GetFiles().Sum(f => f.Length);
                }
                catch (IOException)
                {
                    bytes = 0;
                }

                sets.Add((set, bytes));
            }
        }

        return sets;
    }

    /// <summary>
    /// Deletes a package's set.
    /// </summary>
    /// <param name="game">The game.</param>
    /// <param name="package">The mod's package.</param>
    /// <returns><see langword="true"/> when one was deleted.</returns>
    /// <exception cref="IOException">The folder cannot be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder cannot be deleted.</exception>
    public bool Delete(
        TruckGame game,
        string package)
    {
        if (Folder(game, package) is not { } folder)
        {
            return false;
        }

        lock (_gate)
        {
            if (!Directory.Exists(folder))
            {
                return false;
            }

            // Only the two files this store writes, then the folder when nothing else is in it.
            foreach (var name in new[] { SetFile, LogosFile, SetFile + ".tmp", LogosFile + ".tmp" })
            {
                var file = Path.Combine(folder, name);
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }

            if (!Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }

            return true;
        }
    }

    private static void Replace(
        string path,
        byte[] bytes)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        File.Move(temp, path);
    }

    private string? Folder(
        TruckGame game,
        string package) => GameId(game) is { } id && IsStorable(package) ? Path.Combine(Root, id, package) : null;
}
