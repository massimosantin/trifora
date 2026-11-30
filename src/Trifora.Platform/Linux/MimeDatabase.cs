using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Trifora.Platform.Linux;

/// <summary>
/// The types of files as the Linux desktops know them, from shared-mime-info's
/// files (<c>mime/globs2</c>, <c>mime/icons</c>, <c>mime/generic-icons</c>):
/// which type a name is, and which icons a type is drawn with.
/// Only names are looked at here; a file's contents are looked at by
/// <see cref="Sniff"/> when its name says nothing.
/// </summary>
internal sealed class MimeDatabase
{
    private readonly record struct Glob(string Mime, int Weight, int Length);

    private readonly Dictionary<string, Glob> _literals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Glob> _literalsFolded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Glob> _suffixes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Glob> _suffixesFolded = new(StringComparer.Ordinal);
    private readonly List<(Regex Pattern, Glob Glob)> _patterns = [];
    private readonly Dictionary<string, string> _icons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _genericIcons = new(StringComparer.Ordinal);

    public const string Unknown = "application/octet-stream";

    /// <summary>The database of these data folders, the first winning (the user's before the system's).</summary>
    public static MimeDatabase Load(IEnumerable<string> dataDirs)
    {
        var database = new MimeDatabase();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in dataDirs)
        {
            var mime = Path.Combine(dir, "mime");
            database.ReadGlobs(Path.Combine(mime, "globs2"), seen);
            ReadPairs(Path.Combine(mime, "icons"), database._icons);
            ReadPairs(Path.Combine(mime, "generic-icons"), database._genericIcons);
        }
        return database;
    }

    private void ReadGlobs(string file, HashSet<string> seen)
    {
        if (!File.Exists(file))
        {
            return;
        }
        foreach (var line in ReadLines(file))
        {
            // weight:type:pattern[:flags]
            var parts = line.Split(':');
            if (parts.Length < 3 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var weight)
                || parts[2] == "__NOGLOBS__")
            {
                continue;
            }
            var pattern = parts[2];
            var caseSensitive = parts.Length > 3 && parts[3].Split(',').Contains("cs");
            // A pattern given by a folder before this one wins.
            if (!seen.Add(pattern + (caseSensitive ? ":cs" : "")))
            {
                continue;
            }
            Add(pattern, new Glob(parts[1], weight, pattern.Length), caseSensitive);
        }
    }

    private void Add(string pattern, Glob glob, bool caseSensitive)
    {
        static bool HasWildcards(string text) => text.IndexOfAny(['*', '?', '[']) >= 0;
        if (!HasWildcards(pattern))
        {
            Keep(caseSensitive ? _literals : _literalsFolded, caseSensitive ? pattern : Fold(pattern), glob);
        }
        else if (pattern.StartsWith("*.", StringComparison.Ordinal) && !HasWildcards(pattern[2..]))
        {
            Keep(caseSensitive ? _suffixes : _suffixesFolded, caseSensitive ? pattern[2..] : Fold(pattern[2..]), glob);
        }
        else
        {
            var options = RegexOptions.CultureInvariant | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
            _patterns.Add((new Regex("^" + GlobToRegex(pattern) + "$", options), glob));
        }
    }

    private static void Keep(Dictionary<string, Glob> globs, string key, Glob glob)
    {
        if (!globs.TryGetValue(key, out var kept) || glob.Weight > kept.Weight)
        {
            globs[key] = glob;
        }
    }

    /// <summary>The type of a file by its name; null when no pattern matches it.</summary>
    public string? TypeOf(string name)
    {
        if (_literals.TryGetValue(name, out var literal) || _literalsFolded.TryGetValue(Fold(name), out literal))
        {
            return literal.Mime;
        }
        Glob? best = null;
        void Consider(Glob glob)
        {
            if (best is not { } current || glob.Weight > current.Weight || (glob.Weight == current.Weight && glob.Length > current.Length))
            {
                best = glob;
            }
        }
        // Every ending after a dot: "a.tar.gz" is looked up as "tar.gz" and as "gz".
        for (var dot = name.IndexOf('.'); dot >= 0 && dot < name.Length - 1; dot = name.IndexOf('.', dot + 1))
        {
            var suffix = name[(dot + 1)..];
            if (_suffixes.TryGetValue(suffix, out var glob))
            {
                Consider(glob);
            }
            if (_suffixesFolded.TryGetValue(Fold(suffix), out glob))
            {
                Consider(glob);
            }
        }
        foreach (var (pattern, glob) in _patterns)
        {
            if (pattern.IsMatch(name))
            {
                Consider(glob);
            }
        }
        return best?.Mime;
    }

    /// <summary>The icons a type is drawn with, the most particular first.</summary>
    public IEnumerable<string> IconNames(string mime)
    {
        if (_icons.TryGetValue(mime, out var icon))
        {
            yield return icon;
        }
        yield return mime.Replace('/', '-');
        if (_genericIcons.TryGetValue(mime, out var generic))
        {
            yield return generic;
        }
        var slash = mime.IndexOf('/');
        if (slash > 0)
        {
            yield return mime[..slash] + "-x-generic";
        }
    }

    /// <summary>
    /// The type of a file whose name says nothing, from its first bytes and
    /// whether it can be run: a script, a program, text, or unknown data.
    /// </summary>
    public static string Sniff(string path)
    {
        Span<byte> head = stackalloc byte[512];
        int read;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
            read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Unknown;
        }
        head = head[..read];
        var executable = !OperatingSystem.IsWindows() && IsExecutable(path);
        if (head.StartsWith("#!"u8))
        {
            return "application/x-shellscript";
        }
        if (head.StartsWith("\u007fELF"u8))
        {
            return executable ? "application/x-executable" : "application/x-sharedlib";
        }
        if (IsText(head))
        {
            return "text/plain";
        }
        return executable ? "application/x-executable" : Unknown;
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static bool IsExecutable(string path)
    {
        try
        {
            return (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Text: no control characters but the usual ones, and valid UTF-8 (the last character may be cut).</summary>
    private static bool IsText(ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            if (b < 0x20 && b is not ((byte)'\t' or (byte)'\n' or (byte)'\r' or 0x0c or 0x1b))
            {
                return false;
            }
        }
        var decoder = new UTF8Encoding(false, true).GetDecoder();
        try
        {
            Span<char> chars = stackalloc char[bytes.Length + 1];
            decoder.Convert(bytes, chars, flush: false, out _, out _, out _);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static string Fold(string text) => text.ToLowerInvariant();

    private static void ReadPairs(string file, Dictionary<string, string> into)
    {
        if (!File.Exists(file))
        {
            return;
        }
        foreach (var line in ReadLines(file))
        {
            var colon = line.IndexOf(':');
            if (colon > 0)
            {
                into.TryAdd(line[..colon], line[(colon + 1)..]);
            }
        }
    }

    private static IEnumerable<string> ReadLines(string file)
    {
        IEnumerable<string> lines;
        try
        {
            lines = File.ReadAllLines(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            yield break;
        }
        foreach (var line in lines)
        {
            if (line.Length > 0 && line[0] != '#')
            {
                yield return line;
            }
        }
    }

    /// <summary>A shell pattern (<c>*</c>, <c>?</c>, <c>[…]</c>) as a regular expression.</summary>
    internal static string GlobToRegex(string glob)
    {
        var result = new StringBuilder();
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            switch (c)
            {
                case '*':
                    result.Append(".*");
                    break;
                case '?':
                    result.Append('.');
                    break;
                case '[':
                    var end = glob.IndexOf(']', i + 2);
                    if (end < 0)
                    {
                        result.Append(@"\[");
                        break;
                    }
                    var set = glob[(i + 1)..end];
                    if (set.StartsWith('!'))
                    {
                        set = "^" + set[1..];
                    }
                    result.Append('[').Append(set.Replace(@"\", @"\\", StringComparison.Ordinal)).Append(']');
                    i = end;
                    break;
                default:
                    result.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }
        return result.ToString();
    }
}
