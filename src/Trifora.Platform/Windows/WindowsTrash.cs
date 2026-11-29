using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Trifora.Platform.Windows;

/// <summary>Moves items to the Recycle Bin with <c>SHFileOperation</c>.</summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsTrash
{
    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    // Asks before deleting for good what the Recycle Bin cannot take (too big).
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    public static void MoveToTrash(string path)
    {
        var full = Path.GetFullPath(path);
        // Network shares and removable drives have no Recycle Bin: Windows
        // would delete for good without saying so. Refused here, so that the
        // operation asks first, as Bifora does for volumes without a Trash.
        var root = Path.GetPathRoot(full);
        if (root is null || root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType != DriveType.Fixed)
        {
            throw new IOException("This drive has no Recycle Bin.");
        }

        var from = Marshal.StringToHGlobalUni(full + "\0\0");
        try
        {
            var operation = new ShFileOpStruct
            {
                Function = FO_DELETE,
                From = from,
                Flags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT | FOF_WANTNUKEWARNING,
            };
            var result = SHFileOperationW(ref operation);
            if (result != 0)
            {
                throw new IOException($"The item could not be moved to the Recycle Bin (error 0x{result:X}).");
            }
            if (operation.AnyOperationsAborted != 0)
            {
                throw new IOException("Moving to the Recycle Bin was stopped.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(from);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShFileOpStruct
    {
        public IntPtr Window;
        public uint Function;
        public IntPtr From;
        public IntPtr To;
        public ushort Flags;
        public int AnyOperationsAborted;
        public IntPtr NameMappings;
        public IntPtr ProgressTitle;
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHFileOperationW(ref ShFileOpStruct operation);
}
