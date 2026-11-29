using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Trifora.Core;

public enum NodeKind { Directory, Symlink, File, Fifo, Special }

/// <summary>
/// What <c>lstat</c> says about an item, without following a link: its kind,
/// its identity on disk and its size. The operations need it to tell a named
/// pipe from a file, the same file under two names, and two volumes apart,
/// which .NET's own file classes do not expose.
/// </summary>
public readonly partial record struct FileNode(NodeKind Kind, long Device, long Inode, long Size, int Mode)
{
    /// <summary>The node at <paramref name="path"/>, or null when nothing is there.</summary>
    public static FileNode? Of(string path) =>
        OperatingSystem.IsWindows() ? WindowsNode(path) : UnixNode(path);

    /// <summary>The node <paramref name="path"/> leads to, following links; null when nothing is there.</summary>
    public static FileNode? Followed(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsNode(path);
        }
        return SystemNative.Stat(path, out var status) != 0 ? null : FromStatus(status);
    }

    /// <summary>Whether both are the same object on disk (unknown identities never are).</summary>
    public bool SameObject(FileNode other) => Inode != 0 && Device == other.Device && Inode == other.Inode;

    [UnsupportedOSPlatform("windows")]
    private static FileNode? UnixNode(string path)
    {
        return SystemNative.LStat(path, out var status) != 0 ? null : FromStatus(status);
    }

    /// <summary>
    /// The status as the .NET runtime reads it, where the C library's own is
    /// not at hand: no hard links, and the blocks taken from the size.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    internal static UnixStat? RuntimeStatus(string path)
    {
        if (SystemNative.LStat(path, out var s) != 0)
        {
            return null;
        }
        return new UnixStat(
            s.Mode, s.Dev, s.Ino, s.Uid, s.Gid, Links: 0, s.Size, Blocks: (s.Size + 511) / 512,
            UnixNative.Date(s.ATime, s.ATimeNsec), UnixNative.Date(s.MTime, s.MTimeNsec),
            UnixNative.Date(s.CTime, s.CTimeNsec), UnixNative.Date(s.BirthTime, s.BirthTimeNsec), s.UserFlags);
    }

    private static FileNode FromStatus(SystemNative.FileStatus status)
    {
        var kind = (status.Mode & 0xF000) switch
        {
            0x4000 => NodeKind.Directory,
            0xA000 => NodeKind.Symlink,
            0x8000 => NodeKind.File,
            0x1000 => NodeKind.Fifo,
            _ => NodeKind.Special,
        };
        return new FileNode(kind, status.Dev, status.Ino, status.Size, status.Mode);
    }

    private static FileNode? WindowsNode(string path)
    {
        FileSystemInfo info = new FileInfo(path);
        if (!info.Exists)
        {
            info = new DirectoryInfo(path);
            if (!info.Exists)
            {
                return null;
            }
        }
        var kind = info.LinkTarget is not null ? NodeKind.Symlink
            : info is DirectoryInfo ? NodeKind.Directory
            : NodeKind.File;
        var root = Path.GetPathRoot(info.FullName) ?? "";
        var device = StringComparer.OrdinalIgnoreCase.GetHashCode(root);
        return new FileNode(kind, device, 0, info is FileInfo file && kind == NodeKind.File ? file.Length : 0, 0);
    }

    /// <summary>
    /// Makes a named pipe, as the copy of one: reading a pipe would wait for
    /// a writer, so it is never copied by its content.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    public static void MakeFifo(string path, int mode)
    {
        if (LibC.MkFifo(path, (uint)(mode & 0x1FF)) != 0)
        {
            throw new IOException($"mkfifo failed for {path} (errno {Marshal.GetLastPInvokeError()})");
        }
        File.SetUnixFileMode(path, (UnixFileMode)(mode & 0xFFF));
    }

    private static partial class SystemNative
    {
        // The status as the .NET runtime's own native library reports it, with
        // the same layout on every Unix (src/native/libs/System.Native/pal_io.h).
        [StructLayout(LayoutKind.Sequential)]
        internal struct FileStatus
        {
            internal int Flags;
            internal int Mode;
            internal uint Uid;
            internal uint Gid;
            internal long Size;
            internal long ATime;
            internal long ATimeNsec;
            internal long MTime;
            internal long MTimeNsec;
            internal long CTime;
            internal long CTimeNsec;
            internal long BirthTime;
            internal long BirthTimeNsec;
            internal long Dev;
            internal long RDev;
            internal long Ino;
            internal uint UserFlags;
        }

        [LibraryImport("libSystem.Native", EntryPoint = "SystemNative_LStat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial int LStat(string path, out FileStatus output);

        [LibraryImport("libSystem.Native", EntryPoint = "SystemNative_Stat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial int Stat(string path, out FileStatus output);
    }

    private static partial class LibC
    {
        [LibraryImport("libc", EntryPoint = "mkfifo", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial int MkFifo(string path, uint mode);
    }
}
