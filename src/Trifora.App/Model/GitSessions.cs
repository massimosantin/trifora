using System.Globalization;
using System.Text;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>One part of what the differences window shows: a title and a patch.</summary>
public sealed record DiffSection(string Title, string Text)
{
    /// <summary>Untracked files shown in full; the others are only counted.</summary>
    public const int UntrackedLimit = 30;
}

/// <summary>How a line of the differences window is coloured.</summary>
public enum DiffLineKind { Plain, Title, FileHeader, Meta, Hunk, Added, Removed, Note }

/// <summary>The differences window: the patch of the chosen files, of a commit or of a stash, coloured by line.</summary>
/// <remarks>As Bifora's <c>DiffWindowController</c> in <c>GitCommands.swift</c>.</remarks>
public sealed class GitDiffSession
{
    /// <summary>Longer patches are cut: laying out megabytes of coloured text would freeze the window.</summary>
    internal const int Limit = 400_000;

    public GitDiffSession(string title, IReadOnlyList<DiffSection> sections)
    {
        Title = L("Differenze — %@", title);
        (Text, Kinds) = Render(sections);
    }

    public string Title { get; }

    /// <summary>What the window shows, as plain text.</summary>
    public string Text { get; }

    /// <summary>The kind of each line of <see cref="Text"/>.</summary>
    public IReadOnlyList<DiffLineKind> Kinds { get; }

    internal static (string Text, IReadOnlyList<DiffLineKind> Kinds) Render(IReadOnlyList<DiffSection> sections)
    {
        var text = new StringBuilder();
        var kinds = new List<DiffLineKind>();
        void Add(string line, DiffLineKind kind)
        {
            if (kinds.Count > 0)
            {
                text.Append('\n');
            }
            text.Append(line);
            kinds.Add(kind);
        }
        if (sections.Count == 0)
        {
            Add(L("Nessuna differenza dall'ultimo commit."), DiffLineKind.Note);
            return (text.ToString(), kinds);
        }
        var room = Limit;
        for (var index = 0; index < sections.Count; index++)
        {
            var section = sections[index];
            if (index > 0)
            {
                Add("", DiffLineKind.Plain);
            }
            Add("━━ " + section.Title + " ━━", DiffLineKind.Title);
            var lines = section.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            var count = section.Text.EndsWith('\n') ? lines.Length - 1 : lines.Length;
            for (var i = 0; i < count; i++)
            {
                var line = lines[i];
                if (room <= 0)
                {
                    Add(L("… il resto è stato tagliato: usa git diff dalla riga di comando."), DiffLineKind.Note);
                    return (text.ToString(), kinds);
                }
                room -= line.Length + 1;
                Add(line, KindOf(line));
            }
        }
        return (text.ToString(), kinds);
    }

    private static DiffLineKind KindOf(string line)
    {
        if (line.StartsWith("diff --git", StringComparison.Ordinal))
        {
            return DiffLineKind.FileHeader;
        }
        string[] meta = ["+++", "---", "index ", "new file", "deleted file", "similarity", "rename "];
        if (meta.Any(m => line.StartsWith(m, StringComparison.Ordinal)))
        {
            return DiffLineKind.Meta;
        }
        return line.StartsWith("@@", StringComparison.Ordinal) ? DiffLineKind.Hunk
            : line.StartsWith('+') ? DiffLineKind.Added
            : line.StartsWith('-') ? DiffLineKind.Removed
            : DiffLineKind.Plain;
    }
}

/// <summary>
/// The lines of a file, each after the commit that last changed it, with its
/// date and author.
/// </summary>
/// <remarks>As Bifora's window of the authors, in <c>GitCommands.swift</c>.</remarks>
public sealed class GitBlameSession
{
    private readonly Workspace _workspace;
    private readonly string _root;

    internal GitBlameSession(Workspace workspace, string root, string name, IReadOnlyList<GitBlameLine> lines)
    {
        _workspace = workspace;
        _root = root;
        Title = L("Autori delle righe — %@", name);
        Lines = lines;
        Text = Render();
    }

    public string Title { get; }
    public IReadOnlyList<GitBlameLine> Lines { get; }

    /// <summary>What the window shows, as plain text: one line for each of <see cref="Lines"/>, and a note when there are none or too many.</summary>
    public string Text { get; }

    /// <summary>How many characters of a line come before its number, and before its text.</summary>
    public int NumberStart { get; private set; }
    public int TextStart { get; private set; }

    /// <summary>The commit of a line, from 0; null when it is not in one yet, and for the note at the end.</summary>
    public GitCommit? CommitAt(int line) => line >= 0 && line < Lines.Count && line < Shown ? Lines[line].Commit : null;

    /// <summary>How many lines of the file are shown: longer ones are cut, as the differences are.</summary>
    public int Shown { get; private set; }

    private string Render()
    {
        if (Lines.Count == 0)
        {
            return L("Il file è vuoto.");
        }
        var pending = L("non in un commit");
        var width = Math.Min(20, Math.Max(pending.Length, Lines.Max(l => l.Commit?.Author.Length ?? 0)));
        var digits = Lines.Count.ToString(CultureInfo.InvariantCulture).Length;
        // The short name of a commit, its date, its author.
        NumberStart = 8 + 2 + 10 + 2 + width;
        TextStart = NumberStart + 2 + digits + 2;
        var text = new StringBuilder();
        foreach (var line in Lines)
        {
            if (text.Length >= GitDiffSession.Limit)
            {
                return text.Append(L("… il resto è stato tagliato: usa git blame dalla riga di comando.")).ToString();
            }
            var author = line.Commit?.Author ?? pending;
            text.Append(line.Commit is { } commit
                    ? $"{commit.ShortHash,-8}  {commit.Date.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}  "
                    : new string(' ', 22))
                .Append(author.Length > width ? author[..width] : author.PadRight(width))
                .Append("  ").Append((++Shown).ToString(CultureInfo.InvariantCulture).PadLeft(digits)).Append("  ")
                // A return inside a line would make two of it.
                .Append(line.Text.Replace('\r', ' '));
            if (Shown < Lines.Count)
            {
                text.Append('\n');
            }
        }
        return text.ToString();
    }

    /// <summary>What a commit changed, in the differences window. Whole: the file may have had another name then.</summary>
    public async Task ShowCommit(GitCommit commit)
    {
        if (await _workspace.RunGit(() => Git.Show(commit.Hash, _root)) is { } patch)
        {
            _workspace.ShowDiff([new DiffSection(commit.ShortHash, patch)], commit.ShortHash);
        }
    }

    /// <summary>The tooltip of a commit: its message, its author, its date.</summary>
    public string Describe(GitCommit commit) => $"{commit.Subject}\n{commit.Author}, {_workspace.Formatter.Date(commit.Date.LocalDateTime)}";
}

/// <summary>
/// The question asked before a commit: the message, whether to commit
/// every change or only what is staged, and whether to make the last commit
/// again instead of a new one.
/// </summary>
/// <remarks>As Bifora's <c>CommitDialog</c> in <c>GitCommands.swift</c>.</remarks>
public sealed class GitCommitSession
{
    private readonly Workspace _workspace;
    private readonly string _root;
    private readonly GitStatus _status;
    private bool _includeAll;
    private bool _amend;

    /// <param name="last">The commit that can be made again; null when none can.</param>
    internal GitCommitSession(Workspace workspace, string root, GitStatus status, (string Message, bool IsOnRemote)? last)
    {
        _workspace = workspace;
        _root = root;
        _status = status;
        Last = last;
        Staged = status.Entries.Count(e => e.State is { Kind: GitStateKind.Changed, Staged: not null });
        NotStaged = status.Entries.Count(e => e.State.Kind switch
        {
            GitStateKind.Changed => e.State.Unstaged is not null,
            GitStateKind.Untracked or GitStateKind.Conflicted => true,
            _ => false,
        });
        _includeAll = status.CommitsEverything;
        // With nothing to commit, correcting the last one is all there is.
        if (last is not null && !status.CanCommit)
        {
            SetAmend(true);
        }
    }

    public string? Branch => _status.Branch;
    public int Staged { get; }
    public int NotStaged { get; }

    /// <summary>The message of the last commit, and whether a remote already has it; null when it cannot be made again.</summary>
    public (string Message, bool IsOnRemote)? Last { get; }

    public string Title => Amend ? L("Correggi l'ultimo commit su %@", Branch ?? L("nessun branch")) : L("Commit su %@", Branch ?? L("nessun branch"));
    public string Summary => L("File in stage: %d. Con modifiche non in stage: %d.", Staged, NotStaged)
        + (_status.IsMerging ? "\n" + L("Questo commit completa il merge.") : "");

    public string Message { get; set; } = "";

    /// <summary>Make the last commit again instead of a new one.</summary>
    public bool Amend
    {
        get => _amend;
        set
        {
            if (CanChangeAmend)
            {
                SetAmend(value);
            }
        }
    }

    public bool CanChangeAmend => Last is not null && _status.CanCommit;

    /// <summary>Correcting the last commit starts from its message, and may take nothing else in.</summary>
    private void SetAmend(bool amend)
    {
        _amend = amend;
        if (amend && Message.Length == 0)
        {
            Message = Last!.Value.Message;
        }
        else if (!amend && Message == Last!.Value.Message)
        {
            Message = "";
        }
        if (_status.CommitsEverything)
        {
            _includeAll = !amend;
        }
    }

    /// <summary>Stage every change of the working tree first.</summary>
    public bool IncludeAll
    {
        get => _includeAll;
        set
        {
            if (CanChangeIncludeAll)
            {
                _includeAll = value;
            }
        }
    }

    /// <summary>With nothing staged, a new commit takes every change: it cannot be unticked.</summary>
    public bool CanChangeIncludeAll => (Amend || !_status.CommitsEverything) && NotStaged > 0;

    public bool CanCommit => Message.Trim().Length > 0;

    /// <summary>Commits; true when it is done, false when git refused (its words were shown).</summary>
    public async Task<bool> Commit()
    {
        if (!CanCommit)
        {
            return false;
        }
        var message = Message.Trim();
        var all = IncludeAll;
        var amend = Amend;
        var root = _root;
        if (all && !await _workspace.ChangedFilesHaveNoSecrets(root))
        {
            return false;
        }
        return await _workspace.RunGit(() =>
        {
            if (all)
            {
                Git.StageAll(root);
            }
            Git.Commit(message, root, amend);
        });
    }
}

/// <summary>A row of the status window: a changed path, what happened to it.</summary>
public sealed record GitStatusRow(GitEntry Entry)
{
    /// <summary>Conflicts first, then what is staged, what is not, what is new.</summary>
    public int Group => Entry.State.Kind switch
    {
        GitStateKind.Conflicted => 0,
        GitStateKind.Changed => Entry.State.Staged is not null ? 1 : 2,
        GitStateKind.Untracked => 3,
        _ => 4,
    };

    /// <summary>The path as shown: a renamed file says where it was.</summary>
    public string Title => Entry.OriginalPath is { } original ? original + " → " + Entry.Path : Entry.Path + (Entry.IsDirectory ? "/" : "");

    public GitRowState State => GitRowState.Of(Entry.State);
    public string Description => GitTexts.Description(State);
}

/// <summary>
/// The status window: the branch and how it stands with its remote, the
/// counts, one row per changed path; it follows the repository.
/// </summary>
/// <remarks>As Bifora's <c>GitStatusWindowController</c>.</remarks>
public sealed class GitStatusSession
{
    private readonly Workspace _workspace;
    private readonly GitRepositoryMonitor _monitor;
    private readonly Side _beside;
    private bool _closed;

    internal GitStatusSession(Workspace workspace, GitLocation location, Side beside)
    {
        _workspace = workspace;
        _beside = beside;
        Root = location.Root;
        _monitor = workspace.Acquire(location);
        _monitor.Changed += OnChanged;
        Reload();
    }

    public string Root { get; }
    public string Title => L("Stato — %@", Paths.LastComponent(Root));
    public IReadOnlyList<GitStatusRow> Rows { get; private set; } = [];
    public string BranchLine { get; private set; } = "";
    public string Summary { get; private set; } = "";
    public bool CanFill => _monitor.Status is not null && Rows.Count > 0;

    /// <summary>Raised when the rows change.</summary>
    public event Action? Changed;

    private void OnChanged()
    {
        Reload();
        Changed?.Invoke();
    }

    private void Reload()
    {
        var status = _monitor.Status;
        Rows = (status?.Entries ?? []).Where(e => e.State.Kind != GitStateKind.Ignored)
            .Select(e => new GitStatusRow(e))
            .OrderBy(r => r.Group).ThenBy(r => r.Entry.Path, StringComparer.Ordinal)
            .ToList();
        if (status is null)
        {
            BranchLine = "";
            Summary = L("Lettura dello stato in corso…");
            return;
        }
        BranchLine = string.Join(" — ", [.. GitTexts.BranchLines(status), .. status.Pending switch
        {
            null => (string[])[],
            GitPending.Merge => [L("Merge da completare con un commit")],
            { } pending => [L("Interrotto: %@. Risolti i conflitti, Git → Continua", Git.CommandOf(pending))],
        }]);
        if (Rows.Count == 0)
        {
            Summary = L("Nessuna modifica: la cartella di lavoro è pulita.");
            return;
        }
        int staged = 0, unstaged = 0, untracked = 0, conflicted = 0;
        foreach (var row in Rows)
        {
            switch (row.Entry.State.Kind)
            {
                case GitStateKind.Changed:
                    staged += row.Entry.State.Staged is null ? 0 : 1;
                    unstaged += row.Entry.State.Unstaged is null ? 0 : 1;
                    break;
                case GitStateKind.Untracked:
                    untracked++;
                    break;
                case GitStateKind.Conflicted:
                    conflicted++;
                    break;
            }
        }
        Summary = L("In stage: %d · Non in stage: %d · Non tracciati: %d", staged, unstaged, untracked)
            + (conflicted > 0 ? " · " + L("In conflitto: %d", conflicted) : "");
    }

    /// <summary>Stage in the right-click menu: as Stage in the Git menu, files that may hold secrets are named first (Bifora bc73d27).</summary>
    public async Task<bool> Stage(IReadOnlyList<GitStatusRow> rows)
    {
        var paths = rows.Select(r => r.Entry.Path).ToList();
        if (paths.Count == 0)
        {
            return false;
        }
        if ((await _workspace.AskAboutSecrets(paths.Select(FullPathOf), L("aggiungerli allo stage di git"), offersExclude: false)).Choice == SecretsChoice.Cancel)
        {
            return false;
        }
        return await _workspace.RunGit(() => Git.Stage(paths, Root));
    }

    private string FullPathOf(string path) => Git.FullPath(Root, path);

    public Task<bool> Unstage(IReadOnlyList<GitStatusRow> rows)
    {
        var paths = rows.Where(r => r.Entry.State.Staged is not null).Select(r => r.Entry.Path).ToList();
        return paths.Count == 0 ? Task.FromResult(false) : _workspace.RunGit(() => Git.Unstage(paths, Root));
    }

    /// <summary>The files of the rows back to the last commit, after a question.</summary>
    public Task<bool> Discard(IReadOnlyList<GitStatusRow> rows) =>
        _monitor.Status is { } status ? _workspace.DiscardChanges(rows.Select(r => r.Entry.Path).ToList(), status, Root) : Task.FromResult(false);

    public string FullPath(GitStatusRow row) => Git.FullPath(Root, row.Entry.Path);

    /// <summary>Go to File: the active panel to the folder of the file, the cursor on it.</summary>
    public void Reveal(GitStatusRow row) => _workspace.RevealInPanel(FullPath(row));

    /// <summary>Show in the Other Panel: the panel beside the one the command came from lists the changed files and becomes active.</summary>
    public void Fill()
    {
        if (_monitor.Status is not { } status)
        {
            return;
        }
        _workspace.ShowChangedFiles(_workspace.Panel(_beside), Root, status);
        _workspace.SetActive(_beside);
    }

    public void Close()
    {
        if (_closed)
        {
            return;
        }
        _closed = true;
        _monitor.Changed -= OnChanged;
        _workspace.Release(_monitor);
    }
}

/// <summary>
/// The history of a repository, of some of its files, or of a branch or tag
/// not checked out: the commits, newest first. A commit opens as a folder in the panel beside; its
/// differences open in the differences window.
/// </summary>
/// <remarks>
/// Bifora lists the history in a panel (<c>PanelViewController.showHistory</c>);
/// Trifora in a window of its own, with the same rows and actions.
/// </remarks>
public sealed class GitHistorySession
{
    /// <summary>Longest history listed.</summary>
    public const int Limit = 2000;

    private readonly Workspace _workspace;
    private readonly GitRepositoryMonitor _monitor;
    private readonly Side _target;
    private string? _head;
    private int _token;
    private bool _closed;
    private TaskCompletionSource _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal GitHistorySession(Workspace workspace, GitLocation location, IReadOnlyList<string> paths, bool follow, Side target, string? reference = null)
    {
        _workspace = workspace;
        Root = location.Root;
        Scope = paths;
        Follow = follow;
        Reference = reference;
        _target = target;
        _monitor = workspace.Acquire(location);
        _monitor.Changed += OnChanged;
    }

    public string Root { get; }

    /// <summary>Paths from the root; empty for the whole repository.</summary>
    public IReadOnlyList<string> Scope { get; }

    /// <summary>Goes on through the renames of the file (a single file only).</summary>
    public bool Follow { get; }

    /// <summary>The branch or tag; null for what is checked out.</summary>
    public string? Reference { get; }

    /// <summary>What the history is of.</summary>
    public string Subject => Reference ?? string.Join(", ", Scope);

    public string Title => Subject.Length == 0
        ? L("%@ — cronologia", Workspace.Abbreviate(Root))
        : L("%1$@ — cronologia di %2$@", Workspace.Abbreviate(Root), Subject);

    public IReadOnlyList<GitCommit> Commits { get; private set; } = [];
    public string? Error { get; private set; }

    /// <summary>Completes when the commits of the last reading are there.</summary>
    public Task Loaded => _loaded.Task;

    /// <summary>Raised when the commits change.</summary>
    public event Action? Changed;

    /// <summary>A row as Bifora's: short name, subject, branches and tags in brackets.</summary>
    public static string RowTitle(GitCommit commit) =>
        commit.ShortHash + "  " + commit.Subject + (commit.Refs.Count == 0 ? "" : "  [" + string.Join(", ", commit.Refs) + "]");

    /// <summary>What the status line says of a commit: who made it, and how many there are.</summary>
    public string Describe(GitCommit? commit, FileFormatter formatter)
    {
        var text = Commits.Count >= Limit ? L("I %d commit più recenti", Commits.Count) : L("Commit: %d", Commits.Count);
        return commit is null ? text : $"{commit.ShortHash} · {commit.Author} · {formatter.Date(commit.Date.LocalDateTime)}  ·  " + text;
    }

    private void OnChanged()
    {
        // A new commit, or another branch: the history is no longer this one.
        if (_monitor.Status?.Commit != _head)
        {
            Load();
        }
    }

    /// <summary>Reads the commits in the background.</summary>
    public void Load()
    {
        if (_closed)
        {
            return;
        }
        var token = ++_token;
        if (_loaded.Task.IsCompleted)
        {
            _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        var loaded = _loaded;
        var head = _monitor.Status?.Commit;
        _ = Task.Run(() =>
        {
            IReadOnlyList<GitCommit> commits = [];
            string? error = null;
            try
            {
                commits = Git.Log(Root, Limit, Scope, Follow, Reference);
            }
            catch (GitException e)
            {
                error = e.Message;
            }
            _workspace.Post(() =>
            {
                if (token != _token || _closed)
                {
                    return;
                }
                _head = head ?? _monitor.Status?.Commit;
                Commits = commits;
                Error = error;
                loaded.TrySetResult();
                Changed?.Invoke();
            });
        });
    }

    public Task OpenOnSite(GitCommit commit) => _workspace.OpenOnSite(Root, commit: commit.Hash);

    // From a commit: a branch, a tag, its changes applied or undone

    public Task NewBranch(GitCommit commit) => _workspace.NewBranch(Root, commit.ShortHash, commit.Hash);

    public Task NewTag(GitCommit commit) => _workspace.NewTag(Root, commit.ShortHash, commit.Hash);

    /// <summary>Whether a commit can be applied or undone now: nothing is halfway, nothing is running.</summary>
    public bool CanReplay => _monitor.Status is { Pending: null } && !_workspace.GitBusy && !_workspace.OperationRunning;

    /// <summary>Applies a commit to the branch checked out (<see cref="GitPending.CherryPick"/>), or undoes it there (<see cref="GitPending.Revert"/>). False when the user stops.</summary>
    public async Task<bool> Replay(GitPending kind, GitCommit commit) =>
        _monitor.Status is { } status && await _workspace.Replay(kind, commit, status, Root);

    /// <summary>Return on a commit: its files, as they were, as a folder in the panel beside; from the history of a file, on that file.</summary>
    public async Task<bool> Open(GitCommit commit)
    {
        var root = Root;
        var archive = await _workspace.RunGit(() => GitSnapshots.Make(commit, root));
        if (archive is null)
        {
            return false;
        }
        var panel = _workspace.Panel(_target);
        string? cursor = null;
        var inside = archive;
        if (Scope.Count == 1)
        {
            var path = Scope[0];
            var slash = path.LastIndexOf('/');
            var folder = Follow ? (slash < 0 ? "" : path[..slash]) : path;
            cursor = Follow ? path[(slash + 1)..] : null;
            var candidate = folder.Length == 0 ? archive : Path.Combine(archive, folder.Replace('/', Path.DirectorySeparatorChar));
            inside = candidate;
        }
        if (!panel.Navigate(inside, cursor))
        {
            panel.Navigate(archive);
        }
        _workspace.SetActive(_target);
        return true;
    }

    /// <summary>Option+F3 on a commit: author, date, message and its patch; in the history of files, only theirs.</summary>
    public async Task ShowDiff(GitCommit commit)
    {
        var root = Root;
        var paths = Scope;
        if (await _workspace.RunGit(() => Git.Show(commit.Hash, root, paths)) is { } patch)
        {
            _workspace.ShowDiff([new DiffSection(commit.ShortHash, patch)], commit.ShortHash);
        }
    }

    public void Close()
    {
        if (_closed)
        {
            return;
        }
        _closed = true;
        _monitor.Changed -= OnChanged;
        _workspace.Release(_monitor);
    }
}

/// <summary>
/// The window that resolves a merge conflict: each conflict with the two
/// sides, a choice for it, and the file that results.
/// </summary>
/// <remarks>As Bifora's <c>MergeWindowController</c>.</remarks>
public sealed class MergeSession
{
    private readonly Workspace _workspace;
    private readonly Dictionary<int, ConflictChoice> _choices = [];

    internal MergeSession(Workspace workspace, string file, ConflictedFile conflicted, string root, string path)
    {
        _workspace = workspace;
        FilePath = file;
        Conflicted = conflicted;
        Root = root;
        RepositoryPath = path;
    }

    public string FilePath { get; }
    public ConflictedFile Conflicted { get; }
    public string Root { get; }
    public string RepositoryPath { get; }
    public string Title => L("Conflitto: %@", Path.GetFileName(FilePath));

    /// <summary>The conflict shown.</summary>
    public int Current { get; private set; }

    public ConflictedFile.Conflict Conflict => Conflicted.Conflicts[Current];
    public IReadOnlyDictionary<int, ConflictChoice> Choices => _choices;

    public string Position => L("Conflitto %1$d di %2$d", Current + 1, Conflicted.Conflicts.Count);
    public string Resolution => L("Risolti: %1$d di %2$d", _choices.Count, Conflicted.Conflicts.Count);
    public string OursTitle => L("La nostra (%@)", Conflict.OursLabel.Length == 0 ? "HEAD" : Conflict.OursLabel);
    public string TheirsTitle => L("La loro (%@)", Conflict.TheirsLabel);

    /// <summary>The file with the choices made so far; what is not chosen keeps its markers.</summary>
    public string Result => Conflicted.Resolved(_choices);

    public bool CanSave => _choices.Count == Conflicted.Conflicts.Count;
    public bool CanGoBack => Current > 0;
    public bool CanGoForward => Current < Conflicted.Conflicts.Count - 1;

    /// <summary>Raised when the conflict shown or a choice changes.</summary>
    public event Action? Changed;

    public void Show(int index)
    {
        if (index >= 0 && index < Conflicted.Conflicts.Count)
        {
            Current = index;
            Changed?.Invoke();
        }
    }

    /// <summary>A choice for the conflict shown; then on to the next one not resolved yet.</summary>
    public void Choose(ConflictChoice choice)
    {
        _choices[Current] = choice;
        var count = Conflicted.Conflicts.Count;
        var next = Enumerable.Range(0, count).Where(i => i > Current && !_choices.ContainsKey(i))
            .Concat(Enumerable.Range(0, count).Where(i => !_choices.ContainsKey(i)))
            .Select(i => (int?)i).FirstOrDefault();
        if (next is { } index)
        {
            Current = index;
        }
        Changed?.Invoke();
    }

    /// <summary>The lines of the result that the conflict shown becomes, as a range of lines (from 0), to keep it in view.</summary>
    public (int First, int Count) ResultLines(int conflict)
    {
        var line = 0;
        foreach (var part in Conflicted.Parts)
        {
            if (part.Common is { } common)
            {
                line += common.Count;
                continue;
            }
            var lines = _choices.TryGetValue(part.Conflict, out var choice)
                ? ConflictedFile.Lines(Conflicted.Conflicts[part.Conflict], choice).Count
                : Conflicted.Conflicts[part.Conflict].Ours.Count + Conflicted.Conflicts[part.Conflict].Theirs.Count + 3;
            if (part.Conflict == conflict)
            {
                return (line, lines);
            }
            line += lines;
        }
        return (0, 0);
    }

    /// <summary>Writes the file as chosen and stages it, which tells git the conflict is resolved.</summary>
    public async Task<bool> Save()
    {
        if (!CanSave)
        {
            _workspace.Dialogs.Beep();
            return false;
        }
        var text = Result;
        var file = FilePath;
        var root = Root;
        var path = RepositoryPath;
        return await _workspace.RunGit(() =>
        {
            System.IO.File.WriteAllText(file, text, new UTF8Encoding(false));
            Git.Stage([path], root);
        });
    }

    /// <summary>Open in Editor: the file as it is, with its markers, to resolve by hand.</summary>
    public void OpenInEditor()
    {
        try
        {
            _workspace.Platform.Edit(FilePath);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
        {
            _ = _workspace.Dialogs.ShowError(e.Message);
        }
    }
}
