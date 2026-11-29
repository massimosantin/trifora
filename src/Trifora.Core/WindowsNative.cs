using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Trifora.Core;

/// <summary>What Windows says of an item besides its attributes and dates: links, space on disk, last change.</summary>
internal readonly record struct WindowsStat(long Links, long Allocated, DateTime? Changed);

/// <summary>The calls of Windows the file details need.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class WindowsNative
{
    /// <summary>The hard links, the bytes on disk and the time of the last change of the item itself (not of where a link points).</summary>
    public static WindowsStat? Stat(string path)
    {
        const uint ReadAttributes = 0x80;
        const uint ShareAll = 0x7;
        const uint OpenExisting = 3;
        const uint BackupSemantics = 0x02000000; // needed to open folders
        const uint OpenReparsePoint = 0x00200000;
        using var handle = CreateFile(path, ReadAttributes, ShareAll, 0, OpenExisting, BackupSemantics | OpenReparsePoint, 0);
        if (handle.IsInvalid)
        {
            return null;
        }
        // FILE_BASIC_INFO: four times, then the attributes.
        var basic = stackalloc byte[40];
        // FILE_STANDARD_INFO: allocation size, end of file, number of links.
        var standard = stackalloc byte[24];
        if (!GetFileInformationByHandleEx(handle, 0, basic, 40) || !GetFileInformationByHandleEx(handle, 1, standard, 24))
        {
            return null;
        }
        var changed = *(long*)(basic + 24);
        return new WindowsStat(
            Links: *(uint*)(standard + 16),
            Allocated: *(long*)standard,
            Changed: changed > 0 ? DateTime.FromFileTimeUtc(changed) : null);
    }

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, string> Names = [];

    /// <summary>The owner and the primary group of the item, as account names; empty when they cannot be read.</summary>
    public static (string Owner, string Group) OwnerAndGroup(FileSystemInfo item)
    {
        try
        {
            const AccessControlSections Sections = AccessControlSections.Owner | AccessControlSections.Group;
            FileSystemSecurity security = item is DirectoryInfo folder
                ? folder.GetAccessControl(Sections)
                : ((FileInfo)item).GetAccessControl(Sections);
            return (Name(security.GetOwner(typeof(SecurityIdentifier))), Name(security.GetGroup(typeof(SecurityIdentifier))));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
            or PrivilegeNotHeldException or PlatformNotSupportedException)
        {
            return ("", "");
        }
    }

    private static string Name(IdentityReference? identity)
    {
        if (identity is not SecurityIdentifier sid)
        {
            return "";
        }
        lock (Gate)
        {
            if (Names.TryGetValue(sid.Value, out var known))
            {
                return known;
            }
        }
        string name;
        try
        {
            // DOMAIN\user: the user is enough in a narrow column.
            var account = sid.Translate(typeof(NTAccount)).Value;
            var slash = account.LastIndexOf('\\');
            name = slash >= 0 ? account[(slash + 1)..] : account;
        }
        catch (SystemException)
        {
            // Not mapped, or the domain cannot be reached: the SID tells who it is.
            name = sid.Value;
        }
        lock (Gate)
        {
            Names[sid.Value] = name;
        }
        return name;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeFileHandle CreateFile(
        string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass, byte* buffer, uint size);
}
