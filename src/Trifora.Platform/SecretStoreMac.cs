using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Trifora.Platform;

/// <summary>
/// Passwords in the user's Keychain, as internet passwords for SSH: the
/// same items Bifora keeps (server, account, protocol, port), so that each
/// finds those of the other.
/// </summary>
/// <remarks>Security.framework's SecItem calls through P/Invoke, as Bifora's <c>Keychain</c> in <c>RemoteSessions.swift</c>.</remarks>
[SupportedOSPlatform("macos")]
internal sealed partial class MacKeychain : ISecretStore
{
    private const string SecurityLibrary = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundationLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const int Success = 0;
    private const nint NumberSInt32 = 3;
    private const uint Utf8 = 0x08000100;

    private static readonly Lazy<Symbols?> Loaded = new(Symbols.Load);

    public SecretStoreKind Kind => SecretStoreKind.Keychain;

    public bool IsAvailable => Loaded.Value is not null;

    public string? Read(SecretKey key)
    {
        if (Loaded.Value is not { } s)
        {
            return null;
        }
        using var query = Query(s, key);
        query.Add(s.ReturnData, s.True);
        query.Add(s.MatchLimit, s.MatchLimitOne);
        if (SecItemCopyMatching(query.Create(), out var result) != Success || result == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            if (CFGetTypeID(result) != CFDataGetTypeID())
            {
                return null;
            }
            var bytes = new byte[CFDataGetLength(result)];
            Marshal.Copy(CFDataGetBytePtr(result), bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CFRelease(result);
        }
    }

    public bool Contains(SecretKey key)
    {
        if (Loaded.Value is not { } s)
        {
            return false;
        }
        using var query = Query(s, key);
        query.Add(s.ReturnAttributes, s.True);
        query.Add(s.MatchLimit, s.MatchLimitOne);
        var status = SecItemCopyMatching(query.Create(), out var result);
        if (result != IntPtr.Zero)
        {
            CFRelease(result);
        }
        return status == Success;
    }

    public bool Save(SecretKey key, string secret, string label)
    {
        if (Loaded.Value is not { } s)
        {
            return false;
        }
        Delete(key);
        using var item = Query(s, key);
        item.Add(s.ValueData, item.Own(Data(Encoding.UTF8.GetBytes(secret))));
        item.Add(s.Label, item.Own(Text(label)));
        return SecItemAdd(item.Create(), IntPtr.Zero) == Success;
    }

    public void Delete(SecretKey key)
    {
        if (Loaded.Value is not { } s)
        {
            return;
        }
        using var query = Query(s, key);
        _ = SecItemDelete(query.Create());
    }

    private static CFQuery Query(Symbols s, SecretKey key)
    {
        var query = new CFQuery(s);
        query.Add(s.Class, s.ClassInternetPassword);
        query.Add(s.Server, query.Own(Text(key.Host)));
        query.Add(s.Account, query.Own(Text(key.Account)));
        query.Add(s.Protocol, s.ProtocolSsh);
        if (key.Port is { } port)
        {
            var value = port;
            query.Add(s.Port, query.Own(CFNumberCreate(IntPtr.Zero, NumberSInt32, ref value)));
        }
        return query;
    }

    private static IntPtr Text(string text) => CFStringCreateWithBytes(IntPtr.Zero, Encoding.UTF8.GetBytes(text), Encoding.UTF8.GetByteCount(text), Utf8, 0);

    private static IntPtr Data(byte[] bytes) => CFDataCreate(IntPtr.Zero, bytes, bytes.Length);

    /// <summary>A CFDictionary in the making, releasing what it made once done.</summary>
    private sealed class CFQuery(Symbols symbols) : IDisposable
    {
        private readonly List<IntPtr> _keys = [];
        private readonly List<IntPtr> _values = [];
        private readonly List<IntPtr> _owned = [];

        public void Add(IntPtr key, IntPtr value)
        {
            _keys.Add(key);
            _values.Add(value);
        }

        /// <summary>A value made here, released with the dictionary.</summary>
        public IntPtr Own(IntPtr value)
        {
            _owned.Add(value);
            return value;
        }

        public IntPtr Create() => Own(CFDictionaryCreate(IntPtr.Zero, [.. _keys], [.. _values], _keys.Count, symbols.KeyCallbacks, symbols.ValueCallbacks));

        public void Dispose()
        {
            foreach (var value in _owned.Where(v => v != IntPtr.Zero))
            {
                CFRelease(value);
            }
            _owned.Clear();
        }
    }

    /// <summary>The constants of Security.framework and CoreFoundation, read once.</summary>
    private sealed record Symbols(
        IntPtr Class, IntPtr ClassInternetPassword, IntPtr Server, IntPtr Account, IntPtr Protocol, IntPtr ProtocolSsh, IntPtr Port,
        IntPtr ReturnData, IntPtr ReturnAttributes, IntPtr MatchLimit, IntPtr MatchLimitOne, IntPtr ValueData, IntPtr Label,
        IntPtr True, IntPtr KeyCallbacks, IntPtr ValueCallbacks)
    {
        public static Symbols? Load()
        {
            try
            {
                var security = NativeLibrary.Load(SecurityLibrary);
                var foundation = NativeLibrary.Load(CoreFoundationLibrary);
                IntPtr Value(IntPtr library, string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(library, name));
                return new Symbols(
                    Value(security, "kSecClass"), Value(security, "kSecClassInternetPassword"), Value(security, "kSecAttrServer"),
                    Value(security, "kSecAttrAccount"), Value(security, "kSecAttrProtocol"), Value(security, "kSecAttrProtocolSSH"),
                    Value(security, "kSecAttrPort"), Value(security, "kSecReturnData"), Value(security, "kSecReturnAttributes"),
                    Value(security, "kSecMatchLimit"), Value(security, "kSecMatchLimitOne"), Value(security, "kSecValueData"),
                    Value(security, "kSecAttrLabel"), Value(foundation, "kCFBooleanTrue"),
                    NativeLibrary.GetExport(foundation, "kCFTypeDictionaryKeyCallBacks"), NativeLibrary.GetExport(foundation, "kCFTypeDictionaryValueCallBacks"));
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return null;
            }
        }
    }

    [LibraryImport(SecurityLibrary)]
    private static partial int SecItemAdd(IntPtr attributes, IntPtr result);

    [LibraryImport(SecurityLibrary)]
    private static partial int SecItemCopyMatching(IntPtr query, out IntPtr result);

    [LibraryImport(SecurityLibrary)]
    private static partial int SecItemDelete(IntPtr query);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial IntPtr CFStringCreateWithBytes(IntPtr allocator, byte[] bytes, nint length, uint encoding, byte isExternalRepresentation);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nint CFDataGetLength(IntPtr data);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial IntPtr CFDataGetBytePtr(IntPtr data);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial IntPtr CFNumberCreate(IntPtr allocator, nint type, ref int value);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial IntPtr CFDictionaryCreate(IntPtr allocator, IntPtr[] keys, IntPtr[] values, nint count, IntPtr keyCallbacks, IntPtr valueCallbacks);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nuint CFGetTypeID(IntPtr value);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nuint CFDataGetTypeID();

    [LibraryImport(CoreFoundationLibrary)]
    private static partial void CFRelease(IntPtr value);
}
