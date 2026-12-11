using System.Globalization;
using System.Text;

namespace Trifora.Core;

/// <summary>
/// The address of a file server typed in Connect to Server: a full address
/// (<c>smb://server/share</c>), just <c>server/share</c>, taken as SMB, or the
/// Windows way, <c>\\server\share</c>. One form for all three. A WebDAV folder
/// is an <c>http</c> or <c>https</c> address, also written <c>webdav://</c> or
/// <c>davs://</c>; that of a SharePoint library may be the one the browser shows.
/// </summary>
/// <remarks>As <c>NetworkServer.url(fromTyped:)</c> in Bifora's <c>Places.swift</c>.</remarks>
/// <param name="Scheme">In lower case; <c>cifs</c> is read as <c>smb</c>.</param>
/// <param name="User">The user before <c>@</c>, if typed.</param>
/// <param name="Path">What follows the server, without the slashes at its ends: the share and the folders in it.</param>
/// <param name="Query">What follows <c>?</c>, as typed.</param>
public sealed record ServerAddress(string Scheme, string Host, string Path, string? User = null, int? Port = null, string? Query = null)
{
    /// <summary>The kinds of server macOS connects to, as Bifora accepts them.</summary>
    public static IReadOnlyList<string> Schemes { get; } = ["smb", "afp", "nfs", "ftp", "ftps", "http", "https", "vnc"];

    /// <summary>The share: the first folder of the path; empty when only the server was given.</summary>
    public string Share => Path.Split('/')[0];

    /// <summary>The folders inside the share, with <c>/</c>; empty for the share itself.</summary>
    public string Inside => Path.Contains('/', StringComparison.Ordinal) ? Path[(Path.IndexOf('/', StringComparison.Ordinal) + 1)..] : "";

    public bool IsSmb => Scheme == "smb";

    /// <summary>A WebDAV folder: what is reached by <c>http</c> or <c>https</c> is mounted, never opened in the browser.</summary>
    public bool IsWebDav => Scheme is "http" or "https";

    /// <summary>SharePoint Online, which wants a Microsoft 365 login that the systems' WebDAV cannot give.</summary>
    public bool IsSharePointOnline => IsWebDav && Host.EndsWith(".sharepoint.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The Windows path of a WebDAV folder, as Explorer writes it:
    /// <c>\\server@SSL@port\folder</c>, <c>DavWWWRoot</c> for the server's root.
    /// </summary>
    public string WebDavUnc => @"\\" + Host + (Scheme == "https" ? "@SSL" : "") + (Port is { } port ? "@" + port.ToString(CultureInfo.InvariantCulture) : "")
        + @"\" + (Path.Length > 0 ? Path.Replace('/', '\\') : "DavWWWRoot");

    /// <summary>The address as a URL: <c>smb://user@server/share/folder</c>, the path percent-encoded.</summary>
    public string Url
    {
        get
        {
            var text = new StringBuilder(Scheme).Append("://");
            if (User is not null)
            {
                text.Append(Uri.EscapeDataString(User)).Append('@');
            }
            text.Append(Host);
            if (Port is { } port)
            {
                text.Append(':').Append(port.ToString(CultureInfo.InvariantCulture));
            }
            if (Path.Length > 0)
            {
                text.Append('/').Append(string.Join('/', Path.Split('/').Select(Uri.EscapeDataString)));
            }
            if (Query is not null)
            {
                text.Append('?').Append(Query);
            }
            return text.ToString();
        }
    }

    /// <summary>The Windows path of an SMB share: <c>\\server\share\folder</c>.</summary>
    public string Unc => @"\\" + Host + (Path.Length > 0 ? @"\" + Path.Replace('/', '\\') : "");

    /// <summary>What a person reads: <c>share on server</c> as the address without the scheme.</summary>
    public string Title => Host + (Path.Length > 0 ? "/" + Path : "");

    /// <summary>The address typed, or null for nonsense: no server, a kind of server not known, characters a server name cannot have.</summary>
    public static ServerAddress? Parse(string typed)
    {
        var text = typed.Trim();
        if (text.Length == 0 || text.Any(char.IsControl))
        {
            return null;
        }
        // Windows style: \\server\share
        if (text.StartsWith(@"\\", StringComparison.Ordinal))
        {
            text = text[2..].Replace('\\', '/');
        }
        string scheme;
        var separator = text.IndexOf("://", StringComparison.Ordinal);
        if (separator < 0)
        {
            scheme = "smb";
        }
        else
        {
            scheme = text[..separator].ToLowerInvariant();
            text = text[(separator + 3)..];
        }
        scheme = scheme switch
        {
            "cifs" => "smb",
            "webdav" or "dav" => "http",
            "webdavs" or "davs" => "https",
            _ => scheme,
        };
        if (!Schemes.Contains(scheme))
        {
            return null;
        }
        string? query = null;
        if (scheme is "http" or "https")
        {
            // A page's anchor says nothing to WebDAV.
            text = text.Split('#')[0];
            var mark = text.IndexOf('?', StringComparison.Ordinal);
            if (mark >= 0)
            {
                query = text[(mark + 1)..];
                text = text[..mark];
            }
        }
        var slash = text.IndexOf('/', StringComparison.Ordinal);
        var authority = slash < 0 ? text : text[..slash];
        var rest = slash < 0 ? "" : text[(slash + 1)..];

        string? user = null;
        var at = authority.LastIndexOf('@');
        if (at >= 0)
        {
            user = Uri.UnescapeDataString(authority[..at]);
            authority = authority[(at + 1)..];
            if (user.Length == 0 || user.Any(c => char.IsWhiteSpace(c) || c is '/' or ':'))
            {
                return null;
            }
        }
        int? port = null;
        var colon = authority.LastIndexOf(':');
        if (colon >= 0 && !authority.EndsWith(']'))
        {
            if (!int.TryParse(authority[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number is < 1 or > 65535)
            {
                return null;
            }
            port = number;
            authority = authority[..colon];
        }
        if (!IsHost(authority))
        {
            return null;
        }
        var folders = rest.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Unescape).ToList();
        if (folders.Any(f => f is "." or ".."))
        {
            return null;
        }
        return SharePointFolder(new ServerAddress(scheme, authority, string.Join('/', folders), user, port, query));
    }

    /// <summary>
    /// The folder a SharePoint page shows, as WebDAV wants it. The browser is
    /// on <c>…/Library/Forms/AllItems.aspx</c>, with the folder open, if not
    /// the first, in <c>id</c> (<c>RootFolder</c> on older servers).
    /// </summary>
    private static ServerAddress SharePointFolder(ServerAddress address)
    {
        var folders = address.Path.Split('/');
        var forms = Array.FindLastIndex(folders, f => f.Equals("Forms", StringComparison.OrdinalIgnoreCase));
        if (!address.IsWebDav || !address.Path.EndsWith(".aspx", StringComparison.OrdinalIgnoreCase) || forms < 0)
        {
            return address;
        }
        var open = (address.Query ?? "").Split('&').Select(pair => pair.Split('=', 2))
            .Where(pair => pair.Length == 2 && pair[0].ToLowerInvariant() is "id" or "rootfolder")
            .Select(pair => Unescape(pair[1].Replace('+', ' '))).FirstOrDefault();
        var path = open is not null && open.StartsWith('/') && !open.Split('/').Any(f => f is "." or "..")
            ? string.Join('/', open.Split('/', StringSplitOptions.RemoveEmptyEntries)) : string.Join('/', folders[..forms]);
        return address with { Path = path, Query = null };
    }

    /// <summary>A name or an IP address: letters, digits, <c>-</c>, <c>_</c> and dots, or an IPv6 address in brackets.</summary>
    private static bool IsHost(string host)
    {
        if (host.Length == 0 || host.Length > 253)
        {
            return false;
        }
        if (host.StartsWith('[') && host.EndsWith(']'))
        {
            return host.Length > 2 && host[1..^1].All(c => char.IsAsciiHexDigit(c) || c is ':' or '.');
        }
        // % for the bytes of a Bonjour name: Mac%20di%20Anna._smb._tcp.local.
        return host.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '%')
            && char.IsAsciiLetterOrDigit(host[0]) && host[^1] != '-' && !host.Contains("..", StringComparison.Ordinal);
    }

    private static string Unescape(string folder)
    {
        try
        {
            return Uri.UnescapeDataString(folder);
        }
        catch (UriFormatException)
        {
            return folder;
        }
    }
}
