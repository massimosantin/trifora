using System.Globalization;
using System.Text;
using System.Text.Json;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>
/// A server kept by the user under a name: where it is, the folder to open,
/// the key to use, a group and notes. Its password, if any, is in the
/// system's own store (Keychain, Credential Manager, Secret Service), never here.
/// </summary>
/// <remarks>Ported from Bifora's <c>SavedServer</c> in <c>SavedServers.swift</c>, with the same JSON.</remarks>
public sealed record SavedServer
{
    public string Id { get; init; } = NewId();

    public string Name { get; init; } = "";

    /// <summary>Empty for none.</summary>
    public string Group { get; init; } = "";

    public string Host { get; init; } = "";

    /// <summary>Empty for the user of this computer, or the one of <c>~/.ssh/config</c>.</summary>
    public string User { get; init; } = "";

    public int? Port { get; init; }

    /// <summary>Absolute; empty for the home folder.</summary>
    public string Folder { get; init; } = "";

    /// <summary>A private key for this server, <c>~</c> allowed; empty for those ssh finds by itself.</summary>
    public string KeyFile { get; init; } = "";

    public string Notes { get; init; } = "";

    /// <summary>A new identifier, as Bifora's UUIDs are written.</summary>
    public static string NewId() => Guid.NewGuid().ToString().ToUpperInvariant();

    /// <summary>A server to keep, from one reached by its address.</summary>
    public static SavedServer From(RemoteLocation location, string name = "") =>
        new() { Name = name, Host = location.Host, User = location.User ?? "", Port = location.Port, Folder = location.Path };

    /// <summary>Where a panel goes: the server, in its folder.</summary>
    public RemoteLocation Location => new() { User = User.Length == 0 ? null : User, Host = Host, Port = Port, Path = Folder };

    /// <summary>Its name, else its address.</summary>
    public string Title => Name.Trim() is { Length: > 0 } trimmed ? trimmed : Location.Title;

    /// <summary><c>user@host:port</c> and the folder, as a person reads them.</summary>
    public string Address => Location.Title + (Folder.Length == 0 ? "" : ":" + Folder);

    /// <summary>Whether it is the server of <paramref name="location"/>, folders aside.</summary>
    public bool Matches(RemoteLocation location) => !location.IsContainer && location.Server == Location.Server;

    /// <summary>What is wrong with it, for the editor; null when it can be kept.</summary>
    public string? Problem
    {
        get
        {
            var host = Host.Trim();
            if (host.Length == 0)
            {
                return L("Manca il server.");
            }
            if (host.Contains(' ', StringComparison.Ordinal) || host.Contains('/', StringComparison.Ordinal) || host.Contains('@', StringComparison.Ordinal))
            {
                return L("Il server è un nome o un indirizzo, senza spazi, «/» né «@».");
            }
            if (User.Contains(' ', StringComparison.Ordinal) || User.Contains('@', StringComparison.Ordinal) || User.Contains(':', StringComparison.Ordinal))
            {
                return L("L'utente non può avere spazi, «@» né «:».");
            }
            if (Port is { } port && port is < 1 or > 65535)
            {
                return L("La porta va da 1 a 65535.");
            }
            if (Folder.Length > 0 && !Folder.StartsWith('/'))
            {
                return L("La cartella iniziale comincia con «/».");
            }
            return null;
        }
    }

    /// <summary>The key of its own, <c>~</c> expanded; null when it has none.</summary>
    public string? IdentityFile => KeyFile.Trim() is { Length: > 0 } key ? Paths.ExpandTilde(key) : null;
}

/// <summary>The servers kept, as JSON, and how lists and menus show them.</summary>
/// <remarks>Ported from Bifora's <c>ServerLibrary</c>. Bifora keeps the JSON in its defaults; Trifora in <c>servers.json</c> in its settings folder.</remarks>
public static class ServerLibrary
{
    /// <summary>The order of names in lists: natural and case-insensitive, as Bifora's localizedStandardCompare.</summary>
    private static readonly StringComparer Natural =
        StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    /// <summary>As Bifora writes it: an array, keys in order, indented.</summary>
    public static string Encode(IEnumerable<SavedServer> servers)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartArray();
            foreach (var server in servers)
            {
                writer.WriteStartObject();
                writer.WriteString("folder", server.Folder);
                writer.WriteString("group", server.Group);
                writer.WriteString("host", server.Host);
                writer.WriteString("id", server.Id);
                writer.WriteString("keyFile", server.KeyFile);
                writer.WriteString("name", server.Name);
                writer.WriteString("notes", server.Notes);
                if (server.Port is { } port)
                {
                    writer.WriteNumber("port", port);
                }
                writer.WriteString("user", server.User);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>The servers of the JSON; fields missing (or of the wrong kind) are left empty, and what is not JSON gives none.</summary>
    public static IReadOnlyList<SavedServer> Decode(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }
            var servers = new List<SavedServer>();
            foreach (var element in document.RootElement.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object))
            {
                string Text(string key) => element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
                int? port = element.TryGetProperty("port", out var number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out var p) ? p : null;
                servers.Add(new SavedServer
                {
                    Id = Text("id") is { Length: > 0 } id ? id : SavedServer.NewId(),
                    Name = Text("name"),
                    Group = Text("group"),
                    Host = Text("host"),
                    User = Text("user"),
                    Port = port,
                    Folder = Text("folder"),
                    KeyFile = Text("keyFile"),
                    Notes = Text("notes"),
                });
            }
            return servers;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The servers by group: those with no group first, then the groups in alphabetical order; by name within each.</summary>
    public static IReadOnlyList<(string Group, IReadOnlyList<SavedServer> Servers)> Grouped(IEnumerable<SavedServer> servers) =>
        servers.GroupBy(s => s.Group.Trim())
            .OrderBy(g => g.Key.Length > 0)
            .ThenBy(g => g.Key, Natural)
            .Select(g => (g.Key, (IReadOnlyList<SavedServer>)g.OrderBy(s => s.Title, Natural).ToList()))
            .ToList();

    /// <summary>The names of the groups in use, in order.</summary>
    public static IReadOnlyList<string> Groups(IEnumerable<SavedServer> servers) =>
        Grouped(servers).Select(g => g.Group).Where(g => g.Length > 0).ToList();

    /// <summary>The kept server of <paramref name="location"/>, if any.</summary>
    public static SavedServer? Server(RemoteLocation location, IEnumerable<SavedServer> servers) =>
        servers.FirstOrDefault(s => s.Matches(location));

    /// <summary><paramref name="name"/>, or <c>name 2</c>, <c>name 3</c>… when the name is taken.</summary>
    public static string UniqueName(string name, IEnumerable<SavedServer> servers)
    {
        var taken = servers.Select(s => s.Title).ToHashSet(StringComparer.Ordinal);
        if (!taken.Contains(name))
        {
            return name;
        }
        var number = 2;
        while (taken.Contains(string.Create(CultureInfo.InvariantCulture, $"{name} {number}")))
        {
            number++;
        }
        return string.Create(CultureInfo.InvariantCulture, $"{name} {number}");
    }
}

/// <summary>
/// The servers kept, in a file: read when made, written at each change.
/// </summary>
/// <remarks>As Bifora's <c>ServerStore</c>, with a file instead of the defaults.</remarks>
public sealed class ServerStore(string file)
{
    private List<SavedServer> _list = Read(file);

    /// <summary>The file in the settings folder that keeps them.</summary>
    public const string FileName = "servers.json";

    public string File { get; } = file;

    public IReadOnlyList<SavedServer> List => _list;

    /// <summary>Raised after a server is kept, changed or deleted.</summary>
    public event Action? Changed;

    private static List<SavedServer> Read(string file)
    {
        try
        {
            return System.IO.File.Exists(file) ? [.. ServerLibrary.Decode(System.IO.File.ReadAllText(file))] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Keeps a server, new or changed.</summary>
    public void Save(SavedServer server)
    {
        var index = _list.FindIndex(s => s.Id == server.Id);
        if (index >= 0)
        {
            _list[index] = server;
        }
        else
        {
            _list.Add(server);
        }
        Store();
    }

    public void Delete(string id)
    {
        _list.RemoveAll(s => s.Id == id);
        Store();
    }

    /// <summary>The kept server of <paramref name="location"/>, if any.</summary>
    public SavedServer? Server(RemoteLocation location) => ServerLibrary.Server(location, _list);

    private void Store()
    {
        try
        {
            if (System.IO.Path.GetDirectoryName(File) is { Length: > 0 } folder)
            {
                Directory.CreateDirectory(folder);
            }
            // A new file, then a rename: a crash leaves the old one whole.
            var temporary = File + ".tmp";
            System.IO.File.WriteAllText(temporary, ServerLibrary.Encode(_list));
            System.IO.File.Move(temporary, File, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Kept until Trifora quits.
        }
        Changed?.Invoke();
    }
}
