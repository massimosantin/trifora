using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Trifora.Platform.Windows;

/// <summary>
/// Shares of Windows: connecting to one, with Windows asking for a name and
/// a password in its own window (<c>WNetAddConnection2</c> with
/// <c>CONNECT_INTERACTIVE</c>), and those it remembers as network drives.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class WindowsNetwork
{
    private const uint ResourceTypeDisk = 1;
    private const uint ConnectTemporary = 0x4;
    private const uint ConnectInteractive = 0x8;
    private const int ErrorCancelled = 1223;

    public static ConnectionAnswer AddConnection(string share)
    {
        var remote = Marshal.StringToHGlobalUni(share);
        try
        {
            var resource = new NetResource { Type = ResourceTypeDisk, RemoteName = remote };
            var result = WNetAddConnection2W(ref resource, IntPtr.Zero, IntPtr.Zero, ConnectInteractive | ConnectTemporary);
            return result switch
            {
                0 => new ConnectionAnswer.Connected(),
                ErrorCancelled => new ConnectionAnswer.Cancelled(),
                // Among them: connected already with another name (1219); what Windows says is clear enough.
                _ => new ConnectionAnswer.Failed(new Win32Exception(result).Message),
            };
        }
        finally
        {
            Marshal.FreeHGlobal(remote);
        }
    }

    /// <summary>The network drives Windows reconnects at sign-in (<c>HKCU\Network</c>): their shares.</summary>
    public static IReadOnlyList<NetworkServer> RememberedShares()
    {
        var shares = new List<NetworkServer>();
        try
        {
            using var network = Registry.CurrentUser.OpenSubKey("Network");
            if (network is null)
            {
                return shares;
            }
            foreach (var letter in network.GetSubKeyNames())
            {
                using var drive = network.OpenSubKey(letter);
                if (drive?.GetValue("RemotePath") is string path && NetworkTexts.ShareOf(path) is { } share)
                {
                    shares.Add(new NetworkServer(NetworkTexts.ShareTitle(share), share));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Not readable: none remembered.
        }
        return shares;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NetResource
    {
        public uint Scope;
        public uint Type;
        public uint DisplayType;
        public uint Usage;
        public IntPtr LocalName;
        public IntPtr RemoteName;
        public IntPtr Comment;
        public IntPtr Provider;
    }

    [LibraryImport("mpr.dll")]
    private static partial int WNetAddConnection2W(ref NetResource resource, IntPtr password, IntPtr userName, uint flags);
}
