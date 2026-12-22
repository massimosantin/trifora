using System.Diagnostics;
using System.Globalization;
using System.Text;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>How a file differs from the last commit, with the letter <c>git status</c> uses for it.</summary>
public enum GitChange : ushort
{
    Modified = 'M',
    TypeChanged = 'T',
    Added = 'A',
    Deleted = 'D',
    Renamed = 'R',
    Copied = 'C',
}

/// <summary>What happened to a path: changed (in the index, in the working tree, or both), in conflict, untracked or ignored.</summary>
public enum GitStateKind { Changed, Conflicted, Untracked, Ignored }

/// <summary>The state of one path of <c>git status</c>.</summary>
/// <param name="Staged">For <see cref="GitStateKind.Changed"/>: the change in the index.</param>
/// <param name="Unstaged">For <see cref="GitStateKind.Changed"/>: the change in the working tree, not staged.</param>
public readonly record struct GitEntryState(GitStateKind Kind, GitChange? Staged = null, GitChange? Unstaged = null)
{
    public static GitEntryState Changed(GitChange? staged, GitChange? unstaged) => new(GitStateKind.Changed, staged, unstaged);
    public static GitEntryState Conflicted { get; } = new(GitStateKind.Conflicted);
    public static GitEntryState Untracked { get; } = new(GitStateKind.Untracked);
    public static GitEntryState Ignored { get; } = new(GitStateKind.Ignored);
}

/// <summary>One line of <c>git status</c>: a path of the repository and what happened to it.</summary>
/// <param name="Path">From the root of the repository, with <c>/</c>, without a trailing slash.</param>
/// <param name="IsDirectory">Git reported a whole directory (untracked or ignored) instead of the files inside it.</param>
/// <param name="OriginalPath">Where a renamed or copied file was before.</param>
public sealed record GitEntry(string Path, GitEntryState State, bool IsDirectory = false, string? OriginalPath = null);

/// <summary>What a folder holds, summed over the changes inside it.</summary>
[Flags]
public enum GitFolderChanges
{
    None = 0,
    Staged = 1,
    /// <summary>Changes not staged, untracked files included.</summary>
    Unstaged = 2,
    Conflicted = 4,
}

/// <summary>What git says about one row of a panel: a state of its own, or a folder with changes inside.</summary>
public readonly record struct GitRowState(GitEntryState? Entry, GitFolderChanges Folder)
{
    public static GitRowState Of(GitEntryState state) => new(state, GitFolderChanges.None);
    public static GitRowState FolderWith(GitFolderChanges changes) => new(null, changes);
    public bool IsFolder => Entry is null;
}

/// <summary>A status arranged for looking up the state of any path of the repository: a file, or a folder with changes inside.</summary>
/// <remarks>Names are compared in Unicode's composed form: some volumes give them back decomposed.</remarks>
public sealed class GitStateIndex
{
    private readonly Dictionary<string, GitEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GitFolderChanges> _folders = new(StringComparer.Ordinal);

    public GitStateIndex(GitStatus status)
    {
        foreach (var entry in status.Entries)
        {
            var path = Composed(entry.Path);
            _entries[path] = entry;
            // Ignored files do not make a folder "changed".
            if (entry.State.Kind != GitStateKind.Ignored)
            {
                Note(Changes(entry.State), path);
            }
            // Where a renamed file was there is nothing to show, but the
            // folders above it have lost a file.
            if (entry.OriginalPath is { } original)
            {
                Note(GitFolderChanges.Staged, Composed(original));
            }
        }
    }

    private static GitFolderChanges Changes(GitEntryState state) => state.Kind switch
    {
        GitStateKind.Changed => (state.Staged is null ? GitFolderChanges.None : GitFolderChanges.Staged)
            | (state.Unstaged is null ? GitFolderChanges.None : GitFolderChanges.Unstaged),
        GitStateKind.Conflicted => GitFolderChanges.Conflicted,
        GitStateKind.Untracked => GitFolderChanges.Unstaged,
        _ => GitFolderChanges.None,
    };

    private static string Composed(string path) => path.IsNormalized(NormalizationForm.FormC) ? path : path.Normalize(NormalizationForm.FormC);

    private void Note(GitFolderChanges changes, string path)
    {
        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            var folder = path[..slash];
            _folders[folder] = _folders.GetValueOrDefault(folder) | changes;
        }
    }

    /// <summary>The state of <paramref name="path"/> (from the root, with <c>/</c>, no trailing slash); null when git has nothing to say about it.</summary>
    public GitRowState? State(string path)
    {
        path = Composed(path);
        if (_entries.TryGetValue(path, out var entry))
        {
            return GitRowState.Of(entry.State);
        }
        // Inside an untracked or ignored folder everything is like it.
        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            if (_entries.TryGetValue(path[..slash], out var above) && above.IsDirectory)
            {
                return GitRowState.Of(above.State);
            }
        }
        return _folders.TryGetValue(path, out var changes) && changes != GitFolderChanges.None ? GitRowState.FolderWith(changes) : null;
    }
}

/// <summary>What git stopped halfway, usually on a conflict, and waits to go on with or to abandon.</summary>
public enum GitPending { Merge, Rebase, CherryPick, Revert }

/// <summary>The state of a repository: where it is and what has changed.</summary>
public sealed class GitStatus : IEquatable<GitStatus>
{
    /// <summary>The branch checked out; null when HEAD points straight at a commit.</summary>
    public string? Branch { get; set; }

    /// <summary>The commit checked out; null in a repository with no commits yet.</summary>
    public string? Commit { get; set; }

    /// <summary>The remote branch this one follows, as <c>origin/main</c>.</summary>
    public string? Upstream { get; set; }

    /// <summary>Commits here that the upstream branch lacks.</summary>
    public int Ahead { get; set; }

    /// <summary>Commits of the upstream branch not here.</summary>
    public int Behind { get; set; }

    public List<GitEntry> Entries { get; init; } = [];

    /// <summary>What git has begun and not finished.</summary>
    public GitPending? Pending { get; set; }

    /// <summary>A merge has begun and waits for its commit.</summary>
    public bool IsMerging => Pending == GitPending.Merge;

    /// <summary>Whether the last commit can be made again: there is one, and it is not the one something stopped halfway is building on.</summary>
    public bool CanAmend => Commit is not null && Pending is null;

    /// <summary>How many paths differ from the last commit, ignored ones aside.</summary>
    public int ChangeCount => Entries.Count(e => e.State.Kind != GitStateKind.Ignored);

    /// <summary>Whether there is something to commit. A merge resolved with the files as they were changes nothing, yet its commit completes it.</summary>
    public bool CanCommit => ChangeCount > 0 || IsMerging;

    /// <summary>With nothing staged a commit can only take every change, unless it completes a merge whose conflicts are all resolved.</summary>
    public bool CommitsEverything =>
        !Entries.Any(e => e.State is { Kind: GitStateKind.Changed, Staged: not null })
        && !(IsMerging && Entries.All(e => e.State.Kind != GitStateKind.Conflicted));

    public bool Equals(GitStatus? other) =>
        other is not null && Branch == other.Branch && Commit == other.Commit && Upstream == other.Upstream
        && Ahead == other.Ahead && Behind == other.Behind && Pending == other.Pending && Entries.SequenceEqual(other.Entries);

    public override bool Equals(object? obj) => Equals(obj as GitStatus);

    public override int GetHashCode() => HashCode.Combine(Branch, Commit, Upstream, Ahead, Behind, Pending, Entries.Count);
}

/// <summary>One commit of the history.</summary>
/// <param name="Subject">The first line of the message.</param>
/// <param name="Refs">Branches and tags that point at it, as <c>git log</c> decorates them: <c>HEAD -> main</c>, <c>origin/main</c>, <c>tag: v1.0</c>.</param>
public sealed record GitCommit(string Hash, string ShortHash, string Subject, string Author, DateTimeOffset Date, IReadOnlyList<string> Refs)
{
    public bool Equals(GitCommit? other) =>
        other is not null && Hash == other.Hash && ShortHash == other.ShortHash && Subject == other.Subject
        && Author == other.Author && Date == other.Date && Refs.SequenceEqual(other.Refs);

    public override int GetHashCode() => HashCode.Combine(Hash, Subject, Date);
}

/// <summary>A repository elsewhere that this one exchanges commits with.</summary>
/// <param name="PushUrl">Where it pushes to, when that is another address.</param>
public sealed record GitRemote(string Name, string Url, string? PushUrl);

/// <summary>A branch of the repository, or one seen on a remote.</summary>
/// <param name="Name"><c>main</c> for a local branch, <c>origin/main</c> for one of a remote.</param>
/// <param name="Upstream">The remote branch a local one follows.</param>
public sealed record GitBranch(string Name, bool IsRemote, bool IsCurrent, string? Upstream);

/// <summary>A name given to a commit.</summary>
/// <param name="Date">When it was made; for a tag with no message, the date of its commit.</param>
public sealed record GitTag(string Name, DateTimeOffset Date);

/// <summary>A working tree of a repository: the main one, or one added with <c>git worktree add</c>.</summary>
/// <param name="Head">The commit checked out; null in a bare repository.</param>
/// <param name="Branch">The branch checked out, without <c>refs/heads/</c>; null when detached.</param>
/// <param name="IsMain">The first one listed: where the repository itself lives.</param>
/// <param name="IsPrunable">Its folder is gone: <c>git worktree prune</c> forgets it.</param>
public sealed record GitWorktree(
    string Path, string? Head, string? Branch, bool IsMain, bool IsBare = false, bool IsLocked = false, bool IsPrunable = false);

/// <summary>A line of a file and the commit that last changed it; null when that change is not in a commit yet.</summary>
public sealed record GitBlameLine(GitCommit? Commit, string Text);

/// <summary>Changes put aside with <c>git stash</c>.</summary>
/// <param name="Name">How git names it: <c>stash@{0}</c> is the latest.</param>
/// <param name="Message">What it says about itself: <c>On main: message</c>.</param>
public sealed record GitStash(string Name, string Message, DateTimeOffset Date);

/// <summary>What a git command that talks to a remote said, for the user to read.</summary>
/// <param name="Command">The command as it would be typed.</param>
public sealed record GitReport(string Command, string Output, bool Succeeded);

/// <summary>A directory seen as part of a git working tree.</summary>
/// <param name="Root">The top directory of the working tree.</param>
/// <param name="Prefix">Path of the directory from <paramref name="Root"/>, with <c>/</c>, ending with one; empty at the root.</param>
/// <param name="GitDirectory">Where git keeps the index and HEAD of this working tree.</param>
public sealed record GitLocation(string Root, string Prefix, string GitDirectory);

public enum GitErrorKind
{
    Unavailable, Failed, Cancelled,

    /// <summary>The repository's configuration runs commands the user has not accepted: git was not run.</summary>
    Untrusted,
}

public sealed class GitException : Exception
{
    public GitException(GitErrorKind kind, string said = "") : base(Describe(kind, said))
    {
        Kind = kind;
        Said = said;
    }

    public GitException() : this(GitErrorKind.Failed) { }

    public GitException(string message) : this(GitErrorKind.Failed, message) { }

    public GitException(string message, Exception inner) : base(message, inner)
    {
        Kind = GitErrorKind.Failed;
        Said = message;
    }

    /// <summary>The configuration of the repository at <paramref name="root"/> makes git run the commands of <paramref name="settings"/>, not accepted.</summary>
    internal GitException(string root, IReadOnlyList<string> settings)
        : base(L("La configurazione del repository «%@» fa eseguire dei comandi e non è stata accettata: git non è stato eseguito.", Paths.LastComponent(root)))
    {
        Kind = GitErrorKind.Untrusted;
        Said = "";
        Settings = settings;
    }

    public GitErrorKind Kind { get; }

    /// <summary>The settings that run commands, for <see cref="GitErrorKind.Untrusted"/>.</summary>
    public IReadOnlyList<string> Settings { get; } = [];

    /// <summary>What git said, for <see cref="GitErrorKind.Failed"/>.</summary>
    public string Said { get; }

    private static string Describe(GitErrorKind kind, string said) => kind switch
    {
        GitErrorKind.Cancelled => L("Operazione annullata."),
        GitErrorKind.Unavailable => OperatingSystem.IsMacOS() ? L("Su questo Mac git non è installato.") : L("Su questo computer git non è installato."),
        _ => said.Length == 0 ? L("git ha segnalato un errore.") : said,
    };
}

/// <summary>Stops a git command that is running: <see cref="Cancel"/> from any thread.</summary>
public sealed class GitCancellation
{
    private readonly Lock _lock = new();
    private Process? _process;
    private bool _cancelled;

    public bool IsCancelled
    {
        get
        {
            lock (_lock)
            {
                return _cancelled;
            }
        }
    }

    public void Cancel()
    {
        lock (_lock)
        {
            _cancelled = true;
            Stop(_process);
        }
    }

    /// <summary>Ties the command to this object; ends it at once if <see cref="Cancel"/> came first.</summary>
    internal void Attach(Process running)
    {
        lock (_lock)
        {
            _process = running;
            if (_cancelled)
            {
                Stop(running);
            }
        }
    }

    internal static void Stop(Process? process)
    {
        try
        {
            if (process is { HasExited: false })
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Ended in the meantime.
        }
    }
}

/// <summary>Writing the <c>.gitignore</c> of a repository.</summary>
public static class GitIgnore
{
    /// <summary>The line that ignores exactly <paramref name="path"/> (from the root), with the characters that mean something in a pattern taken literally.</summary>
    public static string Pattern(string path, bool isDirectory)
    {
        var escaped = new StringBuilder();
        foreach (var c in path)
        {
            if (c is '\\' or '*' or '?' or '[')
            {
                escaped.Append('\\');
            }
            escaped.Append(c);
        }
        // Spaces at the end of a line are dropped unless escaped.
        var trailing = 0;
        while (escaped.Length > 0 && escaped[^1] == ' ')
        {
            escaped.Length--;
            trailing++;
        }
        for (var i = 0; i < trailing; i++)
        {
            escaped.Append("\\ ");
        }
        return "/" + escaped + (isDirectory ? "/" : "");
    }

    private static IEnumerable<string> Lines(string text) =>
        text.Split('\n', '\r').Where(l => l.Length > 0).Select(l => l.Trim(' ', '\t'));

    /// <summary><paramref name="text"/> with the patterns it does not have yet added at the end, one per line.</summary>
    public static string Adding(IEnumerable<string> patterns, string text)
    {
        var present = Lines(text).ToHashSet(StringComparer.Ordinal);
        var result = new StringBuilder(text);
        if (text.Length > 0 && !text.EndsWith('\n'))
        {
            result.Append('\n');
        }
        foreach (var pattern in patterns)
        {
            if (present.Add(pattern))
            {
                result.Append(pattern).Append('\n');
            }
        }
        return result.ToString();
    }

    /// <summary>
    /// Adds the paths to the <c>.gitignore</c> at the root of the repository,
    /// making the file if there is none. Returns the lines added: none for
    /// paths that were there already. A name with a line break in it cannot
    /// be written as a pattern and is left out.
    /// </summary>
    public static IReadOnlyList<string> Add(IEnumerable<(string Path, bool IsDirectory)> paths, string root)
    {
        var file = System.IO.Path.Combine(root, ".gitignore");
        var old = File.Exists(file) ? File.ReadAllText(file) : "";
        var patterns = paths.Where(p => !p.Path.Contains('\n') && !p.Path.Contains('\r'))
            .Select(p => Pattern(p.Path, p.IsDirectory)).ToList();
        var updated = Adding(patterns, old);
        if (updated == old)
        {
            return [];
        }
        // Written in place: the file may be a link, or have its own permissions.
        using (var stream = new FileStream(file, FileMode.OpenOrCreate, FileAccess.Write))
        {
            var bytes = new UTF8Encoding(false).GetBytes(updated);
            stream.Write(bytes);
            stream.SetLength(bytes.Length);
        }
        var before = Lines(old).ToHashSet(StringComparer.Ordinal);
        var added = new List<string>();
        foreach (var pattern in patterns.Where(p => !before.Contains(p) && !added.Contains(p)))
        {
            added.Add(pattern);
        }
        return added;
    }
}

/// <summary>
/// Reading and changing git repositories with the <c>git</c> command.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>Git.swift</c>. Paths of the repository are
/// written with <c>/</c>, as git writes them; <see cref="FullPath"/> turns
/// them into paths of the system.
/// </remarks>
public static partial class Git
{
    private static readonly Lazy<string?> FoundExecutable = new(() => FindExecutable());

    /// <summary>The git to run, or null when there is none: then the Git features are absent.</summary>
    public static string? Executable => FoundExecutable.Value;

    public static bool IsAvailable => Executable is not null;

    /// <summary>
    /// The git on the <c>PATH</c> (<c>git.exe</c> on Windows). On macOS, as
    /// Bifora, first the one of the developer tools in use, Homebrew's and
    /// /usr/local's: <c>/usr/bin/git</c> is avoided, since on a Mac without
    /// developer tools it is a stub that opens Apple's "install the command
    /// line tools" dialog; and an app opened from the Finder has a short PATH.
    /// </summary>
    internal static string? FindExecutable(string? developerDirectory = null, string? path = null)
    {
        var candidates = new List<string>();
        if (OperatingSystem.IsMacOS())
        {
            if ((developerDirectory ?? ActiveDeveloperDirectory()) is { } developer)
            {
                candidates.Add(developer + "/usr/bin/git");
            }
            candidates.AddRange([
                "/Library/Developer/CommandLineTools/usr/bin/git",
                "/Applications/Xcode.app/Contents/Developer/usr/bin/git",
                "/opt/homebrew/bin/git",
                "/usr/local/bin/git",
            ]);
        }
        var name = OperatingSystem.IsWindows() ? "git.exe" : "git";
        foreach (var folder in (path ?? Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = System.IO.Path.Combine(folder.Trim('"'), name);
            if (!(OperatingSystem.IsMacOS() && candidate == "/usr/bin/git"))
            {
                candidates.Add(candidate);
            }
        }
        if (OperatingSystem.IsWindows())
        {
            foreach (var programs in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
            {
                var folder = Environment.GetFolderPath(programs);
                if (folder.Length > 0)
                {
                    candidates.Add(System.IO.Path.Combine(folder, "Git", "cmd", "git.exe"));
                }
            }
        }
        return candidates.FirstOrDefault(IsExecutable);
    }

    private static bool IsExecutable(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }
            return OperatingSystem.IsWindows() || (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The developer directory in use on macOS (Xcode or the Command Line Tools), as <c>xcode-select -p</c> tells it.</summary>
    private static string? ActiveDeveloperDirectory()
    {
        if (Environment.GetEnvironmentVariable("DEVELOPER_DIR") is { Length: > 0 } chosen)
        {
            return chosen;
        }
        try
        {
            var start = new ProcessStartInfo("/usr/bin/xcode-select", "-p")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false,
            };
            using var process = Process.Start(start);
            if (process is null)
            {
                return null;
            }
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEnd().Trim();
            process.StandardError.ReadToEnd();
            if (!process.WaitForExit(10_000))
            {
                GitCancellation.Stop(process);
                return null;
            }
            return process.ExitCode == 0 && output.StartsWith('/') ? output : null;
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    // Paths

    /// <summary>A path of the repository (with <c>/</c>) as a path of the system.</summary>
    public static string FullPath(string root, string relative) =>
        relative.Length == 0 ? root : System.IO.Path.Join(root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>A path of the system as a path of the repository at <paramref name="root"/>: empty for the root, null outside it.</summary>
    public static string? RelativePath(string path, string root)
    {
        var full = Paths.Standardize(path);
        var top = Paths.Standardize(root);
        if (string.Equals(full, top, Paths.Comparison))
        {
            return "";
        }
        if (!Paths.IsInside(full, top))
        {
            return null;
        }
        var relative = System.IO.Path.GetRelativePath(top, full);
        return System.IO.Path.DirectorySeparatorChar == '/' ? relative : relative.Replace(System.IO.Path.DirectorySeparatorChar, '/');
    }

    // Finding the repository

    /// <summary>
    /// The working tree <paramref name="directory"/> belongs to, found by
    /// walking up to the first directory that has a <c>.git</c>. Null outside
    /// a repository and inside the <c>.git</c> directory itself. Nothing is
    /// run: it is cheap enough for every change of directory.
    /// </summary>
    public static GitLocation? Locate(string directory)
    {
        string current;
        try
        {
            current = Paths.Standardize(directory);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
        var below = new List<string>();
        while (true)
        {
            var marker = System.IO.Path.Join(current, ".git");
            var gitDirectory = Directory.Exists(marker) ? RepositoryDirectory(marker)
                : File.Exists(marker) ? LinkedDirectory(marker, current) : null;
            if (gitDirectory is not null)
            {
                if (below.Count > 0 && below[^1] == ".git")
                {
                    return null;
                }
                below.Reverse();
                var inside = string.Join('/', below);
                return new GitLocation(current, inside.Length == 0 ? "" : inside + "/", gitDirectory);
            }
            if (Paths.Parent(current) is not { } parent || parent == current)
            {
                return null;
            }
            below.Add(Paths.LastComponent(current));
            current = parent;
        }
    }

    /// <summary><paramref name="directory"/> if it looks like the inside of a repository.</summary>
    private static string? RepositoryDirectory(string directory) =>
        File.Exists(System.IO.Path.Join(directory, "HEAD")) ? directory : null;

    /// <summary>The directory named by a <c>.git</c> file ("gitdir: path"), as linked working trees and submodules have.</summary>
    private static string? LinkedDirectory(string file, string root)
    {
        try
        {
            using var stream = File.OpenRead(file);
            var buffer = new byte[4096];
            var count = stream.Read(buffer);
            var text = Encoding.UTF8.GetString(buffer, 0, count);
            var line = text.Split('\n', '\r').FirstOrDefault(l => l.Length > 0) ?? "";
            if (!line.StartsWith("gitdir:", StringComparison.Ordinal))
            {
                return null;
            }
            var path = line[7..].Trim(' ', '\t');
            if (path.Length == 0)
            {
                return null;
            }
            var full = System.IO.Path.IsPathFullyQualified(path) ? path : System.IO.Path.Combine(root, path);
            return RepositoryDirectory(Paths.Standardize(full));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The root of the working tree of <paramref name="directory"/> when git is there; null otherwise.</summary>
    public static string? RootOf(string directory) => IsAvailable ? Locate(directory)?.Root : null;

    // Running git

    internal sealed record ToolResult(int Status, byte[] Output, string Errors)
    {
        public string Text => Encoding.UTF8.GetString(Output);
    }

    /// <summary>Longest a git command that only reads may take before it is given up.</summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>The same for a commit, whose hooks may run tests.</summary>
    internal static readonly TimeSpan CommitTimeout = TimeSpan.FromSeconds(900);

    /// <summary>Longest a command that talks to a remote may take.</summary>
    internal static readonly TimeSpan NetworkTimeout = TimeSpan.FromSeconds(1800);

    /// <summary>Longest the export of a commit may take.</summary>
    internal static readonly TimeSpan ExportTimeout = TimeSpan.FromSeconds(600);

    /// <summary>
    /// Runs git in <paramref name="directory"/> and waits for it to end.
    /// <paramref name="input"/> is what git reads from its standard input.
    /// Throws <see cref="GitErrorKind.Untrusted"/>, without running it, for a
    /// repository that would run commands of its own.
    /// </summary>
    internal static ToolResult Run(
        IReadOnlyList<string> arguments, string directory, byte[]? input = null, TimeSpan? timeout = null, GitCancellation? cancellation = null)
    {
        RequireTrust(directory);
        return Launch(arguments, directory, input, timeout, cancellation);
    }

    /// <summary>The same without the check: only for the check itself.</summary>
    /// <param name="lazyFetch">Whether a partial clone may fetch what is missing.</param>
    internal static ToolResult Launch(
        IReadOnlyList<string> arguments, string directory, byte[]? input = null, TimeSpan? timeout = null, GitCancellation? cancellation = null,
        bool lazyFetch = true)
    {
        var executable = Executable ?? throw new GitException(GitErrorKind.Unavailable);
        var start = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // Names as they are, never quoted with octal escapes; and a diff would
        // write the index, and run the hook for that.
        foreach (var argument in (string[])["-C", directory, "-c", "core.quotepath=off", "-c", "diff.autoRefreshIndex=false"])
        {
            start.ArgumentList.Add(argument);
        }
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        // Messages in English, no question asked on a terminal that is not
        // there, no write to the index, and no repository other than the one
        // found from the directory; nor an editor that nobody could see.
        start.Environment["LC_ALL"] = "C";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["GIT_EDITOR"] = "true";
        start.Environment["GIT_MERGE_AUTOEDIT"] = "no";
        if (!lazyFetch)
        {
            start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        }
        foreach (var name in (string[])["GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE"])
        {
            start.Environment.Remove(name);
        }

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new GitException(GitErrorKind.Failed, e.Message);
        }
        cancellation?.Attach(process);
        var feeding = Task.Run(() =>
        {
            try
            {
                if (input is not null)
                {
                    process.StandardInput.BaseStream.Write(input);
                }
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // Git ended without reading: its error says why.
            }
        });
        // Both pipes are drained at once, or a chatty one would block git.
        var output = new MemoryStream();
        var reading = process.StandardOutput.BaseStream.CopyToAsync(output);
        var errors = process.StandardError.ReadToEndAsync();
        // A repository on a disk that stopped answering must not hold a thread for ever.
        if (!process.WaitForExit(timeout ?? Timeout))
        {
            GitCancellation.Stop(process);
        }
        try
        {
            Task.WaitAll([reading, errors, feeding], TimeSpan.FromSeconds(10));
        }
        catch (AggregateException)
        {
            // A pipe closed by the end of git: what was read is kept.
        }
        process.WaitForExit();
        if (cancellation?.IsCancelled == true)
        {
            throw new GitException(GitErrorKind.Cancelled);
        }
        return new ToolResult(process.ExitCode, output.ToArray(), errors.IsCompletedSuccessfully ? errors.Result : "");
    }

    /// <summary>Runs a git command that must succeed; returns what it wrote.</summary>
    private static string Succeed(IReadOnlyList<string> arguments, string root, byte[]? input = null, TimeSpan? timeout = null)
    {
        var result = Run(arguments, root, input, timeout);
        if (result.Status != 0)
        {
            var said = result.Errors.Length == 0 ? result.Text : result.Errors;
            throw new GitException(GitErrorKind.Failed, said.Trim());
        }
        return result.Text;
    }

    private static GitException Failure(ToolResult result) => new(GitErrorKind.Failed, result.Errors.Trim());

    /// <summary>Paths handed to git on its standard input: as many as needed, and taken as they are, with no meaning given to <c>*</c> or <c>[</c>.</summary>
    private static void WithPaths(IReadOnlyList<string> command, IReadOnlyList<string> paths, string root, TimeSpan? timeout = null) =>
        Succeed(["--literal-pathspecs", .. command, "--pathspec-from-file=-", "--pathspec-file-nul"], root,
            Encoding.UTF8.GetBytes(string.Concat(paths.Select(p => p + "\0"))), timeout);

    /// <summary>Whether <paramref name="path"/> is one of <paramref name="chosen"/>, or inside one.</summary>
    private static bool IsAmong(string path, IEnumerable<string> chosen) =>
        chosen.Any(c => path == c || path.StartsWith(c + "/", StringComparison.Ordinal));

    /// <summary>A name or an address typed by the user, given to git as an argument: it must not be empty, nor read as an option.</summary>
    private static string Checked(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('-'))
        {
            throw new GitException(GitErrorKind.Failed, L("«%@» non è un nome valido.", trimmed));
        }
        return trimmed;
    }

    private static bool HasCommits(string root) => Run(["rev-parse", "--verify", "-q", "HEAD"], root).Status == 0;

    // Reading the state

    /// <summary>
    /// The state of the repository whose working tree is at <paramref name="root"/>.
    /// Reads only: git is told not to refresh the index on disk, so this
    /// never gets in the way of a git command running elsewhere.
    /// </summary>
    public static GitStatus Status(string root)
    {
        var result = Run(["status", "--porcelain=v2", "-z", "--branch", "--ignored=matching"], root);
        if (result.Status != 0)
        {
            throw Failure(result);
        }
        var status = ParseStatus(result.Output);
        status.Pending = Locate(root) is { } location ? PendingIn(location.GitDirectory) : null;
        return status;
    }

    /// <summary>What is halfway, from the files git leaves in its directory. A rebase comes first: it leaves those of the others too.</summary>
    private static GitPending? PendingIn(string gitDirectory)
    {
        foreach (var (mark, pending) in ((string, GitPending)[])[
            ("rebase-merge", GitPending.Rebase), ("rebase-apply/rebasing", GitPending.Rebase), ("MERGE_HEAD", GitPending.Merge),
            ("CHERRY_PICK_HEAD", GitPending.CherryPick), ("REVERT_HEAD", GitPending.Revert)])
        {
            if (System.IO.Path.Exists(FullPath(gitDirectory, mark)))
            {
                return pending;
            }
        }
        return null;
    }

    /// <summary>Reads the output of <c>git status --porcelain=v2 -z --branch</c>.</summary>
    internal static GitStatus ParseStatus(byte[] data)
    {
        var status = new GitStatus();
        var records = new Queue<string>(Encoding.UTF8.GetString(data).Split('\0', StringSplitOptions.RemoveEmptyEntries));

        // The fields of a record: count words, then a path that may itself contain spaces.
        static string[]? Fields(string record, int count)
        {
            var parts = record.Split(' ', count + 1);
            return parts.Length == count + 1 ? parts : null;
        }
        static GitChange? Change(char letter) => Enum.IsDefined((GitChange)letter) ? (GitChange)letter : null;
        static GitEntryState? Changes(string pair)
        {
            if (pair.Length != 2)
            {
                return null;
            }
            var staged = Change(pair[0]);
            var unstaged = Change(pair[1]);
            return staged is null && unstaged is null ? null : GitEntryState.Changed(staged, unstaged);
        }
        void Whole(string record, GitEntryState state)
        {
            var path = record.Length > 2 ? record[2..] : "";
            var isDirectory = path.EndsWith('/');
            status.Entries.Add(new GitEntry(isDirectory ? path[..^1] : path, state, isDirectory));
        }

        while (records.TryDequeue(out var record))
        {
            switch (record[0])
            {
                case '#':
                    var words = record.Length > 2 ? record[2..].Split(' ', 2) : [];
                    if (words.Length != 2)
                    {
                        continue;
                    }
                    var value = words[1];
                    switch (words[0])
                    {
                        case "branch.oid":
                            status.Commit = value == "(initial)" ? null : value;
                            break;
                        case "branch.head":
                            status.Branch = value == "(detached)" ? null : value;
                            break;
                        case "branch.upstream":
                            status.Upstream = value;
                            break;
                        case "branch.ab":
                            foreach (var word in value.Split(' '))
                            {
                                if (word.StartsWith('+'))
                                {
                                    status.Ahead = int.TryParse(word[1..], CultureInfo.InvariantCulture, out var ahead) ? ahead : 0;
                                }
                                if (word.StartsWith('-'))
                                {
                                    status.Behind = int.TryParse(word[1..], CultureInfo.InvariantCulture, out var behind) ? behind : 0;
                                }
                            }
                            break;
                    }
                    break;
                case '1':
                    // 1 XY sub mH mI mW hH hI path
                    if (Fields(record, 8) is { } one && Changes(one[1]) is { } state)
                    {
                        status.Entries.Add(new GitEntry(one[8], state));
                    }
                    break;
                case '2':
                    // 2 XY sub mH mI mW hH hI Xscore path, then the old path as a record of its own.
                    records.TryDequeue(out var original);
                    if (Fields(record, 9) is { } two && Changes(two[1]) is { } moved)
                    {
                        status.Entries.Add(new GitEntry(two[9], moved, OriginalPath: original));
                    }
                    break;
                case 'u':
                    // u XY sub m1 m2 m3 mW h1 h2 h3 path
                    if (Fields(record, 10) is { } conflict)
                    {
                        status.Entries.Add(new GitEntry(conflict[10], GitEntryState.Conflicted));
                    }
                    break;
                case '?':
                    Whole(record, GitEntryState.Untracked);
                    break;
                case '!':
                    Whole(record, GitEntryState.Ignored);
                    break;
            }
        }
        return status;
    }

    /// <summary>
    /// The files git sees in <paramref name="folder"/> (inside the working
    /// tree of <paramref name="root"/>): committed or new, not those it
    /// ignores. Paths are full. Bifora's <c>Git.listFiles</c>.
    /// </summary>
    public static IReadOnlyList<string> ListFiles(string folder, string root)
    {
        var relative = RelativePath(folder, root);
        var pathspec = string.IsNullOrEmpty(relative) ? "." : relative;
        var result = Run(["--literal-pathspecs", "ls-files", "--cached", "--others", "--exclude-standard", "-z", "--", pathspec], root);
        if (result.Status != 0)
        {
            throw Failure(result);
        }
        // A file deleted but not yet committed is still in the index.
        return result.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(path => FullPath(root, path))
            .Where(path => FileNode.Of(path) is not null)
            .ToList();
    }

    /// <summary>
    /// The files git sees in a folder, for Search in Files, under the path of
    /// the folder; null outside a repository, in a folder a link leads to out
    /// of it, or without git.
    /// </summary>
    public static IReadOnlyList<string>? RepositoryFiles(string folder)
    {
        if (RootOf(folder) is not { } root)
        {
            return null;
        }
        // Through a link, the folder may be elsewhere than its path says.
        var real = TransferPlan.RealPath(folder);
        var realRoot = TransferPlan.RealPath(root);
        if (!Paths.Same(real, realRoot) && !Paths.IsInside(real, realRoot))
        {
            return null;
        }
        try
        {
            var files = ListFiles(real, realRoot);
            return Paths.Same(real, folder) ? files : files.Select(f => FullPath(folder, RelativePath(f, real) ?? f)).ToList();
        }
        catch (GitException)
        {
            return null;
        }
    }

    /// <summary>
    /// True when git keeps files inside <paramref name="folder"/>: then it is
    /// not only made by a tool, and Clean Up leaves it alone; so it does in a
    /// repository that is not trusted, where git cannot be asked. Bifora's
    /// <c>BuildFolders.holdsTrackedFiles</c>.
    /// </summary>
    public static bool HoldsTrackedFiles(string folder)
    {
        if (!IsAvailable || Paths.Parent(folder) is not { } parent || Locate(parent)?.Root is not { } root
            || RelativePath(folder, root) is not { Length: > 0 } relative)
        {
            return false;
        }
        try
        {
            var result = Run(["--literal-pathspecs", "ls-files", "--cached", "-z", "--", relative], root);
            return result.Status == 0 && result.Output.Length > 0;
        }
        catch (GitException e)
        {
            return e.Kind == GitErrorKind.Untrusted;
        }
    }

    // Changing the index

    /// <summary>
    /// Adds to the index what has changed in <paramref name="paths"/> (from
    /// the root; a folder stands for everything inside): new files,
    /// modifications and deletions. Git refuses paths it ignores.
    /// </summary>
    public static void Stage(IReadOnlyList<string> paths, string root)
    {
        if (paths.Count == 0)
        {
            return;
        }
        RefuseConflictMarkers(ConflictedPaths(root).Where(file => IsAmong(file, paths)), root);
        WithPaths(["add", "-A"], paths, root);
    }

    /// <summary>The files a merge left in conflict, by path from the root.</summary>
    private static string[] ConflictedPaths(string root) =>
        Succeed(["diff", "--name-only", "--diff-filter=U", "-z"], root).Split('\0', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Staging a file in conflict tells git that it is resolved: throws,
    /// naming them, when some of <paramref name="paths"/> still hold the
    /// markers git wrote.
    /// </summary>
    public static void RefuseConflictMarkers(IEnumerable<string> paths, string root)
    {
        var open = paths.Where(path => HoldsConflictMarkers(FullPath(root, path))).ToList();
        if (open.Count == 0)
        {
            return;
        }
        var names = string.Join('\n', open.Take(8)) + (open.Count > 8 ? "\n" + L("… e altri %d", open.Count - 8) : "");
        throw new GitException(GitErrorKind.Failed,
            L("Ci sono ancora segni di conflitto in:\n%@\n\nRisolvi prima i conflitti, con Git → Risolvi conflitto… o nell'editor.", names));
    }

    private static bool HoldsConflictMarkers(string file)
    {
        try
        {
            // As bytes: the file may be in any encoding.
            var content = File.ReadAllBytes(file).AsSpan();
            return content.StartsWith("<<<<<<< "u8) || content.StartsWith(">>>>>>> "u8)
                || content.IndexOf("\n<<<<<<< "u8) >= 0 || content.IndexOf("\n>>>>>>> "u8) >= 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Deleted on one side, or a folder: nothing to look into.
            return false;
        }
    }

    /// <summary>Adds every change of the working tree to the index.</summary>
    public static void StageAll(string root)
    {
        RefuseConflictMarkers(ConflictedPaths(root), root);
        Succeed(["add", "-A"], root);
    }

    /// <summary>Takes the changes of <paramref name="paths"/> back out of the index; the files stay as they are. Git refuses paths it does not know.</summary>
    public static void Unstage(IReadOnlyList<string> paths, string root)
    {
        if (paths.Count == 0)
        {
            return;
        }
        // Before the first commit there is no HEAD to restore from.
        WithPaths(HasCommits(root) ? ["restore", "--staged"] : ["rm", "--cached", "-r", "-q"], paths, root);
    }

    /// <summary>
    /// Makes git forget <paramref name="paths"/> (a folder stands for what is
    /// inside) and leaves the files on disk: the next commit removes them
    /// from the repository. Git refuses one whose staged content is nowhere else.
    /// </summary>
    public static void Untrack(IReadOnlyList<string> paths, string root)
    {
        if (paths.Count > 0)
        {
            WithPaths(["rm", "--cached", "-r", "-q"], paths, root);
        }
    }

    /// <summary>
    /// Commits what is in the index. Returns the short name of the new
    /// commit. Hooks run as from the command line, and what they print is the
    /// error when one of them refuses the commit. With <paramref name="amend"/>
    /// the new commit takes the place of the last one.
    /// </summary>
    public static string Commit(string message, string root, bool amend = false)
    {
        Succeed(["commit", "-q", .. amend ? (string[])["--amend"] : [], "-m", message], root, timeout: CommitTimeout);
        return Succeed(["rev-parse", "--short", "HEAD"], root).Trim();
    }

    /// <summary>The whole message of the last commit, and whether a branch of a remote already has it.</summary>
    public static (string Message, bool IsOnRemote) LastCommit(string root) =>
        (Succeed(["log", "-1", "--format=%B"], root).Trim(),
            Succeed(["for-each-ref", "--count=1", "--contains", "HEAD", "refs/remotes"], root).Length > 0);

    // Discarding changes

    /// <summary>
    /// What discarding the changes of <paramref name="paths"/> (a folder
    /// stands for what is inside) does: <c>Restored</c> go back to the last
    /// commit, <c>Removed</c> are untracked and leave the folder. Files in
    /// conflict are left out, as are folders that take the place of a file,
    /// submodules among them.
    /// </summary>
    public static (IReadOnlyList<GitEntry> Restored, IReadOnlyList<string> Removed) Discardable(
        IReadOnlyList<string> paths, GitStatus status, string root)
    {
        var restored = new List<GitEntry>();
        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in status.Entries)
        {
            var chosen = IsAmong(entry.Path, paths);
            if (entry.State.Kind == GitStateKind.Changed && chosen && FileNode.Of(FullPath(root, entry.Path))?.Kind != NodeKind.Directory)
            {
                restored.Add(entry);
            }
            else if (entry.State.Kind == GitStateKind.Untracked)
            {
                if (chosen)
                {
                    removed.Add(entry.Path);
                }
                else if (entry.IsDirectory)
                {
                    // Something inside a folder git does not look into.
                    removed.UnionWith(paths.Where(p => p.StartsWith(entry.Path + "/", StringComparison.Ordinal)));
                }
            }
        }
        // What is inside a folder that goes, goes with it.
        return (restored, removed.Where(p => !removed.Any(other => p.StartsWith(other + "/", StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// Takes <paramref name="paths"/> back to the last commit, staged changes
    /// included, and untracked ones away. The files as they are go to the
    /// trash first, with <paramref name="trash"/>; if git then fails, or one
    /// cannot go there, those it was to write are put back.
    /// </summary>
    /// <remarks>
    /// Windows does not say where a file is in its Recycle Bin, so what may
    /// have to come back is copied aside first; untracked files, which git
    /// does not write, go once it has succeeded.
    /// </remarks>
    public static void Discard(IReadOnlyList<string> paths, string root, Action<string> trash)
    {
        var (restored, removed) = Discardable(paths, Status(root), root);
        // A folder or a file in the way of one that comes back goes before it.
        var inTheWay = removed.Where(r => restored.Any(e => e.Path.StartsWith(r + "/", StringComparison.Ordinal)
            || e.OriginalPath?.StartsWith(r + "/", StringComparison.Ordinal) == true)).ToList();
        // A deleted file has nothing to save.
        var first = restored.Select(e => e.Path).Concat(inTheWay).Select(p => FullPath(root, p)).Where(p => FileNode.Of(p) is not null).ToList();
        var aside = Directory.CreateTempSubdirectory("Trifora-discard-").FullName;
        try
        {
            string Saved(int index) => System.IO.Path.Join(aside, index.ToString(CultureInfo.InvariantCulture));
            CopyAll(first.Select((path, index) => new TransferPair(path, Saved(index))).ToList());
            try
            {
                first.ForEach(trash);
                if (restored.Count > 0)
                {
                    // A renamed file comes back under its old name.
                    WithPaths(["restore", "--source=HEAD", "--staged", "--worktree"],
                        restored.SelectMany(e => e.OriginalPath is { } original ? (string[])[e.Path, original] : [e.Path]).ToList(), root, CommitTimeout);
                }
            }
            catch
            {
                CopyAll(first.Select((path, index) => new TransferPair(Saved(index), path)).Where(p => FileNode.Of(p.Destination) is null).ToList());
                throw;
            }
        }
        finally
        {
            FileOperation.DeleteItem(aside);
        }
        foreach (var path in removed.Except(inTheWay))
        {
            trash(FullPath(root, path));
        }
    }

    /// <summary>Copies files, links and folders, or throws the first error.</summary>
    private static void CopyAll(IReadOnlyList<TransferPair> pairs)
    {
        if (FileOperation.Copy(pairs).Run().Failures is [var failure, ..])
        {
            throw new IOException(failure.Message);
        }
    }

    // Going on with what stopped halfway, or abandoning it

    /// <summary>The git command that goes on with it and abandons it.</summary>
    public static string CommandOf(GitPending pending) => pending switch
    {
        GitPending.Merge => "merge",
        GitPending.Rebase => "rebase",
        GitPending.CherryPick => "cherry-pick",
        _ => "revert",
    };

    /// <summary>Goes on with a rebase, cherry-pick or revert whose conflicts are resolved. It may stop again at the next commit.</summary>
    public static GitReport Resume(GitPending pending, string root, GitCancellation? cancellation = null) =>
        Report([CommandOf(pending), "--continue"], root, cancellation);

    /// <summary>Goes back to how things were before it began.</summary>
    public static void Abort(GitPending pending, string root) => Succeed([CommandOf(pending), "--abort"], root, timeout: CommitTimeout);

    /// <summary>Merges a branch into what is checked out. It stops on a conflict.</summary>
    public static GitReport Merge(string branch, string root, GitCancellation? cancellation = null) =>
        Report(["merge", "--no-edit", Checked(branch)], root, cancellation);

    /// <summary>
    /// Makes on the branch checked out a commit with the changes of
    /// <paramref name="commit"/> (<see cref="GitPending.CherryPick"/>), or one
    /// that undoes them (<see cref="GitPending.Revert"/>).
    /// </summary>
    public static GitReport Replay(GitPending kind, string commit, string root, GitCancellation? cancellation = null)
    {
        var before = Status(root).Pending;
        var report = Report([CommandOf(kind), .. kind == GitPending.Revert ? (string[])["--no-edit"] : [], commit], root, cancellation);
        // Changes that are already there leave nothing to commit, and git
        // waiting for an empty commit: what it said is enough.
        if (!report.Succeeded && before is null && Status(root).Pending == kind && ConflictedPaths(root).Length == 0
            && Run(["diff", "--cached", "--quiet"], root).Status == 0)
        {
            Abort(kind, root);
        }
        return report;
    }

    // Differences

    /// <summary>The changes of <paramref name="paths"/> (all of them when empty) as a patch: those in the index when <paramref name="staged"/>, otherwise those not yet added to it.</summary>
    public static string Diff(IReadOnlyList<string> paths, bool staged, string root)
    {
        List<string> arguments = ["--literal-pathspecs", "diff", "--no-color", "--no-ext-diff"];
        if (staged)
        {
            arguments.Add("--cached");
        }
        return Succeed([.. arguments, "--", .. paths], root);
    }

    /// <summary>An untracked file as a patch that adds it.</summary>
    public static string DiffOfUntracked(string path, string root)
    {
        // Comparing with nothing "fails" with 1, as diff does when files differ.
        var result = Run(["diff", "--no-color", "--no-ext-diff", "--no-index", "--", "/dev/null", path], root);
        if (result.Status is not (0 or 1))
        {
            throw Failure(result);
        }
        return result.Text;
    }

    // Making a repository

    /// <summary>
    /// Makes <paramref name="directory"/> a repository. Its first branch is
    /// the one the user's configuration names, or <c>main</c>. With
    /// <paramref name="ignoringSystemFiles"/> a <c>.gitignore</c> that leaves
    /// out the files the system leaves around (<c>.DS_Store</c>,
    /// <c>Thumbs.db</c>) is added, unless the directory has one already.
    /// </summary>
    public static void Initialize(string directory, bool ignoringSystemFiles = false)
    {
        List<string> arguments = ["init", "-q"];
        if (Run(["config", "--get", "init.defaultBranch"], directory).Status != 0)
        {
            arguments.AddRange(["-b", "main"]);
        }
        Succeed(arguments, directory);
        var ignore = System.IO.Path.Combine(directory, ".gitignore");
        if (ignoringSystemFiles && !File.Exists(ignore))
        {
            File.WriteAllText(ignore, SystemFilesIgnored);
        }
    }

    /// <summary>What a new repository ignores: the files the system of this computer leaves in folders.</summary>
    public static string SystemFilesIgnored =>
        OperatingSystem.IsMacOS() ? ".DS_Store\n" : OperatingSystem.IsWindows() ? "Thumbs.db\ndesktop.ini\n" : ".directory\n";

    /// <summary>The folder <c>git clone</c> would make for an address: its last part, without <c>.git</c>. <c>git@host:me/project.git</c> gives <c>project</c>.</summary>
    public static string CloneName(string address)
    {
        var text = address.Trim();
        text = text.TrimEnd('/');
        foreach (var suffix in (string[])["/.git", ".git", ".bundle"])
        {
            if (text.EndsWith(suffix, StringComparison.Ordinal))
            {
                text = text[..^suffix.Length];
                break;
            }
        }
        text = text.TrimEnd('/');
        var name = text.Split('/', ':').LastOrDefault(p => p.Length > 0) ?? "";
        return name is "" or "." or ".." ? "repository" : name;
    }

    /// <summary>Copies the repository at <paramref name="address"/> into a new folder <paramref name="name"/> of <paramref name="directory"/>. Git removes what it had made if it fails or is stopped.</summary>
    public static GitReport Clone(string address, string directory, string name, GitCancellation? cancellation = null)
    {
        var folder = Checked(name);
        if (folder.Contains('/') || folder.Contains(System.IO.Path.DirectorySeparatorChar))
        {
            throw new GitException(GitErrorKind.Failed, L("«%@» non è un nome valido.", folder));
        }
        return Report(["clone", "--", Checked(address), folder], directory, cancellation);
    }

    // Remotes

    public static IReadOnlyList<GitRemote> Remotes(string root) => ParseRemotes(Succeed(["remote", "-v"], root));

    /// <summary>Reads the output of <c>git remote -v</c>: <c>name TAB url (fetch)</c>.</summary>
    internal static IReadOnlyList<GitRemote> ParseRemotes(string text)
    {
        var names = new List<string>();
        var fetch = new Dictionary<string, string>();
        var push = new Dictionary<string, string>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')))
        {
            var parts = line.Split('\t', 2);
            if (parts.Length != 2)
            {
                continue;
            }
            var name = parts[0];
            if (!names.Contains(name))
            {
                names.Add(name);
            }
            if (parts[1].EndsWith(" (fetch)", StringComparison.Ordinal))
            {
                fetch[name] = parts[1][..^8];
            }
            if (parts[1].EndsWith(" (push)", StringComparison.Ordinal))
            {
                push[name] = parts[1][..^7];
            }
        }
        return names.Select(name =>
        {
            var url = fetch.GetValueOrDefault(name) ?? push.GetValueOrDefault(name) ?? "";
            var pushUrl = push.GetValueOrDefault(name);
            return new GitRemote(name, url, pushUrl == url ? null : pushUrl);
        }).ToList();
    }

    public static void AddRemote(string name, string url, string root) => Succeed(["remote", "add", Checked(name), Checked(url)], root);

    public static void SetRemoteUrl(string name, string url, string root) => Succeed(["remote", "set-url", Checked(name), Checked(url)], root);

    public static void RemoveRemote(string name, string root) => Succeed(["remote", "remove", Checked(name)], root);

    /// <summary>Runs a command whose words are worth showing: git reports what it fetched or pushed on its error output even when all went well.</summary>
    private static GitReport Report(IReadOnlyList<string> arguments, string root, GitCancellation? cancellation)
    {
        var result = Run(arguments, root, timeout: NetworkTimeout, cancellation: cancellation);
        var text = (result.Text + result.Errors).Trim();
        return new GitReport(string.Join(' ', ["git", .. arguments]), text, result.Status == 0);
    }

    /// <summary>Brings what every remote has, without touching the working tree.</summary>
    public static GitReport Fetch(string root, GitCancellation? cancellation = null) => Report(["fetch", "--all"], root, cancellation);

    /// <summary>Fetches and brings the branch checked out up to date, the way the user's configuration says.</summary>
    public static GitReport Pull(string root, GitCancellation? cancellation = null) => Report(["pull", "--no-edit"], root, cancellation);

    /// <summary>
    /// Sends the branch checked out to the remote branch it follows. A branch
    /// that follows none is sent to <c>origin</c>, or to the only remote
    /// there is, and follows it from then on.
    /// </summary>
    public static GitReport Push(string root, GitCancellation? cancellation = null)
    {
        if (Run(["rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}"], root).Status == 0)
        {
            return Report(["push"], root, cancellation);
        }
        var branch = Succeed(["symbolic-ref", "--short", "-q", "HEAD"], root).Trim();
        var remote = DefaultRemote(root, L("Il branch non segue un branch remoto e i remote sono più di uno: invialo la prima volta dalla riga di comando."));
        return Report(["push", "-u", remote, branch], root, cancellation);
    }

    /// <summary>Where to send what follows no remote: <c>origin</c>, or the only remote there is. With <paramref name="several"/> and none of that name, that is the error.</summary>
    private static string DefaultRemote(string root, string several)
    {
        var names = Remotes(root).Select(r => r.Name).ToList();
        return names.Contains("origin") ? "origin"
            : names.Count == 1 ? names[0]
            : throw new GitException(GitErrorKind.Failed, names.Count == 0 ? L("Il repository non ha un remote a cui inviare.") : several);
    }

    // Branches

    /// <summary>Local branches, then those of the remotes; the pointers of the remotes to their default branch (<c>origin/HEAD</c>) are left out.</summary>
    public static IReadOnlyList<GitBranch> Branches(string root)
    {
        var format = string.Join("%09", "%(refname)", "%(HEAD)", "%(upstream:short)", "%(symref)");
        var text = Succeed(["for-each-ref", "--format=" + format, "refs/heads", "refs/remotes"], root);
        var branches = new List<GitBranch>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')))
        {
            var fields = line.Split('\t');
            if (fields.Length != 4 || fields[3].Length > 0)
            {
                continue;
            }
            var reference = fields[0];
            var isRemote = reference.StartsWith("refs/remotes/", StringComparison.Ordinal);
            if (!isRemote && !reference.StartsWith("refs/heads/", StringComparison.Ordinal))
            {
                continue;
            }
            branches.Add(new GitBranch(reference[(isRemote ? 13 : 11)..], isRemote, fields[1] == "*", fields[2].Length == 0 ? null : fields[2]));
        }
        return branches;
    }

    /// <summary>Checks out a local branch. Git refuses when changes not committed would be lost.</summary>
    public static void SwitchBranch(string name, string root) => Succeed(["switch", Checked(name)], root);

    /// <summary>Makes a local branch that follows a branch of a remote (<c>origin/topic</c> becomes <c>topic</c>) and checks it out.</summary>
    public static void TrackBranch(string remoteBranch, string root) => Succeed(["switch", "--track", Checked(remoteBranch)], root);

    /// <summary>Makes a branch from <paramref name="commit"/>, or from the one checked out, and switches to it.</summary>
    public static void CreateBranch(string name, string root, string? commit = null) =>
        Succeed(["switch", "-c", Checked(name), .. commit is null ? (string[])[] : [commit]], root);

    /// <summary>Deletes a local branch. Without <paramref name="force"/> git refuses one whose commits are nowhere else; <see cref="IsUnmerged"/> tells that refusal apart.</summary>
    public static void DeleteBranch(string name, string root, bool force = false) => Succeed(["branch", force ? "-D" : "-d", Checked(name)], root);

    /// <summary>True for the error of <see cref="DeleteBranch"/> on a branch not merged.</summary>
    public static bool IsUnmerged(Exception error) =>
        error is GitException { Kind: GitErrorKind.Failed } git && git.Said.Contains("not fully merged", StringComparison.Ordinal);

    // Tags

    /// <summary>The tags, newest first.</summary>
    public static IReadOnlyList<GitTag> Tags(string root) =>
        Succeed(["for-each-ref", "--sort=-creatordate", "--format=%(refname:strip=2)%09%(creatordate:unix)", "refs/tags"], root)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r').Split('\t'))
            .Select(fields => new GitTag(fields[0], DateTimeOffset.FromUnixTimeSeconds(
                fields.Length > 1 && long.TryParse(fields[1], CultureInfo.InvariantCulture, out var seconds) ? seconds : 0)))
            .ToList();

    /// <summary>Gives a name to <paramref name="commit"/>, or to the one checked out. With a message the tag keeps it, with who made it and when.</summary>
    public static void CreateTag(string name, string message, string root, string? commit = null)
    {
        var trimmed = message.Trim();
        Succeed(["tag", .. trimmed.Length == 0 ? (string[])[] : ["-a", "-m", trimmed], Checked(name), .. commit is null ? (string[])[] : [commit]], root);
    }

    /// <summary>Deletes a tag of this repository, not those of the remotes.</summary>
    public static void DeleteTag(string name, string root) => Succeed(["tag", "-d", Checked(name)], root);

    /// <summary>Sends a tag to <c>origin</c>, or to the only remote there is.</summary>
    public static GitReport PushTag(string name, string root, GitCancellation? cancellation = null)
    {
        var remote = DefaultRemote(root, L("I remote sono più di uno e nessuno si chiama origin: invia il tag dalla riga di comando."));
        return Report(["push", remote, "refs/tags/" + Checked(name)], root, cancellation);
    }

    // Working trees

    /// <summary>The working trees of the repository, the main one first.</summary>
    public static IReadOnlyList<GitWorktree> Worktrees(string root) => ParseWorktrees(Succeed(["worktree", "list", "--porcelain"], root));

    /// <summary>Reads <c>git worktree list --porcelain</c>: one block of lines for each working tree, blocks separated by an empty line.</summary>
    internal static IReadOnlyList<GitWorktree> ParseWorktrees(string text)
    {
        var trees = new List<GitWorktree>();
        foreach (var block in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split("\n\n"))
        {
            string? path = null, head = null, branch = null;
            bool bare = false, locked = false, prunable = false;
            foreach (var line in block.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split(' ', 2);
                var value = parts.Length > 1 ? parts[1] : "";
                switch (parts[0])
                {
                    case "worktree":
                        path = value;
                        break;
                    case "HEAD":
                        head = value;
                        break;
                    case "branch":
                        branch = value.StartsWith("refs/heads/", StringComparison.Ordinal) ? value[11..] : value;
                        break;
                    case "bare":
                        bare = true;
                        break;
                    case "locked":
                        locked = true;
                        break;
                    case "prunable":
                        prunable = true;
                        break;
                }
            }
            if (path is not null)
            {
                // Git writes "C:/…" on Windows: the system's separators.
                var native = System.IO.Path.DirectorySeparatorChar == '/' ? path : path.Replace('/', System.IO.Path.DirectorySeparatorChar);
                trees.Add(new GitWorktree(native, head, branch, trees.Count == 0, bare, locked, prunable));
            }
        }
        return trees;
    }

    /// <summary>
    /// Adds a working tree in <paramref name="path"/> with <paramref name="branch"/>
    /// checked out: a new branch from the commit checked out here when
    /// <paramref name="createBranch"/>, else a branch not checked out anywhere yet.
    /// </summary>
    public static void AddWorktree(string path, string branch, bool createBranch, string root)
    {
        var name = Checked(branch);
        Succeed(createBranch ? ["worktree", "add", "-b", name, "--", path] : ["worktree", "add", "--", path, name], root);
    }

    /// <summary>Removes a working tree and its folder. Without <paramref name="force"/> git refuses one with changes; <see cref="IsDirtyWorktree"/> tells that refusal apart.</summary>
    public static void RemoveWorktree(string path, string root, bool force = false) =>
        Succeed(["worktree", "remove", .. force ? (string[])["--force"] : [], "--", path], root);

    /// <summary>True for the error of <see cref="RemoveWorktree"/> on a working tree with changes.</summary>
    public static bool IsDirtyWorktree(Exception error) =>
        error is GitException { Kind: GitErrorKind.Failed } git
        && (git.Said.Contains("modified or untracked files", StringComparison.Ordinal) || git.Said.Contains("use --force", StringComparison.Ordinal));

    /// <summary>Forgets the working trees whose folder is gone.</summary>
    public static void PruneWorktrees(string root) => Succeed(["worktree", "prune"], root);

    /// <summary>Where a new working tree for <paramref name="branch"/> goes by default: beside the repository, named after it and the branch (<c>Bifora-topic</c>).</summary>
    public static string SuggestedWorktreePath(string branch, string root)
    {
        var safe = new string(branch.Select(c => c is '/' or ':' or ' ' or '\\' ? '-' : c).ToArray());
        var standard = Paths.Standardize(root);
        return System.IO.Path.Join(System.IO.Path.GetDirectoryName(standard) ?? standard, Paths.LastComponent(standard) + "-" + safe);
    }

    // Stash

    public static IReadOnlyList<GitStash> Stashes(string root)
    {
        var text = Succeed(["stash", "list", "-z", "--format=%gd%x1f%gs%x1f%at"], root);
        var stashes = new List<GitStash>();
        foreach (var record in text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\x1f', 3);
            if (fields.Length == 3 && long.TryParse(fields[2], CultureInfo.InvariantCulture, out var seconds))
            {
                stashes.Add(new GitStash(fields[0], fields[1], DateTimeOffset.FromUnixTimeSeconds(seconds)));
            }
        }
        return stashes;
    }

    /// <summary>Puts every change aside, new files included, and leaves the working tree as the last commit.</summary>
    public static void Stash(string message, string root)
    {
        List<string> arguments = ["stash", "push", "--include-untracked"];
        var trimmed = message.Trim();
        if (trimmed.Length > 0)
        {
            arguments.AddRange(["-m", trimmed]);
        }
        Succeed(arguments, root);
    }

    /// <summary>
    /// Puts aside only the changes of <paramref name="paths"/> (a folder
    /// stands for what is inside); what is staged elsewhere stays staged.
    /// </summary>
    /// <remarks>
    /// Git alone would copy into the stash everything staged, whatever the
    /// paths, and stop halfway on a staged deletion or rename: the index is
    /// emptied of changes first, and put back as it was after.
    /// </remarks>
    public static void Stash(IReadOnlyList<string> paths, string message, string root)
    {
        var (restored, removed) = Discardable(paths, Status(root), root);
        var tracked = restored.SelectMany(e => e.OriginalPath is { } original ? (string[])[e.Path, original] : [e.Path]).ToList();
        if (tracked.Count + removed.Count == 0)
        {
            throw new GitException(GitErrorKind.Failed, L("Non ci sono modifiche da mettere da parte."));
        }
        var index = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, Succeed(["rev-parse", "--git-path", "index"], root).TrimEnd('\r', '\n')));
        var saved = File.ReadAllBytes(index);
        string Latest() => Run(["rev-parse", "-q", "--verify", "refs/stash"], root).Text;
        var before = Latest();
        try
        {
            Succeed(["restore", "--staged", "."], root);
            var trimmed = message.Trim();
            WithPaths(["stash", "push", "--include-untracked", .. trimmed.Length > 0 ? (string[])["-m", trimmed] : []],
                [.. tracked, .. removed], root, CommitTimeout);
            // Git is content with nothing to do, as when only the index differs.
            if (Latest() == before)
            {
                throw new GitException(GitErrorKind.Failed, L("Non ci sono modifiche da mettere da parte."));
            }
        }
        finally
        {
            // Written beside and renamed: never half an index.
            var partial = index + ".trifora";
            File.WriteAllBytes(partial, saved);
            File.Move(partial, index, overwrite: true);
        }
        Unstage(tracked, root);
    }

    /// <summary>Brings the changes of a stash back. With <paramref name="keep"/> the stash stays; otherwise it is dropped, unless bringing it back met a conflict.</summary>
    public static void ApplyStash(string name, bool keep, string root) => Succeed(["stash", keep ? "apply" : "pop", Checked(name)], root);

    /// <summary>Throws a stash away, with the changes in it.</summary>
    public static void DropStash(string name, string root) => Succeed(["stash", "drop", Checked(name)], root);

    /// <summary>The changes of a stash as a patch.</summary>
    public static string ShowStash(string name, string root) =>
        Succeed(["stash", "show", "-p", "--include-untracked", "--no-color", "--no-ext-diff", Checked(name)], root);

    // History

    private const string LogFormat = "%H%x1f%h%x1f%an%x1f%at%x1f%D%x1f%s";

    /// <summary>
    /// The commits that lead to <paramref name="of"/> (a branch, a tag), or
    /// to what is checked out, newest first, <paramref name="limit"/> at most. With <paramref name="paths"/> only
    /// those that touched them; <paramref name="follow"/> goes on through
    /// the renames of a single file.
    /// </summary>
    public static IReadOnlyList<GitCommit> Log(string root, int limit, IReadOnlyList<string>? paths = null, bool follow = false, string? of = null)
    {
        paths ??= [];
        List<string> arguments = ["--literal-pathspecs", "log", "-z", "--format=" + LogFormat, "-n", limit.ToString(CultureInfo.InvariantCulture)];
        if (follow && paths.Count == 1)
        {
            arguments.Add("--follow");
        }
        if (of is not null)
        {
            arguments.Add(Checked(of));
        }
        var result = Run([.. arguments, "--", .. paths], root);
        if (result.Status != 0)
        {
            // A repository with no commits has no history: not an error.
            if (of is null && !HasCommits(root))
            {
                return [];
            }
            throw Failure(result);
        }
        return ParseLog(result.Output);
    }

    /// <summary>The commit a name stands for: a branch, a tag, <c>HEAD~3</c>, a hash.</summary>
    public static GitCommit CommitNamed(string reference, string root)
    {
        var result = Run(["log", "-1", "-z", "--format=" + LogFormat, reference, "--"], root);
        if (result.Status != 0 || ParseLog(result.Output) is not [var commit, ..])
        {
            throw new GitException(GitErrorKind.Failed, L("«%@» non è un branch, un tag o un commit di questo repository.", reference));
        }
        return commit;
    }

    /// <summary>
    /// What differs between <paramref name="reference"/> and the files as they
    /// are now, under <paramref name="folder"/> (a path of the repository,
    /// empty for all of it): files changed, added (also those git does not
    /// track yet) and removed.
    /// </summary>
    public static IReadOnlyList<(GitChange Change, string Path)> Changes(string reference, string folder, string root)
    {
        var pathspec = folder.Length == 0 ? "." : folder;
        var diff = Run(["--literal-pathspecs", "diff", "-z", "--name-status", "--no-renames", reference, "--", pathspec], root);
        if (diff.Status != 0)
        {
            throw Failure(diff);
        }
        var changes = new List<(GitChange Change, string Path)>();
        var fields = diff.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < fields.Length; i += 2)
        {
            var change = fields[i][0] switch
            {
                'A' => GitChange.Added,
                'D' => GitChange.Deleted,
                _ => GitChange.Modified,
            };
            changes.Add((change, fields[i + 1]));
        }
        var untracked = Run(["--literal-pathspecs", "ls-files", "-z", "--others", "--exclude-standard", "--", pathspec], root);
        if (untracked.Status == 0)
        {
            var known = changes.Select(c => c.Path).ToHashSet(StringComparer.Ordinal);
            foreach (var path in untracked.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                if (known.Add(path))
                {
                    changes.Add((GitChange.Added, path));
                }
            }
        }
        var culture = CultureInfo.CurrentCulture.CompareInfo;
        changes.Sort((a, b) => culture.Compare(a.Path, b.Path, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering));
        return changes;
    }

    /// <summary>A file as it is in <paramref name="reference"/>; null when it is not there.</summary>
    public static byte[]? Contents(string path, string reference, string root)
    {
        var result = Run(["show", reference + ":" + path], root);
        return result.Status == 0 ? result.Output : null;
    }

    /// <summary>Who last changed each line of a file, as it is on disk now.</summary>
    public static IReadOnlyList<GitBlameLine> Blame(string path, string root)
    {
        var result = Run(["blame", "--porcelain", "--", path], root);
        if (result.Status != 0)
        {
            throw Failure(result);
        }
        if (TextSniffer.IsBinary(result.Output.AsSpan(0, Math.Min(result.Output.Length, TextSniffer.SampleSize))))
        {
            throw new GitException(GitErrorKind.Failed, L("«%@» non è un file di testo.", System.IO.Path.GetFileName(path)));
        }
        return ParseBlame(result.Text);
    }

    /// <summary>
    /// Reads the output of <c>git blame --porcelain</c>: for each line of the
    /// file the hash, what git knows of the commit the first time it is
    /// named, then the line after a tab.
    /// </summary>
    internal static IReadOnlyList<GitBlameLine> ParseBlame(string text)
    {
        var lines = new List<GitBlameLine>();
        var commits = new Dictionary<string, GitCommit>();
        var fields = new Dictionary<string, string>();
        string? hash = null;
        foreach (var raw in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (hash is null)
            {
                hash = raw.Split(' ')[0];
            }
            else if (raw[0] != '\t')
            {
                if (raw.Split(' ', 2) is [var name, var value])
                {
                    fields[name] = value;
                }
            }
            else
            {
                if (!commits.ContainsKey(hash) && hash.Any(c => c != '0'))
                {
                    _ = long.TryParse(fields.GetValueOrDefault("author-time"), CultureInfo.InvariantCulture, out var seconds);
                    commits[hash] = new GitCommit(hash, hash[..Math.Min(8, hash.Length)], fields.GetValueOrDefault("summary") ?? "",
                        fields.GetValueOrDefault("author") ?? "", DateTimeOffset.FromUnixTimeSeconds(seconds), []);
                }
                lines.Add(new GitBlameLine(commits.GetValueOrDefault(hash), raw.EndsWith('\r') ? raw[1..^1] : raw[1..]));
                hash = null;
                fields.Clear();
            }
        }
        return lines;
    }

    // On the site of the remote

    /// <summary>
    /// The page of a repository on the site its remote is on, from the
    /// address git uses: <c>git@host:owner/name.git</c>, <c>ssh://</c>,
    /// <c>https://</c>. Null for a folder of a disk and for a host that is
    /// only a name in the configuration of ssh. A user name or a token in
    /// it is left out.
    /// </summary>
    internal static Uri? SiteOf(string address)
    {
        string scheme = "https", host, path;
        if (address.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
            {
                return null;
            }
            host = uri.Host;
            if (uri.Scheme is "http" or "https")
            {
                scheme = uri.Scheme;
                host = uri.IsDefaultPort ? host : host + ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
            }
            else if (uri.Scheme is not ("ssh" or "git" or "git+ssh" or "ssh+git") || !host.Contains('.'))
            {
                return null;
            }
            path = Uri.UnescapeDataString(uri.AbsolutePath);
        }
        else
        {
            // A slash before the colon makes it the path of a folder.
            var colon = address.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0 || address[..colon].Contains('/'))
            {
                return null;
            }
            host = address[..colon].Split('@')[^1];
            if (!host.Contains('.') || !host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-'))
            {
                return null;
            }
            path = address[(colon + 1)..];
        }
        path = path.Trim('/');
        path = path.EndsWith(".git", StringComparison.Ordinal) ? path[..^4] : path;
        return path.Length > 0 && Uri.TryCreate($"{scheme}://{host}/{Escaped(path)}", UriKind.Absolute, out var site) ? site : null;
    }

    private static string Escaped(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    /// <summary>The address of the page of a commit. Sites are told by their name: one that is none of those known is taken to be like GitHub.</summary>
    internal static string CommitPage(Uri site, string hash) =>
        site.AbsoluteUri + (IsGitLab(site) ? "/-/commit/" : IsBitbucket(site) ? "/commits/" : "/commit/") + hash;

    /// <summary>The address of the page of a file or folder in a branch or in a commit; an empty path is the root.</summary>
    internal static string FilesPage(Uri site, string reference, bool isBranch, string path, bool isFolder)
    {
        var kind = isFolder ? "tree" : "blob";
        return site.AbsoluteUri
            + (IsGitLab(site) ? $"/-/{kind}/" : IsBitbucket(site) ? "/src/" : IsGitea(site) ? (isBranch ? "/src/branch/" : "/src/commit/") : $"/{kind}/")
            + Escaped(reference) + (path.Length == 0 ? "" : "/" + Escaped(path));
    }

    // Uri gives the host in lower case.
    private static bool IsGitLab(Uri site) => site.Host.Contains("gitlab", StringComparison.Ordinal);

    private static bool IsBitbucket(Uri site) => site.Host == "bitbucket.org";

    private static bool IsGitea(Uri site) => ((string[])["codeberg", "gitea", "forgejo"]).Any(name => site.Host.Contains(name, StringComparison.Ordinal));

    /// <summary>
    /// Where a file or folder (empty for the whole repository), or a commit,
    /// is seen on the site of the remote: on the branch followed, or else in
    /// the commit checked out. An error when the remote does not have it, as
    /// far as the last fetch or push knows.
    /// </summary>
    public static string WebPage(string root, string path = "", string? commit = null)
    {
        var remotes = Remotes(root);
        if (remotes.Count == 0)
        {
            throw new GitException(GitErrorKind.Failed, L("Il repository non ha remote."));
        }
        Uri Site(GitRemote remote) => SiteOf(remote.Url)
            ?? throw new GitException(GitErrorKind.Failed, L("Il remote «%@» non è su un sito che si possa aprire.", remote.Name));
        // What is at the path in a reference: whether it is a folder, null when nothing is.
        bool? IsFolder(string reference)
        {
            if (path.Length == 0)
            {
                return Run(["rev-parse", "-q", "--verify", reference + "^{commit}"], root).Status == 0 ? true : null;
            }
            var entry = Run(["--literal-pathspecs", "ls-tree", reference, "--", path], root);
            return entry.Status != 0 || entry.Output.Length == 0 ? null
                : !entry.Text.StartsWith("100", StringComparison.Ordinal) && !entry.Text.StartsWith("120", StringComparison.Ordinal);
        }

        // The branch followed: the remote, the branch there, the one here that mirrors it.
        var head = Run(["symbolic-ref", "-q", "HEAD"], root);
        string[] followed = head.Status != 0 ? []
            : Succeed(["for-each-ref", "--format=%(upstream:remotename)%09%(upstream:remoteref)%09%(upstream)", head.Text.Trim()], root).TrimEnd('\r', '\n').Split('\t');
        const string Heads = "refs/heads/";
        if (commit is null && followed.Length == 3 && followed[1].StartsWith(Heads, StringComparison.Ordinal)
            && remotes.FirstOrDefault(r => r.Name == followed[0]) is { } upstream && IsFolder(followed[2]) is { } there)
        {
            return FilesPage(Site(upstream), followed[1][Heads.Length..], isBranch: true, path, there);
        }

        // Which remote has the commit: the one followed, origin, the others.
        var ordered = remotes.OrderBy(r => r.Name == followed.FirstOrDefault() ? 0 : r.Name == "origin" ? 1 : 2).ToList();
        var hash = commit ?? Run(["rev-parse", "-q", "--verify", "HEAD"], root).Text.Trim();
        if (hash.Length > 0 && (commit is null ? IsFolder(hash) : true) is { } folder
            && ordered.Find(r => Succeed(["for-each-ref", "--count=1", "--contains", hash, $"refs/remotes/{r.Name}/"], root).Length > 0) is { } holder)
        {
            return commit is null ? FilesPage(Site(holder), hash, isBranch: false, path, folder) : CommitPage(Site(holder), hash);
        }
        if (commit is not null || path.Length > 0)
        {
            throw new GitException(GitErrorKind.Failed, L("«%@» non è ancora sul remote: prima va inviato con Push.",
                commit is null ? System.IO.Path.GetFileName(path) : commit[..Math.Min(8, commit.Length)]));
        }
        return Site(ordered[0]).AbsoluteUri;
    }

    /// <summary>Reads the output of <c>git log -z</c> in <see cref="LogFormat"/>.</summary>
    internal static IReadOnlyList<GitCommit> ParseLog(byte[] data)
    {
        var commits = new List<GitCommit>();
        foreach (var record in Encoding.UTF8.GetString(data).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\x1f', 6);
            if (fields.Length != 6 || !long.TryParse(fields[3], CultureInfo.InvariantCulture, out var seconds))
            {
                continue;
            }
            commits.Add(new GitCommit(fields[0], fields[1], fields[5], fields[2], DateTimeOffset.FromUnixTimeSeconds(seconds),
                fields[4].Length == 0 ? [] : fields[4].Split(", ")));
        }
        return commits;
    }

    /// <summary>Writes the files of a commit, as they were, into a tar archive. Files the repository marks <c>export-ignore</c> are left out.</summary>
    public static void Export(string commit, string archive, string root)
    {
        // Written beside and renamed, so that a half-written archive is never taken for the commit.
        var partial = archive + ".partial";
        try
        {
            Succeed(["archive", "--format=tar", "-o", partial, commit], root, timeout: ExportTimeout);
            File.Move(partial, archive, overwrite: true);
        }
        finally
        {
            if (File.Exists(partial))
            {
                File.Delete(partial);
            }
        }
    }

    /// <summary>A commit as git shows it: author, date, message and its changes as a patch, limited to <paramref name="paths"/> when given.</summary>
    public static string Show(string commit, string root, IReadOnlyList<string>? paths = null) =>
        Succeed(["--literal-pathspecs", "show", "--no-color", "--no-ext-diff", "--format=medium", "--date=iso", commit, "--", .. paths ?? []], root);
}
