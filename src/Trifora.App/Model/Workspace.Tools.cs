using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// The tools: Multi-Rename, Checksums, Make Executable or Not, Make
/// Symbolic Link, What Takes Space, Clean Up Build Folders, Change Attributes.
/// </summary>
/// <remarks>
/// As Bifora's actions in <c>MainWindowController.swift</c> (multiRename,
/// showChecksums, toggleExecutable, makeSymbolicLink, showDiskUsage,
/// cleanUpBuildFolders) and <c>AttributesSheet.swift</c> (changeAttributes).
/// Each window works on a session made here, which the tests drive without it.
/// </remarks>
public sealed partial class Workspace
{
    /// <summary>The Multi-Rename asked for last, for its window.</summary>
    public MultiRenameSession? MultiRenameSession { get; private set; }

    public ChecksumSession? ChecksumSession { get; private set; }
    public DiskUsageSession? DiskUsageSession { get; private set; }
    public CleanupSession? CleanupSession { get; private set; }
    public AttributesSession? AttributesSession { get; private set; }

    /// <summary>A short message that needs no answer, shown for a moment over the panels.</summary>
    public event Action<string>? NoticeShown;

    public string? LastNotice { get; private set; }

    internal IDialogs Dialogs => _dialogs;

    internal void Post(Action action) => _post(action);

    internal void RefreshPanels()
    {
        Left.Refresh();
        Right.Refresh();
    }

    private void ShowNotice(string text)
    {
        LastNotice = text;
        NoticeShown?.Invoke(text);
    }

    /// <summary>A path with the home folder written as <c>~</c>.</summary>
    internal static string Abbreviate(string path)
    {
        var home = Paths.Standardize(Paths.Home);
        return Paths.IsInside(path, home) && !Paths.Same(path, home)
            ? "~" + Path.DirectorySeparatorChar + Path.GetRelativePath(home, path)
            : path;
    }

    /// <summary>The active panel goes to an item: its folder, the cursor on it.</summary>
    public void RevealInPanel(string path)
    {
        var standard = Paths.Standardize(path);
        if (Paths.Parent(standard) is { } folder)
        {
            Active.Navigate(folder, Paths.LastComponent(standard));
        }
        else
        {
            Active.Navigate(standard);
        }
        Changed?.Invoke();
    }

    /// <summary>What the tools may do where the active panel is: archives can only be read.</summary>
    private bool CanExecuteTool(CommandId id) => id switch
    {
        CommandId.MultiRename or CommandId.Checksums or CommandId.ChangeAttributes or CommandId.MakeSymbolicLink
            or CommandId.DiskUsage or CommandId.CleanUpBuildFolders => !Active.InArchive,
        // Windows has no executable bit: files run by their extension.
        CommandId.ToggleExecutable => !OperatingSystem.IsWindows() && !Active.InArchive,
        _ => true,
    };

    private async Task ExecuteTool(CommandId id)
    {
        switch (id)
        {
            case CommandId.MultiRename:
                OpenMultiRename();
                break;
            case CommandId.Checksums:
                OpenChecksums();
                break;
            case CommandId.ToggleExecutable:
                await ToggleExecutable();
                break;
            case CommandId.MakeSymbolicLink:
                await MakeSymbolicLink();
                break;
            case CommandId.DiskUsage:
                DiskUsageSession?.Stop();
                DiskUsageSession = new DiskUsageSession(this, Active.Directory);
                DiskUsageSession.Start();
                Requested?.Invoke(UiRequest.DiskUsage);
                break;
            case CommandId.CleanUpBuildFolders:
                CleanupSession?.Stop();
                CleanupSession = new CleanupSession(this, Active.Directory);
                CleanupSession.Start();
                Requested?.Invoke(UiRequest.CleanUpBuildFolders);
                break;
            case CommandId.ChangeAttributes:
                OpenAttributes();
                break;
        }
    }

    /// <summary>Ctrl+M: the marked files, or all those of the list, renamed together after a preview.</summary>
    private void OpenMultiRename()
    {
        var panel = Active;
        var marked = panel.Items.Where(i => !i.IsParentEntry && panel.IsMarked(i)).ToList();
        var items = marked.Count > 0 ? marked : panel.Items.Where(i => !i.IsParentEntry).ToList();
        if (items.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        MultiRenameSession = new MultiRenameSession(this, items.Select(i => new RenameEntry(i.Path, i.Modified)).ToList(),
            outcomes => AfterMultiRename(panel, outcomes));
        Requested?.Invoke(UiRequest.MultiRename);
    }

    /// <summary>The panels after a multi-rename: a results list keeps the files under their new names, the cursor follows its file.</summary>
    private void AfterMultiRename(FilePanel panel, IReadOnlyList<RenameOutcome> outcomes)
    {
        var renamed = outcomes.Where(o => o.To is not null).ToList();
        if (panel.InResults)
        {
            foreach (var outcome in renamed)
            {
                panel.ReplaceResult(Paths.Standardize(outcome.From), outcome.To!);
            }
        }
        else if (panel.CursorItem is { } cursor && renamed.FirstOrDefault(o => string.Equals(o.From, cursor.Path, Paths.Comparison)) is { } moved
            && Paths.Same(Path.GetDirectoryName(moved.To!)!, panel.Directory))
        {
            panel.Navigate(panel.Directory, Path.GetFileName(moved.To!), recordHistory: false);
        }
        RefreshPanels();
    }

    /// <summary>The files a checksum or the executable bit is for: the marked ones, or the one under the cursor; never folders.</summary>
    private List<FileItem> TargetFiles()
    {
        var panel = Active;
        var marked = panel.Items.Where(i => !i.IsParentEntry && !i.IsDirectory && panel.IsMarked(i)).ToList();
        if (marked.Count > 0)
        {
            return marked;
        }
        return panel.CursorItem is { IsParentEntry: false, IsDirectory: false } item ? [item] : [];
    }

    /// <summary>Tools → Checksums: of the files; on a file of checksums, the files it lists are checked.</summary>
    private void OpenChecksums()
    {
        var files = TargetFiles();
        if (files.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        ChecksumSession? session = null;
        if (files.Count == 1 && ChecksumFile.IsChecksumFile(Path.GetFileName(files[0].Path)))
        {
            try
            {
                var text = File.ReadAllText(files[0].Path);
                if (ChecksumFile.Parse(text).Count > 0)
                {
                    session = ChecksumSession.Verification(this, files[0].Path, text);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Not readable as a list: its own checksums, which will say why.
            }
        }
        session ??= ChecksumSession.Computing(this, files.Select(f => f.Path).ToList());
        ChecksumSession = session;
        session.Start();
        Requested?.Invoke(UiRequest.Checksums);
    }

    /// <summary>
    /// Tools → Make Executable or Not: the executable bits added where the
    /// files can be read, or taken away when all of them already are executable.
    /// </summary>
    private async Task ToggleExecutable()
    {
        var files = TargetFiles();
        if (OperatingSystem.IsWindows() || files.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        try
        {
            var executable = FileUtilities.ToggleExecutable(files.Select(f => f.Path).ToList());
            RefreshPanels();
            var count = Formatter.Number(files.Count);
            ShowNotice(executable ? L("Resi eseguibili: %@", count) : L("Non più eseguibili: %@", count));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowError(e.Message);
        }
    }

    /// <summary>Ctrl+Shift+F5: a link to the item under the cursor, in the folder of the other panel unless another place is typed.</summary>
    private async Task MakeSymbolicLink()
    {
        var panel = Active;
        var other = Other;
        if (other.InArchive || other.InResults || panel.CursorItem is not { IsParentEntry: false } item)
        {
            _dialogs.Beep();
            return;
        }
        var target = Paths.Standardize(item.Path);
        var name = Path.GetFileName(target);
        var typed = (await _dialogs.AskText(L("Crea collegamento simbolico"), L("Collegamento a %@, da creare in:", Abbreviate(target)),
            Path.Combine(other.Directory, name), L("Crea")))?.Trim();
        if (string.IsNullOrEmpty(typed))
        {
            return;
        }
        var expanded = Paths.ExpandTilde(typed);
        var link = Path.IsPathFullyQualified(expanded) ? expanded : Path.Combine(panel.Directory, expanded);
        // A folder typed: the link goes in it, with the name of the item.
        if (Directory.Exists(link) && FileNode.Of(link) is { Kind: NodeKind.Directory })
        {
            link = Path.Combine(link, name);
        }
        try
        {
            if (FileNode.Of(link) is not null)
            {
                throw new IOException(L("«%@» esiste già.", Path.GetFileName(link)));
            }
            if (Directory.Exists(target))
            {
                Directory.CreateSymbolicLink(link, target);
            }
            else
            {
                File.CreateSymbolicLink(link, target);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await _dialogs.ShowError(e.Message);
        }
        RefreshPanels();
    }

    /// <summary>Tools → Change Attributes: of the marked files, or of the one under the cursor.</summary>
    private void OpenAttributes()
    {
        var targets = Active.Targets();
        if (targets.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        AttributesSession = new AttributesSession(targets.Select(t => Paths.Standardize(t.Path)).ToList(), RefreshPanels);
        Requested?.Invoke(UiRequest.ChangeAttributes);
    }
}
