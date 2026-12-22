using System.Diagnostics;
using Trifora.Core;

namespace Trifora.App.Model;

/// <summary>
/// Keeps the git state of one repository up to date for the panels that
/// show a folder inside it. Panels in the same repository share one
/// monitor, so <c>git status</c> runs once for all of them.
/// </summary>
/// <remarks>
/// As Bifora's <c>GitRepositoryMonitor</c> in <c>GitMonitor.swift</c>, with a
/// <see cref="FileSystemWatcher"/> where Bifora has FSEvents. Changes that
/// arrive together, or while git is running, become one run; a slow
/// repository is read less often; changes only inside ignored folders
/// (build products, dependencies) run nothing.
/// </remarks>
public sealed class GitRepositoryMonitor : IDisposable
{
    private readonly Action<Action> _post;
    private readonly Func<string, IReadOnlyList<string>, Task<bool>> _asksTrust;
    private readonly Lock _lock = new();
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Timer _timer;
    private bool _running;
    private bool _scheduled;
    private bool _stale;
    private bool _answered;
    private bool _disposed;
    private DateTime _earliestNextRun = DateTime.MinValue;
    /// <summary>The ignored folders, as full paths ending with a separator.</summary>
    private volatile string[] _ignoredFolders = [];

    /// <summary>The wait after a change, so that a burst of them is read once.</summary>
    internal static TimeSpan Settle { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <param name="asksTrust">Asks, on the UI thread, whether to accept the commands of the configuration of the repository at this root.</param>
    internal GitRepositoryMonitor(GitLocation location, Action<Action> post, Func<string, IReadOnlyList<string>, Task<bool>> asksTrust)
    {
        Root = location.Root;
        Location = location;
        _post = post;
        _asksTrust = asksTrust;
        _timer = new Timer(_ => Run());
        Watch(Root);
        // The index and HEAD of a linked working tree are kept elsewhere.
        if (!Paths.IsInside(location.GitDirectory, Root))
        {
            Watch(location.GitDirectory);
        }
        Refresh(immediately: true);
    }

    public string Root { get; }
    public GitLocation Location { get; }

    /// <summary>The last state read; null until the first answer, and when git fails.</summary>
    public GitStatus? Status { get; private set; }

    /// <summary>The same, arranged for looking up the state of a path.</summary>
    public GitStateIndex? Index { get; private set; }

    /// <summary>Raised on the UI thread when <see cref="Status"/> has changed.</summary>
    public event Action? Changed;

    /// <summary>How many panels and windows use it: it goes when none does.</summary>
    internal int Users { get; set; }

    private void Watch(string folder)
    {
        try
        {
            var watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            watcher.Changed += OnFileEvent;
            watcher.Created += OnFileEvent;
            watcher.Deleted += OnFileEvent;
            watcher.Renamed += OnFileEvent;
            // Too many changes at once: everything may have changed.
            watcher.Error += (_, _) => Refresh();
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Not watched (on Linux, past the limit of inotify watches): the
            // state follows the refreshes of the panels and the commands.
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        // Build products and dependencies change all the time and cannot
        // change the state: nothing to read again for them.
        var ignored = _ignoredFolders;
        if (ignored.Length > 0)
        {
            var path = e.FullPath.EndsWith(Path.DirectorySeparatorChar) ? e.FullPath : e.FullPath + Path.DirectorySeparatorChar;
            if (ignored.Any(folder => path.StartsWith(folder, Paths.Comparison)))
            {
                return;
            }
        }
        Refresh();
    }

    /// <summary>Reads the state again, soon. Requests that arrive together, or while git is running, become one run.</summary>
    public void Refresh(bool immediately = false)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }
            if (_running)
            {
                _stale = true;
                return;
            }
            if (_scheduled && !immediately)
            {
                return;
            }
            _scheduled = true;
            var wait = _earliestNextRun - DateTime.UtcNow;
            var delay = immediately ? TimeSpan.Zero : wait > Settle ? wait : Settle;
            _timer.Change(delay, Timeout.InfiniteTimeSpan);
        }
    }

    private void Run()
    {
        lock (_lock)
        {
            if (_disposed || _running)
            {
                return;
            }
            _scheduled = false;
            _running = true;
        }
        var watch = Stopwatch.StartNew();
        GitStatus? status = null;
        IReadOnlyList<string>? untrusted = null;
        try
        {
            status = Git.Status(Root);
        }
        catch (GitException e) when (e.Kind == GitErrorKind.Untrusted)
        {
            untrusted = e.Settings;
        }
        catch (Exception e) when (e is GitException or IOException or InvalidOperationException)
        {
            // No state, then.
        }
        var duration = watch.Elapsed;
        _post(() => _ = Answered(status, untrusted, duration));
    }

    private async Task Answered(GitStatus? status, IReadOnlyList<string>? untrusted, TimeSpan duration)
    {
        // Still running during the question: a second one cannot open.
        if (untrusted is not null && await _asksTrust(Root, untrusted))
        {
            lock (_lock)
            {
                _stale = true;
            }
        }
        Finished(status, duration);
    }

    private void Finished(GitStatus? status, TimeSpan duration)
    {
        bool again;
        lock (_lock)
        {
            _running = false;
            // A slow repository is read less often, so that git never takes
            // more than a fraction of the time.
            var pause = TimeSpan.FromTicks(Math.Clamp(duration.Ticks * 4, TimeSpan.FromMilliseconds(200).Ticks, TimeSpan.FromSeconds(30).Ticks));
            _earliestNextRun = DateTime.UtcNow + pause;
            again = _stale && !_disposed;
            _stale = false;
        }
        if (_disposed)
        {
            return;
        }
        if (!_answered || !Equals(status, Status))
        {
            _answered = true;
            Status = status;
            Index = status is null ? null : new GitStateIndex(status);
            _ignoredFolders = (status?.Entries ?? [])
                .Where(e => e.State.Kind == GitStateKind.Ignored && e.IsDirectory)
                .Select(e => Git.FullPath(Root, e.Path) + Path.DirectorySeparatorChar)
                .ToArray();
            Changed?.Invoke();
        }
        if (again)
        {
            Refresh();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
        }
        foreach (var watcher in _watchers)
        {
            watcher.Dispose();
        }
        _watchers.Clear();
        _timer.Dispose();
    }
}

/// <summary>How the git state is written in the panels and the windows.</summary>
/// <remarks>As Bifora's <c>GitText</c> in <c>GitMonitor.swift</c>.</remarks>
public static class GitTexts
{
    /// <summary>What a mark is drawn in: green for what is staged, orange for what is not, red for a conflict.</summary>
    public enum Tone { Staged, Unstaged, Conflict }

    /// <summary>
    /// The mark in the Git column: the letters of <c>git status</c>, staged
    /// then not staged; a dot for a folder with changes inside; nothing for
    /// a clean or ignored path.
    /// </summary>
    public static IReadOnlyList<(string Text, Tone Tone)> Badge(GitRowState? state)
    {
        if (state is not { } row)
        {
            return [];
        }
        if (row.Entry is not { } entry)
        {
            var tone = row.Folder.HasFlag(GitFolderChanges.Conflicted) ? Tone.Conflict
                : row.Folder.HasFlag(GitFolderChanges.Unstaged) ? Tone.Unstaged : Tone.Staged;
            return [("●", tone)];
        }
        return entry.Kind switch
        {
            GitStateKind.Changed => [.. entry.Staged is { } s ? [(((char)s).ToString(), Tone.Staged)] : Array.Empty<(string, Tone)>(),
                .. entry.Unstaged is { } u ? [(((char)u).ToString(), Tone.Unstaged)] : Array.Empty<(string, Tone)>()],
            GitStateKind.Conflicted => [("U", Tone.Conflict)],
            GitStateKind.Untracked => [("?", Tone.Unstaged)],
            _ => [],
        };
    }

    /// <summary>The mark in words, for its tooltip.</summary>
    public static string Description(GitRowState state)
    {
        if (state.Entry is not { } entry)
        {
            var changes = state.Folder;
            if (changes.HasFlag(GitFolderChanges.Conflicted))
            {
                return Texts.L("Contiene conflitti");
            }
            return changes switch
            {
                GitFolderChanges.Staged => Texts.L("Contiene modifiche in stage"),
                GitFolderChanges.Unstaged => Texts.L("Contiene modifiche non in stage"),
                _ => Texts.L("Contiene modifiche in stage e non in stage"),
            };
        }
        switch (entry.Kind)
        {
            case GitStateKind.Changed:
                var parts = new List<string>();
                if (entry.Staged is { } staged)
                {
                    parts.Add(Texts.L("In stage: %@", Name(staged)));
                }
                if (entry.Unstaged is { } unstaged)
                {
                    parts.Add(Texts.L("Non in stage: %@", Name(unstaged)));
                }
                return string.Join(" · ", parts);
            case GitStateKind.Conflicted:
                return Texts.L("In conflitto");
            case GitStateKind.Untracked:
                return Texts.L("Non tracciato");
            default:
                return Texts.L("Ignorato da git");
        }
    }

    private static string Name(GitChange change) => change switch
    {
        GitChange.Modified => Texts.L("modificato"),
        GitChange.TypeChanged => Texts.L("tipo cambiato"),
        GitChange.Added => Texts.L("aggiunto"),
        GitChange.Deleted => Texts.L("eliminato"),
        GitChange.Renamed => Texts.L("rinominato"),
        _ => Texts.L("copiato"),
    };

    /// <summary>
    /// The menu items that go on with what git stopped halfway, or abandon
    /// it; they name it while there is one, with a capital in English.
    /// </summary>
    public static string ContinueTitle(GitPending? pending) => pending is not { } kind ? Texts.L("Continua ciò che si è interrotto")
        // A merge goes on with the dialog of its commit.
        : Texts.L("Continua il %1$@", Git.CommandOf(kind), Capitalized(kind)) + (kind == GitPending.Merge ? "…" : "");

    public static string AbortTitle(GitPending? pending) => pending is not { } kind ? Texts.L("Abbandona ciò che si è interrotto…")
        : Texts.L("Abbandona il %1$@…", Git.CommandOf(kind), Capitalized(kind));

    private static string Capitalized(GitPending pending) =>
        System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Git.CommandOf(pending));

    private static string Short(string? commit) => commit is null ? "HEAD" : commit[..Math.Min(7, commit.Length)];

    /// <summary>The branch as shown in the header of a panel: its name, the commits to push and to pull, how many paths have changed.</summary>
    public static string Summary(GitStatus status)
    {
        var text = status.Branch ?? "(" + Short(status.Commit) + ")";
        if (status.Ahead > 0)
        {
            text += " ↑" + status.Ahead;
        }
        if (status.Behind > 0)
        {
            text += " ↓" + status.Behind;
        }
        if (status.ChangeCount > 0)
        {
            text += " ●" + status.ChangeCount;
        }
        return text;
    }

    /// <summary>The same in words, for the tooltip of the header.</summary>
    public static string Details(GitStatus status, string root)
    {
        var lines = new List<string> { Texts.L("Repository: %@", Workspace.Abbreviate(root)) };
        lines.AddRange(BranchLines(status));
        lines.Add(Texts.L("File modificati: %d", status.ChangeCount));
        return string.Join('\n', lines);
    }

    /// <summary>Where the repository is: branch, and how it stands with its remote.</summary>
    public static IReadOnlyList<string> BranchLines(GitStatus status)
    {
        var lines = new List<string>();
        if (status.Branch is { } branch)
        {
            lines.Add(Texts.L("Branch: %@", branch));
        }
        else if (status.Commit is { } commit)
        {
            lines.Add(Texts.L("Nessun branch: commit %@", Short(commit)));
        }
        if (status.Commit is null)
        {
            lines.Add(Texts.L("Nessun commit"));
        }
        if (status.Upstream is { } upstream)
        {
            lines.Add(Texts.L("Segue %@: %d da inviare, %d da ricevere", upstream, status.Ahead, status.Behind));
        }
        else if (status.Branch is not null)
        {
            lines.Add(Texts.L("Non segue un branch remoto"));
        }
        return lines;
    }
}
