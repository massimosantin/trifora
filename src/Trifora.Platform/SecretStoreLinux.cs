using System.Runtime.Versioning;
using System.Text;
using Tmds.DBus.Protocol;

namespace Trifora.Platform;

/// <summary>
/// Passwords in the Secret Service of the desktop (GNOME Keyring, KWallet,
/// KeePassXC), over the session's D-Bus. Where none runs, or there is no
/// session bus, nothing is kept and <see cref="IsAvailable"/> says so.
/// </summary>
/// <remarks>
/// The freedesktop.org Secret Service API, spoken with Tmds.DBus.Protocol (MIT,
/// already shipped with Avalonia): a "plain" session, items in the default
/// collection with Trifora's attributes, and the prompts the service shows
/// to unlock a collection.
/// </remarks>
[SupportedOSPlatform("linux")]
internal sealed class LinuxSecretService : ISecretStore
{
    private const string Service = "org.freedesktop.secrets";
    private const string ServicePath = "/org/freedesktop/secrets";
    private const string ServiceInterface = "org.freedesktop.Secret.Service";
    private const string ItemInterface = "org.freedesktop.Secret.Item";
    private const string CollectionInterface = "org.freedesktop.Secret.Collection";
    private const string PromptInterface = "org.freedesktop.Secret.Prompt";
    private const string DefaultCollection = "/org/freedesktop/secrets/aliases/default";
    private const string NoPrompt = "/";

    /// <summary>How long the user has to answer the service's own dialog (unlocking the keyring).</summary>
    private static readonly TimeSpan PromptTimeout = TimeSpan.FromMinutes(2);

    private bool? _available;

    public SecretStoreKind Kind => SecretStoreKind.SecretService;

    public bool IsAvailable => _available ??= Run(async connection =>
    {
        await OpenSession(connection).ConfigureAwait(false);
        return true;
    });

    private static Dictionary<string, string> Attributes(SecretKey key) => new(StringComparer.Ordinal)
    {
        ["application"] = "trifora",
        ["protocol"] = "sftp",
        ["server"] = key.Host,
        ["user"] = key.Account,
        ["port"] = key.Port?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "",
    };

    public string? Read(SecretKey key) => Run<string?>(async connection =>
    {
        var session = await OpenSession(connection).ConfigureAwait(false);
        var (unlocked, locked) = await Search(connection, Attributes(key)).ConfigureAwait(false);
        var item = unlocked.FirstOrDefault();
        if (item is null && locked.FirstOrDefault() is { } closed)
        {
            item = (await Unlock(connection, closed).ConfigureAwait(false)) ? closed : null;
        }
        return item is null ? null : await Secret(connection, item, session).ConfigureAwait(false);
    });

    public bool Contains(SecretKey key) => Run(async connection =>
    {
        var (unlocked, locked) = await Search(connection, Attributes(key)).ConfigureAwait(false);
        return unlocked.Length + locked.Length > 0;
    });

    public bool Save(SecretKey key, string secret, string label) => Run(async connection =>
    {
        var session = await OpenSession(connection).ConfigureAwait(false);
        var attributes = Attributes(key);
        var create = Message(connection, DefaultCollection, CollectionInterface, "CreateItem", "a{sv}(oayays)b", (ref MessageWriter writer) =>
        {
            var properties = writer.WriteDictionaryStart();
            writer.WriteDictionaryEntryStart();
            writer.WriteString("org.freedesktop.Secret.Item.Label");
            writer.WriteVariantString(label);
            writer.WriteDictionaryEntryStart();
            writer.WriteString("org.freedesktop.Secret.Item.Attributes");
            writer.WriteVariant(new Dict<string, string>(attributes).AsVariantValue());
            writer.WriteDictionaryEnd(properties);
            writer.WriteStructureStart();
            writer.WriteObjectPath(session);
            writer.WriteArray(Array.Empty<byte>());
            writer.WriteArray(Encoding.UTF8.GetBytes(secret));
            writer.WriteString("text/plain; charset=utf8");
            writer.WriteBool(true);
        });
        var (_, prompt) = await connection.CallMethodAsync(create, static (message, _) =>
        {
            var reader = message.GetBodyReader();
            return (reader.ReadObjectPathAsString(), reader.ReadObjectPathAsString());
        }).ConfigureAwait(false);
        return prompt == NoPrompt || await Prompt(connection, prompt).ConfigureAwait(false);
    });

    public void Delete(SecretKey key) => Run(async connection =>
    {
        var (unlocked, locked) = await Search(connection, Attributes(key)).ConfigureAwait(false);
        foreach (var item in unlocked.Concat(locked))
        {
            var delete = Message(connection, item, ItemInterface, "Delete", null, null);
            var prompt = await connection.CallMethodAsync(delete, static (message, _) => message.GetBodyReader().ReadObjectPathAsString()).ConfigureAwait(false);
            if (prompt != NoPrompt)
            {
                await Prompt(connection, prompt).ConfigureAwait(false);
            }
        }
        return true;
    });

    /// <summary>Runs a conversation with the service on a connection of its own; anything that goes wrong gives the default answer.</summary>
    private static T? Run<T>(Func<DBusConnection, Task<T>> work)
    {
        if (DBusAddress.Session is not { Length: > 0 } address)
        {
            return default;
        }
        try
        {
            return Task.Run(async () =>
            {
                using var connection = new DBusConnection(address);
                await connection.ConnectAsync().ConfigureAwait(false);
                return await work(connection).ConfigureAwait(false);
            }).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is DBusConnectionException or DBusErrorReplyException or DBusMessageException or DBusReadException
                                       or DBusUnexpectedValueException or IOException or TimeoutException or OperationCanceledException
                                       or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            return default;
        }
    }

    private static bool Run(Func<DBusConnection, Task<bool>> work) => Run<bool>(work);

    private delegate void Body(ref MessageWriter writer);

    /// <summary>A call of a method of the service, ready to send.</summary>
    private static MessageBuffer Message(DBusConnection connection, string path, string @interface, string member, string? signature, Body? body)
    {
        var writer = connection.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(Service, path, @interface, member, signature);
            body?.Invoke(ref writer);
            return writer.CreateMessage();
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>A session that passes secrets as they are: the bus is the user's own.</summary>
    private static async Task<string> OpenSession(DBusConnection connection)
    {
        var open = Message(connection, ServicePath, ServiceInterface, "OpenSession", "sv", static (ref MessageWriter writer) =>
        {
            writer.WriteString("plain");
            writer.WriteVariantString("");
        });
        return await connection.CallMethodAsync(open, static (message, _) =>
        {
            var reader = message.GetBodyReader();
            reader.ReadVariantValue();
            return reader.ReadObjectPathAsString();
        }).ConfigureAwait(false);
    }

    private static async Task<(string[] Unlocked, string[] Locked)> Search(DBusConnection connection, Dictionary<string, string> attributes)
    {
        var search = Message(connection, ServicePath, ServiceInterface, "SearchItems", "a{ss}", (ref MessageWriter writer) =>
        {
            var dictionary = writer.WriteDictionaryStart();
            foreach (var (name, value) in attributes)
            {
                writer.WriteDictionaryEntryStart();
                writer.WriteString(name);
                writer.WriteString(value);
            }
            writer.WriteDictionaryEnd(dictionary);
        });
        return await connection.CallMethodAsync(search, static (message, _) =>
        {
            var reader = message.GetBodyReader();
            var unlocked = reader.ReadArrayOfObjectPath().Select(p => p.ToString()).ToArray();
            var locked = reader.ReadArrayOfObjectPath().Select(p => p.ToString()).ToArray();
            return (unlocked, locked);
        }).ConfigureAwait(false);
    }

    /// <summary>Unlocks an item, the service asking the user if it must; false when they refused.</summary>
    private static async Task<bool> Unlock(DBusConnection connection, string item)
    {
        var unlock = Message(connection, ServicePath, ServiceInterface, "Unlock", "ao", (ref MessageWriter writer) => writer.WriteArray(new[] { new ObjectPath(item) }));
        var (unlocked, prompt) = await connection.CallMethodAsync(unlock, static (message, _) =>
        {
            var reader = message.GetBodyReader();
            return (reader.ReadArrayOfObjectPath().Length, reader.ReadObjectPathAsString());
        }).ConfigureAwait(false);
        return unlocked > 0 || (prompt != NoPrompt && await Prompt(connection, prompt).ConfigureAwait(false));
    }

    private static async Task<string> Secret(DBusConnection connection, string item, string session)
    {
        var get = Message(connection, item, ItemInterface, "GetSecret", "o", (ref MessageWriter writer) => writer.WriteObjectPath(session));
        return await connection.CallMethodAsync(get, static (message, _) =>
        {
            var reader = message.GetBodyReader();
            reader.AlignStruct();
            reader.ReadObjectPath();
            reader.ReadArrayOfByte();
            return Encoding.UTF8.GetString(reader.ReadArrayOfByte());
        }).ConfigureAwait(false);
    }

    /// <summary>Shows the service's own dialog and waits for its answer: true when the user went ahead.</summary>
    private static async Task<bool> Prompt(DBusConnection connection, string prompt)
    {
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch = await connection.WatchSignalAsync(Service, prompt, PromptInterface, "Completed",
            static (message, _) => message.GetBodyReader().ReadBool(),
            handler: (Notification<bool> notification) => answer.TrySetResult(notification is { HasValue: true, Value: false }),
            flags: ObserverFlags.None, emitOnCapturedContext: false).ConfigureAwait(false);
        await connection.CallMethodAsync(Message(connection, prompt, PromptInterface, "Prompt", "s", static (ref MessageWriter writer) => writer.WriteString(""))).ConfigureAwait(false);
        var finished = await Task.WhenAny(answer.Task, Task.Delay(PromptTimeout)).ConfigureAwait(false);
        return finished == answer.Task && answer.Task.Result;
    }
}
