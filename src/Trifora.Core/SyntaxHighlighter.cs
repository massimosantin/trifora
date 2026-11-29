using System.Collections.Frozen;

namespace Trifora.Core;

/// <summary>What a piece of source code is, for its colour in the viewer.</summary>
/// <remarks>Ported from Bifora's <c>SyntaxHighlighter.swift</c>.</remarks>
public enum SyntaxKind
{
    Comment,
    // The names match the theme roles: String goes with SyntaxString.
#pragma warning disable CA1720
    String,
#pragma warning restore CA1720
    Number,
    Keyword,
    Preprocessor,
    /// <summary>Markup: the name of a tag.</summary>
    Tag,
    /// <summary>Markup: an attribute or key.</summary>
    Attribute,
    /// <summary>A heading, a section.</summary>
    Heading,
    /// <summary>A line a patch adds.</summary>
    Added,
    /// <summary>A line a patch removes.</summary>
    Removed,
}

/// <summary>A coloured piece of a text, in UTF-16 units as .NET strings count.</summary>
public readonly record struct SyntaxToken(SyntaxKind Kind, int Location, int Length);

/// <summary>
/// The rules for colouring one language. Kept simple on purpose: comments,
/// strings, numbers and keywords cover most of what helps the eye, and a
/// scanner of this kind is fast enough for files of megabytes.
/// </summary>
/// <remarks>Two languages are the same when they have the same name.</remarks>
public sealed class SyntaxLanguage : IEquatable<SyntaxLanguage>
{
    internal enum Styles { Code, Markup, Markdown, Patch }

    private SyntaxLanguage(string name) => Name = name;

    /// <summary>How the language is called in the status line of the viewer.</summary>
    public string Name { get; }

    internal Styles Style { get; private init; } = Styles.Code;
    internal string[] LineComments { get; private init; } = [];
    internal (string Open, string Close)[] BlockComments { get; private init; } = [];
    /// <summary>Characters that open and close a string on one line.</summary>
    internal char[] Quotes { get; private init; } = [];
    /// <summary>Delimiters of strings that can span lines.</summary>
    internal string[] LongStrings { get; private init; } = [];
    /// <summary>Words and what they are: keywords mostly.</summary>
    internal FrozenDictionary<string, SyntaxKind> Words { get; private init; } = FrozenDictionary<string, SyntaxKind>.Empty;
    /// <summary><c>#</c> at the start of a line begins a preprocessor directive.</summary>
    internal bool Preprocessor { get; private init; }
    /// <summary>A string followed by <c>:</c> is a key (JSON).</summary>
    internal bool KeyStrings { get; private init; }
    /// <summary><c>name:</c> or <c>name =</c> at the start of a line is a key (YAML, INI).</summary>
    internal bool LineKeys { get; private init; }
    /// <summary><c>[name]</c> alone on a line is a section (INI, TOML).</summary>
    internal bool Sections { get; private init; }

    public bool Equals(SyntaxLanguage? other) => other is not null && other.Name == Name;

    public override bool Equals(object? obj) => Equals(obj as SyntaxLanguage);

    public override int GetHashCode() => Name.GetHashCode(StringComparison.Ordinal);

    public static bool operator ==(SyntaxLanguage? a, SyntaxLanguage? b) => a?.Equals(b) ?? b is null;

    public static bool operator !=(SyntaxLanguage? a, SyntaxLanguage? b) => !(a == b);

    public override string ToString() => Name;

    /// <summary>The language of a file, from its name; null for one without colours.</summary>
    public static SyntaxLanguage? ForFile(string name)
    {
        var lower = name.ToLowerInvariant();
        switch (lower)
        {
            case "makefile" or "gnumakefile":
                return Makefile;
            case "dockerfile" or "containerfile":
                return Dockerfile;
            case "gemfile" or "rakefile" or "podfile" or "fastfile" or "brewfile":
                return Ruby;
            case ".zshrc" or ".bashrc" or ".bash_profile" or ".zprofile" or ".profile" or ".zshenv" or ".zlogin":
                return Shell;
            case ".gitignore" or ".gitattributes" or ".gitmodules" or ".editorconfig" or ".env" or ".npmrc" or ".gitconfig":
                return Config;
        }
        if (lower.StartsWith(".env.", StringComparison.Ordinal))
        {
            return Config;
        }
        if (lower.StartsWith("dockerfile.", StringComparison.Ordinal))
        {
            return Dockerfile;
        }
        return Extension(lower) switch
        {
            "swift" => Swift,
            "c" or "h" or "cc" or "cpp" or "cxx" or "hpp" or "hh" or "hxx" or "m" or "mm" or "ino" => C,
            "cs" => CSharp,
            "java" => Java,
            "kt" or "kts" => Kotlin,
            "js" or "mjs" or "cjs" or "jsx" or "ts" or "tsx" or "mts" or "cts" => JavaScript,
            "go" => Go,
            "rs" => Rust,
            "py" or "pyw" or "pyi" => Python,
            "rb" or "rake" or "gemspec" => Ruby,
            "php" => Php,
            "sh" or "bash" or "zsh" or "fish" or "command" => Shell,
            "sql" => Sql,
            "json" or "jsonc" or "json5" or "geojson" or "jsonl" or "ndjson" or "har" or "webmanifest" => Json,
            "yml" or "yaml" => Yaml,
            "toml" or "ini" or "cfg" or "conf" or "properties" or "env" or "desktop" or "service" => Config,
            "xml" or "html" or "htm" or "xhtml" or "plist" or "svg" or "xib" or "storyboard" or "csproj" or "fsproj"
                or "vbproj" or "props" or "targets" or "xaml" or "axaml" or "resx" or "config" or "entitlements"
                or "xsd" or "xsl" or "xslt" or "vue" => Markup,
            "css" or "scss" or "sass" or "less" => Css,
            "md" or "markdown" or "mdx" => Markdown,
            "mk" => Makefile,
            "diff" or "patch" => Patch,
            "log" => Log,
            _ => null,
        };
    }

    /// <summary>The extension of a name as NSString's <c>pathExtension</c> gives it: none for ".zshrc".</summary>
    private static string Extension(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot <= 0 ? "" : name[(dot + 1)..];
    }

    private static IEnumerable<KeyValuePair<string, SyntaxKind>> Keywords(string text, SyntaxKind kind = SyntaxKind.Keyword) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => KeyValuePair.Create(word, kind));

    /// <summary>The words of a language; a word listed twice keeps its first kind.</summary>
    private static FrozenDictionary<string, SyntaxKind> Dictionary(bool caseInsensitive, params IEnumerable<KeyValuePair<string, SyntaxKind>>[] groups)
    {
        var words = new Dictionary<string, SyntaxKind>(caseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var group in groups)
        {
            foreach (var (word, kind) in group)
            {
                words.TryAdd(word, kind);
            }
        }
        return words.ToFrozenDictionary(words.Comparer);
    }

    private static FrozenDictionary<string, SyntaxKind> WordsOf(string text) => Dictionary(false, Keywords(text));

    private const string CKeywords = "auto break case char const continue default do double else enum extern float for goto if inline int long register restrict return short signed sizeof static struct switch typedef union unsigned void volatile while bool true false NULL nullptr class namespace template typename public private protected virtual override final new delete this throw try catch using operator friend explicit mutable constexpr noexcept static_cast dynamic_cast reinterpret_cast const_cast nil YES NO self super id instancetype @interface @implementation @end @property @protocol @class @selector";

    public static readonly SyntaxLanguage Swift = new("Swift")
    {
        LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = ['"'], LongStrings = ["\"\"\""],
        Words = WordsOf("associatedtype class deinit enum extension fileprivate func import init inout internal let open operator private precedencegroup protocol public rethrows static struct subscript typealias var break case catch continue default defer do else fallthrough for guard if in repeat return throw switch where while as false is nil self Self super throws true try await async actor some any convenience dynamic final indirect lazy mutating nonmutating optional override required unowned weak willSet didSet get set nonisolated isolated consuming borrowing package macro"),
        Preprocessor = true,
    };

    public static readonly SyntaxLanguage C = new("C")
    {
        LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = ['"', '\''],
        Words = WordsOf(CKeywords), Preprocessor = true,
    };

    public static readonly SyntaxLanguage CSharp = new("C#")
    {
        LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = ['"', '\''], LongStrings = ["\"\"\""],
        Words = WordsOf("abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while var async await get set init record required yield dynamic nameof when where partial global value"),
        Preprocessor = true,
    };

    public static readonly SyntaxLanguage Java = new("Java")
    {
        LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = ['"', '\''], LongStrings = ["\"\"\""],
        Words = WordsOf("abstract assert boolean break byte case catch char class const continue default do double else enum extends final finally float for goto if implements import instanceof int interface long native new package private protected public return short static strictfp super switch synchronized this throw throws transient try void volatile while true false null var record sealed permits yield"),
    };

    public static readonly SyntaxLanguage Kotlin = new("Kotlin")
    {
        LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = ['"', '\''], LongStrings = ["\"\"\""],
        Words = WordsOf("as break class continue do else false for fun if in interface is null object package return super this throw true try typealias typeof val var when while by catch constructor delegate dynamic field file finally get import init param property receiver set setparam where actual abstract annotation companion const crossinline data enum expect external final infix inline inner internal lateinit noinline open operator out override private protected public reified sealed suspend tailrec vararg"),
    };

    public static readonly SyntaxLanguage JavaScript = new("JavaScript")
    {
        LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = ['"', '\''], LongStrings = ["`"],
        Words = WordsOf("break case catch class const continue debugger default delete do else export extends false finally for function if import in instanceof let new null return super switch this throw true try typeof undefined var void while with yield async await of static get set from as interface type enum implements private protected public readonly declare namespace abstract keyof never unknown any number string boolean"),
    };

    public static readonly SyntaxLanguage Go = new("Go")
    {
        LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = ['"', '\''], LongStrings = ["`"],
        Words = WordsOf("break case chan const continue default defer else fallthrough for func go goto if import interface map package range return select struct switch type var true false nil iota any error string int bool byte rune"),
    };

    public static readonly SyntaxLanguage Rust = new("Rust")
    {
        LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = ['"'],
        Words = WordsOf("as async await break const continue crate dyn else enum extern false fn for if impl in let loop match mod move mut pub ref return self Self static struct super trait true type unsafe use where while Some None Ok Err"),
    };

    public static readonly SyntaxLanguage Python = new("Python")
    {
        LineComments = ["#"], Quotes = ['"', '\''], LongStrings = ["\"\"\"", "'''"],
        Words = WordsOf("False None True and as assert async await break class continue def del elif else except finally for from global if import in is lambda nonlocal not or pass raise return try while with yield match case self"),
    };

    public static readonly SyntaxLanguage Ruby = new("Ruby")
    {
        LineComments = ["#"], Quotes = ['"', '\''],
        Words = WordsOf("BEGIN END alias and begin break case class def defined? do else elsif end ensure false for if in module next nil not or redo rescue retry return self super then true undef unless until when while yield require attr_accessor attr_reader private protected public"),
    };

    public static readonly SyntaxLanguage Php = new("PHP")
    {
        LineComments = ["//", "#"], BlockComments = [("/*", "*/")], Quotes = ['"', '\''],
        Words = WordsOf("abstract and array as break callable case catch class clone const continue declare default do echo else elseif empty enddeclare endfor endforeach endif endswitch endwhile extends final finally fn for foreach function global goto if implements include instanceof interface isset list match namespace new or print private protected public require return static switch throw trait try unset use var while yield true false null"),
    };

    public static readonly SyntaxLanguage Shell = new("Shell")
    {
        LineComments = ["#"], Quotes = ['"', '\''],
        Words = WordsOf("if then else elif fi case esac for while until do done in function select time return break continue export local readonly declare typeset unset source alias set shift exit eval exec trap"),
    };

    public static readonly SyntaxLanguage Sql = new("SQL")
    {
        LineComments = ["--"], BlockComments = [("/*", "*/")], Quotes = ['\'', '"'],
        Words = Dictionary(true, Keywords("select from where insert into values update set delete create table view index drop alter add column primary key foreign references not null unique default and or in is like between join inner left right outer full cross on as order by group having limit offset union all distinct case when then else end exists begin commit rollback transaction integer int text varchar char boolean date timestamp real float double numeric with returning if")),
    };

    public static readonly SyntaxLanguage Json = new("JSON")
    {
        LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = ['"'],
        Words = WordsOf("true false null"), KeyStrings = true,
    };

    public static readonly SyntaxLanguage Yaml = new("YAML")
    {
        LineComments = ["#"], Quotes = ['"', '\''],
        Words = WordsOf("true false null yes no on off ~"), LineKeys = true,
    };

    public static readonly SyntaxLanguage Config = new("Config")
    {
        LineComments = ["#", ";"], Quotes = ['"', '\''],
        Words = WordsOf("true false"), LineKeys = true, Sections = true,
    };

    public static readonly SyntaxLanguage Markup = new("XML") { Style = Styles.Markup };

    public static readonly SyntaxLanguage Css = new("CSS")
    {
        LineComments = ["//"], BlockComments = [("/*", "*/")], Quotes = ['"', '\''],
        Words = WordsOf("important inherit initial unset none auto"),
    };

    public static readonly SyntaxLanguage Markdown = new("Markdown") { Style = Styles.Markdown };

    public static readonly SyntaxLanguage Makefile = new("Makefile")
    {
        LineComments = ["#"], Quotes = ['"', '\''],
        Words = WordsOf("ifeq ifneq ifdef ifndef else endif include define endef export override .PHONY"),
    };

    public static readonly SyntaxLanguage Dockerfile = new("Dockerfile")
    {
        LineComments = ["#"], Quotes = ['"', '\''],
        Words = Dictionary(true, Keywords("from run cmd label maintainer expose env add copy entrypoint volume user workdir arg onbuild stopsignal healthcheck shell as")),
    };

    public static readonly SyntaxLanguage Patch = new("Diff") { Style = Styles.Patch };

    public static readonly SyntaxLanguage Log = new("Log")
    {
        Quotes = ['"'],
        Words = Dictionary(false,
            Keywords("ERROR FATAL CRITICAL error fatal critical Error Fatal Exception exception failed Failed FAILED", SyntaxKind.Removed),
            Keywords("WARN WARNING warn warning Warning"),
            Keywords("INFO DEBUG TRACE NOTICE info debug trace notice Info Debug", SyntaxKind.Preprocessor)),
    };
}

/// <summary>Finds comments, strings, numbers and keywords in a text.</summary>
/// <remarks>Ported from Bifora's <c>SyntaxHighlighter.swift</c>.</remarks>
public static class SyntaxHighlighter
{
    public static IReadOnlyList<SyntaxToken> Tokens(string text, SyntaxLanguage language) => language.Style switch
    {
        SyntaxLanguage.Styles.Markup => MarkupTokens(text),
        SyntaxLanguage.Styles.Markdown => MarkdownTokens(text),
        SyntaxLanguage.Styles.Patch => PatchTokens(text),
        _ => new CodeScanner(text, language).Run(),
    };

    // Lines

    /// <summary>Calls <paramref name="body"/> with the start and end (before the newline) of each line.</summary>
    private static void ForEachLine(string units, Action<int, int> body)
    {
        var start = 0;
        for (var index = 0; index <= units.Length; index++)
        {
            if (index < units.Length && units[index] != '\n')
            {
                continue;
            }
            var end = index;
            if (end > start && units[end - 1] == '\r')
            {
                end--;
            }
            if (index < units.Length || start < units.Length)
            {
                body(start, end);
            }
            start = index + 1;
        }
    }

    internal static bool StartsWith(string units, int at, string prefix) =>
        at <= units.Length && units.AsSpan(at).StartsWith(prefix, StringComparison.Ordinal);

    private static int FirstNonSpace(string units, int start, int end)
    {
        var index = start;
        while (index < end && units[index] is ' ' or '\t')
        {
            index++;
        }
        return index;
    }

    // Patches

    private static List<SyntaxToken> PatchTokens(string units)
    {
        var tokens = new List<SyntaxToken>();
        ForEachLine(units, (start, end) =>
        {
            if (end <= start)
            {
                return;
            }
            SyntaxKind? kind;
            if (StartsWith(units, start, "+++") || StartsWith(units, start, "---")
                || StartsWith(units, start, "diff ") || StartsWith(units, start, "index "))
            {
                kind = SyntaxKind.Heading;
            }
            else if (StartsWith(units, start, "@@"))
            {
                kind = SyntaxKind.Preprocessor;
            }
            else
            {
                kind = units[start] switch
                {
                    '+' => SyntaxKind.Added,
                    '-' => SyntaxKind.Removed,
                    _ => null,
                };
            }
            if (kind is { } found)
            {
                tokens.Add(new SyntaxToken(found, start, end - start));
            }
        });
        return tokens;
    }

    // Markdown

    private static List<SyntaxToken> MarkdownTokens(string units)
    {
        var tokens = new List<SyntaxToken>();
        int? fence = null;
        ForEachLine(units, (start, end) =>
        {
            var first = FirstNonSpace(units, start, end);
            var isFence = StartsWith(units, first, "```") || StartsWith(units, first, "~~~");
            if (fence is { } open)
            {
                if (isFence)
                {
                    tokens.Add(new SyntaxToken(SyntaxKind.String, open, end - open));
                    fence = null;
                }
                return;
            }
            if (isFence)
            {
                fence = start;
                return;
            }
            if (first < end && units[first] == '#')
            {
                tokens.Add(new SyntaxToken(SyntaxKind.Heading, start, end - start));
                return;
            }
            if (first < end && units[first] == '>')
            {
                tokens.Add(new SyntaxToken(SyntaxKind.Comment, start, end - start));
                return;
            }
            // Inline code.
            var index = start;
            while (index < end)
            {
                if (units[index] == '`')
                {
                    var close = index + 1;
                    while (close < end && units[close] != '`')
                    {
                        close++;
                    }
                    if (close < end)
                    {
                        tokens.Add(new SyntaxToken(SyntaxKind.String, index, close - index + 1));
                        index = close + 1;
                        continue;
                    }
                }
                index++;
            }
        });
        if (fence is { } unclosed)
        {
            tokens.Add(new SyntaxToken(SyntaxKind.String, unclosed, units.Length - unclosed));
        }
        return tokens;
    }

    // Markup

    private static bool IsNameUnit(char unit) =>
        unit is (>= '0' and <= '9') or (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_' or '-' or '.' or ':' || unit > 127;

    private static List<SyntaxToken> MarkupTokens(string units)
    {
        var tokens = new List<SyntaxToken>();
        var count = units.Length;
        var index = 0;
        int End(string close, int from)
        {
            var found = units.IndexOf(close, Math.Min(from, count), StringComparison.Ordinal);
            return found < 0 ? count : found + close.Length;
        }
        while (index < count)
        {
            if (units[index] != '<')
            {
                index++;
                continue;
            }
            if (StartsWith(units, index, "<!--"))
            {
                var end = End("-->", index + 4);
                tokens.Add(new SyntaxToken(SyntaxKind.Comment, index, end - index));
                index = end;
                continue;
            }
            if (StartsWith(units, index, "<![CDATA["))
            {
                var end = End("]]>", index + 9);
                tokens.Add(new SyntaxToken(SyntaxKind.String, index, end - index));
                index = end;
                continue;
            }
            // The name of the tag, with its < and / or ? or !.
            var cursor = index + 1;
            while (cursor < count && units[cursor] is '/' or '?' or '!')
            {
                cursor++;
            }
            var nameStart = cursor;
            while (cursor < count && IsNameUnit(units[cursor]))
            {
                cursor++;
            }
            if (cursor <= nameStart)
            {
                index++;
                continue;
            }
            tokens.Add(new SyntaxToken(SyntaxKind.Tag, index, cursor - index));
            // Attributes and their values, up to the closing >.
            while (cursor < count && units[cursor] != '>')
            {
                var unit = units[cursor];
                if (unit is '"' or '\'')
                {
                    var close = cursor + 1;
                    while (close < count && units[close] != unit)
                    {
                        close++;
                    }
                    var end = Math.Min(count, close + 1);
                    tokens.Add(new SyntaxToken(SyntaxKind.String, cursor, end - cursor));
                    cursor = end;
                }
                else if (IsNameUnit(unit))
                {
                    var start = cursor;
                    while (cursor < count && IsNameUnit(units[cursor]))
                    {
                        cursor++;
                    }
                    tokens.Add(new SyntaxToken(SyntaxKind.Attribute, start, cursor - start));
                }
                else if (unit == '<')
                {
                    // A < before any >: the tag was not closed.
                    break;
                }
                else
                {
                    cursor++;
                }
            }
            if (cursor < count && units[cursor] == '>')
            {
                var slash = cursor > 0 && units[cursor - 1] is '/' or '?' ? 1 : 0;
                tokens.Add(new SyntaxToken(SyntaxKind.Tag, cursor - slash, 1 + slash));
                cursor++;
            }
            index = cursor;
        }
        return tokens;
    }

    /// <summary>The scanner of programming languages and the like.</summary>
    private sealed class CodeScanner(string units, SyntaxLanguage language)
    {
        private readonly List<SyntaxToken> _tokens = [];
        private readonly FrozenDictionary<string, SyntaxKind>.AlternateLookup<ReadOnlySpan<char>> _words =
            language.Words.GetAlternateLookup<ReadOnlySpan<char>>();

        private bool At(int index, string prefix) => StartsWith(units, index, prefix);

        private static bool IsIdentifierStart(char unit) =>
            unit is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_' or '@' || unit > 127;

        private static bool IsIdentifier(char unit) =>
            unit is (>= '0' and <= '9') or (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or '_' || unit > 127;

        private static bool IsDigit(char unit) => unit is >= '0' and <= '9';

        private int EndOfLine(int index)
        {
            var end = index;
            while (end < units.Length && units[end] != '\n')
            {
                end++;
            }
            if (end > index && units[end - 1] == '\r')
            {
                end--;
            }
            return end;
        }

        /// <summary>Whether <paramref name="index"/> is at the start of its line, spaces aside.</summary>
        private bool StartsLine(int index)
        {
            var back = index - 1;
            while (back >= 0 && units[back] is ' ' or '\t')
            {
                back--;
            }
            return back < 0 || units[back] == '\n';
        }

        private void Add(SyntaxKind kind, int start, int end)
        {
            if (end > start)
            {
                _tokens.Add(new SyntaxToken(kind, start, end - start));
            }
        }

        public List<SyntaxToken> Run()
        {
            var index = 0;
            var count = units.Length;
            while (index < count)
            {
                var unit = units[index];
                if (unit is '\n' or ' ' or '\t' or '\r')
                {
                    index++;
                    continue;
                }
                if (language.Preprocessor && unit == '#' && StartsLine(index))
                {
                    var end = EndOfLine(index);
                    Add(SyntaxKind.Preprocessor, index, end);
                    index = end;
                    continue;
                }
                if (language.Sections && unit == '[' && StartsLine(index))
                {
                    var end = EndOfLine(index);
                    Add(SyntaxKind.Heading, index, end);
                    index = end;
                    continue;
                }
                if (BlockComment(ref index) || LineComment(ref index) || LongString(ref index))
                {
                    continue;
                }
                if (language.Quotes.Contains(unit))
                {
                    var end = index + 1;
                    while (end < count && units[end] != unit && units[end] != '\n')
                    {
                        end += units[end] == '\\' ? 2 : 1;
                    }
                    end = Math.Min(count, end < count && units[end] == unit ? end + 1 : end);
                    var kind = SyntaxKind.String;
                    if (language.KeyStrings)
                    {
                        var next = end;
                        while (next < count && units[next] is ' ' or '\t')
                        {
                            next++;
                        }
                        if (next < count && units[next] == ':')
                        {
                            kind = SyntaxKind.Attribute;
                        }
                    }
                    Add(kind, index, end);
                    index = end;
                    continue;
                }
                var previous = index > 0 ? units[index - 1] : ' ';
                if ((IsDigit(unit) || (unit == '.' && index + 1 < count && IsDigit(units[index + 1]))) && !IsIdentifier(previous))
                {
                    var end = index + 1;
                    var seenDot = unit == '.';
                    while (end < count)
                    {
                        var next = units[end];
                        if (IsIdentifier(next))
                        {
                            // An exponent may have a sign: 1e-5.
                            if (next is 'e' or 'E' && end + 1 < count && units[end + 1] is '+' or '-')
                            {
                                end += 2;
                                continue;
                            }
                            end++;
                        }
                        else if (next == '.' && !seenDot && end + 1 < count && IsDigit(units[end + 1]))
                        {
                            seenDot = true;
                            end++;
                        }
                        else
                        {
                            break;
                        }
                    }
                    Add(SyntaxKind.Number, index, end);
                    index = end;
                    continue;
                }
                if (IsIdentifierStart(unit))
                {
                    var end = index + 1;
                    while (end < count && (IsIdentifier(units[end]) || (units[end] == '-' && language.LineKeys)))
                    {
                        end++;
                    }
                    if (language.LineKeys && StartsLine(index))
                    {
                        var next = end;
                        while (next < count && units[next] is ' ' or '\t')
                        {
                            next++;
                        }
                        if (next < count && units[next] is ':' or '=')
                        {
                            Add(SyntaxKind.Attribute, index, end);
                            index = end;
                            continue;
                        }
                    }
                    // Case-insensitive languages have case-insensitive dictionaries.
                    if (_words.TryGetValue(units.AsSpan(index, end - index), out var kind))
                    {
                        Add(kind, index, end);
                    }
                    index = end;
                    continue;
                }
                index++;
            }
            return _tokens;
        }

        private bool BlockComment(ref int index)
        {
            foreach (var (open, close) in language.BlockComments)
            {
                if (!At(index, open))
                {
                    continue;
                }
                var end = index + open.Length;
                while (end < units.Length && !At(end, close))
                {
                    end++;
                }
                end = Math.Min(units.Length, end + close.Length);
                Add(SyntaxKind.Comment, index, end);
                index = end;
                return true;
            }
            return false;
        }

        private bool LineComment(ref int index)
        {
            foreach (var prefix in language.LineComments)
            {
                if (!At(index, prefix))
                {
                    continue;
                }
                // `#` begins a comment only after a space: `$#` and `${#x}`
                // in a shell are not comments.
                if (prefix == "#" && index > 0 && units[index - 1] is not (' ' or '\t' or '\n'))
                {
                    continue;
                }
                var end = EndOfLine(index);
                Add(SyntaxKind.Comment, index, end);
                index = end;
                return true;
            }
            return false;
        }

        private bool LongString(ref int index)
        {
            foreach (var delimiter in language.LongStrings)
            {
                if (!At(index, delimiter))
                {
                    continue;
                }
                var end = index + delimiter.Length;
                while (end < units.Length && !At(end, delimiter))
                {
                    end += units[end] == '\\' ? 2 : 1;
                }
                end = Math.Min(units.Length, end + delimiter.Length);
                Add(SyntaxKind.String, index, end);
                index = end;
                return true;
            }
            return false;
        }
    }
}
