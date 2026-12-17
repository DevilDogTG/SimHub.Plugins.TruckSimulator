using System;
using System.Collections.Generic;

namespace DevDogs.TruckSimulator.Core.GameFiles;

/// <summary>
/// One game archive. Paths are as the game writes them, without a leading slash (<c>def/world/sign.sii</c>); the root
/// is "". Moved from Navigation Dash's <c>GameFiles</c> (b3dac79, docs/adr/ADR-0012) without texture reading, then
/// from GameData into Core for mods (docs/adr/ADR-0014): HashFS v2 (base game, DLC), HashFS v1, zip and folders
/// (<see cref="GameArchive"/>).
/// </summary>
internal interface IGameArchive : IDisposable
{
    /// <summary>Gets the file this archive was opened from.</summary>
    string Source { get; }

    /// <summary>
    /// Whether the archive has a file.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    bool FileExists(string path);

    /// <summary>
    /// Reads a file.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <returns>Its bytes, or <see langword="null"/> when the archive has no such file.</returns>
    byte[]? ReadFile(string path);

    /// <summary>
    /// Reads the start of a file, decompressing no more than that needs.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <param name="count">The most bytes to read.</param>
    /// <returns>The first <paramref name="count"/> bytes (the whole file when shorter), or <see langword="null"/>.</returns>
    byte[]? ReadFileStart(
        string path,
        int count);

    /// <summary>
    /// Lists a folder's files (not its sub-folders).
    /// </summary>
    /// <param name="path">The folder's path.</param>
    /// <returns>The file names, or <see langword="null"/> when the archive has no listing for that folder.</returns>
    IReadOnlyList<string>? ListFiles(string path);
}

/// <summary>
/// Game paths.
/// </summary>
internal static class GamePath
{
    /// <summary>
    /// A path as archives store it: forward slashes, no leading or trailing slash.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>The normalized path.</returns>
    public static string Normalize(string path)
    {
        if (path is null)
        {
            throw new ArgumentNullException(nameof(path));
        }

        return path.Replace('\\', '/').Trim('/');
    }
}
