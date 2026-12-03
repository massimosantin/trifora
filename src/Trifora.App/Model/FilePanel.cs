using Trifora.Core;

namespace Trifora.App.Model;

public enum Side { Left, Right }

/// <summary>
/// One tab of a panel: its folder, sort order and history, and while shown,
/// its cursor, marks and quick filter.
/// </summary>
public sealed class PanelTab
{
    public PanelTab(string directory, FileSortOrder sort = default)
    {
        Directory = directory;
        Sort = sort;
    }

    public string Directory { get; set; }
    public FileSortOrder Sort { get; set; }
    public List<string> Back { get; } = [];
    public List<string> Forward { get; } = [];
    public string? CursorName { get; set; }
    public int TopRow { get; set; }
    public HashSet<string> Marked { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> FolderSizes { get; } = new(StringComparer.Ordinal);
    public string Filter { get; set; } = "";
    public bool FilterOpen { get; set; }

    /// <summary>The files a search found, shown instead of the folder; null for a folder.</summary>
    public List<string>? Results { get; set; }

    public string Title => Results is null ? Paths.LastComponent(Directory) : ResultsTitle ?? Texts.L("Risultati");

    /// <summary>The title of a results list made by another command than a search (Git's changed files).</summary>
    public string? ResultsTitle { get; set; }

    public PanelTab Duplicate()
    {
        var copy = new PanelTab(Directory, Sort) { CursorName = CursorName };
        copy.Back.AddRange(Back);
        copy.Forward.AddRange(Forward);
        return copy;
    }
}

/// <summary>
/// One of the two panels: its tabs, and the list of the tab shown with
/// cursor, marks, sorting, quick filter, history and a watch on the folder.
/// </summary>
/// <remarks>Behaviour as in Bifora's <c>PanelViewController.swift</c> and <c>PaneController.swift</c>.</remarks>
public sealed class FilePanel : IDisposable
{
    private readonly Action<Action> _post;
    private List<FileItem> _all = [];
    private List<FileItem> _items = [];
    private FolderWatcher? _watcher;
    private CancellationTokenSource? _refreshDelay;

    /// <param name="post">Runs an action on the UI thread (the watcher reports on others).</param>
    public FilePanel(Side side, IEnumerable<PanelTab> tabs, int selected, Action<Action> post)
    {
        Side = side;
        _post = post;
        Tabs.AddRange(tabs);
        if (Tabs.Count == 0)
        {
            Tabs.Add(new PanelTab(Paths.Home));
        }
        SelectedIndex = Math.Clamp(selected, 0, Tabs.Count - 1);
        // First of the handlers: what the status line counts is counted again
        // after any change but a move of the cursor.
        Changed += () =>
        {
            if (!_cursorMoveOnly)
            {
                _summary = null;
            }
        };
    }

    /// <summary>What the status line says of the rows shown, counted once per change.</summary>
    public PanelSummary Summary => _summary ??= Summarize();

    private PanelSummary? _summary;
    private bool _cursorMoveOnly;

    private PanelSummary Summarize()
    {
        int files = 0, folders = 0, marked = 0;
        long size = 0, markedSize = 0;
        foreach (var item in _items)
        {
            if (item.IsParentEntry)
            {
                continue;
            }
            var itemSize = SizeOf(item) ?? 0;
            size += itemSize;
            if (item.IsNavigable)
            {
                folders++;
            }
            else
            {
                files++;
            }
            if (Tab.Marked.Contains(item.Name))
            {
                marked++;
                markedSize += itemSize;
            }
        }
        var all = _all.Count(i => !i.IsParentEntry);
        return new PanelSummary(files, folders, size, marked, markedSize, all - files - folders);
    }

    public Side Side { get; }
    public List<PanelTab> Tabs { get; } = [];
    public int SelectedIndex { get; private set; }
    public PanelTab Tab => Tabs[SelectedIndex];
    public string Directory => Tab.Directory;

    /// <summary>The rows shown: "..", folders, files, after the quick filter.</summary>
    public IReadOnlyList<FileItem> Items => _items;

    /// <summary>Every row of the folder, before the quick filter.</summary>
    public IReadOnlyList<FileItem> AllItems => _all;

    public int Cursor { get; private set; }
    public FileItem? CursorItem => Cursor >= 0 && Cursor < _items.Count ? _items[Cursor] : null;
    public string? Error { get; private set; }

    /// <summary>Where the panel is inside an archive; null in a real folder.</summary>
    public ArchiveLocation? Archive { get; private set; }

    public bool InArchive => Archive is not null;

    /// <summary>The password known for an archive, given by the workspace (a 7z whose names are encrypted needs it to list).</summary>
    public Func<string, string?>? PassphraseFor { get; set; }

    /// <summary>The copies of archives found inside archives, shared by both panels: leaving one goes back where it was found.</summary>
    public NestedArchives? Nested { get; set; }

    /// <summary>Set by the workspace: the columns that need more than name, size and date.</summary>
    public IReadOnlySet<SortKey> DetailColumns { get; set; } = new HashSet<SortKey>();

    /// <summary>Set by the workspace: whether hidden files are listed.</summary>
    public bool ShowHidden { get; set; }

    /// <summary>The tabs closed lately, the latest last, for Reopen Closed Tab.</summary>
    public List<PanelTab> ClosedTabs { get; } = [];

    /// <summary>Whether the panel shows the results of a search rather than a folder.</summary>
    public bool InResults => Tab.Results is not null;

    /// <summary>
    /// Shows the files a search found as the list of the panel, names with
    /// their folder under <paramref name="root"/>: they can be copied, moved,
    /// renamed, packed together; ".." goes back to the folder searched.
    /// </summary>
    public void ShowResults(string root, IEnumerable<string> paths)
    {
        var tab = Tab;
        if (!string.Equals(Paths.Standardize(root), tab.Directory, Paths.Comparison))
        {
            tab.Back.Add(tab.Directory);
            tab.Forward.Clear();
        }
        tab.Directory = Paths.Standardize(root);
        tab.Results = paths.ToList();
        tab.ResultsTitle = null;
        tab.Marked.Clear();
        tab.FolderSizes.Clear();
        tab.Filter = "";
        tab.FilterOpen = false;
        Archive = null;
        Error = null;
        LeaveRemote();
        Show(ResultItems(tab), null);
        Watch();
    }

    /// <summary>The rows of a results list: what still exists, named by its path under the folder searched.</summary>
    private static List<FileItem> ResultItems(PanelTab tab)
    {
        var items = new List<FileItem>();
        // What went away is left out, not forgotten: a rename puts the new name in its place afterwards.
        foreach (var path in tab.Results!.Where(p => FileNode.Of(p) is not null))
        {
            FileSystemInfo info = System.IO.Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            var relative = Path.GetRelativePath(tab.Directory, path);
            items.Add(new FileItem
            {
                Path = info.FullName,
                Name = relative.StartsWith("..", StringComparison.Ordinal) ? path : relative,
                IsDirectory = info is DirectoryInfo,
                IsSymlink = info.LinkTarget is not null,
                IsHidden = info.Name.StartsWith('.'),
                Size = info is FileInfo file && file.Exists ? file.Length : 0,
                Modified = info.LastWriteTime,
            });
        }
        return items;
    }

    /// <summary>After a rename in a results list: the file keeps its place under its new name.</summary>
    public void ReplaceResult(string oldPath, string newPath)
    {
        if (Tab.Results is not { } results)
        {
            return;
        }
        var index = results.FindIndex(p => string.Equals(p, oldPath, Paths.Comparison));
        if (index >= 0)
        {
            results[index] = newPath;
        }
        Show(ResultItems(Tab), Path.GetRelativePath(Directory, newPath));
    }

    /// <summary>Raised after anything shown changes: rows, cursor, marks, tabs.</summary>
    public event Action? Changed;

    /// <summary>Raised when the folder shown is a new one (not a refresh).</summary>
    public event Action<string>? Visited;

    /// <summary>Lets the tests and the UI wait for a refresh caused by the watcher.</summary>
    public event Action? Refreshed;

    public IReadOnlyCollection<string> Marked => Tab.Marked;

    // Loading

    /// <summary>Shows <paramref name="directory"/>; false (and the panel unchanged) when it cannot be read.</summary>
    public bool Navigate(string directory, string? cursorName = null, bool recordHistory = true)
    {
        if (RemoteLocation.IsAddress(directory))
        {
            return NavigateRemote(directory, cursorName, recordHistory, quiet: false);
        }
        var target = Paths.Standardize(directory);
        if (Nested?.Redirect(target) is { } found)
        {
            // Up out of an archive found inside another, or taken from a server: back where it was, on it.
            if (RemoteLocation.IsAddress(found.Directory))
            {
                return NavigateRemote(found.Directory, found.Name, recordHistory, quiet: false);
            }
            target = found.Directory;
            cursorName = found.Name;
        }
        IReadOnlyList<FileItem> listed;
        ArchiveLocation? archive;
        try
        {
            (listed, archive) = Load(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Error = e.Message;
            Changed?.Invoke();
            return false;
        }
        var tab = Tab;
        var same = string.Equals(target, tab.Directory, Paths.Comparison) && tab.Results is null;
        tab.Results = null;
        if (!same)
        {
            if (recordHistory)
            {
                tab.Back.Add(tab.Directory);
                tab.Forward.Clear();
            }
            tab.Directory = target;
            tab.Marked.Clear();
            tab.FolderSizes.Clear();
            tab.Filter = "";
            tab.FilterOpen = false;
            tab.TopRow = 0;
        }
        Error = null;
        Archive = archive;
        LeaveRemote();
        Show(listed, cursorName ?? (same ? CursorItem?.Name : null));
        Watch();
        if (!same)
        {
            Visited?.Invoke(target);
        }
        return true;
    }

    /// <summary>
    /// The rows of a real folder, or of a folder inside an archive: a path
    /// that goes on past an archive file (<c>/a/b.zip/docs</c>) is one.
    /// </summary>
    private (IReadOnlyList<FileItem> Items, ArchiveLocation? Archive) Load(string target)
    {
        if (System.IO.Directory.Exists(target))
        {
            return (DirectoryListing.Load(target, ShowHidden, DetailColumns.Count > 0 ? DetailColumns : null), null);
        }
        if (Trifora.Core.Archive.Locate(target) is { } location && Trifora.Core.Archive.CanBrowse(location.Archive))
        {
            return (Trifora.Core.Archive.Items(location, ShowHidden, PassphraseFor?.Invoke(location.Archive)), location);
        }
        throw new DirectoryNotFoundException(target);
    }

    /// <summary>Whether a folder can still be shown: it exists, or its archive does.</summary>
    private static bool Exists(string directory) =>
        System.IO.Directory.Exists(directory)
        || (Trifora.Core.Archive.Locate(directory) is { } location && File.Exists(location.Archive));

    /// <summary>Reads the folder again, keeping cursor and marks; falls back to the nearest existing ancestor.</summary>
    public void Refresh()
    {
        if (RemoteLocation.IsAddress(Tab.Directory) && Tab.Results is null)
        {
            NavigateRemote(Tab.Directory, CursorItem?.Name, recordHistory: false, quiet: true);
            return;
        }
        if (Tab.Results is not null)
        {
            // A results list keeps what still exists.
            Show(ResultItems(Tab), CursorItem?.Name);
            return;
        }
        var directory = Directory;
        while (!Exists(directory))
        {
            var parent = Paths.Parent(directory);
            if (parent is null)
            {
                directory = Paths.Home;
                break;
            }
            directory = parent;
        }
        if (!string.Equals(directory, Directory, Paths.Comparison))
        {
            // The folder went away: the nearest one still there, as Bifora does.
            var child = Paths.LastComponent(FirstStepBelow(directory, Directory));
            Navigate(directory, child, recordHistory: false);
            return;
        }
        Navigate(directory, CursorItem?.Name, recordHistory: false);
    }

    private static string FirstStepBelow(string ancestor, string path)
    {
        var current = path;
        for (var parent = Paths.Parent(current); parent is not null; parent = Paths.Parent(current))
        {
            if (string.Equals(parent, ancestor, Paths.Comparison))
            {
                return current;
            }
            current = parent;
        }
        return path;
    }

    /// <summary>Shows the tab selected without recording a visit: after switching tabs, or at launch.</summary>
    public void ShowSelectedTab()
    {
        var tab = Tab;
        if (tab.Results is null && Nested?.Redirect(tab.Directory) is { } found)
        {
            tab.Directory = found.Directory;
            tab.CursorName = found.Name;
        }
        if (RemoteLocation.IsAddress(tab.Directory) && tab.Results is null)
        {
            // A folder of a server: an empty list until it comes.
            var cursor = tab.CursorName;
            LeaveRemote();
            Archive = null;
            Error = null;
            Show([], null);
            Watch();
            NavigateRemote(tab.Directory, cursor, recordHistory: false, quiet: false);
            return;
        }
        LeaveRemote();
        if (tab.Results is not null)
        {
            Archive = null;
            Show(ResultItems(tab), tab.CursorName);
            Watch();
            return;
        }
        if (!Exists(tab.Directory))
        {
            // The folder of a tab may have gone since: the nearest existing ancestor.
            var directory = tab.Directory;
            while (!Exists(directory) && Paths.Parent(directory) is { } parent)
            {
                directory = parent;
            }
            tab.Directory = Exists(directory) ? directory : Paths.Home;
        }
        try
        {
            var (items, archive) = Load(tab.Directory);
            Archive = archive;
            Show(items, tab.CursorName);
            Error = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // An archive that cannot be read any more: its folder instead.
            if (Trifora.Core.Archive.Locate(tab.Directory) is { } location && Paths.Parent(location.Archive) is { } folder)
            {
                tab.Directory = folder;
                tab.CursorName = Path.GetFileName(location.Archive);
                Archive = null;
                Show(DirectoryListing.Load(folder, ShowHidden), tab.CursorName);
                Error = e.Message;
                Watch();
                return;
            }
            Error = e.Message;
            Show([], null);
        }
        Watch();
    }

    private void Show(IReadOnlyList<FileItem> listed, string? cursorName)
    {
        var tab = Tab;
        var sorted = DirectoryListing.Sort(listed, tab.Sort, tab.FolderSizes);
        var all = new List<FileItem>(sorted.Count + 1);
        if (tab.Results is not null)
        {
            // ".." of a results list goes back to the folder searched.
            all.Add(FileItem.ParentEntry(tab.Directory) with { Path = tab.Directory });
        }
        else if (Paths.Parent(tab.Directory) is { } parent)
        {
            all.Add(RemoteLocation.IsAddress(tab.Directory) ? FileItem.ParentEntry(tab.Directory) with { Path = parent } : FileItem.ParentEntry(tab.Directory));
        }
        all.AddRange(sorted);
        _all = all;
        if (tab.Marked.Count > 0 || tab.FolderSizes.Count > 0)
        {
            var names = all.Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
            tab.Marked.IntersectWith(names);
            foreach (var gone in tab.FolderSizes.Keys.Where(k => !names.Contains(k)).ToList())
            {
                tab.FolderSizes.Remove(gone);
            }
        }
        ApplyFilter(cursorName);
    }

    private void ApplyFilter(string? cursorName)
    {
        var tab = Tab;
        var previousRow = Cursor;
        _items = tab.Filter.Trim().Length == 0
            ? _all
            : _all.Where(i => i.IsParentEntry || QuickFilter.Matches(i.Name, tab.Filter)).ToList();
        var index = cursorName is null ? -1 : _items.FindIndex(i => i.Name == cursorName);
        if (index < 0 && cursorName is not null)
        {
            index = _items.FindIndex(i => string.Equals(i.Name, cursorName, Paths.Comparison));
        }
        Cursor = index >= 0 ? index : Math.Clamp(previousRow, 0, Math.Max(0, _items.Count - 1));
        tab.CursorName = CursorItem?.Name;
        Changed?.Invoke();
    }

    // Watching the folder

    private int _watchGeneration;

    /// <summary>
    /// Watches the folder shown. Starting a watcher can take seconds (FSEvents
    /// on macOS), so it is made off the UI thread; one started for a folder
    /// left meanwhile is thrown away.
    /// </summary>
    private void Watch()
    {
        var generation = Interlocked.Increment(ref _watchGeneration);
        // Disposed apart: the handlers of the new watcher must not hold the old one.
        if (Interlocked.Exchange(ref _watcher, null) is { } old)
        {
            _ = Task.Run(old.Dispose);
        }
        var directory = Directory;
        // An archive is read once, a results list is a list: F2 reads them again.
        var skip = InArchive || InResults || RemoteLocation.IsAddress(directory);
        var listed = skip ? DateTime.MinValue : LastWrite(directory);
        _ = Task.Run(() =>
        {
            if (skip || _disposed)
            {
                return;
            }
            try
            {
                var watcher = FolderWatcher.Start(directory);
                watcher.Changed += lost =>
                {
                    if (generation == Volatile.Read(ref _watchGeneration))
                    {
                        if (lost)
                        {
                            // The watcher may have stopped: the refresh starts a new one.
                            _rewatch = true;
                        }
                        ScheduleRefresh();
                    }
                };
                if (generation != Volatile.Read(ref _watchGeneration) || _disposed)
                {
                    watcher.Dispose();
                    return;
                }
                Interlocked.Exchange(ref _watcher, watcher)?.Dispose();
                // Disposed meanwhile, after the check above: the watcher would outlive the panel.
                if (_disposed)
                {
                    Interlocked.Exchange(ref _watcher, null)?.Dispose();
                }
                // What changed while the watcher was starting went unseen: the
                // folder's date says whether there was anything.
                if (LastWrite(directory) != listed)
                {
                    ScheduleRefresh();
                }
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // Some volumes cannot be watched: the list refreshes after each operation only.
            }
        });
    }

    private static DateTime LastWrite(string directory)
    {
        try
        {
            // Of the folder itself, when the path is a link to it.
            return System.IO.Directory.GetLastWriteTimeUtc(TransferPlan.RealPath(directory));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    /// <summary>Changes come in bursts: one refresh a quarter of a second after the last.</summary>
    private void ScheduleRefresh()
    {
        if (_disposed)
        {
            return;
        }
        // The sources are only cancelled, never disposed: the watcher reports
        // on other threads, and one may still arrive after the panel closed.
        var delay = new CancellationTokenSource();
        Interlocked.Exchange(ref _refreshDelay, delay)?.Cancel();
        _ = Task.Delay(250, delay.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled && !_disposed)
            {
                _post(RefreshInBackground);
            }
        }, TaskScheduler.Default);
    }

    private volatile bool _rewatch;
    private int _listingGeneration;

    /// <summary>
    /// What the watcher saw: the folder is read again off the UI thread, so
    /// that a folder of tens of thousands of files changing all the time
    /// (a build, an install) does not hold up the keyboard; the rows are
    /// replaced on the UI thread, cursor and marks kept. Anything but a
    /// plain folder of this computer is read again as F2 would.
    /// </summary>
    private void RefreshInBackground()
    {
        var tab = Tab;
        var directory = tab.Directory;
        var rewatch = _rewatch;
        _rewatch = false;
        if (_disposed)
        {
            return;
        }
        if (rewatch || tab.Results is not null || InArchive || IsRemote || RemoteLocation.IsAddress(directory) || !System.IO.Directory.Exists(directory))
        {
            Refresh();
            Refreshed?.Invoke();
            return;
        }
        var generation = ++_listingGeneration;
        var showHidden = ShowHidden;
        var details = DetailColumns;
        _ = Task.Run(() =>
        {
            IReadOnlyList<FileItem>? listed = null;
            try
            {
                listed = DirectoryListing.Load(directory, showHidden, details.Count > 0 ? details : null);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Read again on the UI thread, which shows what went wrong.
            }
            _post(() =>
            {
                // Only the last reading counts; one for a folder or a tab left meanwhile is dropped.
                if (_disposed || generation != _listingGeneration)
                {
                    return;
                }
                if (listed is not null && ReferenceEquals(tab, Tab) && tab.Results is null && !InArchive && !IsRemote
                    && string.Equals(directory, tab.Directory, Paths.Comparison) && showHidden == ShowHidden && ReferenceEquals(details, DetailColumns))
                {
                    Error = null;
                    Show(listed, CursorItem?.Name);
                }
                else if (ReferenceEquals(tab, Tab) && string.Equals(directory, tab.Directory, Paths.Comparison))
                {
                    Refresh();
                }
                Refreshed?.Invoke();
            });
        });
    }

    // Folders of servers and containers: listed by the workspace (Workspace.Remote.cs) in the background

    /// <summary>The server or container whose folder is shown, with that folder; null on this computer.</summary>
    public RemoteLocation? Remote { get; private set; }

    public bool IsRemote => Remote is not null;

    /// <summary>Lists a folder of a server or a container in the background, then calls <see cref="ShowRemote"/>; set by the workspace.</summary>
    public Action<FilePanel, RemoteRequest>? RemoteLister { get; set; }

    /// <summary>What the panel is waiting for ("Connecting to…"), shown in its status line; null when nothing.</summary>
    public string? Pending { get; private set; }

    /// <summary>Tells apart the answers of two remote listings: only the last one asked is shown.</summary>
    public int RemoteGeneration { get; private set; }

    private bool NavigateRemote(string address, string? cursorName, bool recordHistory, bool quiet)
    {
        if (RemoteLocation.Parse(address) is not { } location || RemoteLister is null)
        {
            Error = Texts.L("Indirizzo non valido");
            Changed?.Invoke();
            return false;
        }
        RemoteLister(this, new RemoteRequest(location, cursorName, recordHistory, quiet));
        return true;
    }

    /// <summary>A remote listing starts: what answers before it is ignored.</summary>
    public int BeginRemote(string pending)
    {
        Pending = pending;
        Changed?.Invoke();
        return ++RemoteGeneration;
    }

    private void LeaveRemote()
    {
        Remote = null;
        Pending = null;
        RemoteGeneration++;
    }

    /// <summary>Shows the folder of a server listed for <paramref name="generation"/>; false when another listing was asked meanwhile.</summary>
    public bool ShowRemote(int generation, RemoteLocation location, IReadOnlyList<FileItem> listed, string? cursorName, bool recordHistory)
    {
        if (generation != RemoteGeneration)
        {
            return false;
        }
        var tab = Tab;
        var address = location.Address;
        var same = string.Equals(address, tab.Directory, StringComparison.Ordinal) && tab.Results is null;
        var cursor = cursorName ?? (same ? (IsRemote ? CursorItem?.Name : tab.CursorName) : null);
        tab.Results = null;
        if (!same)
        {
            if (recordHistory)
            {
                tab.Back.Add(tab.Directory);
                tab.Forward.Clear();
            }
            tab.Directory = address;
            tab.Marked.Clear();
            tab.FolderSizes.Clear();
            tab.Filter = "";
            tab.FilterOpen = false;
            tab.TopRow = 0;
        }
        Error = null;
        Archive = null;
        Remote = location;
        Pending = null;
        Show(listed.Where(i => ShowHidden || !i.IsHidden).ToList(), cursor);
        Watch();
        if (!same)
        {
            Visited?.Invoke(address);
        }
        return true;
    }

    /// <summary>
    /// A remote listing failed: the panel stays where it was; a tab that was
    /// waiting for its first listing goes to <paramref name="fallback"/> instead.
    /// </summary>
    public void FailRemote(int generation, string? error, string fallback)
    {
        if (generation != RemoteGeneration)
        {
            return;
        }
        Pending = null;
        if (RemoteLocation.IsAddress(Tab.Directory) && !IsRemote)
        {
            Navigate(fallback, recordHistory: false);
        }
        Error = error;
        Changed?.Invoke();
    }

    // Cursor and marks

    public void SetCursor(int row)
    {
        if (_items.Count == 0)
        {
            return;
        }
        Cursor = Math.Clamp(row, 0, _items.Count - 1);
        Tab.CursorName = CursorItem?.Name;
        _cursorMoveOnly = true;
        try
        {
            Changed?.Invoke();
        }
        finally
        {
            _cursorMoveOnly = false;
        }
    }

    public void SetCursor(string name)
    {
        var index = _items.FindIndex(i => i.Name == name);
        if (index >= 0)
        {
            SetCursor(index);
        }
    }

    /// <summary>Marks or unmarks the row and moves the cursor by <paramref name="advance"/>.</summary>
    public void ToggleMark(int row, int advance)
    {
        if (row < 0 || row >= _items.Count)
        {
            return;
        }
        var item = _items[row];
        if (!item.IsParentEntry && !Tab.Marked.Remove(item.Name))
        {
            Tab.Marked.Add(item.Name);
        }
        Cursor = Math.Clamp(row + advance, 0, _items.Count - 1);
        Tab.CursorName = CursorItem?.Name;
        Changed?.Invoke();
    }

    public bool IsMarked(FileItem item) => Tab.Marked.Contains(item.Name);

    /// <summary>Marks exactly these names (Compare Folders).</summary>
    public void SetMarks(IEnumerable<string> names)
    {
        Tab.Marked.Clear();
        Tab.Marked.UnionWith(names);
        Changed?.Invoke();
    }

    public void MarkAll(bool marked)
    {
        if (marked)
        {
            foreach (var item in _items.Where(i => !i.IsParentEntry))
            {
                Tab.Marked.Add(item.Name);
            }
        }
        else
        {
            Tab.Marked.Clear();
        }
        Changed?.Invoke();
    }

    /// <summary>Select Group / Deselect Group: the names that match the pattern, folders included.</summary>
    public void MarkGroup(string pattern, bool marked)
    {
        foreach (var item in _items.Where(i => !i.IsParentEntry && Wildcard.Matches(i.Name, pattern)))
        {
            if (marked)
            {
                Tab.Marked.Add(item.Name);
            }
            else
            {
                Tab.Marked.Remove(item.Name);
            }
        }
        Changed?.Invoke();
    }

    public void InvertMarks()
    {
        foreach (var item in _items.Where(i => !i.IsParentEntry))
        {
            if (!Tab.Marked.Remove(item.Name))
            {
                Tab.Marked.Add(item.Name);
            }
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// What a command acts on: the marked rows shown, or else the row under
    /// the cursor (never ".."). Marked rows hidden by the quick filter are left out.
    /// </summary>
    public IReadOnlyList<FileItem> Targets()
    {
        var marked = _items.Where(i => !i.IsParentEntry && Tab.Marked.Contains(i.Name)).ToList();
        if (marked.Count > 0)
        {
            return marked;
        }
        return CursorItem is { IsParentEntry: false } item ? [item] : [];
    }

    /// <summary>The size shown for a row: a file's, or a folder's once computed.</summary>
    public long? SizeOf(FileItem item) =>
        item.IsDirectory ? (Tab.FolderSizes.TryGetValue(item.Name, out var size) ? size : null) : item.Size;

    /// <summary>Computes the size of a folder in the background, then shows it.</summary>
    public void ComputeSize(FileItem folder)
    {
        var tab = Tab;
        var path = folder.Path;
        _ = Task.Run(() =>
        {
            long size;
            if (folder.InArchive && Trifora.Core.Archive.Locate(path) is { } location)
            {
                try
                {
                    size = Trifora.Core.Archive.List(location.Archive, PassphraseFor?.Invoke(location.Archive)).TreeSize(location.InnerPath);
                }
                catch (ArchiveException)
                {
                    size = 0;
                }
            }
            else
            {
                size = FileOperation.TreeSize(path);
            }
            _post(() =>
            {
                tab.FolderSizes[folder.Name] = size;
                if (ReferenceEquals(tab, Tab))
                {
                    if (tab.Sort.Key == SortKey.Size)
                    {
                        Show(_all.Where(i => !i.IsParentEntry).ToList(), CursorItem?.Name);
                    }
                    else
                    {
                        Changed?.Invoke();
                    }
                }
            });
        });
    }

    // Sorting, hidden files, quick filter

    public void SetSort(FileSortOrder sort)
    {
        Tab.Sort = sort;
        Show(_all.Where(i => !i.IsParentEntry).ToList(), CursorItem?.Name);
    }

    /// <summary>A click on a column header: that key, or the other direction when already sorted by it.</summary>
    public void SortBy(SortKey key) =>
        SetSort(Tab.Sort.Key == key ? Tab.Sort with { Descending = !Tab.Sort.Descending } : new FileSortOrder(key));

    public void SetFilter(string text)
    {
        Tab.Filter = text;
        ApplyFilter(CursorItem?.Name);
    }

    public void SetFilterOpen(bool open)
    {
        Tab.FilterOpen = open;
        if (!open)
        {
            Tab.Filter = "";
        }
        ApplyFilter(CursorItem?.Name);
    }

    // History

    public bool CanGoBack => Tab.Back.Count > 0;
    public bool CanGoForward => Tab.Forward.Count > 0;
    public bool CanGoUp => Paths.Parent(Directory) is not null;

    public void GoBack()
    {
        var tab = Tab;
        while (tab.Back.Count > 0)
        {
            var target = tab.Back[^1];
            tab.Back.RemoveAt(tab.Back.Count - 1);
            var from = tab.Directory;
            if (Navigate(target, recordHistory: false))
            {
                tab.Forward.Add(from);
                return;
            }
        }
    }

    public void GoForward()
    {
        var tab = Tab;
        while (tab.Forward.Count > 0)
        {
            var target = tab.Forward[^1];
            tab.Forward.RemoveAt(tab.Forward.Count - 1);
            var from = tab.Directory;
            if (Navigate(target, recordHistory: false))
            {
                tab.Back.Add(from);
                return;
            }
        }
    }

    /// <summary>The parent folder, with the cursor on the folder we came from.</summary>
    public void GoUp()
    {
        if (InResults)
        {
            Navigate(Directory, recordHistory: false);
            return;
        }
        if (Paths.Parent(Directory) is { } parent)
        {
            Navigate(parent, Paths.LastComponent(Directory));
        }
    }

    // Tabs

    public void SelectTab(int index)
    {
        if (index < 0 || index >= Tabs.Count || index == SelectedIndex)
        {
            return;
        }
        Tab.CursorName = CursorItem?.Name;
        SelectedIndex = index;
        ShowSelectedTab();
    }

    public void NewTab(string? directory = null, int? at = null)
    {
        var tab = new PanelTab(directory ?? Directory, Tab.Sort);
        Tab.CursorName = CursorItem?.Name;
        var index = at ?? SelectedIndex + 1;
        Tabs.Insert(index, tab);
        SelectedIndex = index;
        ShowSelectedTab();
        Visited?.Invoke(tab.Directory);
    }

    public void InsertTab(PanelTab tab, int index)
    {
        Tab.CursorName = CursorItem?.Name;
        index = Math.Clamp(index, 0, Tabs.Count);
        Tabs.Insert(index, tab);
        SelectedIndex = index;
        ShowSelectedTab();
    }

    /// <summary>Closes a tab; the last one cannot be closed.</summary>
    public bool CloseTab(int index)
    {
        if (Tabs.Count <= 1 || index < 0 || index >= Tabs.Count)
        {
            return false;
        }
        var closed = Tabs[index];
        closed.CursorName = index == SelectedIndex ? CursorItem?.Name : closed.CursorName;
        RememberClosed(closed);
        Tabs.RemoveAt(index);
        if (index < SelectedIndex || SelectedIndex >= Tabs.Count)
        {
            SelectedIndex = Math.Max(0, SelectedIndex - 1);
        }
        ShowSelectedTab();
        return true;
    }

    /// <summary>The tabs Reopen Closed Tab can bring back: the last twenty, however they were closed.</summary>
    private void RememberClosed(PanelTab tab)
    {
        ClosedTabs.Add(tab);
        if (ClosedTabs.Count > MaximumClosedTabs)
        {
            ClosedTabs.RemoveRange(0, ClosedTabs.Count - MaximumClosedTabs);
        }
    }

    public const int MaximumClosedTabs = 20;

    public void CloseOtherTabs(int keep)
    {
        if (keep < 0 || keep >= Tabs.Count)
        {
            return;
        }
        var kept = Tabs[keep];
        foreach (var tab in Tabs.Where(t => !ReferenceEquals(t, kept)))
        {
            RememberClosed(tab);
        }
        Tabs.Clear();
        Tabs.Add(kept);
        SelectedIndex = 0;
        ShowSelectedTab();
    }

    public void CloseTabsToTheRight(int index)
    {
        while (Tabs.Count > index + 1)
        {
            RememberClosed(Tabs[^1]);
            Tabs.RemoveAt(Tabs.Count - 1);
        }
        SelectedIndex = Math.Min(SelectedIndex, Tabs.Count - 1);
        ShowSelectedTab();
    }

    public bool ReopenClosedTab()
    {
        if (ClosedTabs.Count == 0)
        {
            return false;
        }
        var tab = ClosedTabs[^1];
        ClosedTabs.RemoveAt(ClosedTabs.Count - 1);
        InsertTab(tab, SelectedIndex + 1);
        return true;
    }

    public void MoveTab(int from, int to)
    {
        if (from < 0 || from >= Tabs.Count)
        {
            return;
        }
        var selected = Tab;
        var tab = Tabs[from];
        Tabs.RemoveAt(from);
        to = Math.Clamp(to > from ? to - 1 : to, 0, Tabs.Count);
        Tabs.Insert(to, tab);
        SelectedIndex = Tabs.IndexOf(selected);
        Changed?.Invoke();
    }

    public void SelectNextTab(int offset)
    {
        if (Tabs.Count > 1)
        {
            SelectTab(((SelectedIndex + offset) % Tabs.Count + Tabs.Count) % Tabs.Count);
        }
    }

    public SavedSide Save() => new(
        Tabs.Select(t => new SavedTab(Nested?.Saved(t.Directory) ?? t.Directory, t.Sort.Key, t.Sort.Descending)).ToList(),
        SelectedIndex);

    private volatile bool _disposed;

    public void Dispose()
    {
        _disposed = true;
        Interlocked.Increment(ref _watchGeneration);
        Interlocked.Exchange(ref _watcher, null)?.Dispose();
        _refreshDelay?.Cancel();
    }
}

/// <summary>The counts of a panel's status line: rows shown, marked ones, and those the quick filter hides.</summary>
public sealed record PanelSummary(int Files, int Folders, long Size, int Marked, long MarkedSize, int Filtered);

/// <summary>A folder of a server or a container to list in a panel.</summary>
/// <param name="Quiet">A refresh: a failure is not shown.</param>
public sealed record RemoteRequest(RemoteLocation Location, string? CursorName, bool RecordHistory, bool Quiet);
