using System;
using System.Collections.Generic;
using System.Linq;

namespace DevDogs.TruckSimulator.Core.GameFiles;

/// <summary>
/// Archives mounted on top of each other: a file in a later archive hides the same path in earlier ones; folder
/// listings are merged. Moved from Navigation Dash's <c>GameFiles</c> (b3dac79, docs/adr/ADR-0012).
/// </summary>
internal sealed class MountStack : IDisposable
{
    private readonly List<IGameArchive> _archives = [];

    /// <summary>Gets the mounted archives, bottom first.</summary>
    public IReadOnlyList<IGameArchive> Archives => _archives;

    /// <summary>
    /// Mounts an archive on top: it wins over everything mounted before.
    /// </summary>
    /// <param name="archive">The archive; the stack disposes it.</param>
    public void Mount(IGameArchive archive) => _archives.Add(archive ?? throw new ArgumentNullException(nameof(archive)));

    /// <summary>
    /// Reads a file from the archive that wins for it.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <returns>Its bytes, or <see langword="null"/> when no archive has it.</returns>
    public byte[]? ReadFile(string path) => Owner(path)?.ReadFile(path);

    /// <summary>
    /// Reads the start of a file from the archive that wins for it.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <param name="count">The most bytes to read.</param>
    /// <returns>The bytes, or <see langword="null"/> when no archive has it.</returns>
    public byte[]? ReadFileStart(
        string path,
        int count) => Owner(path)?.ReadFileStart(path, count);

    /// <summary>
    /// The archive that wins for a file.
    /// </summary>
    /// <param name="path">The file's path.</param>
    /// <returns>The archive, or <see langword="null"/>.</returns>
    public IGameArchive? Owner(string path)
    {
        for (var i = _archives.Count - 1; i >= 0; i--)
        {
            if (_archives[i].FileExists(path))
            {
                return _archives[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Lists a folder's files in every archive.
    /// </summary>
    /// <param name="path">The folder's path.</param>
    /// <returns>The file names, merged and sorted ordinally; <see langword="null"/> when no archive has the folder.</returns>
    public IReadOnlyList<string>? ListFiles(string path)
    {
        SortedSet<string>? files = null;
        foreach (var archive in _archives)
        {
            if (archive.ListFiles(path) is not { } listing)
            {
                continue;
            }

            files ??= new SortedSet<string>(StringComparer.Ordinal);
            files.UnionWith(listing);
        }

        return files?.ToList();
    }

    /// <summary>
    /// The archive that wins for a texture.
    /// </summary>
    /// <param name="tobjPath">The <c>.tobj</c>'s path.</param>
    /// <returns>The archive, or <see langword="null"/>.</returns>
    public IGameArchive? TextureOwner(string tobjPath)
    {
        for (var i = _archives.Count - 1; i >= 0; i--)
        {
            if (_archives[i].TextureExists(tobjPath))
            {
                return _archives[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Reads a texture from the archive that wins for it.
    /// </summary>
    /// <param name="tobjPath">The <c>.tobj</c>'s path.</param>
    /// <returns>Mip 0, or <see langword="null"/> when no archive has it.</returns>
    public Texture? ReadTexture(string tobjPath) => TextureOwner(tobjPath)?.ReadTexture(tobjPath);

    /// <summary>
    /// Takes the top archive off the stack without disposing it.
    /// </summary>
    /// <returns>The archive.</returns>
    /// <exception cref="InvalidOperationException">The stack is empty.</exception>
    public IGameArchive Unmount()
    {
        if (_archives.Count == 0)
        {
            throw new InvalidOperationException("No archive is mounted.");
        }

        var top = _archives[_archives.Count - 1];
        _archives.RemoveAt(_archives.Count - 1);
        return top;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var archive in _archives)
        {
            archive.Dispose();
        }

        _archives.Clear();
    }
}
