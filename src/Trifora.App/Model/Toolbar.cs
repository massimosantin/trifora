using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// One button the toolbar can hold: a command of the menus, its short name
/// in the list of Customize Toolbar, and the icon it shows.
/// </summary>
/// <param name="Id">Bifora's identifier of the item ("goBack"), as saved in the settings.</param>
/// <param name="Icon">The name of its icon in Assets/Icons (Lucide's, "chevron-left"), the counterpart of Bifora's SF Symbol.</param>
public sealed record ToolbarButton(string Id, CommandId Command, string Label, string Icon);

/// <summary>
/// The buttons of the toolbar and their arrangement, as Bifora's
/// <c>MainToolbar</c> in <c>Toolbar.swift</c>: the same items, the same
/// default set, and two kinds of space between them. Bifora leaves the
/// arranging to the sheet of macOS; Trifora has its own window for it on
/// the three systems.
/// </summary>
public static class ToolbarItems
{
    /// <summary>A gap of a button's width.</summary>
    public const string Space = "-";

    /// <summary>A gap that takes the room left, pushing what follows to the right end.</summary>
    public const string FlexibleSpace = "<->";

    /// <summary>Every button, in the order of Bifora's list; Trifora's own at the end.</summary>
    public static IReadOnlyList<ToolbarButton> All => _all ??= Build();

    private static IReadOnlyList<ToolbarButton>? _all;

    /// <summary>Forgets the labels, after the language changes (tests).</summary>
    public static void Reset() => _all = null;

    private static List<ToolbarButton> Build() =>
    [
        new("goBack", CommandId.Back, L("Indietro"), "chevron-left"),
        new("goForward", CommandId.Forward, L("Avanti"), "chevron-right"),
        new("goParent", CommandId.Parent, L("Su"), "arrow-up"),
        new("goHome", CommandId.GoHome, L("Inizio"), "house"),
        new("goToFolder", CommandId.GoToFolder, L("Vai a"), "corner-down-right"),
        new("refresh", CommandId.Refresh, L("Aggiorna"), "rotate-cw"),

        new("showBookmarks", CommandId.Bookmarks, L("Segnalibri"), "star"),
        new("findFiles", CommandId.FindFiles, L("Cerca"), "search"),

        new("compareDirectories", CommandId.CompareFolders, L("Confronta"), "columns-2"),
        new("synchronizeDirectories", CommandId.SynchronizeFolders, L("Sincronizza"), "folder-sync"),

        new("newPanelTab", CommandId.NewTab, L("Nuova scheda"), "copy-plus"),
        new("swapPanels", CommandId.SwapPanels, L("Scambia"), "arrow-left-right"),
        new("syncPanels", CommandId.TargetEqualsSource, L("Uguaglia"), "circle-equal"),
        new("toggleRecentMark", CommandId.ToggleRecentMark, L("Da adesso"), "clock-plus"),
        new("toggleHidden", CommandId.ToggleHidden, L("File nascosti"), "eye-off"),

        new("viewFile", CommandId.View, L("Visualizza"), "file-search"),
        new("copyAsContext", CommandId.CopyAsContext, L("Contesto"), "clipboard-copy"),
        new("searchInFiles", CommandId.SearchInFiles, L("Cerca nel testo"), "text-search"),
        new("compareFiles", CommandId.CompareFiles, L("Confronta file"), "file-diff"),
        new("openFolderInEditor", CommandId.OpenFolderInEditor, L("Progetto"), "code"),
        new("editFile", CommandId.Edit, L("Modifica"), "pencil"),
        new("copyFiles", CommandId.Copy, L("Copia"), "copy"),
        new("moveFiles", CommandId.Move, L("Sposta"), "forward"),
        new("renameFile", CommandId.Rename, L("Rinomina"), "text-cursor-input"),
        new("multiRename", CommandId.MultiRename, L("Rinomina multipla"), "replace-all"),
        new("newFolder", CommandId.NewFolder, L("Nuova cartella"), "folder-plus"),
        new("trashFiles", CommandId.Trash, L("Elimina"), "trash-2"),

        new("packFiles", CommandId.Pack, L("Comprimi"), "package"),
        new("unpackFiles", CommandId.Unpack, L("Estrai"), "package-open"),

        new("markAll", CommandId.MarkAll, L("Seleziona tutto"), "circle-check"),
        new("invertMarks", CommandId.InvertMarks, L("Inverti"), "contrast"),
        new("copyPath", CommandId.CopyPath, L("Copia percorso"), "link"),
        new("revealInFinder", CommandId.Reveal, OperatingSystem.IsMacOS() ? L("Finder") : Commands.Info(CommandId.Reveal).Title, "folder-open"),

        new("gitShowStatus", CommandId.GitStatus, L("Stato"), "list"),
        new("gitShowChanges", CommandId.GitShowChanges, L("Modifiche"), "git-branch"),
        new("gitHistory", CommandId.GitHistory, L("Cronologia"), "history"),
        new("gitDiff", CommandId.GitDiff, L("Differenze"), "diff"),
        new("gitStage", CommandId.GitStage, L("Stage"), "circle-plus"),
        new("gitUnstage", CommandId.GitUnstage, L("Togli"), "circle-minus"),
        new("gitCommit", CommandId.GitCommit, L("Commit"), "git-commit-horizontal"),

        new("gitClone", CommandId.GitClone, L("Clona"), "folder-down"),
        new("gitInit", CommandId.GitInit, L("Crea repository"), "folder-git-2"),
        new("gitIgnore", CommandId.GitIgnore, L("Ignora"), "ban"),
        new("gitFetch", CommandId.GitFetch, L("Fetch"), "refresh-cw"),
        new("gitPull", CommandId.GitPull, L("Pull"), "circle-arrow-down"),
        new("gitPush", CommandId.GitPush, L("Push"), "circle-arrow-up"),

        new("launchAgent", CommandId.LaunchAgent, L("Agente"), "sparkles"),
        new("openTerminalHere", CommandId.OpenTerminalHere, L("Terminale"), "square-terminal"),
        new("toggleConsole", CommandId.ToggleCommandPane, L("Terminale"), "panel-bottom"),

        // Trifora's own: the buttons its toolbar had before it could be arranged.
        new("quickFilter", CommandId.QuickFilter, L("Filtro rapido"), "funnel"),
        new("goToFile", CommandId.GoToFile, L("Vai al file"), "file-input"),
        new("settings", CommandId.Settings, L("Impostazioni"), "settings"),
    ];

    /// <summary>The buttons of a fresh installation, Bifora's: file operations are left to the function keys, always there.</summary>
    public static IReadOnlyList<string> Defaults { get; } =
    [
        "goBack", "goForward", "goParent", "goHome", "refresh", "findFiles", Space,
        "newPanelTab", "swapPanels", "syncPanels", "toggleHidden", Space,
        "viewFile", "editFile", "newFolder", Space,
        "gitShowStatus", "gitHistory", "gitDiff", "gitStage", "gitCommit", "gitPull", "gitPush", FlexibleSpace,
        "openTerminalHere", "toggleConsole",
    ];

    public static ToolbarButton? Button(string id) => All.FirstOrDefault(b => b.Id == id);

    /// <summary>The git buttons are there only when the git features are on.</summary>
    private static bool IsGit(string id) => Button(id) is { } button && Workspace.IsGitFeature(button.Command);

    /// <summary><see cref="Defaults"/>, without the git buttons when git is off.</summary>
    public static IReadOnlyList<string> DefaultsWith(bool git) => git ? Defaults : Defaults.Where(id => !IsGit(id)).ToList();

    /// <summary>The usual git buttons back, before the flexible space, when an arrangement has none: git was turned on.</summary>
    public static List<string> WithGit(IReadOnlyList<string> arrangement)
    {
        var list = arrangement.ToList();
        if (!list.Any(IsGit))
        {
            var start = list.IndexOf(FlexibleSpace);
            list.InsertRange(start < 0 ? list.Count : start, Defaults.Where(IsGit));
        }
        return list;
    }

    public static bool IsSpace(string id) => id is Space or FlexibleSpace;

    /// <summary>
    /// The arrangement to show: the one saved, without what this version does
    /// not know and without a button twice; the defaults when none is saved.
    /// The git buttons only with <paramref name="git"/>.
    /// </summary>
    public static IReadOnlyList<string> Arrangement(IReadOnlyList<string>? saved, bool git = true)
    {
        if (saved is null)
        {
            return DefaultsWith(git);
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return saved.Where(id => IsSpace(id) || (Button(id) is not null && (git || !IsGit(id)) && seen.Add(id))).ToList();
    }

    /// <summary>The buttons not on the toolbar, in the order of the list; the spaces are always there to add.</summary>
    public static IReadOnlyList<string> Available(IReadOnlyList<string> arrangement, bool git = true) =>
        [.. All.Select(b => b.Id).Where(id => !arrangement.Contains(id) && (git || !IsGit(id))), Space, FlexibleSpace];

    /// <summary>What a row of Customize Toolbar says for an item.</summary>
    public static string Title(string id) => id switch
    {
        Space => L("Spazio"),
        FlexibleSpace => L("Spazio flessibile"),
        _ => Button(id)?.Label ?? id,
    };

    /// <summary>The mark of a space in the list of Customize Toolbar; null for a button, which shows its icon.</summary>
    public static string? SpaceMark(string id) => id switch
    {
        Space => "␣",
        FlexibleSpace => "↔",
        _ => null,
    };

    /// <summary>The tooltip of a button: the title of its command and its key on this system.</summary>
    public static string ToolTip(ToolbarButton button)
    {
        var info = Commands.Info(button.Command);
        return info.Gesture is { } gesture ? $"{info.Title}  ({Commands.Describe(gesture)})" : info.Title;
    }

    /// <summary>Buttons that stay pressed while their command is on.</summary>
    public static bool IsToggle(CommandId id) =>
        id is CommandId.ToggleHidden or CommandId.QuickFilter or CommandId.ToggleOutput or CommandId.ToggleRecentMark or CommandId.ToggleCommandPane;

    // Changes, as Customize Toolbar makes them

    /// <summary>Adds an item at <paramref name="index"/> (the end when out of range); a button already there moves instead.</summary>
    public static List<string> Insert(IReadOnlyList<string> arrangement, string id, int index)
    {
        var list = arrangement.ToList();
        if (!IsSpace(id) && list.IndexOf(id) is >= 0 and var existing)
        {
            list.RemoveAt(existing);
            if (existing < index)
            {
                index--;
            }
        }
        list.Insert(Math.Clamp(index, 0, list.Count), id);
        return list;
    }

    public static List<string> RemoveAt(IReadOnlyList<string> arrangement, int index)
    {
        var list = arrangement.ToList();
        if (index >= 0 && index < list.Count)
        {
            list.RemoveAt(index);
        }
        return list;
    }

    /// <summary>Moves the item at <paramref name="from"/> so that it ends at <paramref name="to"/>.</summary>
    public static List<string> Move(IReadOnlyList<string> arrangement, int from, int to)
    {
        var list = arrangement.ToList();
        if (from < 0 || from >= list.Count)
        {
            return list;
        }
        var item = list[from];
        list.RemoveAt(from);
        list.Insert(Math.Clamp(to, 0, list.Count), item);
        return list;
    }
}
