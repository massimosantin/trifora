using System.Diagnostics;
using System.Text;

namespace Trifora.Core;

/// <summary>How Copy as Context writes the files.</summary>
public enum ContextFormat
{
    /// <summary>A heading with the path, then the content in a code block.</summary>
    Markdown,

    /// <summary>Each file in <c>&lt;document&gt;</c> tags with its <c>&lt;source&gt;</c>, the way Anthropic suggests giving documents to Claude.</summary>
    Xml,
}

public enum SkipReason { Binary, TooLarge, OverLimit, Unreadable }

/// <summary>A file left out of the text, and why.</summary>
public sealed record SkippedFile(string Path, SkipReason Reason);

/// <summary>A file to write: where it is, and the path shown for it.</summary>
public sealed record ContextFile(string FullPath, string Path);

/// <summary>What Copy as Context made.</summary>
public sealed record ContextText(string Text, IReadOnlyList<string> Files, IReadOnlyList<SkippedFile> Skipped)
{
    /// <summary>A rough count of the tokens the text costs a language model: about four characters each.</summary>
    public int EstimatedTokens => (Text.EnumerateRunes().Count() + 3) / 4;
}

/// <summary>
/// Files as one text to paste into a chat with a language model: each with
/// its path from the project, binary files left out. Folders bring the files
/// inside them: in a git repository the ones git does not ignore; elsewhere
/// all but the hidden ones and the usual folders of dependencies and builds.
/// </summary>
/// <remarks>Ported from Bifora's <c>ContextExport.swift</c>. Paths are written with <c>/</c> on every system, as git writes them.</remarks>
public static class ContextExport
{
    /// <summary>A single file larger than this is left out.</summary>
    public const int FileLimit = 256 * 1024;

    /// <summary>The text stops growing past this.</summary>
    public const int TotalLimit = 1024 * 1024;

    /// <summary>Folders left out when walking outside a repository.</summary>
    public static readonly IReadOnlySet<string> SkippedFolders = new HashSet<string>(StringComparer.Ordinal)
    {
        ".git", "node_modules", ".build", "DerivedData", "Pods", ".venv", "venv", "__pycache__",
        "target", "dist", "build", ".gradle", ".idea", ".swiftpm",
    };

    /// <summary>
    /// The files of <paramref name="items"/>, folders opened, each once, in
    /// path order. Paths are from <paramref name="basePath"/>. Files chosen one
    /// by one are kept even when git ignores them or they are hidden: they were asked for.
    /// </summary>
    public static IReadOnlyList<ContextFile> Collect(IEnumerable<string> items, string basePath, string? gitRoot)
    {
        var seen = new HashSet<string>(Paths.Comparer);
        var files = new List<ContextFile>();
        void Add(string path)
        {
            var standard = Paths.Standardize(path);
            if (seen.Add(standard))
            {
                files.Add(new ContextFile(standard, RelativePath(standard, basePath)));
            }
        }
        foreach (var item in items)
        {
            if (File.Exists(item))
            {
                Add(item);
                continue;
            }
            if (!Directory.Exists(item))
            {
                continue;
            }
            var listed = gitRoot is null ? null : ContextGit.ListFiles(item, gitRoot);
            foreach (var file in listed ?? Walk(item))
            {
                Add(file);
            }
        }
        files.Sort((a, b) => DirectoryListing.CompareNames(a.Path, b.Path));
        return files;
    }

    private static List<string> Walk(string folder)
    {
        var files = new List<string>();
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(folder));
        while (pending.TryPop(out var directory))
        {
            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = directory.EnumerateFileSystemInfos().ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var entry in entries)
            {
                // Hidden files, links and the folders of dependencies and builds stay out.
                if (entry.Name.StartsWith('.') || entry.Attributes.HasFlag(FileAttributes.Hidden) || entry.LinkTarget is not null)
                {
                    continue;
                }
                if (entry is DirectoryInfo sub)
                {
                    if (!SkippedFolders.Contains(sub.Name))
                    {
                        pending.Push(sub);
                    }
                }
                else
                {
                    files.Add(entry.FullName);
                }
            }
        }
        return files;
    }

    /// <summary><paramref name="path"/> from <paramref name="basePath"/>, with <c>/</c>; its whole path when it is not inside.</summary>
    public static string RelativePath(string path, string basePath)
    {
        var real = TransferPlan.RealPath(path);
        var root = TransferPlan.RealPath(basePath);
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return real.StartsWith(prefix, Paths.Comparison)
            ? real[prefix.Length..].Replace(Path.DirectorySeparatorChar, '/')
            : Paths.Standardize(path);
    }

    /// <summary>The text of the files, as many as fit in the limits.</summary>
    public static ContextText Make(IReadOnlyList<ContextFile> files, ContextFormat format, int fileLimit = FileLimit, int totalLimit = TotalLimit)
    {
        var parts = new List<string>();
        var written = new List<string>();
        var skipped = new List<SkippedFile>();
        var total = 0;
        foreach (var file in files)
        {
            byte[] data;
            try
            {
                // A large file is not read just to be left out.
                if (new FileInfo(file.FullPath).Length > fileLimit)
                {
                    skipped.Add(new SkippedFile(file.Path, SkipReason.TooLarge));
                    continue;
                }
                data = File.ReadAllBytes(file.FullPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                skipped.Add(new SkippedFile(file.Path, SkipReason.Unreadable));
                continue;
            }
            if (data.Length > fileLimit)
            {
                skipped.Add(new SkippedFile(file.Path, SkipReason.TooLarge));
                continue;
            }
            if (TextSniffer.IsBinary(data.AsSpan(0, Math.Min(data.Length, TextSniffer.SampleSize))))
            {
                skipped.Add(new SkippedFile(file.Path, SkipReason.Binary));
                continue;
            }
            var content = TextSniffer.Decode(data, TextSniffer.EncodingOf(data));
            var part = format == ContextFormat.Xml ? XmlPart(file.Path, content) : MarkdownPart(file.Path, content);
            var size = Encoding.UTF8.GetByteCount(part);
            if (total + size > totalLimit)
            {
                skipped.Add(new SkippedFile(file.Path, SkipReason.OverLimit));
                continue;
            }
            total += size;
            parts.Add(part);
            written.Add(file.Path);
        }
        var body = string.Join('\n', parts);
        var text = format == ContextFormat.Xml && parts.Count > 0 ? "<documents>\n" + body + "</documents>\n" : body;
        return new ContextText(text, written, skipped);
    }

    private static string Ending(string content) => content.EndsWith('\n') || content.Length == 0 ? "" : "\n";

    private static string MarkdownPart(string path, string content)
    {
        var fence = Fence(content);
        return $"## {path}\n\n{fence}{Language(path)}\n{content}{Ending(content)}{fence}\n";
    }

    private static string XmlPart(string path, string content) =>
        $"<document>\n<source>{path}</source>\n<document_content>\n{content}{Ending(content)}</document_content>\n</document>\n";

    /// <summary>Three backticks, or one more than the longest run of them in the content, so that the content cannot close the block.</summary>
    public static string Fence(string content)
    {
        int longest = 0, run = 0;
        foreach (var character in content)
        {
            run = character == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        return new string('`', Math.Max(3, longest + 1));
    }

    private static readonly Dictionary<string, string> LanguageNames = new(StringComparer.Ordinal)
    {
        ["h"] = "c", ["m"] = "objectivec", ["mm"] = "objectivec", ["hpp"] = "cpp", ["cc"] = "cpp", ["cxx"] = "cpp",
        ["cs"] = "csharp", ["kt"] = "kotlin", ["kts"] = "kotlin", ["js"] = "javascript", ["mjs"] = "javascript",
        ["cjs"] = "javascript", ["jsx"] = "jsx", ["ts"] = "typescript", ["tsx"] = "tsx", ["py"] = "python", ["rb"] = "ruby",
        ["rs"] = "rust", ["sh"] = "bash", ["zsh"] = "bash", ["bash"] = "bash", ["yml"] = "yaml", ["md"] = "markdown",
        ["htm"] = "html", ["plist"] = "xml", ["xib"] = "xml", ["storyboard"] = "xml", ["csproj"] = "xml", ["axaml"] = "xml",
        ["xaml"] = "xml", ["txt"] = "",
    };

    /// <summary>The name of the language after the opening fence, for the colours of whoever shows the Markdown.</summary>
    public static string Language(string path)
    {
        var name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..].ToLowerInvariant();
        if (name is "makefile" or "dockerfile")
        {
            return name;
        }
        var dot = name.LastIndexOf('.');
        var extension = dot > 0 ? name[(dot + 1)..] : "";
        if (LanguageNames.TryGetValue(extension, out var known))
        {
            return known;
        }
        return extension.All(char.IsLetterOrDigit) ? extension : "";
    }
}

/// <summary>
/// The little of git that Copy as Context and Launch Agent Here need: the top
/// of a repository and the files git sees in a folder.
/// </summary>
/// <remarks>
/// A plain <c>git</c> call, kept here while Bifora's <c>Git.swift</c> is ported
/// on its own: once Trifora has its Git core, these two can call it instead.
/// </remarks>
public static class ContextGit
{
    /// <summary>The top of the working tree <paramref name="folder"/> is in: the nearest folder above with a <c>.git</c> (a folder, or a file in a worktree).</summary>
    public static string? Root(string folder)
    {
        for (var current = Directory.Exists(folder) ? Paths.Standardize(folder) : null; current is not null; current = Paths.Parent(current))
        {
            var marker = Path.Combine(current, ".git");
            if (Directory.Exists(marker) || File.Exists(marker))
            {
                return current;
            }
        }
        return null;
    }

    /// <summary>
    /// The files git sees in <paramref name="folder"/>, inside the working tree
    /// of <paramref name="root"/>: committed or new, not those it ignores.
    /// Paths are full; null when git cannot say (not installed, not a
    /// repository, a link that leads out of it).
    /// </summary>
    public static IReadOnlyList<string>? ListFiles(string folder, string root)
    {
        // Through a link, the folder may be elsewhere than its path says.
        var real = TransferPlan.RealPath(folder);
        var realRoot = TransferPlan.RealPath(root);
        if (!Paths.Same(real, realRoot) && !Paths.IsInside(real, realRoot))
        {
            return null;
        }
        var pathspec = Paths.Same(real, realRoot) ? "." : ContextExport.RelativePath(real, realRoot);
        var info = new ProcessStartInfo("git")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            WorkingDirectory = root,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "--literal-pathspecs", "ls-files", "--cached", "--others", "--exclude-standard", "-z", "--", pathspec })
        {
            info.ArgumentList.Add(argument);
        }
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        try
        {
            using var process = Process.Start(info);
            if (process is null)
            {
                return null;
            }
            process.StandardInput.Close();
            var errors = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            _ = errors.Result;
            if (process.ExitCode != 0)
            {
                return null;
            }
            // A file deleted but not yet committed is still in the index.
            return output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => Path.Combine(root, p.Replace('/', Path.DirectorySeparatorChar)))
                .Where(File.Exists)
                .ToList();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
