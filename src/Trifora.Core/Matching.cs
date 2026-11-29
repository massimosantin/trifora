using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Trifora.Core;

/// <summary>Shell patterns for names, as Select Group takes them.</summary>
/// <remarks>Ported from Bifora's <c>DirectoryLoader.swift</c> (which uses fnmatch).</remarks>
public static class Wildcard
{
    /// <summary>
    /// Matches <paramref name="name"/> against one or more <c>;</c>-separated
    /// shell patterns (case-insensitive). <c>*.*</c> matches everything, with
    /// or without an extension.
    /// </summary>
    public static bool Matches(string name, string pattern) =>
        pattern.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(p => ToRegex(p == "*.*" ? "*" : p).IsMatch(name));

    private static readonly Dictionary<string, Regex> Cache = [];
    private static readonly Lock Gate = new();

    private static Regex ToRegex(string pattern)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(pattern, out var cached))
            {
                return cached;
            }
            var regex = new StringBuilder("^");
            for (var i = 0; i < pattern.Length; i++)
            {
                var c = pattern[i];
                switch (c)
                {
                    case '*':
                        regex.Append(".*");
                        break;
                    case '?':
                        regex.Append('.');
                        break;
                    case '[':
                        var end = pattern.IndexOf(']', i + 1);
                        if (end > i + 1)
                        {
                            var set = pattern[(i + 1)..end];
                            regex.Append('[').Append(set.StartsWith('!') ? "^" + Regex.Escape(set[1..]) : Regex.Escape(set)).Append(']');
                            i = end;
                        }
                        else
                        {
                            regex.Append("\\[");
                        }
                        break;
                    case '\\' when i + 1 < pattern.Length:
                        regex.Append(Regex.Escape(pattern[++i].ToString()));
                        break;
                    default:
                        regex.Append(Regex.Escape(c.ToString()));
                        break;
                }
            }
            regex.Append('$');
            var compiled = new Regex(regex.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
            if (Cache.Count > 200)
            {
                Cache.Clear();
            }
            Cache[pattern] = compiled;
            return compiled;
        }
    }
}

/// <summary>
/// The quick filter of a panel: what is typed is looked for anywhere in the
/// names, whatever the capitals and accents; with <c>*</c>, <c>?</c> or
/// <c>;</c> it is a pattern, as for Select Group.
/// </summary>
public static class QuickFilter
{
    public static bool Matches(string name, string filter)
    {
        var text = filter.Trim();
        if (text.Length == 0)
        {
            return true;
        }
        if (text.AsSpan().IndexOfAny("*?;") >= 0)
        {
            return Wildcard.Matches(name, text);
        }
        return CultureInfo.InvariantCulture.CompareInfo.IndexOf(
            name, text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }
}
