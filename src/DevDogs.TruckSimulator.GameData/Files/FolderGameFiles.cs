using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DevDogs.TruckSimulator.GameData.Files;

/// <summary>
/// An extracted game: the archives' files unpacked into one folder tree, later archives over earlier ones (what
/// <c>tools/DevDogs.TruckSimulator.DataTools</c> reads for the embedded lists).
/// </summary>
public sealed class FolderGameFiles : IGameFiles
{
    private readonly string _root;

    /// <summary>
    /// Initializes a new instance of the <see cref="FolderGameFiles"/> class.
    /// </summary>
    /// <param name="root">The extracted game's root, holding <c>def</c>, <c>map</c>, <c>model</c>, ...</param>
    public FolderGameFiles(string root)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
    }

    /// <inheritdoc />
    public string Source => _root;

    /// <inheritdoc />
    public byte[]? Read(string path)
    {
        var full = FullPath(path);
        return File.Exists(full) ? File.ReadAllBytes(full) : null;
    }

    /// <inheritdoc />
    public byte[]? ReadStart(
        string path,
        int count)
    {
        var full = FullPath(path);
        if (!File.Exists(full))
        {
            return null;
        }

        using var file = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        var buffer = new byte[Math.Min(count, file.Length)];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = file.Read(buffer, read, buffer.Length - read);
            if (n == 0)
            {
                break;
            }

            read += n;
        }

        return read == buffer.Length ? buffer : buffer.Take(read).ToArray();
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Files(string folder)
    {
        var full = FullPath(folder);
        return Directory.Exists(full)
            ? Directory.GetFiles(full).Select(f => Path.GetFileName(f)).OrderBy(n => n, StringComparer.Ordinal).ToList()
            : Array.Empty<string>();
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }

    /// <summary>
    /// The full path of a game path.
    /// </summary>
    /// <param name="path">The game path.</param>
    /// <returns>The path on disk.</returns>
    private string FullPath(string path) =>
        Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar));
}
