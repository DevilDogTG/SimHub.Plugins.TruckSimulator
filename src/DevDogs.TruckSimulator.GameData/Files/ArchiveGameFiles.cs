using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DevDogs.TruckSimulator.GameData.Archives;

namespace DevDogs.TruckSimulator.GameData.Files;

/// <summary>
/// The installed game's files, read from its archives: every <c>*.scs</c> in the game folder (base game and DLC),
/// mounted in file name order with a later archive winning. That gives the same files as an extracted game
/// (docs/adr/ADR-0012). Only HashFS v2 archives are read, which is what the base game and DLC use.
/// </summary>
public sealed class ArchiveGameFiles : IGameFiles
{
    private readonly MountStack _stack = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ArchiveGameFiles"/> class. Opens every archive (only their tables
    /// are read).
    /// </summary>
    /// <param name="gameFolder">The game's folder, holding <c>base.scs</c>, <c>def.scs</c>, <c>dlc_*.scs</c>, ...</param>
    /// <exception cref="IOException">An archive cannot be read.</exception>
    /// <exception cref="InvalidDataException">A HashFS v2 archive is damaged.</exception>
    public ArchiveGameFiles(string gameFolder)
    {
        GameFolder = gameFolder ?? throw new ArgumentNullException(nameof(gameFolder));
        try
        {
            var skipped = new List<string>();
            foreach (var file in ArchiveFiles(gameFolder))
            {
                // The base game and DLC are all HashFS v2; a zip or HashFS v1 .scs (a mod put in the game folder) is not
                // part of them and is left out rather than failing the build.
                if (!HashFsV2Archive.IsHashFsV2(file))
                {
                    skipped.Add(Path.GetFileName(file));
                    continue;
                }

                _stack.Mount(HashFsV2Archive.Open(file));
            }

            Skipped = skipped;
        }
        catch
        {
            _stack.Dispose();
            throw;
        }
    }

    /// <summary>Gets the game's folder.</summary>
    public string GameFolder { get; }

    /// <summary>Gets the archive file names, in the order they are mounted.</summary>
    public IReadOnlyList<string> Archives => _stack.Archives.Select(a => Path.GetFileName(a.Source)).ToList();

    /// <summary>Gets the <c>.scs</c> files left out because they are not HashFS v2 archives (zip or HashFS v1).</summary>
    public IReadOnlyList<string> Skipped { get; } = [];

    /// <inheritdoc />
    public string Source => GameFolder;

    /// <summary>
    /// The game's archives, in the order they are mounted: by file name.
    /// </summary>
    /// <param name="gameFolder">The game's folder.</param>
    /// <returns>The full paths.</returns>
    public static IReadOnlyList<string> ArchiveFiles(string gameFolder) =>
        Directory.GetFiles(gameFolder, "*.scs")
            .Where(f => string.Equals(Path.GetExtension(f), ".scs", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <inheritdoc />
    public byte[]? Read(string path) => _stack.ReadFile(path);

    /// <inheritdoc />
    public byte[]? ReadStart(
        string path,
        int count) => _stack.ReadFileStart(path, count);

    /// <inheritdoc />
    public IReadOnlyList<string> Files(string folder) => _stack.ListFiles(folder) ?? (IReadOnlyList<string>)Array.Empty<string>();

    /// <inheritdoc />
    public void Dispose() => _stack.Dispose();
}
