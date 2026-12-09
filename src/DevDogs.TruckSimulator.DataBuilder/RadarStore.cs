using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace DevDogs.TruckSimulator.DataBuilder;

/// <summary>
/// The player's built radar lists (docs/adr/ADR-0012): <c>&lt;root&gt;\&lt;game&gt;\camera_db.csv</c> and
/// <c>camera_db.meta.json</c>. A build writes into <c>&lt;root&gt;\.building\&lt;game&gt;-&lt;pid&gt;\</c> and is swapped in
/// only when complete, so a failed, cancelled (killed) or running build never changes the list in use. One build per
/// game at a time: <c>&lt;root&gt;\.building\&lt;game&gt;.lock</c> is held open while it runs.
/// </summary>
internal sealed class RadarStore
{
    /// <summary>How often a move is tried while the plugin has the list open.</summary>
    private const int MoveAttempts = 50;

    /// <summary>The wait between two tries.</summary>
    private static readonly TimeSpan MoveWait = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Initializes a new instance of the <see cref="RadarStore"/> class.
    /// </summary>
    /// <param name="root">The store's folder.</param>
    public RadarStore(string root)
    {
        Root = Path.GetFullPath(root ?? throw new ArgumentNullException(nameof(root)));
    }

    /// <summary>
    /// Gets the default store: <c>%LOCALAPPDATA%\DevDogs\TruckSimulator\radar</c>. The plugin passes its own
    /// (<c>--out</c>), so this is for running the builder by hand.
    /// </summary>
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevDogs", "TruckSimulator", "radar");

    /// <summary>Gets the store's folder.</summary>
    public string Root { get; }

    /// <summary>Gets the folder of builds in progress.</summary>
    private string Building => Path.Combine(Root, ".building");

    /// <summary>
    /// The folder of a game's list.
    /// </summary>
    /// <param name="game">The game id.</param>
    /// <returns>The folder.</returns>
    public string GameFolder(string game) => Path.Combine(Root, game);

    /// <summary>
    /// Takes a game's build lock.
    /// </summary>
    /// <param name="game">The game id.</param>
    /// <returns>The lock, to dispose when the build ends; <see langword="null"/> while another build of the game holds it.</returns>
    public IDisposable? Lock(string game)
    {
        Directory.CreateDirectory(Building);
        try
        {
            // Closed (and deleted) by Windows when the process ends, killed or not.
            return new FileStream(Path.Combine(Building, game + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException ex) when (IsSharingViolation(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Deletes what earlier builds of a game left (killed builds, an old list that was still open). A build killed in
    /// the middle of <see cref="Install"/> leaves the game without a list and the previous one moved aside: that one
    /// is put back first. Call while holding the game's lock.
    /// </summary>
    /// <param name="game">The game id.</param>
    public void RemoveLeftovers(string game)
    {
        if (!Directory.Exists(Building))
        {
            return;
        }

        var target = GameFolder(game);
        if (!Directory.Exists(target)
            && Directory.GetDirectories(Building, game + "-*-old")
                .Where(folder => File.Exists(Path.Combine(folder, "camera_db.csv")))
                .OrderByDescending(Directory.GetLastWriteTimeUtc)
                .FirstOrDefault() is { } previous)
        {
            Retry(() => Directory.Move(previous, target));
        }

        foreach (var folder in Directory.GetDirectories(Building, game + "-*"))
        {
            TryDelete(folder);
        }
    }

    /// <summary>
    /// A new, empty folder for a build.
    /// </summary>
    /// <param name="game">The game id.</param>
    /// <returns>The folder.</returns>
    public string NewBuildFolder(string game)
    {
        var folder = Path.Combine(Building, $"{game}-{Environment.ProcessId}");
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>
    /// Puts a finished build in place of the game's list, keeping the old list when that fails.
    /// </summary>
    /// <param name="game">The game id.</param>
    /// <param name="build">The build's folder, from <see cref="NewBuildFolder"/>.</param>
    /// <exception cref="IOException">The list could not be replaced; the old one is still in place.</exception>
    public void Install(
        string game,
        string build)
    {
        var target = GameFolder(game);
        var old = build + "-old";
        var hadOld = Directory.Exists(target);
        if (hadOld)
        {
            Retry(() => Directory.Move(target, old));
        }

        try
        {
            Retry(() => Directory.Move(build, target));
        }
        catch
        {
            if (hadOld && !Directory.Exists(target))
            {
                // If this fails too, the next build puts it back (RemoveLeftovers).
                Retry(() => Directory.Move(old, target));
            }

            throw;
        }

        if (hadOld)
        {
            TryDelete(old);
        }
    }

    /// <summary>
    /// Deletes a folder, leaving it when it cannot be deleted now (the next build tries again).
    /// </summary>
    /// <param name="folder">The folder.</param>
    public static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still open; a later build removes it.
        }
    }

    /// <summary>
    /// Runs a move, trying again for a while when a file in it is open (the plugin reading the list).
    /// </summary>
    /// <param name="move">The move.</param>
    private static void Retry(Action move)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                move();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < MoveAttempts)
            {
                Thread.Sleep(MoveWait);
            }
        }
    }

    /// <summary>
    /// Whether an error is Windows' sharing violation (the file is open elsewhere without sharing).
    /// </summary>
    /// <param name="ex">The error.</param>
    /// <returns><see langword="true"/> for a sharing violation.</returns>
    private static bool IsSharingViolation(IOException ex) => (ex.HResult & 0xFFFF) == 32;
}
