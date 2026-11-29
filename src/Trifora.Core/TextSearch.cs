using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace Trifora.Core;

/// <summary>What to look for in the lines of the files of a folder.</summary>
/// <remarks>Ported from Bifora's <c>TextSearch.swift</c>.</remarks>
public sealed record TextSearchQuery(string Text)
{
    public bool IsRegularExpression { get; init; }
    public bool MatchesCase { get; init; }

    /// <summary>Only where the text is a word of its own.</summary>
    public bool WholeWord { get; init; }

    /// <summary>
    /// <c>;</c>-separated wildcard patterns of the files to read
    /// (<c>*.swift; *.cs</c>); empty for every file.
    /// </summary>
    public string Files { get; init; } = "";

    /// <summary>Lines shown before and after each match.</summary>
    public int ContextLines { get; init; }

    /// <summary>
    /// Files git ignores are left out (with <see cref="TextSearch.ListRepositoryFiles"/>);
    /// outside a repository, hidden files and the usual folders of
    /// dependencies and builds.
    /// </summary>
    public bool SkipsIgnored { get; init; } = true;
}

/// <summary>A line where the text was found.</summary>
/// <param name="Path">The file from the folder searched, with the separators of the system.</param>
/// <param name="Line">From 1.</param>
/// <param name="Text">The line, cut when very long.</param>
/// <param name="Range">Where the text is in the line, in UTF-16 units.</param>
public sealed record TextMatch(
    string File, string Path, int Line, string Text, Range Range, IReadOnlyList<string> Before, IReadOnlyList<string> After);

/// <summary>
/// Looks for a text, or a regular expression, line by line in the files of
/// a folder and its subfolders, as <c>grep -rn</c> does. Binary files and
/// files larger than <see cref="FileLimit"/> are not read.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>TextSearch.swift</c>. Bifora asks git for the
/// files of a repository; Git comes to Trifora with wave 3, so here the
/// list is given from outside through <see cref="ListRepositoryFiles"/>,
/// and without it every folder is walked as outside a repository. Regular
/// expressions are .NET's rather than ICU's, which differ in a few rare
/// constructs.
/// </remarks>
public sealed class TextSearch
{
    /// <param name="Error">Why the regular expression is not one.</param>
    /// <param name="Truncated">Stopped at <see cref="MatchLimit"/> matches.</param>
    public sealed record Summary(
        int Files = 0, int Matches = 0, int FilesWithMatches = 0, bool Cancelled = false, bool Truncated = false, string? Error = null);

    public const int FileLimit = 8 << 20;
    public const int MatchLimit = 20_000;

    /// <summary>Longer lines are cut in the results.</summary>
    internal const int LongestLine = 400;

    /// <summary>Folders left out when walking outside a repository (Bifora's <c>ContextExport.skippedFolders</c>).</summary>
    public static readonly IReadOnlySet<string> SkippedFolders = new HashSet<string>(StringComparer.Ordinal)
    {
        ".git", "node_modules", ".build", "DerivedData", "Pods", ".venv", "venv", "__pycache__",
        "target", "dist", "build", ".gradle", ".idea", ".swiftpm",
    };

    private volatile bool _cancelled;

    public TextSearch(string root, TextSearchQuery query)
    {
        Root = Paths.Standardize(root);
        Query = query;
    }

    public string Root { get; }
    public TextSearchQuery Query { get; }

    /// <summary>The matches of each file, as soon as the file has been read.</summary>
    public Action<IReadOnlyList<TextMatch>>? OnMatches { get; set; }

    /// <summary>
    /// The files git sees in a folder, committed or new but not ignored, as
    /// full paths; null outside a repository. To be given by the Git layer
    /// (Bifora's <c>Git.listFiles</c>), which is not ported yet.
    /// </summary>
    public Func<string, IReadOnlyList<string>?>? ListRepositoryFiles { get; set; }

    /// <summary>Thread-safe: may be called while <see cref="Run"/> is executing.</summary>
    public void Cancel() => _cancelled = true;

    private bool IsCancelled => _cancelled;

    /// <summary>The expression that finds the text in a line.</summary>
    /// <exception cref="ArgumentException">When the text is not a regular expression.</exception>
    internal static Regex Expression(TextSearchQuery query)
    {
        var pattern = query.IsRegularExpression ? query.Text : Regex.Escape(query.Text);
        if (query.WholeWord)
        {
            pattern = @"\b(?:" + pattern + @")\b";
        }
        var options = RegexOptions.CultureInvariant | (query.MatchesCase ? RegexOptions.None : RegexOptions.IgnoreCase);
        // A pattern that backtracks without end gives up on the line.
        return new Regex(pattern, options, TimeSpan.FromSeconds(1));
    }

    /// <summary>Runs the search on the calling thread; long for a large tree.</summary>
    public Summary Run()
    {
        var summary = new Summary();
        if (Query.Text.Length == 0)
        {
            return summary;
        }
        Regex expression;
        try
        {
            expression = Expression(Query);
        }
        catch (ArgumentException error)
        {
            return summary with { Error = error.Message };
        }
        int files = 0, matches = 0, filesWithMatches = 0;
        var truncated = false;
        foreach (var file in Files())
        {
            if (IsCancelled)
            {
                break;
            }
            if (Lines(file) is not { } lines)
            {
                continue;
            }
            files++;
            var found = new List<TextMatch>();
            var path = RelativePath(file, Root);
            var context = Query.ContextLines;
            for (var index = 0; index < lines.Count; index++)
            {
                Match match;
                try
                {
                    match = expression.Match(lines[index]);
                }
                catch (RegexMatchTimeoutException)
                {
                    continue;
                }
                if (!match.Success)
                {
                    continue;
                }
                var first = Math.Max(0, index - context);
                var last = Math.Min(lines.Count, index + 1 + context);
                found.Add(new TextMatch(
                    file, path, index + 1, Cut(lines[index]), match.Index..(match.Index + match.Length),
                    lines.Take(first..index).Select(Cut).ToList(),
                    lines.Take((index + 1)..last).Select(Cut).ToList()));
                if (matches + found.Count >= MatchLimit)
                {
                    break;
                }
            }
            if (found.Count == 0)
            {
                continue;
            }
            matches += found.Count;
            filesWithMatches++;
            OnMatches?.Invoke(found);
            if (matches >= MatchLimit)
            {
                truncated = true;
                break;
            }
        }
        return new Summary(files, matches, filesWithMatches, IsCancelled, truncated);
    }

    private static string Cut(string line)
    {
        if (line.Length <= LongestLine)
        {
            return line;
        }
        // Never between the two halves of a character outside the BMP.
        var end = char.IsHighSurrogate(line[LongestLine - 1]) ? LongestLine - 1 : LongestLine;
        return line[..end] + " …";
    }

    /// <summary><paramref name="file"/> from <paramref name="root"/>; its whole path when it is not inside.</summary>
    internal static string RelativePath(string file, string root)
    {
        if (Paths.IsInside(file, root))
        {
            return Path.GetRelativePath(root, file);
        }
        // Reached through a link, as /var and /private/var on the Mac.
        var real = TransferPlan.RealPath(file);
        var realRoot = TransferPlan.RealPath(root);
        return Paths.IsInside(real, realRoot) ? Path.GetRelativePath(realRoot, real) : file;
    }

    /// <summary>The lines of a text file; null for one that is binary, too large or unreadable.</summary>
    internal static IReadOnlyList<string>? Lines(string file)
    {
        byte[] data;
        try
        {
            if (new FileInfo(file).Length > FileLimit)
            {
                return null;
            }
            data = File.ReadAllBytes(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        var sample = data.AsSpan(0, Math.Min(data.Length, Sniffing.SampleSize));
        if (Sniffing.IsBinary(sample))
        {
            return null;
        }
        return Sniffing.SplitLines(Sniffing.Decode(data, sample, isWholeFile: data.Length <= sample.Length));
    }

    /// <summary>The files to read, in the order of their paths.</summary>
    internal IReadOnlyList<string> Files()
    {
        var files = (Query.SkipsIgnored ? ListRepositoryFiles?.Invoke(Root) : null) ?? Walk();
        if (Query.Files.Trim().Length > 0)
        {
            files = files.Where(f => Wildcard.Matches(Path.GetFileName(f), Query.Files)).ToList();
        }
        return files.Order(Comparer<string>.Create(DirectoryListing.CompareNames)).ToList();
    }

    private List<string> Walk()
    {
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true, RecurseSubdirectories = false };
        var files = new List<string>();
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(Root));
        while (pending.Count > 0 && !IsCancelled)
        {
            var folder = pending.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = folder.EnumerateFileSystemInfos("*", options).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var entry in entries)
            {
                var hidden = entry.Attributes.HasFlag(FileAttributes.Hidden) || entry.Name.StartsWith('.');
                if (Query.SkipsIgnored && hidden)
                {
                    continue;
                }
                // Links are not followed, as by grep -r.
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget is not null)
                {
                    continue;
                }
                if (entry is DirectoryInfo directory)
                {
                    if (entry.Name != ".git" && !(Query.SkipsIgnored && SkippedFolders.Contains(entry.Name)))
                    {
                        pending.Push(directory);
                    }
                }
                else if (OperatingSystem.IsWindows() || FileNode.Of(entry.FullName) is { Kind: NodeKind.File })
                {
                    files.Add(entry.FullName);
                }
            }
        }
        return files;
    }

    /// <summary>
    /// What the search needs of Bifora's <c>TextSniffer</c> and
    /// <c>TextLines</c> (<c>TextDecoding.swift</c>), which come with the
    /// viewer: to be replaced by them once it is ported.
    /// </summary>
    private static class Sniffing
    {
        public const int SampleSize = 64 * 1024;

        /// <summary>
        /// True for bytes that are not text: a NUL byte, or many control
        /// characters. Text in UTF-16 with its byte order mark is text.
        /// </summary>
        public static bool IsBinary(ReadOnlySpan<byte> sample)
        {
            if (sample.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || sample.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
            {
                return false;
            }
            var controls = 0;
            foreach (var b in sample)
            {
                if (b == 0)
                {
                    return true;
                }
                // Tab, line feed, form feed, carriage return and escape (the
                // colours of a log) are at home in text.
                if (b < 0x20 && b is not (9 or 10 or 12 or 13 or 27))
                {
                    controls++;
                }
            }
            return controls * 10 > sample.Length;
        }

        /// <summary>
        /// The bytes as text: in the encoding of their byte order mark, UTF-8
        /// when they are valid UTF-8, Windows Latin 1 otherwise.
        /// </summary>
        public static string Decode(byte[] data, ReadOnlySpan<byte> sample, bool isWholeFile)
        {
            ReadOnlySpan<byte> bytes = data;
            if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            {
                return Encoding.UTF8.GetString(bytes[3..]);
            }
            if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
            {
                return Encoding.Unicode.GetString(bytes[2..]);
            }
            if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
            {
                return Encoding.BigEndianUnicode.GetString(bytes[2..]);
            }
            if (IsValidUtf8(sample, allowingCutEnd: !isWholeFile))
            {
                return Encoding.UTF8.GetString(bytes);
            }
            var latin = System.Text.CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;
            return latin.GetString(bytes);
        }

        /// <summary>
        /// Whether the bytes are UTF-8. With <paramref name="allowingCutEnd"/>,
        /// a character cut in half at the end (a sample taken from a longer
        /// file) is accepted.
        /// </summary>
        private static bool IsValidUtf8(ReadOnlySpan<byte> bytes, bool allowingCutEnd)
        {
            var buffer = new char[bytes.Length];
            var status = Utf8.ToUtf16(bytes, buffer, out _, out _, replaceInvalidSequences: false, isFinalBlock: !allowingCutEnd);
            return status == OperationStatus.Done || (allowingCutEnd && status == OperationStatus.NeedMoreData);
        }

        /// <summary>The lines of a text, without what ends them: <c>\n</c>, <c>\r\n</c> or <c>\r</c>.</summary>
        public static List<string> SplitLines(string text)
        {
            var lines = new List<string>();
            if (text.Length == 0)
            {
                return lines;
            }
            var start = 0;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] is '\n' or '\r')
                {
                    lines.Add(text[start..i]);
                    if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }
                    start = i + 1;
                }
            }
            // A text that ends with a newline has no empty last line.
            if (start < text.Length || lines.Count == 0)
            {
                lines.Add(text[start..]);
            }
            return lines;
        }
    }
}
