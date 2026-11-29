using System.Runtime.CompilerServices;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>The submenus of the Git menu that list what a repository has: filled when opened.</summary>
public enum GitList { Branches, Stashes, Remotes, Worktrees }

/// <summary>A submenu of the Git menu filled by the workspace when it opens.</summary>
public sealed record GitListEntry(string Title, GitList Kind) : MenuEntry;

/// <summary>An item of a list of the Git menu: an action, a submenu, or a line with nothing to do (dimmed).</summary>
public sealed record GitMenuItem(
    string Title, Func<Task>? Action = null, bool IsChecked = false, IReadOnlyList<GitMenuItem>? Children = null, string? ToolTip = null)
{
    public static GitMenuItem Separator { get; } = new("-");
    public bool IsSeparator => ReferenceEquals(this, Separator);
}

/// <summary>What a git command applies to: a path of the repository and its state.</summary>
public sealed record GitTarget(string Path, GitRowState? State);

/// <summary>
/// Git: the state of the repository a panel is in, and the commands of the Git menu.
/// </summary>
/// <remarks>
/// As Bifora's <c>GitCommands.swift</c>, <c>GitRepository.swift</c>,
/// <c>GitCompare.swift</c>, <c>MergeWindow.swift</c> and the Git part of
/// <c>PanelViewController.swift</c>. The history opens in a window of its
/// own rather than in a panel (see DECISIONS.md).
/// </remarks>
public sealed partial class Workspace
{
    private static readonly HashSet<CommandId> GitCommandIds =
    [
        CommandId.GitInit, CommandId.GitClone, CommandId.GitStage, CommandId.GitUnstage, CommandId.GitStageAll, CommandId.GitIgnore,
        CommandId.GitCommit, CommandId.GitStatus, CommandId.GitDiff, CommandId.GitShowChanges, CommandId.GitHistory,
        CommandId.GitCompare, CommandId.GitResolveConflict, CommandId.GitFetch, CommandId.GitPull, CommandId.GitPush,
        CommandId.ToggleRecentMark,
    ];

    /// <summary>Whether a command is one of the Git menu's (or of the recent changes), handled here.</summary>
    internal static bool IsGitCommand(CommandId id) => GitCommandIds.Contains(id);

    /// <summary>What a panel knows of the repository it is in.</summary>
    private sealed class PanelGit
    {
        public string? Directory;
        public object? Items;
        public bool Wanted;
        public GitLocation? Location;
        public GitRepositoryMonitor? Monitor;
    }

    /// <summary>A list of a panel made by Git: the changed files (no reference), or what differs from a reference.</summary>
    private sealed record GitPanelList(string Root, string? Reference);

    private readonly Dictionary<Side, PanelGit> _panelGit = new() { [Side.Left] = new(), [Side.Right] = new() };
    private readonly Dictionary<string, GitRepositoryMonitor> _monitors = new(Paths.Comparer);
    private readonly ConditionalWeakTable<PanelTab, GitPanelList> _gitLists = new();

    /// <summary>Raised when the git state shown by a side changes: its column, its header.</summary>
    public event Action<Side>? GitChanged;

    /// <summary>A git command is running: the others wait.</summary>
    public bool GitBusy { get; private set; }

    public GitCommitSession? GitCommitSession { get; private set; }
    public GitDiffSession? GitDiffSession { get; private set; }
    public GitStatusSession? GitStatusSession { get; private set; }
    public GitHistorySession? GitHistorySession { get; private set; }
    public MergeSession? MergeSession { get; private set; }

    /// <summary>Follows both panels; called once by the constructor.</summary>
    private void StartGit()
    {
        Left.Changed += () => TrackGit(Left);
        Right.Changed += () => TrackGit(Right);
        StartRecentChanges();
    }

    /// <summary>
    /// Finds the repository of the folder a panel shows, when it shows a new
    /// one or a new listing of it (git init from the command line), and
    /// shares one monitor among the panels in the same repository.
    /// </summary>
    private void TrackGit(FilePanel panel, bool force = false)
    {
        var state = _panelGit[panel.Side];
        var wanted = Settings.ShowsGitStatus && Git.IsAvailable && !panel.InArchive;
        if (!force && state.Wanted == wanted && ReferenceEquals(state.Items, panel.Items)
            && string.Equals(state.Directory, panel.Directory, StringComparison.Ordinal))
        {
            return;
        }
        state.Directory = panel.Directory;
        state.Items = panel.Items;
        state.Wanted = wanted;
        var location = wanted ? Git.Locate(panel.Directory) : null;
        if (location == state.Location && !force)
        {
            RecentListChanged(panel);
            return;
        }
        state.Location = location;
        if (!string.Equals(location?.Root, state.Monitor?.Root, Paths.Comparison))
        {
            Release(state.Monitor);
            state.Monitor = location is null ? null : Acquire(location);
        }
        RecentListChanged(panel);
        GitChanged?.Invoke(panel.Side);
    }

    /// <summary>The monitor of a repository, shared; made on first use.</summary>
    internal GitRepositoryMonitor Acquire(GitLocation location)
    {
        if (!_monitors.TryGetValue(location.Root, out var monitor))
        {
            monitor = new GitRepositoryMonitor(location, _post);
            monitor.Changed += () => MonitorChanged(monitor);
            _monitors[location.Root] = monitor;
        }
        monitor.Users++;
        return monitor;
    }

    /// <summary>How many repositories are followed now: one per repository a panel or a window shows.</summary>
    internal int GitMonitorCount => _monitors.Count;

    internal void Release(GitRepositoryMonitor? monitor)
    {
        if (monitor is null)
        {
            return;
        }
        monitor.Users--;
        if (monitor.Users <= 0 && _monitors.Remove(monitor.Root))
        {
            monitor.Dispose();
        }
    }

    private void MonitorChanged(GitRepositoryMonitor monitor)
    {
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            if (_panelGit[side].Monitor != monitor)
            {
                continue;
            }
            var panel = Panel(side);
            // The list of the changes is the changes themselves: it follows them.
            if (GitListOf(panel) is { Reference: null } list && Paths.Same(list.Root, monitor.Root) && monitor.Status is { } status)
            {
                var cursor = panel.CursorItem?.Name;
                ShowChangedFiles(panel, monitor.Root, status);
                if (cursor is not null)
                {
                    panel.SetCursor(cursor);
                }
            }
            GitChanged?.Invoke(side);
        }
        Changed?.Invoke();
    }

    private void DisposeGit()
    {
        foreach (var monitor in _monitors.Values)
        {
            monitor.Dispose();
        }
        _monitors.Clear();
        _recentTimer?.Dispose();
    }

    // What the panels show

    public GitLocation? GitLocationOf(FilePanel panel) => _panelGit[panel.Side].Location;

    /// <summary>The state of the repository of a panel; null outside one, and until git has answered.</summary>
    public GitStatus? GitStatusOf(FilePanel panel) => _panelGit[panel.Side].Monitor?.Status;

    /// <summary>The root of the repository a panel is in, once its state is known.</summary>
    public string? GitRootOf(FilePanel panel) => GitStatusOf(panel) is null ? null : GitLocationOf(panel)?.Root;

    /// <summary>The path of a row from the root of the repository of its panel; null outside it.</summary>
    private string? GitPath(FilePanel panel, FileItem item)
    {
        if (item.IsParentEntry || GitLocationOf(panel) is not { } location)
        {
            return null;
        }
        // In a results list a row's name is its path below the folder searched.
        return panel.InResults ? Git.RelativePath(item.Path, location.Root) : location.Prefix + item.Name;
    }

    /// <summary>What git says about a row: its letters in the Git column.</summary>
    public GitRowState? GitStateOf(FilePanel panel, FileItem item) =>
        _panelGit[panel.Side].Monitor?.Index is { } index && GitPath(panel, item) is { Length: > 0 } path ? index.State(path) : null;

    /// <summary>The branch shown at the right of the header of a panel, and the same in words for its tooltip.</summary>
    public (string Summary, string Details)? GitHeader(FilePanel panel) =>
        GitStatusOf(panel) is { } status && GitLocationOf(panel) is { } location
            ? (GitTexts.Summary(status), GitTexts.Details(status, location.Root))
            : null;

    private GitPanelList? GitListOf(FilePanel panel) =>
        panel.InResults && panel.Tab.ResultsTitle is not null && _gitLists.TryGetValue(panel.Tab, out var list) ? list : null;

    /// <summary>The header of a list made by Git: the changed files, or what differs from a reference; null for any other.</summary>
    public string? GitHeaderPath(FilePanel panel) => GitListOf(panel) switch
    {
        { Reference: null } list => L("%@ — file modificati", Abbreviate(list.Root)),
        { Reference: { } reference } list => L("%1$@ — rispetto a %2$@", Abbreviate(list.Root), reference),
        _ => null,
    };

    /// <summary>Whether the active panel lists what differs from a reference (Shift+F3 compares with it).</summary>
    public bool InGitComparison => GitListOf(Active) is { Reference: not null };

    /// <summary>The directory shown, as a path of the repository: empty at the root.</summary>
    private string GitDirectoryPath(FilePanel panel) => (GitLocationOf(panel)?.Prefix ?? "").TrimEnd('/');

    /// <summary>What a git command applies to: the marked rows, or else the one under the cursor.</summary>
    public IReadOnlyList<GitTarget> GitTargets(FilePanel panel)
    {
        var chosen = panel.Items.Where(i => !i.IsParentEntry && panel.IsMarked(i)).ToList();
        if (chosen.Count == 0 && panel.CursorItem is { IsParentEntry: false } item)
        {
            chosen.Add(item);
        }
        return chosen.Select(i => (Item: i, Path: GitPath(panel, i)))
            .Where(t => !string.IsNullOrEmpty(t.Path))
            .Select(t => new GitTarget(t.Path!, GitStateOf(panel, t.Item)))
            .ToList();
    }

    /// <summary>Reads the state again in both panels, and their folders: after a git command.</summary>
    public void RefreshGit()
    {
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            _panelGit[side].Monitor?.Refresh(immediately: true);
        }
        RefreshPanels();
        TrackGit(Left, force: true);
        TrackGit(Right, force: true);
        Changed?.Invoke();
    }

    /// <summary>Settings → Git: the state shown or not.</summary>
    public void GitSettingsChanged()
    {
        TrackGit(Left, force: true);
        TrackGit(Right, force: true);
        Changed?.Invoke();
    }

    // Commands

    private bool CanExecuteGit(CommandId id)
    {
        if (id == CommandId.ToggleRecentMark)
        {
            return true;
        }
        var panel = Active;
        if (!Git.IsAvailable || GitBusy)
        {
            return false;
        }
        switch (id)
        {
            case CommandId.GitInit:
                return !OperationRunning && !panel.InArchive && !panel.InResults && Git.Locate(panel.Directory) is null;
            case CommandId.GitClone:
                return !OperationRunning && !panel.InArchive && !panel.InResults;
        }
        if (GitStatusOf(panel) is not { } status || GitRootOf(panel) is null)
        {
            return false;
        }
        return id switch
        {
            CommandId.GitStage or CommandId.GitUnstage or CommandId.GitIgnore => GitTargets(panel).Count > 0,
            CommandId.GitStageAll or CommandId.GitCommit => status.ChangeCount > 0,
            CommandId.GitFetch or CommandId.GitPull or CommandId.GitPush => !OperationRunning,
            CommandId.GitResolveConflict => ConflictedTarget(panel) is not null,
            _ => true,
        };
    }

    private bool IsGitChecked(CommandId id) =>
        id == CommandId.ToggleRecentMark && Settings.HighlightsRecentChanges && Settings.RecentChangesMark is not null;

    private async Task ExecuteGit(CommandId id)
    {
        switch (id)
        {
            case CommandId.GitInit:
                await GitInit();
                break;
            case CommandId.GitClone:
                await GitClone();
                break;
            case CommandId.GitStage:
                await GitStage();
                break;
            case CommandId.GitUnstage:
                await GitUnstage();
                break;
            case CommandId.GitStageAll:
                if (GitRootOf(Active) is { } root && await ChangedFilesHaveNoSecrets(root))
                {
                    await RunGit(() => Git.StageAll(root));
                }
                break;
            case CommandId.GitIgnore:
                await GitIgnoreTargets();
                break;
            case CommandId.GitCommit:
                OpenCommit();
                break;
            case CommandId.GitStatus:
                OpenGitStatus();
                break;
            case CommandId.GitDiff:
                await GitDiff();
                break;
            case CommandId.GitShowChanges:
                if (GitStatusOf(Active) is { } status && GitRootOf(Active) is { } changesRoot)
                {
                    ShowChangedFiles(Active, changesRoot, status);
                }
                else
                {
                    _dialogs.Beep();
                }
                break;
            case CommandId.GitHistory:
                OpenHistory();
                break;
            case CommandId.GitCompare:
                await GitCompare();
                break;
            case CommandId.GitResolveConflict:
                await ResolveConflict();
                break;
            case CommandId.GitFetch:
                await RunWithRemote(L("Fetch in corso"), Git.Fetch);
                break;
            case CommandId.GitPull:
                await RunWithRemote(L("Pull in corso"), Git.Pull);
                break;
            case CommandId.GitPush:
                await RunWithRemote(L("Push in corso"), Git.Push);
                break;
            case CommandId.ToggleRecentMark:
                ToggleRecentMark();
                break;
        }
    }

    /// <summary>
    /// Runs a quick git command in the background, then reads everything
    /// again. <paramref name="recover"/> gets the error first and returns
    /// true if it has dealt with it; otherwise the error is shown.
    /// </summary>
    internal async Task<bool> RunGit(Action work, Func<Exception, Task<bool>>? recover = null)
    {
        if (GitBusy)
        {
            _dialogs.Beep();
            return false;
        }
        GitBusy = true;
        Changed?.Invoke();
        Exception? error = null;
        try
        {
            await Task.Run(work);
        }
        catch (Exception e) when (e is GitException or IOException or UnauthorizedAccessException)
        {
            error = e;
        }
        finally
        {
            GitBusy = false;
            RefreshGit();
        }
        if (error is null)
        {
            return true;
        }
        if (recover is null || !await recover(error))
        {
            await _dialogs.ShowError(error.Message);
        }
        return false;
    }

    /// <summary>The same for a command that gives something back; null when it failed.</summary>
    internal async Task<T?> RunGit<T>(Func<T> work) where T : class
    {
        T? result = null;
        return await RunGit(() => { result = work(); }) ? result : null;
    }

    /// <summary>A git command that may take long (clone, fetch, pull, push), with a sheet to stop it; what git said goes to the output pane.</summary>
    private async Task<GitReport?> RunLong(string title, string directory, Func<string, GitCancellation, GitReport> work)
    {
        if (GitBusy || OperationRunning)
        {
            _dialogs.Beep();
            return null;
        }
        GitBusy = true;
        OperationRunning = true;
        var cancellation = new GitCancellation();
        var sheet = _dialogs.BeginProgress(title, cancellation.Cancel);
        GitReport? report = null;
        Exception? error = null;
        try
        {
            report = await Task.Run(() => work(directory, cancellation));
        }
        catch (Exception e) when (e is GitException or IOException)
        {
            error = e;
        }
        finally
        {
            sheet.Close();
            OperationRunning = false;
            GitBusy = false;
            // A pull changes the files; all of them move the branch.
            RefreshGit();
        }
        if (report is not null)
        {
            ShowInOutput(report, directory);
        }
        else if (error is not GitException { Kind: GitErrorKind.Cancelled } && error is not null)
        {
            await _dialogs.ShowError(error.Message);
        }
        return report;
    }

    /// <summary>What a git command said, in the output pane, which opens by itself only if git failed.</summary>
    private void ShowInOutput(GitReport report, string directory)
    {
        AppendOutput(new OutputPiece(Prompt(directory) + report.Command + "\n", OutputKind.Command));
        if (report.Output.Length > 0)
        {
            AppendOutput(new OutputPiece(report.Output + "\n", OutputKind.Text));
        }
        if (!report.Succeeded)
        {
            AppendOutput(new OutputPiece(L("Codice di uscita %d", 1) + "\n", OutputKind.Failure));
            ShowOutput(true);
        }
    }

    private async Task RunWithRemote(string title, Func<string, GitCancellation, GitReport> work)
    {
        if (GitRootOf(Active) is not { } root)
        {
            _dialogs.Beep();
            return;
        }
        await RunLong(title, root, work);
    }

    // Making a repository

    /// <summary>Git → Create Repository: the folder shown becomes a repository.</summary>
    private async Task GitInit()
    {
        var directory = Active.Directory;
        var message = OperatingSystem.IsMacOS()
            ? L("I file restano come sono: viene aggiunta la cartella nascosta .git e, se manca, un file .gitignore che lascia fuori i .DS_Store del Finder.")
            : L("I file restano come sono: viene aggiunta la cartella nascosta .git e, se manca, un file .gitignore che lascia fuori i file che il sistema lascia nelle cartelle.");
        if (!await _dialogs.Confirm(L("Creare un repository git in «%@»?", Paths.LastComponent(directory)), message, L("Crea")))
        {
            return;
        }
        await RunGit(() => Git.Initialize(directory, ignoringSystemFiles: true));
    }

    /// <summary>Git → Clone Repository: a repository copied from an address into a new folder of the one shown.</summary>
    private async Task GitClone()
    {
        var panel = Active;
        var directory = panel.Directory;
        var address = (await _dialogs.AskText(L("Clona repository"),
            L("Indirizzo del repository da clonare (per esempio git@github.com:nome/progetto.git):"), "", L("Continua")))?.Trim();
        if (string.IsNullOrEmpty(address))
        {
            return;
        }
        var name = (await _dialogs.AskText(L("Clona repository"), L("Nome della cartella da creare in %@:", Paths.LastComponent(directory)),
            Git.CloneName(address), L("Clona")))?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return;
        }
        var report = await RunLong(L("Clonazione in corso"), directory, (folder, cancellation) => Git.Clone(address, folder, name, cancellation));
        if (report is { Succeeded: true } && Paths.Same(panel.Directory, directory))
        {
            panel.Navigate(directory, name, recordHistory: false);
        }
    }

    // The index

    /// <summary>Ctrl+S: the changes of the chosen files into the index; a folder stands for everything inside it.</summary>
    private async Task GitStage()
    {
        var panel = Active;
        if (GitRootOf(panel) is not { } root)
        {
            return;
        }
        // Git refuses ignored files: they are left out without a word.
        var paths = GitTargets(panel).Where(t => t.State?.Entry?.Kind != GitStateKind.Ignored).Select(t => t.Path).ToList();
        if (paths.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        if ((await AskAboutSecrets(paths.Select(p => Path.Combine(root, p)), L("aggiungerli allo stage di git"), offersExclude: false)).Choice == SecretsChoice.Cancel)
        {
            return;
        }
        if (await RunGit(() => Git.Stage(paths, root)))
        {
            panel.MarkAll(false);
        }
    }

    /// <summary>
    /// The files git sees changed or new, looked at for secrets before they
    /// all go into the index (Stage All, a commit of everything). False when
    /// the user stops there.
    /// </summary>
    internal async Task<bool> ChangedFilesHaveNoSecrets(string root)
    {
        var status = await Task.Run(() => Git.Status(root));
        var files = status.Entries.Select(e => Path.Combine(root, e.Path.Replace('/', Path.DirectorySeparatorChar))).Where(File.Exists);
        return (await AskAboutSecrets(files, L("aggiungerli allo stage di git"), offersExclude: false)).Choice != SecretsChoice.Cancel;
    }

    /// <summary>Ctrl+U: the chosen files out of the index; the files themselves are not touched.</summary>
    private async Task GitUnstage()
    {
        var panel = Active;
        if (GitRootOf(panel) is not { } root)
        {
            return;
        }
        // Git refuses paths with nothing staged: only those that have.
        var paths = GitTargets(panel).Where(t => t.State is { } state
            && (state.Entry is { Kind: GitStateKind.Changed, Staged: not null } || state.Folder.HasFlag(GitFolderChanges.Staged)))
            .Select(t => t.Path).ToList();
        if (paths.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        if (await RunGit(() => Git.Unstage(paths, root)))
        {
            panel.MarkAll(false);
        }
    }

    /// <summary>Git → Add to .gitignore: the chosen files and folders, by their exact path.</summary>
    private async Task GitIgnoreTargets()
    {
        var panel = Active;
        if (GitRootOf(panel) is not { } root)
        {
            return;
        }
        var targets = GitTargets(panel).Where(t => t.State?.Entry?.Kind != GitStateKind.Ignored).ToList();
        if (targets.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        var paths = targets.Select(t => (t.Path, Directory.Exists(Git.FullPath(root, t.Path)))).ToList();
        // Git goes on following what it already tracks, ignored or not.
        var tracked = targets.Count(t => t.State?.Entry?.Kind != GitStateKind.Untracked);
        if (await RunGit(() => { GitIgnore.Add(paths, root); }))
        {
            panel.MarkAll(false);
            if (tracked > 0)
            {
                await _dialogs.Inform(L("Già seguiti da git: %d", tracked),
                    L("Aggiungerli a .gitignore non basta: git continua a seguirli finché non li togli dal repository con git rm --cached."));
            }
        }
    }

    /// <summary>Shift+Cmd+K: the commit dialog.</summary>
    private void OpenCommit()
    {
        if (GitRootOf(Active) is not { } root || GitStatusOf(Active) is not { } status)
        {
            _dialogs.Beep();
            return;
        }
        GitCommitSession = new GitCommitSession(this, root, status);
        Requested?.Invoke(UiRequest.GitCommit);
    }

    // Looking at the changes

    /// <summary>Ctrl+T: the status of the repository in a window; from there the list goes to the panel beside.</summary>
    private void OpenGitStatus()
    {
        if (GitLocationOf(Active) is not { } location || GitStatusOf(Active) is null)
        {
            _dialogs.Beep();
            return;
        }
        GitStatusSession?.Close();
        GitStatusSession = new GitStatusSession(this, location, ActiveSide == Side.Left ? Side.Right : Side.Left);
        Requested?.Invoke(UiRequest.GitStatus);
    }

    /// <summary>Ctrl+G, and the status window: every changed file of a repository as the list of a panel.</summary>
    internal void ShowChangedFiles(FilePanel panel, string root, GitStatus status)
    {
        var paths = status.Entries.Where(e => e.State.Kind != GitStateKind.Ignored)
            .Select(e => Git.FullPath(root, e.Path))
            .Where(p => FileNode.Of(p) is not null)
            .ToList();
        panel.ShowResults(root, paths);
        panel.Tab.ResultsTitle = L("Modifiche");
        _gitLists.AddOrUpdate(panel.Tab, new GitPanelList(Paths.Standardize(root), null));
        Changed?.Invoke();
    }

    /// <summary>
    /// Option+F3: what has changed in the chosen files since the last commit;
    /// on "..", in the whole folder shown. Untracked files are shown as added.
    /// </summary>
    private async Task GitDiff()
    {
        var panel = Active;
        if (GitRootOf(panel) is not { } root || GitStatusOf(panel) is not { } status)
        {
            return;
        }
        var targets = panel.CursorItem is { IsParentEntry: true } && panel.Marked.Count == 0 ? [] : GitTargets(panel);
        var folder = GitDirectoryPath(panel);
        IReadOnlyList<string> paths = targets.Count == 0 ? (folder.Length == 0 ? [] : [folder]) : targets.Select(t => t.Path).ToList();
        var title = targets.Count == 1 ? Path.GetFileName(targets[0].Path)
            : targets.Count == 0 ? (folder.Length == 0 ? Paths.LastComponent(root) : folder[(folder.LastIndexOf('/') + 1)..])
            : L("%d elementi", targets.Count);
        var scopes = paths.Select(p => p + "/").ToList();
        var untracked = status.Entries.Where(e => e.State.Kind == GitStateKind.Untracked
            && (paths.Count == 0 || paths.Contains(e.Path) || scopes.Any(s => e.Path.StartsWith(s, StringComparison.Ordinal)))).ToList();
        // A file inside an untracked folder has no entry of its own.
        foreach (var target in targets.Where(t => t.State?.Entry?.Kind == GitStateKind.Untracked && untracked.All(u => u.Path != t.Path)))
        {
            var full = Git.FullPath(root, target.Path);
            if (FileNode.Of(full) is not null)
            {
                untracked.Add(new GitEntry(target.Path, GitEntryState.Untracked, Directory.Exists(full)));
            }
        }
        var sections = await RunGit(() =>
        {
            var found = new List<DiffSection>();
            var staged = Git.Diff(paths, staged: true, root);
            if (staged.Length > 0)
            {
                found.Add(new DiffSection(L("In stage"), staged));
            }
            var unstaged = Git.Diff(paths, staged: false, root);
            if (unstaged.Length > 0)
            {
                found.Add(new DiffSection(L("Non in stage"), unstaged));
            }
            var added = new System.Text.StringBuilder();
            foreach (var entry in untracked.Take(DiffSection.UntrackedLimit))
            {
                added.Append(entry.IsDirectory ? L("Cartella non tracciata: %@", entry.Path) + "\n" : Git.DiffOfUntracked(entry.Path, root));
            }
            if (untracked.Count > DiffSection.UntrackedLimit)
            {
                added.Append(L("… e altri %d", untracked.Count - DiffSection.UntrackedLimit)).Append('\n');
            }
            if (added.Length > 0)
            {
                found.Add(new DiffSection(L("Non tracciati"), added.ToString()));
            }
            return found;
        });
        if (sections is not null)
        {
            ShowDiff(sections, title);
        }
    }

    /// <summary>The differences window, with what it is given.</summary>
    internal void ShowDiff(IReadOnlyList<DiffSection> sections, string title)
    {
        GitDiffSession = new GitDiffSession(title, sections);
        Requested?.Invoke(UiRequest.GitDiff);
    }

    /// <summary>
    /// Ctrl+L: the history of the repository in a window; with files chosen
    /// their history, on "..", that of the folder shown. Commits open in the
    /// panel beside the active one.
    /// </summary>
    private void OpenHistory()
    {
        var panel = Active;
        if (GitRootOf(panel) is not { } root)
        {
            _dialogs.Beep();
            return;
        }
        var targets = panel.CursorItem is { IsParentEntry: true } && panel.Marked.Count == 0 ? [] : GitTargets(panel);
        var folder = GitDirectoryPath(panel);
        IReadOnlyList<string> paths = targets.Count == 0 ? (folder.Length == 0 ? [] : [folder]) : targets.Select(t => t.Path).ToList();
        // Only a file can be followed through its renames.
        var single = targets.Count == 1 && File.Exists(Git.FullPath(root, paths[0]));
        GitHistorySession?.Close();
        GitHistorySession = new GitHistorySession(this, GitLocationOf(panel)!, paths, single, ActiveSide == Side.Left ? Side.Right : Side.Left);
        GitHistorySession.Load();
        Requested?.Invoke(UiRequest.GitHistory);
    }

    // Compare with a branch or a commit

    /// <summary>
    /// Git → Compare with Branch or Commit: the active panel lists the files
    /// of its folder that differ from a branch, a tag or a commit; the other
    /// panel shows that folder as it was there.
    /// </summary>
    private async Task GitCompare()
    {
        var panel = Active;
        if (GitRootOf(panel) is not { } root || panel.InArchive)
        {
            _dialogs.Beep();
            return;
        }
        var folder = GitDirectoryPath(panel);
        var typed = (await _dialogs.AskText(L("Confronta con un branch o un commit"),
            L("Un branch, un tag o un commit (per esempio main, v1.0, HEAD~3): i file della cartella sono confrontati con com'erano lì."),
            Settings.LastComparedReference ?? "HEAD~1", L("Confronta")))?.Trim();
        if (string.IsNullOrEmpty(typed))
        {
            return;
        }
        Settings.LastComparedReference = typed;
        var opposite = Other;
        var result = await RunGit(() =>
        {
            var commit = Git.CommitNamed(typed, root);
            var changes = Git.Changes(typed, folder, root);
            return new Tuple<IReadOnlyList<(GitChange Change, string Path)>, string>(changes, GitSnapshots.Make(commit, root));
        });
        if (result is null)
        {
            return;
        }
        var (changes, snapshot) = (result.Item1, result.Item2);
        var paths = changes.Select(c => Git.FullPath(root, c.Path)).Where(p => FileNode.Of(p) is not null).ToList();
        panel.ShowResults(root, paths);
        panel.Tab.ResultsTitle = L("Risultati");
        _gitLists.AddOrUpdate(panel.Tab, new GitPanelList(Paths.Standardize(root), typed));
        opposite.Navigate(folder.Length == 0 ? snapshot : Path.Combine(snapshot, folder.Replace('/', Path.DirectorySeparatorChar)));
        var removed = changes.Count(c => c.Change == GitChange.Deleted);
        var added = changes.Count(c => c.Change == GitChange.Added);
        ShowNotice(L("Rispetto a %1$@: %2$d file diversi, di cui %3$d nuovi; %4$d tolti (sono nell'altro pannello)",
            typed, changes.Count - removed, added, removed));
        Changed?.Invoke();
    }

    /// <summary>Shift+F3 in such a list: the file as it was in the branch or commit, beside the file as it is. False when it is not such a list.</summary>
    internal async Task<bool> CompareWithReference()
    {
        var panel = Active;
        if (GitListOf(panel) is not { Reference: { } reference } list || panel.Marked.Count >= 2
            || panel.CursorItem is not { IsParentEntry: false, IsDirectory: false } item)
        {
            return false;
        }
        var path = Git.RelativePath(item.Path, list.Root) ?? "";
        byte[]? data;
        try
        {
            data = await Task.Run(() => Git.Contents(path, reference, list.Root));
        }
        catch (GitException e)
        {
            await _dialogs.ShowError(e.Message);
            return true;
        }
        if (data is null)
        {
            await _dialogs.Inform(L("«%@» è nuovo", Path.GetFileName(item.Path)), L("In %@ questo file non c'era.", reference));
            return true;
        }
        var folder = Path.Combine(Path.GetTempPath(), "Trifora", "compare", Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(folder);
            var old = Path.Combine(folder, Path.GetFileName(item.Path));
            await File.WriteAllBytesAsync(old, data);
            CompareRequested?.Invoke(new CompareRequest(old, item.Path, reference + ":" + path, item.Path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowError(e.Message);
        }
        return true;
    }

    // Conflicts

    /// <summary>The file under the cursor when git says it is in conflict.</summary>
    private (string File, string Root, string Path)? ConflictedTarget(FilePanel panel)
    {
        if (GitRootOf(panel) is not { } root || panel.CursorItem is not { IsParentEntry: false, IsDirectory: false } item
            || GitStateOf(panel, item)?.Entry?.Kind != GitStateKind.Conflicted || GitPath(panel, item) is not { } path)
        {
            return null;
        }
        return (item.Path, root, path);
    }

    /// <summary>Git → Resolve Conflict: the file under the cursor, when it is in conflict.</summary>
    private async Task ResolveConflict()
    {
        if (ConflictedTarget(Active) is not var (file, root, path))
        {
            _dialogs.Beep();
            return;
        }
        string text;
        try
        {
            text = await File.ReadAllTextAsync(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowError(e.Message);
            return;
        }
        if (ConflictedFile.Parse(text) is not { } conflicted)
        {
            await _dialogs.Inform(L("Nessun segno di conflitto in «%@»", Path.GetFileName(file)),
                L("Se l'hai già sistemato, aggiungilo allo stage (⌃S) per segnarlo risolto."));
            return;
        }
        MergeSession = new MergeSession(this, file, conflicted, root, path);
        Requested?.Invoke(UiRequest.GitMerge);
    }

    // The lists of the Git menu

    /// <summary>One of the lists of the Git menu: branches, stashes, remotes, working trees. Outside a repository one dimmed line says so.</summary>
    public IReadOnlyList<GitMenuItem> GitMenu(GitList kind)
    {
        if (GitRootOf(Active) is not { } root)
        {
            return [new GitMenuItem(L("Il pannello attivo non è in un repository git"))];
        }
        try
        {
            return kind switch
            {
                GitList.Branches => BranchItems(root),
                GitList.Stashes => StashItems(root),
                GitList.Remotes => RemoteItems(root),
                _ => WorktreeItems(root),
            };
        }
        catch (GitException e)
        {
            return [new GitMenuItem(e.Message)];
        }
    }

    private List<GitMenuItem> BranchItems(string root)
    {
        var branches = Git.Branches(root);
        var local = branches.Where(b => !b.IsRemote).ToList();
        var items = new List<GitMenuItem>();
        if (!local.Any(b => b.IsCurrent) && GitStatusOf(Active)?.Commit is { } commit)
        {
            items.Add(new GitMenuItem(L("Nessun branch: commit %@", commit[..Math.Min(7, commit.Length)])));
        }
        foreach (var branch in local)
        {
            var name = branch.Name;
            items.Add(new GitMenuItem(name, () => RunGit(() => Git.SwitchBranch(name, root)), branch.IsCurrent,
                ToolTip: branch.Upstream is { } upstream ? L("Segue %@", upstream) : null));
        }
        // Branches of the remotes that have no local branch yet.
        var names = local.Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        var onlyRemote = branches.Where(b => b.IsRemote && !names.Contains(b.Name.Contains('/') ? b.Name[(b.Name.IndexOf('/') + 1)..] : b.Name)).ToList();
        if (onlyRemote.Count > 0)
        {
            items.Add(new GitMenuItem(L("Branch dei remote"), Children: onlyRemote.Select(b =>
            {
                var name = b.Name;
                return new GitMenuItem(name, () => RunGit(() => Git.TrackBranch(name, root)));
            }).ToList()));
        }
        items.Add(GitMenuItem.Separator);
        items.Add(new GitMenuItem(L("Nuovo branch…"), () => NewBranch(root)));
        var others = local.Where(b => !b.IsCurrent).ToList();
        if (others.Count > 0)
        {
            items.Add(new GitMenuItem(L("Elimina branch"), Children: others.Select(b =>
            {
                var name = b.Name;
                return new GitMenuItem(name + "…", () => DeleteBranch(name, root));
            }).ToList()));
        }
        return items;
    }

    private async Task NewBranch(string root)
    {
        var status = GitStatusOf(Active);
        var from = status?.Branch ?? (status?.Commit is { } commit ? commit[..Math.Min(7, commit.Length)] : "");
        var name = (await _dialogs.AskText(L("Nuovo branch"), L("Nome del branch da creare a partire da %@:", from), "", L("Crea")))?.Trim();
        if (!string.IsNullOrEmpty(name))
        {
            await RunGit(() => Git.CreateBranch(name, root));
        }
    }

    private async Task DeleteBranch(string name, string root)
    {
        if (!await _dialogs.Confirm(L("Eliminare il branch «%@»?", name), L("Viene eliminato solo qui, non sui remote."), L("Elimina")))
        {
            return;
        }
        var force = false;
        await RunGit(() => Git.DeleteBranch(name, root), async error =>
        {
            // Git holds on to commits that are nowhere else: ask again, plainly.
            if (!Git.IsUnmerged(error))
            {
                return false;
            }
            force = await _dialogs.Confirm(L("«%@» ha commit che non sono in nessun altro branch", name),
                L("Eliminandolo quei commit vanno persi.") + "\n\n" + L("L'operazione non può essere annullata."), L("Elimina comunque"), destructive: true);
            return true;
        });
        if (force)
        {
            await RunGit(() => Git.DeleteBranch(name, root, force: true));
        }
    }

    private List<GitMenuItem> StashItems(string root)
    {
        var stashes = Git.Stashes(root);
        var items = new List<GitMenuItem>
        {
            new(L("Metti da parte le modifiche…"), () => StashPush(root)),
            // With nothing put aside there is nothing to take back: no action, dimmed.
            new(L("Riprendi le ultime messe da parte"), stashes.Count == 0 ? null : () => RunGit(() => Git.ApplyStash(stashes[0].Name, keep: false, root))),
        };
        if (stashes.Count == 0)
        {
            return items;
        }
        items.Add(GitMenuItem.Separator);
        foreach (var stash in stashes)
        {
            var name = stash.Name;
            items.Add(new GitMenuItem(stash.Message + " — " + Formatter.Date(stash.Date.LocalDateTime), Children:
            [
                new(L("Applica e conserva"), () => RunGit(() => Git.ApplyStash(name, keep: true, root))),
                new(L("Riprendi"), () => RunGit(() => Git.ApplyStash(name, keep: false, root))),
                new(L("Mostra differenze"), () => ShowStash(name, root)),
                GitMenuItem.Separator,
                new(L("Elimina…"), () => DropStash(name, root)),
            ]));
        }
        return items;
    }

    private async Task StashPush(string root)
    {
        var message = await _dialogs.AskText(L("Metti da parte le modifiche"),
            L("Tutte le modifiche, anche i file nuovi, vengono tolte dalla cartella e conservate: si riprendono dal menu Stash. Descrizione (facoltativa):"),
            "", L("Metti da parte"));
        if (message is not null)
        {
            await RunGit(() => Git.Stash(message, root));
        }
    }

    private async Task ShowStash(string name, string root)
    {
        if (await RunGit(() => Git.ShowStash(name, root)) is { } patch)
        {
            ShowDiff([new DiffSection(name, patch)], name);
        }
    }

    private async Task DropStash(string name, string root)
    {
        if (await _dialogs.Confirm(L("Eliminare %@?", name),
            L("Le modifiche messe da parte vanno perse.") + "\n\n" + L("L'operazione non può essere annullata."), L("Elimina"), destructive: true))
        {
            await RunGit(() => Git.DropStash(name, root));
        }
    }

    private List<GitMenuItem> RemoteItems(string root)
    {
        var remotes = Git.Remotes(root);
        var items = remotes.Select(remote =>
        {
            var name = remote.Name;
            return new GitMenuItem(remote.Name + " — " + remote.Url, Children:
            [
                new(L("Cambia indirizzo…"), () => EditRemote(name, root)),
                new(L("Rimuovi…"), () => RemoveRemote(name, root)),
            ]);
        }).ToList();
        if (items.Count > 0)
        {
            items.Add(GitMenuItem.Separator);
        }
        items.Add(new GitMenuItem(L("Aggiungi remote…"), () => AddRemote(root)));
        return items;
    }

    private async Task AddRemote(string root)
    {
        var taken = (await Task.Run(() => Git.Remotes(root))).Select(r => r.Name).ToList();
        var name = (await _dialogs.AskText(L("Aggiungi remote"), L("Nome del remote:"), taken.Contains("origin") ? "" : "origin", L("Continua")))?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return;
        }
        var url = (await _dialogs.AskText(L("Aggiungi remote"), L("Indirizzo di «%@» (per esempio git@github.com:nome/progetto.git):", name), "", L("Aggiungi")))?.Trim();
        if (!string.IsNullOrEmpty(url))
        {
            await RunGit(() => Git.AddRemote(name, url, root));
        }
    }

    private async Task EditRemote(string name, string root)
    {
        var current = (await Task.Run(() => Git.Remotes(root))).FirstOrDefault(r => r.Name == name)?.Url ?? "";
        var url = (await _dialogs.AskText(L("Cambia indirizzo"), L("Nuovo indirizzo di «%@»:", name), current, L("Cambia")))?.Trim();
        if (!string.IsNullOrEmpty(url) && url != current)
        {
            await RunGit(() => Git.SetRemoteUrl(name, url, root));
        }
    }

    private async Task RemoveRemote(string name, string root)
    {
        if (await _dialogs.Confirm(L("Rimuovere il remote «%@»?", name), L("Il repository smette di conoscerlo; ciò che è sul remote resta com'è."), L("Rimuovi")))
        {
            await RunGit(() => Git.RemoveRemote(name, root));
        }
    }

    /// <summary>The working trees of the repository, the one shown ticked; a choice opens it in a new tab.</summary>
    private List<GitMenuItem> WorktreeItems(string root)
    {
        var trees = Git.Worktrees(root).Where(t => !t.IsBare).ToList();
        var here = TransferPlan.RealPath(root);
        bool IsHere(GitWorktree tree) => string.Equals(TransferPlan.RealPath(tree.Path), here, Paths.Comparison);
        string Title(GitWorktree tree) =>
            (tree.Branch ?? (tree.Head is { } head ? L("commit %@", head[..Math.Min(7, head.Length)]) : "?")) + " — " + Abbreviate(tree.Path);
        var items = trees.Select(tree =>
        {
            var path = tree.Path;
            return new GitMenuItem(tree.IsPrunable ? Title(tree) + "  " + L("(cartella sparita)") : Title(tree),
                tree.IsPrunable ? null : () => OpenWorktree(path), IsHere(tree),
                ToolTip: tree.IsLocked ? L("Bloccato: git non lo rimuove né lo dimentica") : null);
        }).ToList();
        items.Add(GitMenuItem.Separator);
        items.Add(new GitMenuItem(L("Nuovo worktree…"), () => NewWorktree(root)));
        var removable = trees.Where(t => !t.IsMain && !t.IsPrunable && !IsHere(t)).ToList();
        if (removable.Count > 0)
        {
            items.Add(new GitMenuItem(L("Rimuovi worktree"), Children: removable.Select(tree =>
            {
                var path = tree.Path;
                return new GitMenuItem(Title(tree) + "…", () => RemoveWorktree(path, root));
            }).ToList()));
        }
        if (trees.Any(t => t.IsPrunable))
        {
            items.Add(new GitMenuItem(L("Dimentica i worktree spariti"), () => RunGit(() => Git.PruneWorktrees(root))));
        }
        return items;
    }

    private Task OpenWorktree(string path)
    {
        Active.NewTab(path);
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>A branch and a folder asked for; the working tree made and opened in a new tab.</summary>
    private async Task NewWorktree(string root)
    {
        var status = GitStatusOf(Active);
        var from = status?.Branch ?? (status?.Commit is { } commit ? commit[..Math.Min(7, commit.Length)] : "");
        var branch = (await _dialogs.AskText(L("Nuovo worktree"),
            L("Branch da aprire nel nuovo worktree. Un nome che non esiste ancora crea un branch nuovo da %@:", from), "", L("Avanti")))?.Trim();
        if (string.IsNullOrEmpty(branch))
        {
            return;
        }
        var branches = await Task.Run(() => Git.Branches(root));
        var exists = branches.Any(b => !b.IsRemote && b.Name == branch);
        var onRemote = branches.Any(b => b.IsRemote && b.Name.EndsWith("/" + branch, StringComparison.Ordinal));
        var main = await Task.Run(() => Git.Worktrees(root)) is [var first, ..] ? first.Path : root;
        var folder = (await _dialogs.AskText(L("Nuovo worktree"), L("Cartella del worktree, che non deve esistere:"),
            Git.SuggestedWorktreePath(branch, main), L("Crea")))?.Trim();
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }
        var path = Paths.Standardize(Paths.ExpandTilde(folder));
        if (await RunGit(() => Git.AddWorktree(path, branch, createBranch: !exists && !onRemote, root)))
        {
            await OpenWorktree(path);
        }
    }

    private async Task RemoveWorktree(string path, string root)
    {
        var shown = Abbreviate(path);
        if (!await _dialogs.Confirm(L("Rimuovere il worktree %@?", shown),
            L("La cartella viene eliminata; il branch e i suoi commit restano nel repository."), L("Rimuovi")))
        {
            return;
        }
        var force = false;
        await RunGit(() => Git.RemoveWorktree(path, root), async error =>
        {
            if (!Git.IsDirtyWorktree(error))
            {
                return false;
            }
            force = await _dialogs.Confirm(L("%@ ha modifiche non in un commit o file nuovi", shown),
                L("Rimuovendolo quelle modifiche vanno perse.") + "\n\n" + L("L'operazione non può essere annullata."), L("Rimuovi comunque"), destructive: true);
            return true;
        });
        if (force)
        {
            await RunGit(() => Git.RemoveWorktree(path, root, force: true));
        }
    }
}

/// <summary>
/// The files of past commits, kept as tar archives so that a panel can walk
/// through a commit as through any other archive. They live in a folder of
/// caches, so a tab left inside a commit opens again at the next launch, and
/// are thrown away after a week.
/// </summary>
/// <remarks>As Bifora's <c>GitSnapshots</c> in <c>GitHistory.swift</c>.</remarks>
public static class GitSnapshots
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    private static int _pruned;

    /// <summary>Where the archives go: the system's folder of caches, or beside the settings of the tests.</summary>
    public static string Folder
    {
        get
        {
            if (Environment.GetEnvironmentVariable("TRIFORA_SETTINGS_DIR") is { Length: > 0 } settings)
            {
                return Path.Combine(settings, "commits");
            }
            if (OperatingSystem.IsMacOS())
            {
                return Path.Combine(Paths.Home, "Library", "Caches", "Trifora", "commits");
            }
            if (OperatingSystem.IsWindows())
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Trifora", "Cache", "commits");
            }
            var cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(Paths.Home, ".cache");
            return Path.Combine(cache, "trifora", "commits");
        }
    }

    /// <summary>Where the archive of a commit is, or will be: named after the repository and the commit.</summary>
    public static string Archive(GitCommit commit, string root)
    {
        var repository = Paths.LastComponent(root).Replace('/', '-').Replace(':', '-').Replace('\\', '-');
        return Path.Combine(Folder, $"{repository} @ {commit.Hash[..Math.Min(10, commit.Hash.Length)]}.tar");
    }

    /// <summary>Makes the archive of a commit, unless it is already there: a commit never changes.</summary>
    public static string Make(GitCommit commit, string root)
    {
        Directory.CreateDirectory(Folder);
        if (Interlocked.Exchange(ref _pruned, 1) == 0)
        {
            Prune();
        }
        var archive = Archive(commit, root);
        if (!File.Exists(archive))
        {
            Git.Export(commit.Hash, archive, root);
        }
        return archive;
    }

    private static void Prune()
    {
        var old = DateTime.Now - Lifetime;
        foreach (var file in Directory.EnumerateFiles(Folder))
        {
            try
            {
                if (File.GetLastWriteTime(file) < old)
                {
                    File.Delete(file);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Still open somewhere: next time.
            }
        }
    }
}
