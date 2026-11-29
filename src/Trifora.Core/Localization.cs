using System.Globalization;
using System.Text;

namespace Trifora.Core;

/// <summary>The language of the interface.</summary>
/// <remarks>
/// Ported from Bifora's <c>Localization.swift</c>, with the same keys: the
/// texts in the code are the Italian ones, and each language has a
/// <c>.strings</c> file (imported from Bifora) that maps them to its own,
/// plus a <c>.trifora.strings</c> file for texts only Trifora uses. A text
/// with no translation shows as written.
/// </remarks>
public static class Localization
{
    /// <summary>Languages the app is translated into, as language codes.</summary>
    public static readonly IReadOnlyList<string> Supported = ["en", "it"];

    /// <summary>Preference value meaning "follow the system".</summary>
    public const string System = "system";

    private static readonly Lock Gate = new();
    private static Dictionary<string, string> _table = [];
    private static string _current = "it";

    /// <summary>The language in use.</summary>
    public static string Language
    {
        get
        {
            lock (Gate)
            {
                return _current;
            }
        }
    }

    /// <summary>
    /// The language to use for a preference ("system", "it", "en") given the
    /// languages the user prefers, most wanted first. Without a match the
    /// interface is in English.
    /// </summary>
    public static string Resolve(string? preference, IEnumerable<string> preferredLanguages)
    {
        if (preference is not null && Supported.Contains(preference))
        {
            return preference;
        }
        foreach (var identifier in preferredLanguages)
        {
            var code = identifier.Split('-', '_')[0].ToLowerInvariant();
            if (Supported.Contains(code))
            {
                return code;
            }
        }
        return "en";
    }

    /// <summary>The languages the system prefers, most wanted first.</summary>
    public static IEnumerable<string> SystemLanguages()
    {
        yield return CultureInfo.CurrentUICulture.Name;
        var lang = Environment.GetEnvironmentVariable("LANGUAGE");
        if (!string.IsNullOrEmpty(lang))
        {
            foreach (var part in lang.Split(':'))
            {
                yield return part;
            }
        }
    }

    /// <summary>Selects the language. Called once at launch, before any text is shown.</summary>
    public static void Use(string language)
    {
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        // Bifora's file first, then Trifora's own ones: en.trifora.strings and
        // one per group of features (en.trifora-viewer.strings…), so that
        // work on separate features never touches the same file.
        var prefix = "Trifora.Core.Resources." + language + ".trifora";
        var own = typeof(Localization).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".strings", StringComparison.Ordinal))
            .Select(n => n["Trifora.Core.Resources.".Length..])
            .Order(StringComparer.Ordinal);
        foreach (var file in new[] { $"{language}.strings" }.Concat(own))
        {
            var text = ReadResource(file);
            if (text is not null)
            {
                foreach (var (key, value) in StringsFile.Parse(text))
                {
                    table[key] = value;
                }
            }
        }
        lock (Gate)
        {
            _current = language;
            _table = table;
        }
    }

    internal static string Translate(string key)
    {
        lock (Gate)
        {
            return _table.TryGetValue(key, out var value) ? value : key;
        }
    }

    internal static string? ReadResource(string file)
    {
        using var stream = typeof(Localization).Assembly.GetManifestResourceStream("Trifora.Core.Resources." + file);
        if (stream is null)
        {
            return null;
        }
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}

/// <summary>Texts of the interface, as Bifora's <c>L(…)</c>.</summary>
public static class Texts
{
    /// <summary>
    /// The text <paramref name="key"/> in the language of the interface. With
    /// arguments, the text is a format with <c>%@</c> and <c>%d</c> (<c>%1$@</c>
    /// when a language needs another order), as in Bifora.
    /// </summary>
    public static string L(string key, params object[] arguments)
    {
        var text = Localization.Translate(key);
        return arguments.Length == 0 ? text : Printf.Format(text, arguments);
    }
}

/// <summary>The subset of printf formats Bifora's texts use: %@, %d, %ld, %lld, %N$…, %%.</summary>
public static class Printf
{
    public static string Format(string format, IReadOnlyList<object> arguments)
    {
        var result = new StringBuilder(format.Length + 16);
        var next = 0;
        for (var i = 0; i < format.Length; i++)
        {
            var c = format[i];
            if (c != '%' || i + 1 >= format.Length)
            {
                result.Append(c);
                continue;
            }
            if (format[i + 1] == '%')
            {
                result.Append('%');
                i++;
                continue;
            }
            var j = i + 1;
            var position = -1;
            var digits = j;
            while (digits < format.Length && char.IsAsciiDigit(format[digits]))
            {
                digits++;
            }
            if (digits > j && digits < format.Length && format[digits] == '$')
            {
                position = int.Parse(format.AsSpan(j, digits - j), CultureInfo.InvariantCulture) - 1;
                j = digits + 1;
            }
            while (j < format.Length && format[j] is 'l' or 'h' or 'q')
            {
                j++;
            }
            if (j >= format.Length || format[j] is not ('@' or 'd' or 'i' or 'u' or 's'))
            {
                result.Append(c);
                continue;
            }
            var index = position >= 0 ? position : next++;
            result.Append(index < arguments.Count ? Convert.ToString(arguments[index], CultureInfo.InvariantCulture) : "");
            i = j;
        }
        return result.ToString();
    }

    /// <summary>The specifiers of a format, without positions, sorted: to compare a text and its translation.</summary>
    public static IReadOnlyList<string> Specifiers(string format)
    {
        var found = new List<string>();
        for (var i = 0; i < format.Length - 1; i++)
        {
            if (format[i] != '%')
            {
                continue;
            }
            if (format[i + 1] == '%')
            {
                i++;
                continue;
            }
            var j = i + 1;
            while (j < format.Length && (char.IsAsciiDigit(format[j]) || format[j] == '$'))
            {
                j++;
            }
            if (j < format.Length && format[j] is '@' or 'd')
            {
                found.Add("%" + format[j]);
                i = j;
            }
        }
        found.Sort(StringComparer.Ordinal);
        return found;
    }
}

/// <summary>Reads Apple's <c>.strings</c> format: <c>"key" = "value";</c> with comments.</summary>
public static class StringsFile
{
    public static IEnumerable<(string Key, string Value)> Parse(string text)
    {
        var i = 0;
        while (true)
        {
            SkipSpaceAndComments(text, ref i);
            if (i >= text.Length)
            {
                yield break;
            }
            var key = ReadQuoted(text, ref i);
            SkipSpaceAndComments(text, ref i);
            if (i >= text.Length || text[i] != '=')
            {
                throw new FormatException($"'=' expected after \"{key}\"");
            }
            i++;
            SkipSpaceAndComments(text, ref i);
            var value = ReadQuoted(text, ref i);
            SkipSpaceAndComments(text, ref i);
            if (i < text.Length && text[i] == ';')
            {
                i++;
            }
            yield return (key, value);
        }
    }

    private static void SkipSpaceAndComments(string text, ref int i)
    {
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
            }
            else if (text.AsSpan(i).StartsWith("/*"))
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 2;
            }
            else if (text.AsSpan(i).StartsWith("//"))
            {
                var end = text.IndexOf('\n', i);
                i = end < 0 ? text.Length : end + 1;
            }
            else
            {
                return;
            }
        }
    }

    private static string ReadQuoted(string text, ref int i)
    {
        if (text[i] != '"')
        {
            throw new FormatException($"Quote expected at {i}");
        }
        i++;
        var result = new StringBuilder();
        while (i < text.Length && text[i] != '"')
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                result.Append(text[i] switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    _ => text[i],
                });
            }
            else
            {
                result.Append(text[i]);
            }
            i++;
        }
        i++;
        return result.ToString();
    }
}
