using System;
using System.Collections.Generic;

namespace DevDogs.TruckSimulator.GameData.Files;

/// <summary>
/// The game's files, read-only: an extracted game (<see cref="FolderGameFiles"/>) or the installed game's archives
/// (<see cref="ArchiveGameFiles"/>). Paths are relative to the game's root, with forward slashes and no leading slash,
/// for example <c>def/world/sign.sii</c>.
/// </summary>
public interface IGameFiles : IDisposable
{
    /// <summary>Where the files come from, for messages.</summary>
    string Source { get; }

    /// <summary>
    /// Reads a file.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <returns>Its bytes, or <see langword="null"/> when there is no such file.</returns>
    byte[]? Read(string path);

    /// <summary>
    /// Reads the start of a file, without reading (or decompressing) the rest.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <param name="count">The most bytes to read.</param>
    /// <returns>The first <paramref name="count"/> bytes, the whole file when it is shorter, or <see langword="null"/> when there is no such file.</returns>
    byte[]? ReadStart(
        string path,
        int count);

    /// <summary>
    /// Lists a folder's files (not its sub-folders).
    /// </summary>
    /// <param name="folder">The folder's path.</param>
    /// <returns>The file names, sorted ordinally; empty when there is no such folder.</returns>
    IReadOnlyList<string> Files(string folder);
}
