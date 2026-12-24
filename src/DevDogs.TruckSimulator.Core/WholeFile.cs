using System;
using System.IO;
using System.Text;
using System.Threading;

namespace DevDogs.TruckSimulator.Core;

/// <summary>
/// Replaces files so that after a crash or a power cut there is the old file or the new one, never half of one.
/// </summary>
internal static class WholeFile
{
    // Windows' sharing and lock violations, as an exception's result carries them.
    private const int InUse = unchecked((int)0x80070020);
    private const int Locked = unchecked((int)0x80070021);

    /// <summary>
    /// Writes a text file, as UTF-8 without a byte order mark, in place of the old one.
    /// </summary>
    /// <param name="path">The file; its folder is made when it is missing.</param>
    /// <param name="text">The text.</param>
    /// <exception cref="IOException">The file cannot be written, or another program has it open. The old file is whole.</exception>
    public static void Write(
        string path,
        string text)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
        }

        var temp = path + ".tmp";
        var bytes = new UTF8Encoding(false).GetBytes(text);
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(bytes, 0, bytes.Length);

            // To the disk, not only to Windows: the new name can reach the disk before the contents do, and a power cut between
            // the two leaves a file full of zeros under it.
            file.Flush(flushToDisk: true);
        }

        Replace(temp, path, null);
    }

    /// <summary>
    /// Does something with a file up to three times: a virus scanner or a backup has a new file open for a moment.
    /// </summary>
    /// <param name="work">The work; done again from the start.</param>
    /// <exception cref="IOException">It failed the third time too.</exception>
    public static void Retry(Action work)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                work();
                return;
            }
            catch (Exception ex) when (attempt < 3 && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(100 * attempt);
            }
        }
    }

    /// <summary>
    /// Puts a finished file in the place of another.
    /// </summary>
    /// <param name="temp">The new file, in the same folder and already flushed to disk.</param>
    /// <param name="path">The place.</param>
    /// <param name="backup">Where the old file goes; <see langword="null"/> to not keep it.</param>
    /// <exception cref="IOException">It cannot be replaced, or another program has it open. The old file is whole.</exception>
    public static void Replace(
        string temp,
        string path,
        string? backup)
    {
        if (File.Exists(path))
        {
            try
            {
                File.Replace(temp, path, backup);
                return;
            }
            catch (Exception ex) when (File.Exists(temp)
                && (ex is PlatformNotSupportedException || (ex is IOException && ex.HResult is not (InUse or Locked))))
            {
                // A volume without replace support: out of the way first, then move. Not when the new file is gone, for example
                // taken by a virus scanner: then the old one is all there is.
                if (backup is null)
                {
                    File.Delete(path);
                }
                else if (File.Exists(path))
                {
                    File.Move(path, backup);
                }
            }
        }

        File.Move(temp, path);
    }
}
