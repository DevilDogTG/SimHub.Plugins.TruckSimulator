using Microsoft.VisualBasic.FileIO;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// Moves files to the Windows Recycle Bin rather than deleting them for good, so a player can still get one back.
/// </summary>
internal static class RecycleBin
{
    /// <summary>
    /// Moves a file to the Recycle Bin. Windows shows a dialog only when it cannot (the file is in use, or too big for the
    /// Recycle Bin); cancelling it throws <see cref="System.OperationCanceledException"/>.
    /// </summary>
    /// <param name="path">The file.</param>
    public static void Send(string path) =>
        FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
}
