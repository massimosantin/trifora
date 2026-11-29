using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Trifora.Core;

/// <summary>
/// What <c>lstat</c> says about an item, with what .NET's own status leaves
/// out: the hard links and the blocks on disk.
/// </summary>
/// <remarks>Dates are in UTC; null when the system does not keep them.</remarks>
internal readonly record struct UnixStat(
    int Mode, long Device, long Inode, uint Owner, uint Group, long Links, long Size, long Blocks,
    DateTime? Accessed, DateTime? Modified, DateTime? Changed, DateTime? Created, uint Flags)
{
    public bool IsDirectory => (Mode & 0xF000) == 0x4000;
    public bool IsSymlink => (Mode & 0xF000) == 0xA000;

    /// <summary>Bytes taken on disk: blocks of 512 bytes, whatever the block size of the volume.</summary>
    public long OnDisk => Blocks * 512;
}

/// <summary>
/// The calls of the C library the file details need on macOS and Linux.
/// The structures are read at the offsets each system gives them, and only
/// the fields used.
/// </summary>
[UnsupportedOSPlatform("windows")]
internal static unsafe partial class UnixNative
{
    /// <summary>The status of <paramref name="path"/>, of the link itself for a link; null when nothing is there.</summary>
    public static UnixStat? LStat(string path)
    {
        if (OperatingSystem.IsMacOS())
        {
            return DarwinLStat(path);
        }
        if (OperatingSystem.IsLinux() && _hasStatx)
        {
            try
            {
                return LinuxStatx(path);
            }
            catch (EntryPointNotFoundException)
            {
                // A C library older than glibc 2.28 or musl 1.2.5.
                _hasStatx = false;
            }
        }
        return FileNode.RuntimeStatus(path);
    }

    private static bool _hasStatx = true;

    // struct stat of macOS (64-bit inodes, the same on Intel and Apple silicon).
    private static UnixStat? DarwinLStat(string path)
    {
        var buffer = stackalloc byte[144];
        if (LStat64(path, buffer) != 0)
        {
            return null;
        }
        var span = new ReadOnlySpan<byte>(buffer, 144);
        return new UnixStat(
            Mode: Read<ushort>(span, 4),
            Device: Read<int>(span, 0),
            Inode: (long)Read<ulong>(span, 8),
            Owner: Read<uint>(span, 16),
            Group: Read<uint>(span, 20),
            Links: Read<ushort>(span, 6),
            Size: Read<long>(span, 96),
            Blocks: Read<long>(span, 104),
            Accessed: Date(Read<long>(span, 32), Read<long>(span, 40)),
            Modified: Date(Read<long>(span, 48), Read<long>(span, 56)),
            Changed: Date(Read<long>(span, 64), Read<long>(span, 72)),
            Created: Date(Read<long>(span, 80), Read<long>(span, 88)),
            Flags: Read<uint>(span, 116));
    }

    // struct statx of Linux, the same on every architecture.
    private static UnixStat? LinuxStatx(string path)
    {
        const int AtFdCwd = -100;
        const int AtSymlinkNoFollow = 0x100;
        const uint BasicStatsAndBirth = 0x7FF | 0x800;
        const uint Birth = 0x800;
        var buffer = stackalloc byte[256];
        if (Statx(AtFdCwd, path, AtSymlinkNoFollow, BasicStatsAndBirth, buffer) != 0)
        {
            return null;
        }
        var span = new ReadOnlySpan<byte>(buffer, 256);
        var mask = Read<uint>(span, 0);
        return new UnixStat(
            Mode: Read<ushort>(span, 28),
            Device: ((long)Read<uint>(span, 136) << 32) | Read<uint>(span, 140),
            Inode: (long)Read<ulong>(span, 32),
            Owner: Read<uint>(span, 20),
            Group: Read<uint>(span, 24),
            Links: Read<uint>(span, 16),
            Size: (long)Read<ulong>(span, 40),
            Blocks: (long)Read<ulong>(span, 48),
            Accessed: Date(Read<long>(span, 64), Read<uint>(span, 72)),
            Modified: Date(Read<long>(span, 112), Read<uint>(span, 120)),
            Changed: Date(Read<long>(span, 96), Read<uint>(span, 104)),
            Created: (mask & Birth) != 0 ? Date(Read<long>(span, 80), Read<uint>(span, 88)) : null,
            Flags: 0);
    }

    private static T Read<T>(ReadOnlySpan<byte> span, int offset) where T : unmanaged =>
        MemoryMarshal.Read<T>(span[offset..]);

    internal static DateTime? Date(long seconds, long nanoseconds)
    {
        if (seconds == 0 && nanoseconds == 0)
        {
            return null;
        }
        try
        {
            return DateTime.UnixEpoch.AddSeconds(seconds).AddTicks(nanoseconds / 100);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether the item has extended attributes, and whether it has an
    /// access control list, as <c>ls -l</c> marks them with <c>@</c> and <c>+</c>.
    /// </summary>
    public static (bool ExtendedAttributes, bool Acl) ExtendedAttributesAndAcl(string path)
    {
        if (OperatingSystem.IsMacOS())
        {
            const int XattrNoFollow = 1;
            const int AclTypeExtended = 0x100;
            var hasAttributes = DarwinListXattr(path, null, 0, XattrNoFollow) > 0;
            var acl = AclGetLinkNp(path, AclTypeExtended);
            if (acl != 0)
            {
                _ = AclFree(acl);
            }
            return (hasAttributes, acl != 0);
        }
        if (OperatingSystem.IsLinux())
        {
            // ACLs are attributes there; security.* ones (SELinux) are on
            // every file, so only the user's own count as extended.
            var names = LinuxXattrNames(path);
            return (names.Any(n => n.StartsWith("user.", StringComparison.Ordinal)),
                names.Any(n => n is "system.posix_acl_access" or "system.posix_acl_default"));
        }
        return (false, false);
    }

    private static List<string> LinuxXattrNames(string path)
    {
        var size = LinuxLListXattr(path, null, 0);
        if (size <= 0)
        {
            return [];
        }
        var buffer = new byte[size + 256];
        fixed (byte* pointer = buffer)
        {
            size = LinuxLListXattr(path, pointer, (nuint)buffer.Length);
        }
        if (size <= 0)
        {
            return [];
        }
        return System.Text.Encoding.UTF8.GetString(buffer, 0, (int)size)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    /// <summary>When the item was put in its folder (macOS only); null when unknown.</summary>
    public static DateTime? DateAdded(string path)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }
        const uint ReturnedAttributes = 0x80000000;
        const uint AddedTime = 0x10000000;
        const uint NoFollow = 1;
        var list = stackalloc byte[24];
        new Span<byte>(list, 24).Clear();
        *(ushort*)list = 5; // ATTR_BIT_MAP_COUNT
        *(uint*)(list + 4) = ReturnedAttributes | AddedTime;
        var buffer = stackalloc byte[64];
        if (GetAttrList(path, list, buffer, 64, NoFollow) != 0)
        {
            return null;
        }
        // Length, the attributes returned (5 × 4 bytes), then the timespec.
        if ((*(uint*)(buffer + 4) & AddedTime) == 0)
        {
            return null;
        }
        return Date(*(long*)(buffer + 24), *(long*)(buffer + 32));
    }

    /// <summary>Where a link points, as written in it; null when it is not a link.</summary>
    public static string? ReadLink(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>The name of user <paramref name="uid"/>, or null when the system has none.</summary>
    public static string? UserName(uint uid) => AccountName(uid, user: true);

    /// <summary>The name of group <paramref name="gid"/>, or null when the system has none.</summary>
    public static string? GroupName(uint gid) => AccountName(gid, user: false);

    private static string? AccountName(uint id, bool user)
    {
        // struct passwd and struct group differ between systems, but both
        // start with the pointer to the name: only that is read.
        const int Erange = 34;
        var entry = stackalloc byte[256];
        for (var size = 4096; size <= 1 << 20; size *= 4)
        {
            var buffer = new byte[size];
            nint found = 0;
            int status;
            fixed (byte* storage = buffer)
            {
                status = user
                    ? GetPwUidR(id, entry, storage, (nuint)size, &found)
                    : GetGrGidR(id, entry, storage, (nuint)size, &found);
                if (status == 0 && found != 0)
                {
                    return Marshal.PtrToStringUTF8(*(nint*)entry);
                }
            }
            if (status != Erange && Marshal.GetLastPInvokeError() != Erange)
            {
                return null;
            }
        }
        return null;
    }

    private static readonly Lock EntriesGate = new();

    /// <summary>Every user the system knows: number, name and full name.</summary>
    public static List<(uint Id, string Name, string FullName)> AllUsers()
    {
        // struct passwd: name, password, uid, gid, then on macOS change and
        // class before the full name.
        var size = IntPtr.Size;
        var uidOffset = 2 * size;
        var gecosOffset = OperatingSystem.IsMacOS() ? 40 : 2 * size + 8;
        var found = new List<(uint, string, string)>();
        lock (EntriesGate)
        {
            SetPwEnt();
            try
            {
                for (var entry = GetPwEnt(); entry != 0; entry = GetPwEnt())
                {
                    var name = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(entry)) ?? "";
                    var uid = (uint)Marshal.ReadInt32(entry, uidOffset);
                    var gecos = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(entry, gecosOffset)) ?? "";
                    found.Add((uid, name, gecos));
                }
            }
            finally
            {
                EndPwEnt();
            }
        }
        return found;
    }

    /// <summary>Every group the system knows: number and name.</summary>
    public static List<(uint Id, string Name)> AllGroups()
    {
        // struct group: name, password, gid, members.
        var gidOffset = 2 * IntPtr.Size;
        var found = new List<(uint, string)>();
        lock (EntriesGate)
        {
            SetGrEnt();
            try
            {
                for (var entry = GetGrEnt(); entry != 0; entry = GetGrEnt())
                {
                    var name = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(entry)) ?? "";
                    found.Add(((uint)Marshal.ReadInt32(entry, gidOffset), name));
                }
            }
            finally
            {
                EndGrEnt();
            }
        }
        return found;
    }

    /// <summary>The groups the user running Trifora is in.</summary>
    public static List<uint> CurrentGroups()
    {
        var count = GetGroups(0, null);
        if (count <= 0)
        {
            return [];
        }
        var list = new uint[count + 8];
        fixed (uint* pointer = list)
        {
            count = GetGroups(list.Length, pointer);
        }
        return count <= 0 ? [] : list.Take(count).Distinct().ToList();
    }

    /// <summary>Gives the item (the link itself for a link) to a user and a group; null leaves either as it is.</summary>
    public static void ChangeOwner(string path, uint? owner, uint? group)
    {
        if (LChown(path, owner ?? uint.MaxValue, group ?? uint.MaxValue) != 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            const int Eperm = 1;
            const int Eacces = 13;
            const int Enoent = 2;
            var message = Marshal.GetPInvokeErrorMessage(errno) + ": " + path;
            throw errno switch
            {
                Eperm or Eacces => new UnauthorizedAccessException(message),
                Enoent => new FileNotFoundException(message, path),
                _ => new IOException(message),
            };
        }
    }

    [LibraryImport("libc", EntryPoint = "getuid")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    public static partial uint GetUid();

    [LibraryImport("libc", EntryPoint = "lstat64", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int LStat64(string path, byte* buffer);

    [LibraryImport("libc", EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int Statx(int directory, string path, int flags, uint mask, byte* buffer);

    [LibraryImport("libc", EntryPoint = "listxattr", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint DarwinListXattr(string path, byte* names, nuint size, int options);

    [LibraryImport("libc", EntryPoint = "llistxattr", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint LinuxLListXattr(string path, byte* names, nuint size);

    [LibraryImport("libc", EntryPoint = "acl_get_link_np", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint AclGetLinkNp(string path, int type);

    [LibraryImport("libc", EntryPoint = "acl_free")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int AclFree(nint acl);

    [LibraryImport("libc", EntryPoint = "getattrlist", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int GetAttrList(string path, byte* list, byte* buffer, nuint size, uint options);

    [LibraryImport("libc", EntryPoint = "getpwuid_r", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int GetPwUidR(uint uid, byte* entry, byte* buffer, nuint size, nint* result);

    [LibraryImport("libc", EntryPoint = "getgrgid_r", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int GetGrGidR(uint gid, byte* entry, byte* buffer, nuint size, nint* result);

    [LibraryImport("libc", EntryPoint = "setpwent")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial void SetPwEnt();

    [LibraryImport("libc", EntryPoint = "getpwent")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint GetPwEnt();

    [LibraryImport("libc", EntryPoint = "endpwent")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial void EndPwEnt();

    [LibraryImport("libc", EntryPoint = "setgrent")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial void SetGrEnt();

    [LibraryImport("libc", EntryPoint = "getgrent")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint GetGrEnt();

    [LibraryImport("libc", EntryPoint = "endgrent")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial void EndGrEnt();

    [LibraryImport("libc", EntryPoint = "getgroups", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int GetGroups(int size, uint* list);

    [LibraryImport("libc", EntryPoint = "lchown", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int LChown(string path, uint owner, uint group);
}
