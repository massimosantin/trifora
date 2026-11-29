using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Trifora.Core;

/// <summary>
/// Where Trifora finds what ssh would use: the configuration, the known
/// hosts, the keys. The defaults are the user's own (<c>~/.ssh</c>); the tests give theirs.
/// </summary>
public sealed record SshOptions
{
    public static string SshFolder => System.IO.Path.Combine(Paths.Home, ".ssh");

    /// <summary><c>~/.ssh/config</c>; nothing is read when the file is not there.</summary>
    public string ConfigFile { get; init; } = System.IO.Path.Combine(SshFolder, "config");

    /// <summary><c>~/.ssh/known_hosts</c>, read to check servers and written when one is trusted.</summary>
    public string KnownHostsFile { get; init; } = System.IO.Path.Combine(SshFolder, "known_hosts");

    /// <summary>Keys tried before those of the configuration and the default ones.</summary>
    public IReadOnlyList<string> IdentityFiles { get; init; } = [];

    /// <summary>Whether <c>~/.ssh/id_ed25519</c>, <c>id_ecdsa</c> and <c>id_rsa</c> are tried when the configuration names no key.</summary>
    public bool UseDefaultKeys { get; init; } = true;

    /// <summary>The user on the server when neither the address nor the configuration gives one.</summary>
    public string DefaultUser { get; init; } = Environment.UserName;

    /// <summary>Seconds a connection may take to open, as ssh's ConnectTimeout=20 in Bifora.</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>The default keys, in the order ssh tries them.</summary>
    public IReadOnlyList<string> DefaultKeys =>
        UseDefaultKeys ? DefaultKeyNames.Select(n => System.IO.Path.Combine(SshFolder, n)).ToList() : [];

    private static readonly string[] DefaultKeyNames = ["id_ed25519", "id_ecdsa", "id_rsa"];
}

/// <summary>What <c>~/.ssh/config</c> says about one host, once resolved.</summary>
public sealed record SshHostSettings(
    string HostName, string User, int Port, IReadOnlyList<string> IdentityFiles, bool IdentitiesOnly,
    string? KnownHostsFile, string? StrictHostKeyChecking, string? HostKeyAlias, string? ProxyJump);

/// <summary>
/// Reads <c>~/.ssh/config</c> the way ssh does for the keywords Trifora
/// uses: <c>Host</c> blocks with patterns, the first value given wins,
/// <c>IdentityFile</c> adds up, <c>Include</c> reads other files.
/// <c>Match</c> blocks are not followed.
/// </summary>
public sealed class SshConfig
{
    private readonly List<(IReadOnlyList<string> Patterns, string Key, string Value)> _lines = [];

    private SshConfig()
    {
    }

    /// <summary>Reads a configuration; an empty one when the file is not there.</summary>
    public static SshConfig Load(string file)
    {
        var config = new SshConfig();
        config.Read(file, ["*"], 0);
        return config;
    }

    public static SshConfig Parse(string text)
    {
        var config = new SshConfig();
        config.ReadText(text, ["*"], System.IO.Path.GetTempPath(), 0);
        return config;
    }

    private void Read(string file, IReadOnlyList<string> patterns, int depth)
    {
        string text;
        try
        {
            text = File.ReadAllText(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        ReadText(text, patterns, System.IO.Path.GetDirectoryName(file) ?? SshOptions.SshFolder, depth);
    }

    private void ReadText(string text, IReadOnlyList<string> start, string folder, int depth)
    {
        var patterns = start;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }
            var (key, value) = Split(line);
            if (key.Length == 0)
            {
                continue;
            }
            switch (key)
            {
                case "host":
                    patterns = Words(value);
                    break;
                case "match":
                    // Not followed: what it holds applies to no host.
                    patterns = [];
                    break;
                case "include" when depth < 8:
                    foreach (var word in Words(value))
                    {
                        foreach (var file in Expand(word, folder))
                        {
                            Read(file, patterns, depth + 1);
                        }
                    }
                    break;
                default:
                    _lines.Add((patterns, key, value));
                    break;
            }
        }
    }

    private static IEnumerable<string> Expand(string word, string folder)
    {
        var path = Paths.ExpandTilde(word);
        if (!System.IO.Path.IsPathFullyQualified(path))
        {
            path = System.IO.Path.Combine(folder, path);
        }
        var name = System.IO.Path.GetFileName(path);
        if (!name.Contains('*', StringComparison.Ordinal) && !name.Contains('?', StringComparison.Ordinal))
        {
            return [path];
        }
        var directory = System.IO.Path.GetDirectoryName(path);
        try
        {
            return directory is not null && Directory.Exists(directory) ? Directory.GetFiles(directory, name).Order(StringComparer.Ordinal) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary><c>Key value</c> or <c>Key=value</c>; the key in lower case.</summary>
    private static (string Key, string Value) Split(string line)
    {
        var cut = line.IndexOfAny([' ', '\t', '=']);
        if (cut < 0)
        {
            return (line.ToLowerInvariant(), "");
        }
        var key = line[..cut].ToLowerInvariant();
        var value = line[cut..].TrimStart(' ', '\t');
        if (value.StartsWith('='))
        {
            value = value[1..].TrimStart(' ', '\t');
        }
        return (key, value.Trim());
    }

    /// <summary>Words separated by spaces, double quotes keeping spaces in.</summary>
    private static List<string> Words(string value)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var quoted = false;
        foreach (var c in value)
        {
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && c is ' ' or '\t')
            {
                if (word.Length > 0)
                {
                    words.Add(word.ToString());
                    word.Clear();
                }
            }
            else
            {
                word.Append(c);
            }
        }
        if (word.Length > 0)
        {
            words.Add(word.ToString());
        }
        return words;
    }

    /// <summary>Whether a host name matches a <c>Host</c> line: one pattern matches, none negated does.</summary>
    internal static bool Matches(IReadOnlyList<string> patterns, string host)
    {
        var matched = false;
        foreach (var pattern in patterns)
        {
            if (pattern.StartsWith('!'))
            {
                if (Glob(pattern[1..], host))
                {
                    return false;
                }
            }
            else if (Glob(pattern, host))
            {
                matched = true;
            }
        }
        return matched;
    }

    /// <summary>ssh's patterns: <c>*</c> and <c>?</c>, without regard to case.</summary>
    internal static bool Glob(string pattern, string text)
    {
        int p = 0, t = 0, star = -1, mark = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToLowerInvariant(pattern[p]) == char.ToLowerInvariant(text[t])))
            {
                p++;
                t++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                star = p++;
                mark = t;
            }
            else if (star >= 0)
            {
                p = star + 1;
                t = ++mark;
            }
            else
            {
                return false;
            }
        }
        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }
        return p == pattern.Length;
    }

    /// <summary>The first value of a keyword for a host.</summary>
    private string? First(string host, string key) =>
        _lines.FirstOrDefault(l => l.Key == key && Matches(l.Patterns, host)).Value;

    /// <summary>What applies to <paramref name="location"/>: the address wins over the configuration, the configuration over the defaults.</summary>
    public SshHostSettings Resolve(RemoteLocation location, SshOptions options)
    {
        var alias = location.Host;
        var hostName = First(alias, "hostname") is { Length: > 0 } named ? named.Replace("%h", alias, StringComparison.Ordinal) : alias;
        var user = location.User ?? First(alias, "user") ?? options.DefaultUser;
        var port = location.Port
            ?? (int.TryParse(First(alias, "port"), NumberStyles.None, CultureInfo.InvariantCulture, out var configured) ? configured : 22);
        var identities = new List<string>(options.IdentityFiles);
        foreach (var line in _lines.Where(l => l.Key == "identityfile" && Matches(l.Patterns, alias)))
        {
            if (line.Value.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var path = Paths.ExpandTilde(Tokens(line.Value.Trim('"'), alias, hostName, user, port));
            // %d/.ssh/key on Windows: the separators of the system throughout.
            path = path.Replace('/', System.IO.Path.DirectorySeparatorChar);
            identities.Add(System.IO.Path.IsPathFullyQualified(path) ? path : System.IO.Path.Combine(SshOptions.SshFolder, path));
        }
        var identitiesOnly = string.Equals(First(alias, "identitiesonly"), "yes", StringComparison.OrdinalIgnoreCase);
        if (identities.Count == options.IdentityFiles.Count)
        {
            // No key named: ssh's default ones.
            identities.AddRange(options.DefaultKeys);
        }
        var knownHosts = First(alias, "userknownhostsfile") is { Length: > 0 } file ? Paths.ExpandTilde(Words(file).FirstOrDefault() ?? file) : null;
        return new SshHostSettings(
            hostName, user, port, identities.Distinct(StringComparer.Ordinal).ToList(), identitiesOnly,
            knownHosts, First(alias, "stricthostkeychecking")?.ToLowerInvariant(), First(alias, "hostkeyalias"), First(alias, "proxyjump"));
    }

    private static string Tokens(string value, string alias, string host, string user, int port) =>
        value.Replace("%d", Paths.Home, StringComparison.Ordinal).Replace("%u", Environment.UserName, StringComparison.Ordinal)
            .Replace("%r", user, StringComparison.Ordinal).Replace("%h", host, StringComparison.Ordinal)
            .Replace("%n", alias, StringComparison.Ordinal).Replace("%p", port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%%", "%", StringComparison.Ordinal);

    /// <summary>The hosts named in the configuration, patterns aside: they are offered in the locations dropdown.</summary>
    public IReadOnlyList<string> Hosts
    {
        get
        {
            var hosts = new List<string>();
            foreach (var patterns in _lines.Select(l => l.Patterns).Distinct())
            {
                foreach (var name in patterns.Where(n => !n.Contains('*', StringComparison.Ordinal) && !n.Contains('?', StringComparison.Ordinal) && !n.StartsWith('!')))
                {
                    if (!hosts.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        hosts.Add(name);
                    }
                }
            }
            return hosts;
        }
    }
}

/// <summary>
/// The servers this user has trusted, as ssh keeps them in
/// <c>~/.ssh/known_hosts</c>: plain names, <c>[host]:port</c>, hashed names,
/// patterns. Revoked keys and certificate authorities are not trusted.
/// </summary>
public static class KnownHosts
{
    public enum Verdict { Known, Unknown, Changed }

    /// <summary>The name a server has in the file: <c>host</c> on port 22, <c>[host]:port</c> elsewhere.</summary>
    public static string EntryName(string host, int port) =>
        port == 22 ? host : "[" + host + "]:" + port.ToString(CultureInfo.InvariantCulture);

    private sealed record Line(string Names, string KeyType, byte[] Key, bool Revoked);

    private static List<Line> Read(string file)
    {
        var lines = new List<Line>();
        string[] text;
        try
        {
            text = File.ReadAllLines(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return lines;
        }
        foreach (var raw in text)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }
            var words = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var revoked = false;
            if (words[0].StartsWith('@'))
            {
                if (words[0] == "@revoked")
                {
                    revoked = true;
                    words = words[1..];
                }
                else
                {
                    // @cert-authority: Trifora does not check host certificates.
                    continue;
                }
            }
            if (words.Length < 3)
            {
                continue;
            }
            try
            {
                lines.Add(new Line(words[0], words[1], Convert.FromBase64String(words[2]), revoked));
            }
            catch (FormatException)
            {
                // A damaged line is skipped, as ssh does.
            }
        }
        return lines;
    }

    /// <summary>Whether a line names <paramref name="name"/>: a hashed name, or a list of names and patterns.</summary>
    private static bool Names(string names, string name)
    {
        if (names.StartsWith("|1|", StringComparison.Ordinal))
        {
            var parts = names.Split('|');
            if (parts.Length != 4)
            {
                return false;
            }
            try
            {
                var salt = Convert.FromBase64String(parts[2]);
#pragma warning disable CA5350 // ssh hashes the names of known_hosts with HMAC-SHA1: reading them needs it.
                var hash = HMACSHA1.HashData(salt, Encoding.UTF8.GetBytes(name));
#pragma warning restore CA5350
                return CryptographicOperations.FixedTimeEquals(hash, Convert.FromBase64String(parts[3]));
            }
            catch (FormatException)
            {
                return false;
            }
        }
        return SshConfig.Matches(names.Split(','), name);
    }

    /// <summary>The key types known for a server, to ask it for one of them first.</summary>
    public static IReadOnlyList<string> KeyTypes(string file, string name) =>
        Read(file).Where(l => !l.Revoked && Names(l.Names, name)).Select(l => l.KeyType).Distinct().ToList();

    /// <summary>
    /// Whether the key a server shows is the one known for it: Known when it
    /// is; Changed when another key of the same type is known (or this one is
    /// revoked), as ssh refuses; Unknown otherwise.
    /// </summary>
    public static Verdict Check(string file, string name, string keyType, byte[] key)
    {
        var verdict = Verdict.Unknown;
        foreach (var line in Read(file).Where(l => Names(l.Names, name)))
        {
            var same = line.Key.AsSpan().SequenceEqual(key);
            if (line.Revoked && same)
            {
                return Verdict.Changed;
            }
            if (line.Revoked || line.KeyType != keyType)
            {
                continue;
            }
            if (same)
            {
                return Verdict.Known;
            }
            verdict = Verdict.Changed;
        }
        return verdict;
    }

    /// <summary>Adds a server's key at the end of the file, as ssh does when told to trust it.</summary>
    public static void Add(string file, string name, string keyType, byte[] key)
    {
        if (System.IO.Path.GetDirectoryName(file) is { Length: > 0 } folder && !Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        var line = name + " " + keyType + " " + Convert.ToBase64String(key) + "\n";
        var needsBreak = File.Exists(file) && new FileInfo(file).Length > 0 && !File.ReadAllText(file).EndsWith('\n');
        File.AppendAllText(file, (needsBreak ? "\n" : "") + line);
    }

    /// <summary>The fingerprint as ssh shows it: <c>SHA256:</c> and the hash in base64 without padding.</summary>
    public static string Fingerprint(byte[] key) => "SHA256:" + Convert.ToBase64String(SHA256.HashData(key)).TrimEnd('=');

    /// <summary>The type written at the start of a key (<c>ssh-ed25519</c>, <c>ssh-rsa</c>…).</summary>
    public static string KeyType(byte[] key)
    {
        if (key.Length < 4)
        {
            return "";
        }
        var length = (key[0] << 24) | (key[1] << 16) | (key[2] << 8) | key[3];
        return length > 0 && length <= key.Length - 4 ? Encoding.ASCII.GetString(key, 4, length) : "";
    }
}
