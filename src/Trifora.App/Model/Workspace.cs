using System.Collections.ObjectModel;
using System.Globalization;
using SortKey = Trifora.Core.SortKey;
using System.Text;
using Trifora.Core;
using Trifora.Platform;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>What the window has to do for a command: show a menu, move the keyboard, open a window.</summary>
public enum UiRequest
{
    FocusCommandLine, FocusPanel, ShowQuickFilter, LeftVolumes, RightVolumes, RecentFolders, Bookmarks,
    Settings, ManageBookmarks, Quit, About, Shortcuts, ToggleToolbar, OutputChanged, SettingsChanged,
    FindFiles, SearchInFiles, SynchronizeFolders, BackgroundChanged, Operations,
    MultiRename, Checksums, DiskUsage, CleanUpBuildFolders, ChangeAttributes,
    GoToFile, EditUserCommands,
    GitCommit, GitDiff, GitBlame, GitStatus, GitHistory, GitMerge,
}

/// <summary>A piece of the command output: what was run, what it wrote, how it ended.</summary>
public enum OutputKind { Command, Text, Failure, Note }

public sealed record OutputPiece(string Text, OutputKind Kind);

/// <summary>
/// The two panels and everything they share: the active side, the
/// commands, file operations, the command line and its output, bookmarks
/// and recent folders, the settings. No controls: the window shows it, the
/// tests drive it.
/// </summary>
/// <remarks>The work of Bifora's <c>MainWindowController.swift</c> without AppKit.</remarks>
public sealed partial class Workspace : IDisposable
{
    private readonly IDialogs _dialogs;
    private readonly Action<Action> _post;
    private IConsoleCommand? _running;
    private string _commandText = "";
    private int _outputLength;
    private const int OutputLimit = 400_000;

    public Workspace(AppSettings settings, IDialogs dialogs, IPlatform platform, Action<Action> post)
    {
        Settings = settings;
        _dialogs = dialogs;
        Platform = platform;
        _post = post;
        Bookmarks = BookmarkList.Decode(settings.Bookmarks);
        Recent = new FolderHistory(settings.RecentFolders);
        History = new CommandHistory(settings.CommandHistory);
        Formatter = new FileFormatter(settings.Formats, FormatCulture());
        Left = MakePanel(Side.Left, settings.Left);
        Right = MakePanel(Side.Right, settings.Right);
        Left.DetailColumns = Columns(Side.Left).DetailColumns;
        Right.DetailColumns = Columns(Side.Right).DetailColumns;
        ActiveSide = settings.RightIsActive ? Side.Right : Side.Left;
        StartGit();
        InitTerminal();
    }

    public AppSettings Settings { get; }
    public IPlatform Platform { get; }
    public FilePanel Left { get; }
    public FilePanel Right { get; }
    public Side ActiveSide { get; private set; }
    public FilePanel Active => ActiveSide == Side.Left ? Left : Right;
    public FilePanel Other => ActiveSide == Side.Left ? Right : Left;
    public FilePanel Panel(Side side) => side == Side.Left ? Left : Right;

    public BookmarkList Bookmarks { get; }
    public FolderHistory Recent { get; }
    public CommandHistory History { get; }
    public FileFormatter Formatter { get; private set; }
    public bool OperationRunning { get; internal set; }
    public bool OutputVisible { get; private set; }
    public List<OutputPiece> Output { get; } = [];
    public bool CommandRunning => _running is not null;

    /// <summary>Raised when something the window shows changes: the active side, a setting, the command line.</summary>
    public event Action? Changed;

    public event Action<UiRequest>? Requested;

    /// <summary>A new piece of output, appended to <see cref="Output"/>.</summary>
    public event Action<OutputPiece>? OutputAppended;

    /// <summary>Raised when the start of the output was dropped to keep it within bounds.</summary>
    public event Action? OutputTrimmed;

    private FilePanel MakePanel(Side side, SavedSide? saved)
    {
        var tabs = saved?.Tabs.Select(t => new PanelTab(t.Path, new FileSortOrder(t.SortKey, t.Descending))) ?? [new PanelTab(Paths.Home)];
        var panel = new FilePanel(side, tabs, saved?.Selected ?? 0, _post)
        {
            ShowHidden = Settings.ShowHidden,
            PassphraseFor = archive => _passwords.GetValueOrDefault(archive),
            RemoteLister = ListRemote,
            Nested = _nested,
        };
        panel.Visited += directory =>
        {
            Recent.Add(directory);
            // A copy of an archive found in another goes once no tab shows it.
            _nested.Release(ShownByATab);
        };
        return panel;
    }

    /// <summary>Shows both panels' tabs; called once the window is up.</summary>
    public void Start()
    {
        Left.ShowSelectedTab();
        Right.ShowSelectedTab();
        Recent.Add(Active.Directory);
    }

    /// <summary>The culture for month names and the system formats: the interface's language, the system's region.</summary>
    private static CultureInfo FormatCulture()
    {
        var region = CultureInfo.CurrentCulture;
        if (string.Equals(region.TwoLetterISOLanguageName, Localization.Language, StringComparison.OrdinalIgnoreCase))
        {
            return region;
        }
        try
        {
            var mixed = (CultureInfo)CultureInfo.GetCultureInfo(Localization.Language).Clone();
            mixed.NumberFormat = region.NumberFormat;
            mixed.DateTimeFormat.ShortDatePattern = region.DateTimeFormat.ShortDatePattern;
            mixed.DateTimeFormat.ShortTimePattern = region.DateTimeFormat.ShortTimePattern;
            return mixed;
        }
        catch (CultureNotFoundException)
        {
            return region;
        }
    }

    public void ApplyFormats()
    {
        Formatter = new FileFormatter(Settings.Formats, FormatCulture());
        Changed?.Invoke();
        Requested?.Invoke(UiRequest.SettingsChanged);
    }

    /// <summary>The columns of a side after the name; the same for all its tabs.</summary>
    public ColumnLayout Columns(Side side) =>
        ColumnLayout.Decode(side == Side.Left ? Settings.LeftColumns : Settings.RightColumns);

    /// <summary>Raised when the columns of a side change.</summary>
    public event Action<Side>? ColumnsChanged;

    public void SetColumns(Side side, ColumnLayout layout)
    {
        var encoded = layout.Encoded.ToList();
        if (side == Side.Left)
        {
            Settings.LeftColumns = encoded;
        }
        else
        {
            Settings.RightColumns = encoded;
        }
        var panel = Panel(side);
        var details = layout.DetailColumns;
        var needsReading = !details.SetEquals(panel.DetailColumns);
        panel.DetailColumns = details;
        if (needsReading)
        {
            // New columns need what the listing did not read.
            panel.Refresh();
        }
        ColumnsChanged?.Invoke(side);
    }

    public void SetActive(Side side)
    {
        if (side != ActiveSide)
        {
            ActiveSide = side;
            Recent.Add(Active.Directory);
            Changed?.Invoke();
        }
    }

    // Commands

    public bool CanExecute(CommandId id) => id switch
    {
        // On a server only what can be done there over SFTP or in a container.
        _ when !RemoteAllows(id) => false,
        // Files can be moved out of an archive, deleted in it and pasted into
        // it when Trifora can write it again; nothing else changes one.
        CommandId.Move or CommandId.Trash or CommandId.TrashAlternate or CommandId.Delete or CommandId.DeleteAlternate
            or CommandId.PasteFiles when Active.Archive is { } location => CanEditArchive(location.Archive),
        CommandId.Rename or CommandId.NewFolder or CommandId.NewFile or CommandId.Edit or CommandId.Pack
            or CommandId.PackWithPassword when Active.InArchive => false,
        CommandId.Back => Active.CanGoBack,
        CommandId.Forward => Active.CanGoForward,
        CommandId.Parent => Active.CanGoUp,
        CommandId.CloseTab or CommandId.CloseOtherTabs => Active.Tabs.Count > 1,
        CommandId.ReopenClosedTab => Active.ClosedTabs.Count > 0,
        CommandId.StopCommand or CommandId.StopCommandAlternate => CommandRunning,
        // A line to run, and a place that runs it (not a server with only SFTP, nor ConfigMaps and Secrets).
        CommandId.RunCommand or CommandId.RunInTerminal => _commandText.Trim().Length > 0 && CommandLineUnavailable is null,
        CommandId.GoApplications => OperatingSystem.IsMacOS(),
        CommandId.CopyAsContext or CommandId.LaunchAgent => CanExecuteAgent(id),
        CommandId.OpenFolderInEditor or CommandId.GoToFile or CommandId.RepeatProjectCommand or (>= CommandId.UserCommand1 and <= CommandId.UserCommand9) => CanExecuteCommands(id),
        CommandId git when IsGitCommand(git) => CanExecuteGit(git),
        CommandId.CheckForUpdates or CommandId.Manual or CommandId.WhatsNew or CommandId.Repository or CommandId.ReportProblem or CommandId.Acknowledgements => CanExecuteHelp(id),
        CommandId kubernetes when IsKubernetesCommand(kubernetes) => CanExecuteKubernetes(kubernetes),
        _ => CanExecuteTool(id),
    };

    /// <summary>Is the command checked in its menu: the sort order, hidden files…</summary>
    public bool IsChecked(CommandId id) => id switch
    {
        CommandId.ToggleHidden => Settings.ShowHidden,
        CommandId.SortByName => Active.Tab.Sort.Key == SortKey.Name,
        CommandId.SortByExtension => Active.Tab.Sort.Key == SortKey.Extension,
        CommandId.SortByDate => Active.Tab.Sort.Key == SortKey.Date,
        CommandId.SortBySize => Active.Tab.Sort.Key == SortKey.Size,
        CommandId.ToggleOutput => OutputVisible,
        CommandId.ToggleTerminal or CommandId.TerminalFullWindow or CommandId.ToggleCommandPane => IsTerminalChecked(id),
        CommandId.ToggleTypeIntoCommandLine => Settings.TypeIntoCommandLine,
        CommandId.ToggleToolbar => Settings.ToolbarVisible,
        CommandId.QuickFilter => Active.Tab.FilterOpen,
        CommandId git when IsGitCommand(git) => IsGitChecked(git),
        _ => false,
    };

    public async Task Execute(CommandId id)
    {
        if (!CanExecute(id))
        {
            _dialogs.Beep();
            return;
        }
        if (await ExecuteRemote(id) || ExecuteTerminal(id))
        {
            return;
        }
        switch (id)
        {
            case CommandId.Open:
                if (Active.CursorItem is { } item)
                {
                    await Open(item);
                }
                break;
            case CommandId.Edit:
                Edit();
                break;
            case CommandId.View:
                await View();
                break;
            case CommandId.CompareFiles:
                await CompareFiles();
                break;
            case CommandId.NewFolder:
                await NewFolder();
                break;
            case CommandId.NewFile:
                await NewFile();
                break;
            case CommandId.Copy:
                await Transfer(move: false);
                break;
            case CommandId.Move:
                await Transfer(move: true);
                break;
            case CommandId.Rename:
                await Rename(Active, Active.CursorItem, typed: null);
                break;
            case CommandId.Trash or CommandId.TrashAlternate:
                await Remove(toTrash: true);
                break;
            case CommandId.Delete or CommandId.DeleteAlternate:
                await Remove(toTrash: false);
                break;
            case CommandId.CopyPath:
                ClipboardText = string.Join('\n', Active.Targets().Select(i => i.Path));
                break;
            case CommandId.Reveal:
                if (Active.CursorItem is { IsParentEntry: false } shown)
                {
                    Platform.Reveal(shown.Path);
                }
                else
                {
                    Platform.Open(Active.Directory);
                }
                break;
            case CommandId.Pack:
                await Pack(withPassword: false);
                break;
            case CommandId.PackWithPassword:
                await Pack(withPassword: true);
                break;
            case CommandId.Unpack:
                await Unpack();
                break;
            case CommandId.EnterArchive:
                await EnterArchive();
                break;
            case CommandId.CopyFiles:
                CopyFilesToClipboard();
                break;
            case CommandId.PasteFiles:
                await PasteFiles();
                break;
            case CommandId.MarkGroup:
                await AskPattern(select: true);
                break;
            case CommandId.UnmarkGroup:
                await AskPattern(select: false);
                break;
            case CommandId.InvertMarks:
                Active.InvertMarks();
                break;
            case CommandId.MarkAll:
                Active.MarkAll(true);
                break;
            case CommandId.UnmarkAll:
                Active.MarkAll(false);
                break;
            case CommandId.Refresh:
                Active.Refresh();
                break;
            case CommandId.QuickFilter:
                Active.SetFilterOpen(!Active.Tab.FilterOpen);
                Requested?.Invoke(Active.Tab.FilterOpen ? UiRequest.ShowQuickFilter : UiRequest.FocusPanel);
                break;
            case CommandId.ToggleHidden:
                Settings.ShowHidden = !Settings.ShowHidden;
                foreach (var panel in new[] { Left, Right })
                {
                    panel.ShowHidden = Settings.ShowHidden;
                    panel.Refresh();
                }
                Changed?.Invoke();
                break;
            case CommandId.SortByName:
                Active.SortBy(SortKey.Name);
                break;
            case CommandId.SortByExtension:
                Active.SortBy(SortKey.Extension);
                break;
            case CommandId.SortByDate:
                Active.SortBy(SortKey.Date);
                break;
            case CommandId.SortBySize:
                Active.SortBy(SortKey.Size);
                break;
            case CommandId.CalculateFolderSizes:
                foreach (var folder in Active.Items.Where(i => i.IsDirectory && !i.IsParentEntry))
                {
                    Active.ComputeSize(folder);
                }
                break;
            case CommandId.ToggleToolbar:
                Settings.ToolbarVisible = !Settings.ToolbarVisible;
                Requested?.Invoke(UiRequest.ToggleToolbar);
                break;
            case CommandId.NewTab:
                Active.NewTab();
                break;
            case CommandId.OpenInNewTab:
                if (Active.CursorItem is { IsNavigable: true } target)
                {
                    Active.NewTab(target.Path);
                }
                else
                {
                    _dialogs.Beep();
                }
                break;
            case CommandId.CloseTab:
                Active.CloseTab(Active.SelectedIndex);
                break;
            case CommandId.CloseOtherTabs:
                Active.CloseOtherTabs(Active.SelectedIndex);
                break;
            case CommandId.ReopenClosedTab:
                Active.ReopenClosedTab();
                break;
            case CommandId.NextTab:
                Active.SelectNextTab(1);
                break;
            case CommandId.PreviousTab:
                Active.SelectNextTab(-1);
                break;
            case CommandId.SwitchPanel:
                SetActive(ActiveSide == Side.Left ? Side.Right : Side.Left);
                break;
            case CommandId.SwapPanels:
                SwapPanels();
                break;
            case CommandId.TargetEqualsSource:
                Other.Navigate(Active.Directory);
                break;
            case CommandId.FocusCommandLine:
                Requested?.Invoke(UiRequest.FocusCommandLine);
                break;
            case CommandId.InsertName:
                InsertIntoCommandLine(Active.CursorItem is { IsParentEntry: false } named ? Quote(named.Name) : null);
                break;
            case CommandId.InsertPath:
                InsertIntoCommandLine(Active.CursorItem is { IsParentEntry: false } pathed ? Quote(pathed.Path) : null);
                break;
            case CommandId.InsertDirectory:
                InsertIntoCommandLine(Quote(Active.Directory));
                break;
            case CommandId.RunCommand:
                RunCommandLine();
                break;
            case CommandId.RunInTerminal:
                RunInTerminal();
                break;
            case CommandId.StopCommand or CommandId.StopCommandAlternate:
                _running?.Terminate();
                break;
            case CommandId.ToggleOutput:
                OutputVisible = !OutputVisible;
                Requested?.Invoke(UiRequest.OutputChanged);
                break;
            case CommandId.ClearOutput:
                Output.Clear();
                _outputLength = 0;
                Requested?.Invoke(UiRequest.OutputChanged);
                break;
            case CommandId.OpenTerminalHere:
                OpenInTerminal(null, Active.Directory);
                break;
            case CommandId.ToggleTypeIntoCommandLine:
                Settings.TypeIntoCommandLine = !Settings.TypeIntoCommandLine;
                Changed?.Invoke();
                break;
            case CommandId.LeftVolumes:
                Requested?.Invoke(UiRequest.LeftVolumes);
                break;
            case CommandId.RightVolumes:
                Requested?.Invoke(UiRequest.RightVolumes);
                break;
            case CommandId.Back:
                Active.GoBack();
                break;
            case CommandId.Forward:
                Active.GoForward();
                break;
            case CommandId.Parent:
                Active.GoUp();
                break;
            case CommandId.GoHome:
                await GoTo(Paths.Home);
                break;
            case CommandId.GoDesktop:
            case CommandId.GoDocuments:
            case CommandId.GoDownloads:
                var index = id == CommandId.GoDesktop ? 1 : id == CommandId.GoDocuments ? 2 : 3;
                await GoTo(Platform.Favourites()[index].Path);
                break;
            case CommandId.GoApplications:
                await GoTo("/Applications");
                break;
            case CommandId.GoRoot:
                await GoTo(Path.GetPathRoot(Active.Directory) ?? "/");
                break;
            case CommandId.GoToFolder:
                await GoToFolder();
                break;
            case CommandId.RecentFolders:
                Requested?.Invoke(UiRequest.RecentFolders);
                break;
            case CommandId.Bookmarks:
                Requested?.Invoke(UiRequest.Bookmarks);
                break;
            case CommandId.AddBookmark:
                if (!Bookmarks.Add(Active.Directory))
                {
                    _dialogs.Beep();
                }
                SaveLists();
                Changed?.Invoke();
                break;
            case CommandId.FindFiles or CommandId.FindFilesAlternate:
                Requested?.Invoke(UiRequest.FindFiles);
                break;
            case CommandId.SearchInFiles:
                Requested?.Invoke(UiRequest.SearchInFiles);
                break;
            case CommandId.CompareFolders:
                await CompareFolders();
                break;
            case CommandId.SynchronizeFolders:
                Requested?.Invoke(UiRequest.SynchronizeFolders);
                break;
            case CommandId.MultiRename or CommandId.Checksums or CommandId.DiskUsage or CommandId.CleanUpBuildFolders
                or CommandId.ChangeAttributes or CommandId.MakeSymbolicLink or CommandId.ToggleExecutable:
                await ExecuteTool(id);
                break;
            case CommandId.Settings:
                Requested?.Invoke(UiRequest.Settings);
                break;
            case CommandId.Quit:
                Requested?.Invoke(UiRequest.Quit);
                break;
            case CommandId.About:
                Requested?.Invoke(UiRequest.About);
                break;
            case CommandId.Shortcuts:
                Requested?.Invoke(UiRequest.Shortcuts);
                break;
            case CommandId.Operations:
                Requested?.Invoke(UiRequest.Operations);
                break;
            case CommandId.CopyAsContext or CommandId.LaunchAgent:
                await ExecuteAgent(id);
                break;
            case CommandId.OpenFolderInEditor or CommandId.GoToFile or CommandId.RepeatProjectCommand or (>= CommandId.UserCommand1 and <= CommandId.UserCommand9):
                await ExecuteCommands(id);
                break;
            case CommandId git when IsGitCommand(git):
                await ExecuteGit(git);
                break;
            case CommandId.CheckForUpdates or CommandId.Manual or CommandId.WhatsNew or CommandId.Repository or CommandId.ReportProblem or CommandId.Acknowledgements:
                await ExecuteHelp(id);
                break;
        }
    }

    // Navigation

    /// <summary>Enter on a row: a folder opens in the panel, a file in its application.</summary>
    public async Task Open(FileItem item)
    {
        if (item.IsParentEntry)
        {
            Active.GoUp();
            return;
        }
        if (Active.IsRemote)
        {
            await OpenRemote(item);
            return;
        }
        if (item.InArchive && !item.IsNavigable)
        {
            await OpenMember(item);
            return;
        }
        if (!item.IsNavigable && Archive.IsArchiveName(item.Name) && Archive.CanBrowse(item.Path))
        {
            // An archive opens like a folder.
            if (!Active.Navigate(item.Path))
            {
                await _dialogs.ShowError(Active.Error ?? L("Non è possibile leggere l'archivio."));
            }
            return;
        }
        if (item.IsNavigable)
        {
            // A link to a folder is entered under its own path: ".." goes back to where the link is.
            if (!Active.Navigate(item.Path))
            {
                await _dialogs.ShowError(Active.Error ?? L("La cartella non si può leggere."));
            }
            return;
        }
        try
        {
            Platform.Open(item.Path);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            await _dialogs.ShowError(e.Message);
        }
    }

    public async Task GoTo(string directory, Side? side = null)
    {
        var panel = side is { } s ? Panel(s) : Active;
        if (RemoteLocation.IsAddress(directory))
        {
            // A server or a container: listed in the background, which says what went wrong.
            if (!panel.Navigate(directory))
            {
                await _dialogs.ShowError(panel.Error ?? L("Indirizzo non valido"));
            }
            return;
        }
        if (!Directory.Exists(directory))
        {
            await _dialogs.ShowError(L("La cartella «%@» non esiste.", directory));
            return;
        }
        if (!panel.Navigate(directory))
        {
            await _dialogs.ShowError(panel.Error ?? L("La cartella non si può leggere."));
        }
    }

    private async Task GoToFolder()
    {
        var typed = (await _dialogs.AskText(L("Vai alla cartella"), L("Percorso da aprire nel pannello attivo:"), Active.Directory, L("Vai")))?.Trim();
        if (string.IsNullOrEmpty(typed))
        {
            return;
        }
        var expanded = Paths.ExpandTilde(typed);
        if (RemoteLocation.IsAddress(expanded) || Active.IsRemote)
        {
            // An address, or a folder of the server the panel is on.
            await GoTo(RemoteLocation.IsAddress(expanded) ? expanded
                : RemoteLocation.Parse(Active.Directory) is { } here ? (expanded.StartsWith('/') ? here with { Path = expanded } : here.Child(expanded)).Address : expanded);
            return;
        }
        var path = Path.IsPathFullyQualified(expanded) ? expanded : Path.Combine(Active.Directory, expanded);
        if (File.Exists(path))
        {
            // A file: open its folder and put the cursor on it.
            Active.Navigate(Path.GetDirectoryName(Paths.Standardize(path))!, Path.GetFileName(path));
            return;
        }
        await GoTo(path);
    }

    private void SwapPanels()
    {
        var left = Left.Directory;
        var right = Right.Directory;
        Left.Navigate(right);
        Right.Navigate(left);
    }

    // Drag and drop

    /// <summary>
    /// Where files dropped on <paramref name="row"/> of <paramref name="panel"/> would
    /// go: into that row if it is a folder, else into the folder shown. Null when a
    /// drop makes no sense there (an archive, a results list).
    /// </summary>
    public static string? DropDirectory(FilePanel panel, FileItem? row)
    {
        if (panel.InResults || RemoteLocation.IsAddress(panel.Directory))
        {
            return null;
        }
        // An archive is a place for files when Trifora can write it again.
        if (panel.Archive is { } location && !CanEditArchive(location.Archive))
        {
            return null;
        }
        return row is { IsNavigable: true, IsParentEntry: false } ? row.Path : panel.Directory;
    }

    /// <summary>
    /// The files that a drop into <paramref name="directory"/> would really move or
    /// copy: not those already there, not a folder into itself.
    /// </summary>
    public static IReadOnlyList<string> DroppableSources(IEnumerable<string> paths, string directory) =>
        paths.Where(p => FileNode.Of(p) is not null
                         && !string.Equals(Paths.Parent(p), Paths.Standardize(directory), Paths.Comparison)
                         && !Paths.IsInside(directory, p)
                         // Not out of an archive into that same archive.
                         && !(Archive.Locate(directory) is { } location && Paths.IsInside(p, location.Archive)))
            .ToList();

    /// <summary>Files dropped on a panel: copied there, or moved.</summary>
    public async Task DropFiles(IReadOnlyList<string> paths, string directory, bool move)
    {
        var sources = DroppableSources(paths, directory);
        if (sources.Count == 0)
        {
            return;
        }
        try
        {
            var pairs = TransferPlan.Resolve(sources, Paths.Standardize(directory) + Path.DirectorySeparatorChar, directory);
            if (ArchiveReceiving(pairs) is { } archive)
            {
                await TransferInto(archive, pairs, move, background: false, Active);
                return;
            }
            await Run(move ? FileOperation.Move(pairs) : FileOperation.Copy(pairs), move ? L("Spostamento in corso") : L("Copia in corso"), Active);
        }
        catch (IOException e) when (e is FileOperationException or ArchiveException)
        {
            await _dialogs.ShowError(e.Message);
        }
    }

    // Marks

    /// <summary>
    /// Shift+F2: marks in each panel what the other one lacks and the newer of
    /// two files with the same name, ready to be copied across.
    /// </summary>
    private async Task CompareFolders()
    {
        var caseSensitive = NameMatching.IsCaseSensitive(Left.Directory) && NameMatching.IsCaseSensitive(Right.Directory);
        var marks = PanelComparison.Marks(Left.AllItems, Right.AllItems, caseSensitive);
        Left.SetMarks(marks.Left);
        Right.SetMarks(marks.Right);
        if (marks.IsEmpty)
        {
            await _dialogs.Inform(L("Nessuna differenza"), L("I due pannelli hanno gli stessi file, con le stesse date e dimensioni."));
        }
    }

    private async Task AskPattern(bool select)
    {
        var pattern = await _dialogs.AskText(
            select ? L("Seleziona gruppo") : L("Deseleziona gruppo"),
            L("Modello dei nomi (per esempio *.jpg; *.png):"), "*.*", select ? L("Seleziona") : L("Deseleziona"));
        if (pattern is not null)
        {
            Active.MarkGroup(pattern, select);
        }
    }

    // File operations

    private static string Describe(IReadOnlyList<FileItem> items) =>
        items.Count == 1 ? $"«{items[0].Name}»" : L("%d elementi", items.Count);

    private static string Listing(IReadOnlyList<FileItem> items)
    {
        var lines = items.Take(8).Select(i => i.Name).ToList();
        if (items.Count > 8)
        {
            lines.Add(L("… e altri %d", items.Count - 8));
        }
        return string.Join('\n', lines);
    }

    /// <summary>Where copy and move propose to put the files: the folder the other panel shows, inside an archive too when that archive can be changed.</summary>
    private string TransferDestination =>
        Other.Archive is { } location && CanEditArchive(location.Archive) ? Other.Directory + Path.DirectorySeparatorChar : DefaultDestination;

    /// <summary>The folder of the other panel, as proposed by copy and move.</summary>
    private string DefaultDestination =>
        RemoteLocation.IsAddress(Other.Directory) ? Active.Directory + Path.DirectorySeparatorChar :
        Other.Directory.EndsWith(Path.DirectorySeparatorChar) ? Other.Directory : Other.Directory + Path.DirectorySeparatorChar;

    private async Task Transfer(bool move)
    {
        var panel = Active;
        var sources = panel.Targets();
        if (sources.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        // Moving out of an archive takes the files out of it as well.
        if (move && panel.Archive is { } source && !CanEditArchive(source.Archive))
        {
            await _dialogs.ShowError(new ArchiveException(ArchiveException.Reason.ReadOnly).Message);
            return;
        }
        // Copying out of an archive is extracting.
        var verb = move ? L("Sposta") : panel.InArchive ? L("Estrai") : L("Copia");
        var answer = await _dialogs.AskTextOrBackground(move ? L("Sposta/Rinomina") : verb, L("%1$@ %2$@ in:", verb, Describe(sources)), TransferDestination, verb);
        if (answer is null)
        {
            return;
        }
        var typed = answer.Text;
        var background = answer.Background;
        IReadOnlyList<TransferPair> pairs;
        string? receiving;
        try
        {
            pairs = panel.InArchive
                ? ResolveOutOfArchive(sources, typed, panel)
                : TransferPlan.Resolve(sources.Select(s => s.Path).ToList(), typed, panel.Directory);
            receiving = ArchiveReceiving(pairs);
            // Out of an archive into an archive (the same, or another): not done.
            if (panel.InArchive && receiving is not null)
            {
                throw new ArchiveException(ArchiveException.Reason.ReadOnly);
            }
        }
        catch (IOException e) when (e is FileOperationException or ArchiveException)
        {
            await _dialogs.ShowError(e.Message);
            return;
        }
        if (panel.InArchive && panel.Archive is { } location)
        {
            await ExtractMembers(location.Archive, pairs, panel, background, removing: move);
            return;
        }
        if (receiving is not null)
        {
            await TransferInto(receiving, pairs, move, background, panel);
            return;
        }
        await Run(move ? FileOperation.Move(pairs) : FileOperation.Copy(pairs), move ? L("Spostamento in corso") : L("Copia in corso"), panel, background);
    }

    /// <summary>
    /// Whether <paramref name="item"/> of the active panel can be renamed in
    /// place, with a long press: a file or a folder, not <c>..</c>, not in an
    /// archive, nor where the panel cannot rename (ConfigMaps and Secrets).
    /// </summary>
    public bool CanRenameInPlace(FileItem item) => !item.IsParentEntry && CanExecute(CommandId.Rename);

    /// <summary>The name typed in the field over a row: renames as Shift+F6 does, here or on a server.</summary>
    public Task RenameInPlace(FilePanel panel, FileItem item, string typed) =>
        panel.IsRemote ? RemoteRename(panel, item, typed) : Rename(panel, item, typed);

    /// <summary>
    /// Asks for the new name of a bookmark, from the bookmarks menu; an empty
    /// one gives it back the name of its folder.
    /// </summary>
    public async Task RenameBookmark(Bookmark bookmark)
    {
        var title = await _dialogs.AskText(
            L("Rinomina segnalibro"),
            L("Il nome con cui %@ compare tra i segnalibri. Lasciato vuoto, torna il nome della cartella.", Abbreviate(bookmark.Path)),
            bookmark.Title, L("Rinomina"));
        // Found again by its folder: the list may have changed meanwhile.
        if (title is null || Bookmarks.IndexOf(bookmark.Path) is not { } index)
        {
            return;
        }
        Bookmarks.Rename(index, title);
        SaveLists();
        Changed?.Invoke();
    }

    /// <summary>Renames an item of a panel to the name typed in place, or, with none, to one asked for.</summary>
    private async Task Rename(FilePanel panel, FileItem? cursor, string? typed)
    {
        if (cursor is not { IsParentEntry: false } item)
        {
            _dialogs.Beep();
            return;
        }
        // In a results list the name shown carries the folder: the file's own name is the last part.
        var oldName = Path.GetFileName(Paths.Standardize(item.Path));
        var newName = (typed ?? await _dialogs.AskText(L("Rinomina"), L("Nuovo nome per «%@»:", oldName), oldName, L("Rinomina"), selectBaseName: !item.IsNavigable))?.Trim();
        if (string.IsNullOrEmpty(newName) || newName == oldName)
        {
            return;
        }
        if (newName.IndexOfAny(['/', Path.DirectorySeparatorChar]) >= 0 || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            await _dialogs.ShowError(L("Il nome «%@» non è valido.", newName));
            return;
        }
        var destination = Path.Combine(Path.GetDirectoryName(Paths.Standardize(item.Path))!, newName);
        if (TransferPlan.MergesFolders(item.Path, destination))
        {
            await _dialogs.ShowError(L("«%@» esiste già", newName));
            return;
        }
        var summary = await Run(FileOperation.Move([new TransferPair(item.Path, destination)]), L("Rinomina in corso"), panel);
        if (summary is { Failures.Count: 0, Cancelled: false })
        {
            if (panel.InResults)
            {
                panel.ReplaceResult(Paths.Standardize(item.Path), destination);
            }
            else
            {
                panel.Navigate(panel.Directory, newName, recordHistory: false);
            }
        }
    }

    private async Task NewFolder()
    {
        var panel = Active;
        var typed = (await _dialogs.AskText(L("Nuova cartella"), L("Nome della cartella da creare in %@:", Paths.LastComponent(panel.Directory)), "", L("Crea")))?.Trim();
        if (string.IsNullOrEmpty(typed))
        {
            return;
        }
        var expanded = Paths.ExpandTilde(typed);
        var absolute = Path.IsPathFullyQualified(expanded);
        var path = absolute ? expanded : Path.Combine(panel.Directory, expanded);
        if (FileNode.Of(path) is not null)
        {
            await _dialogs.ShowError(L("«%@» esiste già", typed));
            return;
        }
        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await _dialogs.ShowError(e.Message);
            return;
        }
        var first = expanded.Split(['/', Path.DirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        panel.Navigate(panel.Directory, absolute ? null : first, recordHistory: false);
        Other.Refresh();
    }

    private async Task NewFile()
    {
        var panel = Active;
        var typed = (await _dialogs.AskText(L("Nuovo file"), L("Nome del file da creare in %@:", Paths.LastComponent(panel.Directory)), "", L("Crea")))?.Trim();
        if (string.IsNullOrEmpty(typed))
        {
            return;
        }
        var path = Path.Combine(panel.Directory, Paths.ExpandTilde(typed));
        if (FileNode.Of(path) is not null)
        {
            await _dialogs.ShowError(L("«%@» esiste già", typed));
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (File.Create(path))
            {
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await _dialogs.ShowError(e.Message);
            return;
        }
        panel.Navigate(panel.Directory, Path.GetFileName(path), recordHistory: false);
        Other.Refresh();
        OpenInEditor([path]);
    }

    private void Edit() => EditTargets();

    private async Task Remove(bool toTrash)
    {
        var panel = Active;
        var targets = panel.Targets();
        if (targets.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        if (panel.InArchive)
        {
            await RemoveFromArchive(panel, targets);
            return;
        }
        var confirmed = toTrash
            ? await _dialogs.Confirm(L("Spostare nel Cestino %@?", Describe(targets)), Listing(targets), Commands.Info(CommandId.Trash).Title)
            : await _dialogs.Confirm(L("Eliminare definitivamente %@?", Describe(targets)),
                Listing(targets) + "\n\n" + L("L'operazione non può essere annullata."), L("Elimina"), destructive: true);
        if (!confirmed)
        {
            return;
        }
        await Run(FileOperation.Remove(targets.Select(t => t.Path).ToList(), toTrash),
            toTrash ? L("Spostamento nel Cestino") : L("Eliminazione in corso"), panel);
    }

    /// <summary>The text the clipboard should hold, set by Copy Path; the window puts it there.</summary>
    public string? ClipboardText
    {
        get;
        set
        {
            field = value;
            ClipboardRequested?.Invoke(value is null ? null : new ClipboardContent(value, null));
        }
    }

    /// <summary>Files or text for the system clipboard.</summary>
    public sealed record ClipboardContent(string? Text, IReadOnlyList<string>? Files);

    public event Action<ClipboardContent?>? ClipboardRequested;

    /// <summary>Asks the window for the files on the clipboard.</summary>
    public Func<Task<IReadOnlyList<string>>>? ReadClipboardFiles { get; set; }

    private void CopyFilesToClipboard()
    {
        var targets = Active.Targets();
        if (targets.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        ClipboardRequested?.Invoke(new ClipboardContent(null, targets.Select(t => t.Path).ToList()));
    }

    private async Task PasteFiles()
    {
        var files = ReadClipboardFiles is null ? [] : await ReadClipboardFiles();
        if (files.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        try
        {
            var pairs = TransferPlan.Resolve(files, Active.Directory + Path.DirectorySeparatorChar, Active.Directory);
            if (ArchiveReceiving(pairs) is { } archive)
            {
                await TransferInto(archive, pairs, move: false, background: false, Active);
                return;
            }
            await Run(FileOperation.Copy(pairs), L("Copia in corso"), Active);
        }
        catch (IOException e) when (e is FileOperationException or ArchiveException)
        {
            await _dialogs.ShowError(e.Message);
        }
    }

    /// <summary>
    /// Runs an operation off the UI thread; a progress sheet appears only if
    /// it takes more than a moment. Questions come back to the UI thread and
    /// wait for the answer. Both panels are refreshed at the end, and the
    /// marks of <paramref name="marks"/> are cleared when it succeeds.
    /// </summary>
    public async Task<FileOperation.Summary?> Run(FileOperation operation, string title, FilePanel? marks, bool background = false)
    {
        if (!background && OperationRunning)
        {
            _dialogs.Beep();
            return null;
        }
        var tracker = new OperationTracker(this, title, operation.Cancel, marks);
        tracker.Start(background);
        operation.MoveToTrash = Platform.MoveToTrash;
        operation.OnProgress = update => _post(() => tracker.Update(update));
        operation.OnConflict = (source, destination) => Ask(() =>
            _dialogs.AskConflict(Path.GetFileName(destination), Path.GetDirectoryName(destination) ?? "", Facts(destination), Facts(source)));
        operation.OnError = (path, error) => Ask(() => _dialogs.AskError(Path.GetFileName(path), error.Message));
        operation.OnTrashFailed = (path, error) => Ask(() => _dialogs.AskTrashFailed(Path.GetFileName(path), error.Message));
        FileOperation.Summary summary;
        try
        {
            summary = await Task.Run(operation.Run);
        }
        finally
        {
            tracker.End();
        }
        if (!tracker.InBackground && !summary.Cancelled && summary.Failures.Count == 0)
        {
            marks?.MarkAll(false);
        }
        LastRunInBackground = tracker.InBackground;
        Left.Refresh();
        Right.Refresh();
        return summary;
    }

    /// <summary>Whether the last operation ended in the background: the next step of the same job goes on there.</summary>
    internal bool LastRunInBackground { get; private set; }

    /// <summary>The operations going on in the background, in the order they started.</summary>
    public ObservableCollection<BackgroundOperation> Background { get; } = [];

    /// <summary>
    /// Follows one operation: in the foreground with a progress sheet that
    /// can send it to the background, or in the background from the start,
    /// as a row of the Operations in Progress panel.
    /// </summary>
    internal sealed class OperationTracker(Workspace workspace, string title, Action cancel, FilePanel? marks)
    {
        private IProgressSheet? _sheet;
        private BackgroundOperation? _entry;

        public bool InBackground => _entry is not null;

        public void Start(bool background)
        {
            if (background)
            {
                ToBackground();
                return;
            }
            workspace.OperationRunning = true;
            _sheet = workspace._dialogs.BeginProgress(title, cancel, ToBackground);
        }

        /// <summary>Into the background: the window is free again, and a new operation can start.</summary>
        public void ToBackground()
        {
            if (_entry is not null)
            {
                return;
            }
            _entry = new BackgroundOperation(title, cancel);
            workspace.Background.Add(_entry);
            if (_sheet is not null)
            {
                _sheet.Close();
                _sheet = null;
                workspace.OperationRunning = false;
            }
            // The marks are cleared at once: the user's next ones are theirs.
            marks?.MarkAll(false);
            workspace.Requested?.Invoke(UiRequest.BackgroundChanged);
        }

        public void Update(FileOperation.Progress progress)
        {
            _sheet?.Update(progress);
            _entry?.Update(progress.Fraction, progress.CurrentName);
        }

        public void End()
        {
            if (_entry is not null)
            {
                workspace.Background.Remove(_entry);
                workspace.Requested?.Invoke(UiRequest.BackgroundChanged);
            }
            else
            {
                _sheet?.Close();
                workspace.OperationRunning = false;
            }
        }
    }

    /// <summary>Stops every operation in the background (quitting).</summary>
    public void CancelBackground()
    {
        foreach (var operation in Background.ToList())
        {
            operation.Cancel();
        }
    }

    /// <summary>A question from the operation's thread, answered on the UI thread.</summary>
    private T Ask<T>(Func<Task<T>> question)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(async () =>
        {
            try
            {
                answer.SetResult(await question());
            }
            catch (Exception e)
            {
                answer.SetException(e);
            }
        });
        return answer.Task.GetAwaiter().GetResult();
    }

    /// <summary>Size and date, for the two sides of a conflict.</summary>
    private string Facts(string path)
    {
        var parts = new List<string>();
        if (Directory.Exists(path))
        {
            parts.Add(L("cartella"));
            parts.Add(Formatter.Date(Directory.GetLastWriteTime(path)));
        }
        else if (File.Exists(path))
        {
            var info = new FileInfo(path);
            parts.Add(Formatter.Size(info.Length));
            parts.Add(Formatter.Date(info.LastWriteTime));
        }
        return string.Join(", ", parts);
    }

    // Command line

    /// <summary>What is on the command line.</summary>
    public string CommandText
    {
        get => _commandText;
        set
        {
            if (_commandText != value)
            {
                _commandText = value;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Raised to ask the command line to show <see cref="CommandText"/> with the caret at the end.</summary>
    public event Action? CommandTextReplaced;

    public void TypeIntoCommandLine(string text)
    {
        // Dimmed on a server that offers only SFTP: what is typed does not reach it.
        if (CommandLineUnavailable is not null)
        {
            return;
        }
        CommandText += text;
        CommandTextReplaced?.Invoke();
    }

    private void InsertIntoCommandLine(string? text)
    {
        if (text is null || CommandLineUnavailable is not null)
        {
            _dialogs.Beep();
            return;
        }
        var line = CommandText;
        CommandText = line + (line.Length > 0 && !line.EndsWith(' ') ? " " : "") + text + " ";
        CommandTextReplaced?.Invoke();
    }

    public ShellInfo Shell =>
        OperatingSystem.IsWindows() && Settings.WindowsShell == "cmd"
            ? new ShellInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"), [], ShellFamily.Cmd)
            : Platform.Shell;

    private string Quote(string text) => ShellQuote.For(Shell.Family, text);

    /// <summary>Return on the command line: runs it in the folder of the active panel.</summary>
    public void RunCommandLine()
    {
        var command = CommandText.Trim();
        if (command.Length == 0)
        {
            return;
        }
        // The terminal under the panels: the line typed into its shell; it stays while a program runs there.
        if (RunsInTerminal)
        {
            if (!NavigateFromCommandLine(command) && SendToTerminal(command))
            {
                History.Add(command);
                CommandText = "";
                CommandTextReplaced?.Invoke();
            }
            return;
        }
        if (CommandRunning)
        {
            _dialogs.Beep();
            return;
        }
        if (NavigateFromCommandLine(command) || RunOnServer(command))
        {
            return;
        }
        History.Add(command);
        CommandText = "";
        CommandTextReplaced?.Invoke();
        var panel = Active;
        var runIn = RemoteLocation.IsAddress(panel.Directory) ? Paths.Home : panel.Directory;
        var shell = new ShellCommand(command, runIn, Shell);
        AppendOutput(new OutputPiece(Prompt(panel.Directory) + command + "\n", OutputKind.Command));
        if (!OutputVisible)
        {
            OutputVisible = true;
            Requested?.Invoke(UiRequest.OutputChanged);
        }
        shell.OnOutput = text => _post(() => AppendOutput(new OutputPiece(TerminalText.Plain(text), OutputKind.Text)));
        shell.OnExit = result => _post(() =>
        {
            _running = null;
            if (result.WasTerminated)
            {
                AppendOutput(new OutputPiece(L("Interrotto") + "\n", OutputKind.Failure));
            }
            else if (result.ExitCode != 0)
            {
                AppendOutput(new OutputPiece(L("Codice di uscita %d", result.ExitCode) + "\n", OutputKind.Failure));
            }
            // cd in any form moves the panel.
            if (result.Directory is { } directory && Directory.Exists(directory)
                && !string.Equals(TransferPlan.RealPath(directory), TransferPlan.RealPath(RemoteLocation.IsAddress(panel.Directory) ? runIn : panel.Directory), Paths.Comparison))
            {
                panel.Navigate(directory);
            }
            else
            {
                panel.Refresh();
            }
            Other.Refresh();
            Changed?.Invoke();
            CommandFinished?.Invoke();
        });
        try
        {
            _running = shell;
            shell.Start();
            Changed?.Invoke();
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _running = null;
            AppendOutput(new OutputPiece(e.Message + "\n", OutputKind.Failure));
        }
    }

    /// <summary>Raised when a command of the command line ends: lets the tests wait for it.</summary>
    public event Action? CommandFinished;

    private static string Prompt(string directory) => Paths.LastComponent(directory) + " › ";

    private void RunInTerminal()
    {
        var command = CommandText.Trim();
        History.Add(command);
        CommandText = "";
        CommandTextReplaced?.Invoke();
        OpenInTerminal(command, Active.Directory);
    }

    public void StopCommand() => _running?.Terminate();

    /// <summary>Stops a running command and waits up to a few seconds for it: when quitting.</summary>
    public void StopRunningCommand()
    {
        var running = _running;
        if (running is null)
        {
            return;
        }
        running.Terminate();
        for (var i = 0; i < 30 && _running is not null; i++)
        {
            Thread.Sleep(100);
        }
    }

    public void ShowOutput(bool visible)
    {
        if (OutputVisible != visible)
        {
            OutputVisible = visible;
            Requested?.Invoke(UiRequest.OutputChanged);
        }
    }

    private void AppendOutput(OutputPiece piece)
    {
        if (piece.Text.Length == 0)
        {
            return;
        }
        Output.Add(piece);
        _outputLength += piece.Text.Length;
        OutputAppended?.Invoke(piece);
        if (_outputLength > OutputLimit)
        {
            // A command that never stops writing must not fill the memory.
            while (_outputLength > OutputLimit * 3 / 4 && Output.Count > 1)
            {
                _outputLength -= Output[0].Text.Length;
                Output.RemoveAt(0);
            }
            OutputTrimmed?.Invoke();
        }
    }

    public string OutputText()
    {
        var text = new StringBuilder();
        foreach (var piece in Output)
        {
            text.Append(piece.Text);
        }
        return text.ToString();
    }

    // Settings

    private void SaveLists()
    {
        Settings.Bookmarks = Bookmarks.Encode().ToList();
        Settings.RecentFolders = Recent.Entries.ToList();
        Settings.CommandHistory = History.Entries.ToList();
    }

    /// <summary>Puts the state in the settings and writes them.</summary>
    public void SaveSettings()
    {
        SaveLists();
        Settings.Left = Left.Save();
        Settings.Right = Right.Save();
        Settings.RightIsActive = ActiveSide == Side.Right;
        Settings.Save();
    }

    public void NotifyChanged() => Changed?.Invoke();

    public void Dispose()
    {
        StopKubernetes();
        StopBackgroundCommands();
        _nested.DeleteAll();
        DisposeGit();
        Left.Dispose();
        Right.Dispose();
        _remoteEdits?.Dispose();
        _remote?.Dispose();
    }
}
