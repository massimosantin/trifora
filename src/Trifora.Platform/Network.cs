using System.Globalization;
using System.Text;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.Platform;

/// <summary>
/// A file server this computer knows of: seen on the network (Bonjour on
/// macOS, the network of the file manager on Linux), or a share Windows
/// remembers.
/// </summary>
/// <param name="Address">What Connect to Server takes: <c>smb://…</c> or <c>\\server\share</c>.</param>
public sealed record NetworkServer(string Title, string Address);

/// <summary>A folder GNOME's gvfs mounts in <c>/run/user/&lt;uid&gt;/gvfs</c>: <c>smb-share:server=nas,share=photos</c>.</summary>
public sealed record GvfsMount(string Kind, IReadOnlyDictionary<string, string> Values)
{
    public string Get(string key) => Values.GetValueOrDefault(key, "");
}

/// <summary>The names gvfs gives the folders where it mounts servers and accounts.</summary>
public static class Gvfs
{
    /// <summary>The folder of this user's mounts: <c>$XDG_RUNTIME_DIR/gvfs</c>, else <c>/run/user/&lt;uid&gt;/gvfs</c>.</summary>
    public static string Folder()
    {
        var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (string.IsNullOrEmpty(runtime) && !OperatingSystem.IsWindows())
        {
            runtime = "/run/user/" + Account.CurrentUserId?.ToString(CultureInfo.InvariantCulture);
        }
        return Path.Combine(runtime ?? "", "gvfs");
    }

    /// <summary><c>kind:key=value,key=value</c>, the values unescaped; null for another name.</summary>
    public static GvfsMount? Parse(string name)
    {
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
        {
            return null;
        }
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in name[(colon + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                return null;
            }
            values[pair[..equals]] = Unescape(pair[(equals + 1)..]);
        }
        return new GvfsMount(name[..colon], values);
    }

    internal static string Unescape(string text)
    {
        try
        {
            return Uri.UnescapeDataString(text);
        }
        catch (UriFormatException)
        {
            return text;
        }
    }

    /// <summary>The SMB shares mounted in <paramref name="folder"/>: <c>share on server</c>, by name.</summary>
    public static IReadOnlyList<Place> Shares(string folder)
    {
        var shares = new List<Place>();
        try
        {
            if (!Directory.Exists(folder))
            {
                return shares;
            }
            foreach (var path in Directory.EnumerateDirectories(folder))
            {
                if (Parse(Path.GetFileName(path)) is { Kind: "smb-share" } mount)
                {
                    shares.Add(new Place(L("%1$@ su %2$@", mount.Get("share"), mount.Get("server")), path));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing mounted that can be read.
        }
        return [.. shares.OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The folder of the SMB share or of the WebDAV folder of <paramref name="address"/>, if gvfs has it mounted.</summary>
    public static string? FindShare(string folder, ServerAddress address)
    {
        try
        {
            if (!Directory.Exists(folder))
            {
                return null;
            }
            foreach (var path in Directory.EnumerateDirectories(folder))
            {
                if (address.IsWebDav)
                {
                    // dav:host=nas,ssl=true,port=5005,prefix=%2Fdati
                    if (Parse(Path.GetFileName(path)) is { Kind: "dav" } dav
                        && dav.Get("host").Equals(address.Host, StringComparison.OrdinalIgnoreCase)
                        && dav.Get("ssl").Equals("true", StringComparison.OrdinalIgnoreCase) == (address.Scheme == "https")
                        && dav.Get("port") == (address.Port?.ToString(CultureInfo.InvariantCulture) ?? "")
                        && dav.Get("prefix").Trim('/').Equals(address.Path, StringComparison.Ordinal))
                    {
                        return path;
                    }
                    continue;
                }
                if (Parse(Path.GetFileName(path)) is { Kind: "smb-share" } mount
                    && mount.Get("server").Equals(address.Host, StringComparison.OrdinalIgnoreCase)
                    && mount.Get("share").Equals(address.Share, StringComparison.OrdinalIgnoreCase)
                    && (address.User is null || mount.Get("user").Length == 0 || mount.Get("user").Equals(address.User, StringComparison.OrdinalIgnoreCase)))
                {
                    return path;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not readable: not mounted.
        }
        return null;
    }
}

/// <summary>What the systems print about servers: the mounts of macOS, Bonjour's browser, the network of gvfs.</summary>
public static class NetworkTexts
{
    /// <summary>
    /// The mount point of a share in the output of macOS's <c>mount</c>, whose
    /// lines read <c>//user@server/share on /Volumes/share (smbfs, …)</c>, or
    /// of a WebDAV folder, <c>https://server/folder/ on /Volumes/folder (webdav, …)</c>.
    /// </summary>
    public static string? MountPointOf(string mountOutput, ServerAddress address)
    {
        foreach (var line in mountOutput.Split('\n'))
        {
            var on = line.IndexOf(" on /", StringComparison.Ordinal);
            var kind = line.LastIndexOf(" (", StringComparison.Ordinal);
            if (on <= 0 || kind <= on)
            {
                continue;
            }
            var source = line[..on];
            var point = line[(on + 4)..kind];
            if (address.IsWebDav)
            {
                if (ServerAddress.Parse(source) is { IsWebDav: true } mounted && mounted.Scheme == address.Scheme && mounted.Port == address.Port
                    && mounted.Host.Equals(address.Host, StringComparison.OrdinalIgnoreCase) && mounted.Path == address.Path)
                {
                    return point;
                }
                continue;
            }
            if (!source.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }
            var rest = source[2..];
            var slash = rest.IndexOf('/', StringComparison.Ordinal);
            if (slash <= 0)
            {
                continue;
            }
            var authority = rest[..slash];
            var at = authority.LastIndexOf('@');
            var host = at >= 0 ? authority[(at + 1)..] : authority;
            var colon = host.LastIndexOf(':');
            if (colon > 0 && !host.EndsWith(']'))
            {
                host = host[..colon];
            }
            var share = Gvfs.Unescape(rest[(slash + 1)..].TrimEnd('/'));
            if (host.Equals(address.Host, StringComparison.OrdinalIgnoreCase) && share.Equals(address.Share, StringComparison.OrdinalIgnoreCase))
            {
                return point;
            }
        }
        return null;
    }

    /// <summary>
    /// The SMB servers <c>dns-sd -B _smb._tcp local.</c> printed, without
    /// <paramref name="localName"/>, each once: the lines that add one end
    /// with its name.
    /// </summary>
    public static IReadOnlyList<NetworkServer> DnsSdServers(string output, string? localName)
    {
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var line in output.Split('\n'))
        {
            // 10:00:00.123  Add        3   6 local.               _smb._tcp.           Mac di Anna
            var marker = line.IndexOf("_smb._tcp.", StringComparison.Ordinal);
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (marker < 0 || fields.Length < 7 || fields[1] != "Add")
            {
                continue;
            }
            var name = line[(marker + "_smb._tcp.".Length)..].Trim();
            if (name.Length > 0 && !string.Equals(name, localName, StringComparison.OrdinalIgnoreCase))
            {
                names.Add(name);
            }
        }
        return [.. names.Select(n => new NetworkServer(n, BonjourAddress(n)))];
    }

    /// <summary>
    /// The disk shares in what macOS's <c>smbutil view</c> writes, whose lines
    /// read <c>Foto 2024    Disk    Le foto</c>; the hidden ones (<c>C$</c>,
    /// <c>IPC$</c>) and printers are left out.
    /// </summary>
    public static IReadOnlyList<string> SmbutilShares(string output) =>
        [.. output.Split('\n').Select(line => System.Text.RegularExpressions.Regex.Match(line, @"^(.+?)\s+Disk(\s|$)"))
            .Where(m => m.Success).Select(m => m.Groups[1].Value.Trim()).Where(name => !name.EndsWith('$'))];

    /// <summary>The shares in what <c>gio list smb://server/</c> writes, one name a line; the hidden ones left out.</summary>
    public static IReadOnlyList<string> GioShares(string output) =>
        [.. output.Split('\n').Select(l => l.TrimEnd('\r')).Where(name => name.Trim().Length > 0 && !name.EndsWith('$'))];

    /// <summary>The address that connects to a server by its Bonjour name, as the Finder does: <c>smb://Name._smb._tcp.local</c>.</summary>
    public static string BonjourAddress(string name)
    {
        var host = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(name))
        {
            var c = (char)b;
            host.Append(b < 128 && (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~') ? c.ToString() : "%" + b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return "smb://" + host + "._smb._tcp.local";
    }

    /// <summary>
    /// The SMB servers of <c>gio list -l -a standard::display-name,standard::target-uri network:///</c>,
    /// whose lines end with the attributes: <c>name\t0\t(shortcut)\tstandard::display-name=Name standard::target-uri=smb://host/</c>.
    /// </summary>
    public static IReadOnlyList<NetworkServer> GioServers(string output)
    {
        var servers = new List<NetworkServer>();
        foreach (var line in output.Split('\n'))
        {
            var fields = line.Split('\t');
            if (fields.Length < 4)
            {
                continue;
            }
            var attributes = Attributes(fields[^1]);
            var uri = attributes.GetValueOrDefault("standard::target-uri", "");
            if (!uri.StartsWith("smb://", StringComparison.OrdinalIgnoreCase) || ServerAddress.Parse(uri) is not { } address)
            {
                continue;
            }
            var title = attributes.GetValueOrDefault("standard::display-name", "").Trim();
            servers.Add(new NetworkServer(title.Length > 0 ? title : address.Host, uri));
        }
        return [.. servers.DistinctBy(s => s.Address, StringComparer.OrdinalIgnoreCase).OrderBy(s => s.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary><c>a::b=one two c::d=three</c>: each attribute starts with its namespace and <c>::</c>.</summary>
    private static Dictionary<string, string> Attributes(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var starts = System.Text.RegularExpressions.Regex.Matches(text, @"(?:^|\s)([a-z0-9-]+::[a-z0-9-]+)=").ToList();
        for (var i = 0; i < starts.Count; i++)
        {
            var key = starts[i].Groups[1];
            var valueStart = key.Index + key.Length + 1;
            var valueEnd = i + 1 < starts.Count ? starts[i + 1].Index : text.Length;
            result[key.Value] = text[valueStart..valueEnd].Trim();
        }
        return result;
    }

    /// <summary><c>\\server\share</c> of a path on a share; null for a local path.</summary>
    public static string? ShareOf(string path)
    {
        if (!path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return null;
        }
        var parts = path[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 ? @"\\" + parts[0] + @"\" + parts[1] : null;
    }

    /// <summary><c>\\nas\photos</c> → <c>photos on nas</c>.</summary>
    public static string ShareTitle(string share)
    {
        var parts = share.TrimStart('\\').Split('\\');
        return parts.Length >= 2 ? L("%1$@ su %2$@", parts[1], parts[0]) : share;
    }
}
