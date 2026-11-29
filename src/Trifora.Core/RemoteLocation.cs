using System.Globalization;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>
/// A folder on a server reached with SFTP, <c>sftp://user@host:port/path</c>,
/// or in a container of Docker or Podman, <c>docker://container/path</c>.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>SFTP.swift</c>. A panel keeps the <see cref="Address"/>,
/// with the path as it is (not percent-encoded), so that it reads as typed;
/// <see cref="Uri"/> gives the encoded form Bifora keeps.
/// </remarks>
public sealed record RemoteLocation
{
    public const string SftpScheme = "sftp";
    public const string DockerScheme = "docker";

    /// <summary><c>sftp</c> or <c>docker</c>.</summary>
    public string Scheme { get; init; } = SftpScheme;

    public string? User
    {
        get;
        init => field = string.IsNullOrEmpty(value) ? null : value;
    }

    public required string Host { get; init; }
    public int? Port { get; init; }

    /// <summary>Absolute; empty for the home folder of the user (the working one of a container), until it is known.</summary>
    public string Path { get; init; } = "";

    public bool IsContainer => Scheme == DockerScheme;

    /// <summary>Whether a typed text is the address of a server or of a container.</summary>
    public static bool IsAddress(string? text) =>
        text is not null
        && (text.StartsWith(SftpScheme + "://", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith(DockerScheme + "://", StringComparison.OrdinalIgnoreCase));

    /// <summary>A container, by its name, with no folder yet.</summary>
    public static RemoteLocation Container(string name, string path = "") => new() { Scheme = DockerScheme, Host = name, Path = path };

    /// <summary>
    /// What was typed to reach a server: <c>sftp://user@host:22/path</c>,
    /// <c>user@host:/path</c> as <c>scp</c> takes it, <c>host:2222</c>, or just
    /// <c>host</c> (a name of <c>~/.ssh/config</c> too); or a container,
    /// <c>docker://name/path</c>. Null when it is none of these.
    /// </summary>
    public static RemoteLocation? Parse(string? typed)
    {
        var text = (typed ?? "").Trim();
        if (text.Length == 0)
        {
            return null;
        }
        if (IsAddress(text))
        {
            return ParseAddress(text);
        }
        if (text.Contains(' ', StringComparison.Ordinal))
        {
            return null;
        }
        var rest = text;
        string? user = null;
        var at = rest.LastIndexOf('@');
        if (at >= 0)
        {
            user = rest[..at];
            rest = rest[(at + 1)..];
        }
        var host = rest;
        int? port = null;
        var path = "";
        var colon = rest.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            host = rest[..colon];
            var after = rest[(colon + 1)..];
            if (int.TryParse(after, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is >= 1 and <= 65535)
            {
                port = number;
            }
            else if (after.StartsWith('/'))
            {
                path = after;
            }
            else if (after.Length > 0)
            {
                return null;
            }
        }
        if (host.Length == 0 || host.Contains('/', StringComparison.Ordinal))
        {
            return null;
        }
        return new RemoteLocation { User = user, Host = host, Port = port, Path = Clean(path) };
    }

    /// <summary><c>scheme://[user@]host[:port][/path]</c>, the path taken as it is written.</summary>
    private static RemoteLocation? ParseAddress(string text)
    {
        var separator = text.IndexOf("://", StringComparison.Ordinal);
        var scheme = text[..separator].ToLowerInvariant();
        var rest = text[(separator + 3)..];
        var slash = rest.IndexOf('/', StringComparison.Ordinal);
        var authority = slash < 0 ? rest : rest[..slash];
        var path = slash < 0 ? "" : rest[slash..];
        string? user = null;
        var at = authority.LastIndexOf('@');
        if (at >= 0)
        {
            user = Uri.UnescapeDataString(authority[..at]);
            authority = authority[(at + 1)..];
        }
        var host = authority;
        int? port = null;
        var portColon = authority.StartsWith('[') ? authority.IndexOf("]:", StringComparison.Ordinal) + 1 : authority.LastIndexOf(':');
        if (portColon > 0)
        {
            if (!int.TryParse(authority[(portColon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number is < 1 or > 65535)
            {
                return null;
            }
            port = number;
            host = authority[..portColon];
        }
        host = host.Trim('[', ']');
        if (host.Length == 0)
        {
            return null;
        }
        var container = scheme == DockerScheme;
        return new RemoteLocation
        {
            Scheme = scheme,
            User = container ? null : user,
            Host = host,
            Port = container ? null : port,
            Path = Clean(path),
        };
    }

    /// <summary>The location of an encoded URI, as Bifora keeps it.</summary>
    public static RemoteLocation? FromUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || !IsAddress(uri.Scheme + "://") || uri.Host.Length == 0)
        {
            return null;
        }
        var container = uri.Scheme.Equals(DockerScheme, StringComparison.OrdinalIgnoreCase);
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        // "sftp://host" and "sftp://host/" are told apart: the first is the home folder.
        if (path == "/" && !uri.OriginalString.TrimEnd().EndsWith('/'))
        {
            path = "";
        }
        return new RemoteLocation
        {
            Scheme = uri.Scheme.ToLowerInvariant(),
            User = container ? null : Uri.UnescapeDataString(uri.UserInfo),
            Host = uri.Host.Trim('[', ']'),
            Port = container || uri.IsDefaultPort || uri.Port < 0 ? null : uri.Port,
            Path = Clean(path),
        };
    }

    /// <summary>A path with no doubled or trailing slashes, <c>.</c> and <c>..</c> resolved.</summary>
    private static string Clean(string path)
    {
        if (path.Length == 0)
        {
            return "";
        }
        var parts = new List<string>();
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..")
            {
                if (parts.Count > 0)
                {
                    parts.RemoveAt(parts.Count - 1);
                }
            }
            else if (part != ".")
            {
                parts.Add(part);
            }
        }
        return "/" + string.Join('/', parts);
    }

    private string HostPart => Host.Contains(':', StringComparison.Ordinal) ? "[" + Host + "]" : Host;

    /// <summary>The server or container with no folder: <c>sftp://me@host:2222</c>.</summary>
    public string ServerAddress =>
        Scheme + "://" + (User is null ? "" : User + "@") + HostPart + (Port is { } port ? ":" + port.ToString(CultureInfo.InvariantCulture) : "");

    /// <summary>What a panel and its tabs keep: <c>sftp://me@host:2222/a dir/b</c>.</summary>
    public string Address => ServerAddress + Path;

    /// <summary>The address encoded as a URI: <c>sftp://me@host:2222/a%20dir/b</c>.</summary>
    public Uri Uri
    {
        get
        {
            var builder = new UriBuilder { Scheme = Scheme, Host = Host };
            if (User is not null)
            {
                builder.UserName = Uri.EscapeDataString(User);
            }
            if (Port is { } port)
            {
                builder.Port = port;
            }
            builder.Path = string.Join('/', Path.Split('/').Select(Uri.EscapeDataString));
            var text = builder.Uri.AbsoluteUri;
            return new Uri(Path.Length == 0 ? text.TrimEnd('/') : text);
        }
    }

    /// <summary><c>user@host</c>, as ssh takes it.</summary>
    public string Destination => User is null ? Host : User + "@" + Host;

    /// <summary>The server as a person reads it: <c>user@host</c> or <c>user@host:2222</c>.</summary>
    public string Title => Destination + (Port is { } port ? ":" + port.ToString(CultureInfo.InvariantCulture) : "");

    /// <summary>The same server, with no folder.</summary>
    public RemoteLocation Server => this with { Path = "" };

    /// <summary>The last name of the path; the server's title at the top.</summary>
    public string Name
    {
        get
        {
            var last = Path.TrimEnd('/');
            last = last[(last.LastIndexOf('/') + 1)..];
            return last.Length == 0 ? Title : last;
        }
    }

    public RemoteLocation Child(string name) => this with { Path = (Path.EndsWith('/') ? Path : Path + "/") + name };

    /// <summary>The folder above; null at the root (and for the home folder not yet known).</summary>
    public RemoteLocation? Parent
    {
        get
        {
            if (Path.Length == 0 || Path == "/")
            {
                return null;
            }
            var slash = Path.LastIndexOf('/');
            return this with { Path = slash <= 0 ? "/" : Path[..slash] };
        }
    }

    /// <summary>Whether this is <paramref name="folder"/> or inside it, on the same server.</summary>
    public bool IsInside(RemoteLocation folder) =>
        Server == folder.Server
        && (Path == folder.Path || folder.Path == "/" || Path.StartsWith(folder.Path + "/", StringComparison.Ordinal));

    public override string ToString() => Address;
}

/// <summary>A row of a remote folder.</summary>
public sealed record RemoteEntry(string Name, bool IsDirectory, bool IsSymlink, long Size, DateTime? Modified, string Permissions = "");

/// <summary>A file or folder somewhere under a folder of a server.</summary>
/// <param name="Path">Absolute on the server.</param>
/// <param name="Relative">From the folder the tree was read from.</param>
public sealed record RemoteTreeEntry(string Path, string Relative, bool IsDirectory, long Size, DateTime? Modified);

/// <summary>What there is at a path: enough to tell a file from a folder and to describe both sides of a conflict.</summary>
public sealed record FileFacts(bool IsDirectory, long Size = 0, DateTime? Modified = null)
{
    /// <summary>What is at a local path; null when nothing is.</summary>
    public static FileFacts? Local(string path)
    {
        if (Directory.Exists(path))
        {
            return new FileFacts(true, 0, Directory.GetLastWriteTime(path));
        }
        if (File.Exists(path))
        {
            var info = new FileInfo(path);
            return new FileFacts(false, info.Length, info.LastWriteTime);
        }
        return null;
    }
}

/// <summary>Why something on a server or in a container did not work; the message says it to the user.</summary>
public sealed class RemoteException : IOException
{
    public enum Reason { Failed, Cancelled, HostUnknown, Refused, Timeout, AuthenticationFailed, HostKeyChanged, NotRunning, NoTool }

    public RemoteException(Reason kind, string? message = null, Exception? inner = null)
        : base(MessageFor(kind, message), inner)
    {
        Kind = kind;
    }

    public RemoteException()
        : this(Reason.Failed)
    {
    }

    public RemoteException(string message)
        : this(Reason.Failed, message)
    {
    }

    public RemoteException(string message, Exception inner)
        : this(Reason.Failed, message, inner)
    {
    }

    public Reason Kind { get; }

    public bool IsCancelled => Kind == Reason.Cancelled;

    private static string MessageFor(Reason kind, string? message) => kind switch
    {
        Reason.Cancelled => L("Operazione annullata."),
        _ when string.IsNullOrWhiteSpace(message) => L("Il server non ha risposto come atteso."),
        _ => message,
    };
}
