using System.Globalization;
using Trifora.Core;

namespace Trifora.Platform;

/// <summary>The store a system keeps passwords in.</summary>
public enum SecretStoreKind
{
    /// <summary>None answers (a Linux desktop with no Secret Service): passwords stay in memory until Trifora quits.</summary>
    None,

    /// <summary>macOS's Keychain.</summary>
    Keychain,

    /// <summary>Windows' Credential Manager.</summary>
    CredentialManager,

    /// <summary>The Secret Service of freedesktop.org: GNOME Keyring, KWallet, KeePassXC.</summary>
    SecretService,
}

/// <summary>Which password: the server, the user on it, the port (null: the default one).</summary>
/// <remarks>As the internet password of Bifora's <c>Keychain</c>: the host as typed, the user (else the one of this computer), SSH, the port.</remarks>
public sealed record SecretKey(string Host, string Account, int? Port)
{
    public static SecretKey For(RemoteLocation server) => new(server.Host, server.User ?? Environment.UserName, server.Port);

    /// <summary><c>user@host:port</c>, for the names a store shows.</summary>
    public string Title => Account + "@" + Host + (Port is { } port ? ":" + port.ToString(CultureInfo.InvariantCulture) : "");
}

/// <summary>
/// The passwords of servers, in the system's own secure store; never in
/// Trifora's files. Calls may take a moment (D-Bus on Linux) and may ask the
/// user to unlock the store; none throws: what cannot be done is said by the result.
/// </summary>
public interface ISecretStore
{
    SecretStoreKind Kind { get; }

    /// <summary>Whether there is somewhere to keep passwords; false where no store answers.</summary>
    bool IsAvailable { get; }

    /// <summary>The password kept, or null.</summary>
    string? Read(SecretKey key);

    /// <summary>Whether a password is kept, without reading it (which could make the system ask for permission).</summary>
    bool Contains(SecretKey key);

    /// <summary>Keeps a password, replacing the one there; false when it could not be kept.</summary>
    /// <param name="label">What the store shows for it.</param>
    bool Save(SecretKey key, string secret, string label);

    void Delete(SecretKey key);
}

/// <summary>The store of the system Trifora runs on.</summary>
public static class SecretStores
{
    /// <summary>
    /// The Keychain, the Credential Manager or the Secret Service. With
    /// <c>TRIFORA_SECRET_STORE=memory</c> (the tests) one that lives in memory
    /// only, never the user's own.
    /// </summary>
    public static ISecretStore ForThisSystem()
    {
        if (Environment.GetEnvironmentVariable("TRIFORA_SECRET_STORE") == "memory")
        {
            return new MemorySecretStore();
        }
        if (OperatingSystem.IsMacOS())
        {
            return new MacKeychain();
        }
        if (OperatingSystem.IsWindows())
        {
            return new WindowsCredentials();
        }
        if (OperatingSystem.IsLinux())
        {
            return new LinuxSecretService();
        }
        return new MemorySecretStore(SecretStoreKind.None);
    }
}

/// <summary>Passwords in memory: for the tests, and where no store answers (then <see cref="IsAvailable"/> is false and nothing is kept).</summary>
public sealed class MemorySecretStore(SecretStoreKind kind = SecretStoreKind.Keychain) : ISecretStore
{
    private readonly Dictionary<SecretKey, string> _secrets = [];
    private readonly Lock _gate = new();

    public SecretStoreKind Kind { get; } = kind;

    public bool IsAvailable => Kind != SecretStoreKind.None;

    /// <summary>How many times a password was read: the tests check that it is not read before it is needed.</summary>
    public int Reads { get; private set; }

    public string? Read(SecretKey key)
    {
        lock (_gate)
        {
            Reads++;
            return _secrets.GetValueOrDefault(key);
        }
    }

    public bool Contains(SecretKey key)
    {
        lock (_gate)
        {
            return _secrets.ContainsKey(key);
        }
    }

    public bool Save(SecretKey key, string secret, string label)
    {
        if (!IsAvailable)
        {
            return false;
        }
        lock (_gate)
        {
            _secrets[key] = secret;
            return true;
        }
    }

    public void Delete(SecretKey key)
    {
        lock (_gate)
        {
            _secrets.Remove(key);
        }
    }
}
