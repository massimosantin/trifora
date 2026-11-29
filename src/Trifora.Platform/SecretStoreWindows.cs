using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Trifora.Platform;

/// <summary>
/// Passwords in the user's Credential Manager, as generic credentials named
/// <c>Trifora SFTP: user@host:port</c>, kept on this computer for this user.
/// </summary>
/// <remarks>advapi32's CredWriteW, CredReadW and CredDeleteW.</remarks>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsCredentials : ISecretStore
{
    private const uint Generic = 1;
    private const uint PersistLocalMachine = 2;

    public SecretStoreKind Kind => SecretStoreKind.CredentialManager;

    public bool IsAvailable => true;

    /// <summary>The name of a credential: the same one for a server, user and port.</summary>
    internal static string Target(SecretKey key) => "Trifora SFTP: " + key.Title;

    public string? Read(SecretKey key)
    {
        if (!CredRead(Target(key), Generic, 0, out var pointer))
        {
            return null;
        }
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0)
            {
                return "";
            }
            var bytes = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            return Encoding.Unicode.GetString(bytes);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public bool Contains(SecretKey key)
    {
        if (!CredRead(Target(key), Generic, 0, out var pointer))
        {
            return false;
        }
        CredFree(pointer);
        return true;
    }

    public bool Save(SecretKey key, string secret, string label)
    {
        var blob = Encoding.Unicode.GetBytes(secret);
        var target = Marshal.StringToHGlobalUni(Target(key));
        var comment = Marshal.StringToHGlobalUni(label);
        var user = Marshal.StringToHGlobalUni(key.Account);
        var data = Marshal.AllocHGlobal(Math.Max(blob.Length, 1));
        try
        {
            Marshal.Copy(blob, 0, data, blob.Length);
            var credential = new Credential
            {
                Type = Generic,
                TargetName = target,
                Comment = comment,
                CredentialBlobSize = (uint)blob.Length,
                CredentialBlob = data,
                Persist = PersistLocalMachine,
                UserName = user,
            };
            return CredWrite(in credential, 0);
        }
        finally
        {
            // The password does not stay in memory longer than needed.
            Marshal.Copy(new byte[blob.Length], 0, data, blob.Length);
            Marshal.FreeHGlobal(data);
            Marshal.FreeHGlobal(target);
            Marshal.FreeHGlobal(comment);
            Marshal.FreeHGlobal(user);
        }
    }

    public void Delete(SecretKey key) => _ = CredDelete(Target(key), Generic, 0);

    /// <summary>CREDENTIALW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public uint LastWrittenLow;
        public uint LastWrittenHigh;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredWrite(in Credential credential, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDelete(string target, uint type, uint flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredFree")]
    private static partial void CredFree(IntPtr buffer);
}
