using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic.FileIO;

namespace DevDogs.TruckSimulator.UI;

/// <summary>
/// Moves files to the Windows Recycle Bin rather than deleting them for good, so a player can still get one back.
/// </summary>
internal static class RecycleBin
{
    private const uint Delete = 3; // FO_DELETE

    // FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI | FOF_WANTNUKEWARNING: no windows of its own, except
    // Windows' question when the file cannot go to the Recycle Bin and would be gone for good.
    private const ushort Quietly = 0x0004 | 0x0010 | 0x0040 | 0x0400 | 0x4000;

    /// <summary>
    /// Moves a file to the Recycle Bin. Windows shows a dialog only when it cannot (the file is in use, or too big for the
    /// Recycle Bin); cancelling it throws <see cref="System.OperationCanceledException"/>.
    /// </summary>
    /// <param name="path">The file.</param>
    public static void Send(string path) =>
        FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);

    /// <summary>
    /// Moves a file to the Recycle Bin, for the drive history, whose folder the player picks: on a drive without a Recycle
    /// Bin (a network folder, some USB drives) <see cref="Send"/> would delete the file for good without a word. Here
    /// Windows asks first, and a No leaves the file where it is.
    /// </summary>
    /// <param name="path">The file's whole path.</param>
    /// <exception cref="OperationCanceledException">The player said no.</exception>
    /// <exception cref="IOException">Windows could not move the file.</exception>
    public static void SendFile(string path)
    {
        // The list of paths ends with an empty one.
        var paths = Path.GetFullPath(path) + "\0\0";
        int result;
        bool cancelled;
        if (IntPtr.Size == 4)
        {
            var operation = new Operation32 { Function = Delete, From = paths, Flags = Quietly };
            result = SHFileOperation32(ref operation);
            cancelled = operation.Cancelled;
        }
        else
        {
            var operation = new Operation64 { Function = Delete, From = paths, Flags = Quietly };
            result = SHFileOperation64(ref operation);
            cancelled = operation.Cancelled;
        }

        if (cancelled || result == 1223)
        {
            throw new OperationCanceledException("not deleted: Windows could not move it to the Recycle Bin");
        }

        if (result != 0 || File.Exists(path))
        {
            throw new IOException($"Windows could not move it to the Recycle Bin (code 0x{result:X})");
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation32(ref Operation32 operation);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation64(ref Operation64 operation);

    /// <summary>
    /// <c>SHFILEOPSTRUCTW</c> in a 32-bit program such as SimHub, where Windows packs it to the byte.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    private struct Operation32
    {
        public IntPtr Window;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string From;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool Cancelled;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? ProgressTitle;
    }

    /// <summary>
    /// <c>SHFILEOPSTRUCTW</c> in a 64-bit program.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Operation64
    {
        public IntPtr Window;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string From;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool Cancelled;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? ProgressTitle;
    }
}
