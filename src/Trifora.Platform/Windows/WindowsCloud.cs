using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace Trifora.Platform.Windows;

/// <summary>
/// The folders the cloud services of this user keep with Windows' Cloud
/// Files (OneDrive, iCloud Drive, Dropbox and others), as they register
/// them: only in these the attributes of a file say where its content is.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsCloud
{
    private const string Manager = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager";
    private static readonly Lock Gate = new();
    private static IReadOnlyList<string> _roots = [];
    private static DateTime _read;

    /// <summary>The folders, read again when what was read is a few seconds old.</summary>
    public static IReadOnlyList<string> SyncRoots()
    {
        lock (Gate)
        {
            if (DateTime.UtcNow - _read > TimeSpan.FromSeconds(10))
            {
                _roots = Read();
                _read = DateTime.UtcNow;
            }
            return _roots;
        }
    }

    private static List<string> Read()
    {
        var roots = new List<string>();
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User?.Value;
            using var manager = Registry.LocalMachine.OpenSubKey(Manager);
            if (user is null || manager is null)
            {
                return roots;
            }
            foreach (var name in manager.GetSubKeyNames())
            {
                using var users = manager.OpenSubKey(name + @"\UserSyncRoots");
                if (users?.GetValue(user) is string { Length: > 0 } folder)
                {
                    roots.Add(folder);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            // Not readable: no marks.
        }
        return roots;
    }
}
