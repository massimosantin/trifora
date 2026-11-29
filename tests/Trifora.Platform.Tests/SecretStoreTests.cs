using Trifora.Core;

namespace Trifora.Platform.Tests;

/// <summary>The passwords of servers in each system's store: a fake for the rules, then the real one, left as it was.</summary>
public class SecretStoreTests
{
    [Fact]
    public void Keys_name_the_server_as_Bifora_does()
    {
        var key = SecretKey.For(new RemoteLocation { User = "admin", Host = "nas.local", Port = 2222, Path = "/volume1" });
        Assert.Equal(new SecretKey("nas.local", "admin", 2222), key);
        Assert.Equal("admin@nas.local:2222", key.Title);
        // The folder does not matter; with no user, the one of this computer.
        Assert.Equal(key, SecretKey.For(new RemoteLocation { User = "admin", Host = "nas.local", Port = 2222 }));
        Assert.Equal(Environment.UserName, SecretKey.For(new RemoteLocation { Host = "box" }).Account);
    }

    [Fact]
    public void A_store_in_memory_keeps_replaces_and_forgets()
    {
        var store = new MemorySecretStore();
        RoundTrip(store, new SecretKey("h", "u", null));
        var none = new MemorySecretStore(SecretStoreKind.None);
        Assert.False(none.IsAvailable);
        Assert.False(none.Save(new SecretKey("h", "u", null), "x", "label"));
        Assert.Null(none.Read(new SecretKey("h", "u", null)));
    }

    [Fact]
    public void The_tests_of_the_app_ask_for_a_store_in_memory()
    {
        var before = Environment.GetEnvironmentVariable("TRIFORA_SECRET_STORE");
        try
        {
            Environment.SetEnvironmentVariable("TRIFORA_SECRET_STORE", "memory");
            Assert.IsType<MemorySecretStore>(SecretStores.ForThisSystem());
        }
        finally
        {
            Environment.SetEnvironmentVariable("TRIFORA_SECRET_STORE", before);
        }
    }

    /// <summary>
    /// The Keychain, the Credential Manager or the Secret Service of this
    /// computer, with a server that cannot exist: kept, found without being
    /// read, read, replaced, deleted. Skipped where the store does not answer
    /// (a Linux runner with no keyring, a locked Keychain).
    /// </summary>
    [Fact]
    public void The_store_of_this_system_keeps_a_password_and_forgets_it()
    {
        ISecretStore store;
        if (OperatingSystem.IsMacOS())
        {
            store = new MacKeychain();
        }
        else if (OperatingSystem.IsWindows())
        {
            store = new WindowsCredentials();
        }
        else if (OperatingSystem.IsLinux())
        {
            store = new LinuxSecretService();
        }
        else
        {
            Assert.Skip("No store on this system.");
            return;
        }
        Assert.SkipUnless(store.IsAvailable, "No store answers here.");
        var key = new SecretKey("trifora-test-" + Guid.NewGuid().ToString("N") + ".invalid", "trifora-test", 2222);
        try
        {
            Assert.False(store.Contains(key));
            Assert.SkipUnless(store.Save(key, "first é ü", "Trifora test: " + key.Title), "The store did not take the password (locked?).");
            RoundTrip(store, key, saved: true);
        }
        finally
        {
            store.Delete(key);
        }
        Assert.False(store.Contains(key));
    }

    private static void RoundTrip(ISecretStore store, SecretKey key, bool saved = false)
    {
        if (!saved)
        {
            Assert.False(store.Contains(key));
            Assert.Null(store.Read(key));
            Assert.True(store.Save(key, "first é ü", "label"));
        }
        Assert.True(store.Contains(key));
        Assert.Equal("first é ü", store.Read(key));
        // Another port is another server.
        Assert.False(store.Contains(key with { Port = 2223 }));
        Assert.True(store.Save(key, "second", "label"));
        Assert.Equal("second", store.Read(key));
        store.Delete(key);
        Assert.False(store.Contains(key));
        Assert.Null(store.Read(key));
    }
}
