using System;
using System.IO;
using DevDogs.TruckSimulator.Core.GameFiles;
using DevDogs.TruckSimulator.Core.Jobs;

namespace DevDogs.TruckSimulator.Core.Drives;

/// <summary>
/// Reads the truck from a profile's newest save, once for each save the game writes (docs/adr/ADR-0018). The game keeps the
/// file for itself at no time because of this: it is opened shared, and only read. Used by one thread at a time.
/// </summary>
/// <param name="log">Receives a line for SimHub's log.</param>
/// <param name="read">Reads a file; <see langword="null"/> for a shared read, tests give their own.</param>
internal sealed class DriveSaveReader(
    Action<string> log,
    Func<string, byte[]>? read = null)
{
    // The recorder asks about once a second, and the game saves every five minutes: looking through the saves less often is enough.
    private const int LookEvery = 5;

    // A save that does not decrypt is still being written, or is damaged for good.
    private const int MostTries = 3;

    private readonly Func<string, byte[]> _readFile = read ?? SharedFile.ReadAllBytes;
    private string? _profile;
    private (string Path, DateTime Written)? _newest;
    private DriveSavedTruck? _truck;
    private int _calls;
    private int _triesLeft;

    /// <summary>
    /// The truck in the newest save.
    /// </summary>
    /// <param name="profileFolder">The loaded profile's folder; <see langword="null"/> when not known.</param>
    /// <param name="atOnce">Whether to look now rather than at one of the next calls.</param>
    /// <returns>The truck, or <see langword="null"/> when there is no save, no truck in it, or it cannot be read (yet).</returns>
    public DriveSavedTruck? Read(
        string? profileFolder,
        bool atOnce)
    {
        if (profileFolder is null)
        {
            return null;
        }

        if (!string.Equals(profileFolder, _profile, StringComparison.OrdinalIgnoreCase))
        {
            (_profile, _newest, _truck, _triesLeft) = (profileFolder, null, null, 0);
            atOnce = true;
        }

        _calls = atOnce ? 0 : (_calls + 1) % LookEvery;
        if (_calls != 0)
        {
            return _truck;
        }

        try
        {
            Look(profileFolder);
        }
        catch (InvalidDataException ex)
        {
            _triesLeft--;
            if (_triesLeft == 0)
            {
                log($"drive history: the truck's parts could not be read from the save {Slot(_newest!.Value.Path)}: {ex.Message}"); // not null: it was just read
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // In use, or just replaced: tried again at the next look.
        }

        return _truck;
    }

    private static string Slot(string path) => Path.GetFileName(Path.GetDirectoryName(path)) ?? "";

    private void Look(string profileFolder)
    {
        var newest = SpecialCompanyResolver.NewestSave(profileFolder);
        if (newest != _newest)
        {
            (_newest, _truck, _triesLeft) = (newest, null, MostTries);
        }

        if (newest is not { } save || _triesLeft == 0)
        {
            return;
        }

        var truck = SaveTruckFile.Read(_readFile(save.Path));
        if (File.GetLastWriteTimeUtc(save.Path) != save.Written)
        {
            return; // written again while it was read: this may be the new one with the old one's time
        }

        _triesLeft = 0;
        _truck = truck is null ? null : new DriveSavedTruck(Slot(save.Path), save.Written, truck);
    }
}
