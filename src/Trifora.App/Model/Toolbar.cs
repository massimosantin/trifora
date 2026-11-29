using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// One button the toolbar can hold: a command of the menus, its short name
/// in the list of Customize Toolbar, and the glyph it shows.
/// </summary>
/// <param name="Id">Bifora's identifier of the item ("goBack"), as saved in the settings.</param>
public sealed record ToolbarButton(string Id, CommandId Command, string Label, string Glyph);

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
        new("goBack", CommandId.Back, L("Indietro"), "◂"),
        new("goForward", CommandId.Forward, L("Avanti"), "▸"),
        new("goParent", CommandId.Parent, L("Su"), "▲"),
        new("goHome", CommandId.GoHome, L("Inizio"), "⌂"),
        new("goToFolder", CommandId.GoToFolder, L("Vai a"), "⤷"),
        new("refresh", CommandId.Refresh, L("Aggiorna"), "⟳"),

        new("showBookmarks", CommandId.Bookmarks, L("Segnalibri"), "★"),
        new("findFiles", CommandId.FindFiles, L("Cerca"), "⌕"),

        new("compareDirectories", CommandId.CompareFolders, L("Confronta"), "◫"),
        new("synchronizeDirectories", CommandId.SynchronizeFolders, L("Sincronizza"), "⇄"),

        new("newPanelTab", CommandId.NewTab, L("Nuova scheda"), "＋"),
        new("swapPanels", CommandId.SwapPanels, L("Scambia"), "⇆"),
        new("syncPanels", CommandId.TargetEqualsSource, L("Uguaglia"), "＝"),
        new("toggleRecentMark", CommandId.ToggleRecentMark, L("Da adesso"), "◷"),
        new("toggleHidden", CommandId.ToggleHidden, L("File nascosti"), "◐"),

        new("viewFile", CommandId.View, L("Visualizza"), "▤"),
        new("copyAsContext", CommandId.CopyAsContext, L("Contesto"), "❐"),
        new("searchInFiles", CommandId.SearchInFiles, L("Cerca nel testo"), "⌕≡"),
        new("compareFiles", CommandId.CompareFiles, L("Confronta file"), "◧"),
        new("openFolderInEditor", CommandId.OpenFolderInEditor, L("Progetto"), "</>"),
        new("editFile", CommandId.Edit, L("Modifica"), "✎"),
        new("copyFiles", CommandId.Copy, L("Copia"), "⧉"),
        new("moveFiles", CommandId.Move, L("Sposta"), "➜"),
        new("renameFile", CommandId.Rename, L("Rinomina"), "Aa"),
        new("multiRename", CommandId.MultiRename, L("Rinomina multipla"), "Aa*"),
        new("newFolder", CommandId.NewFolder, L("Nuova cartella"), "⊞"),
        new("trashFiles", CommandId.Trash, L("Elimina"), "✕"),

        new("packFiles", CommandId.Pack, L("Comprimi"), "▣"),
        new("unpackFiles", CommandId.Unpack, L("Estrai"), "⇱"),

        new("markAll", CommandId.MarkAll, L("Seleziona tutto"), "✓"),
        new("invertMarks", CommandId.InvertMarks, L("Inverti"), "◑"),
        new("copyPath", CommandId.CopyPath, L("Copia percorso"), "/⧉"),
        new("revealInFinder", CommandId.Reveal, OperatingSystem.IsMacOS() ? L("Finder") : Commands.Info(CommandId.Reveal).Title, "⇗"),

        new("gitShowStatus", CommandId.GitStatus, L("Stato"), "≡"),
        new("gitShowChanges", CommandId.GitShowChanges, L("Modifiche"), "Δ"),
        new("gitHistory", CommandId.GitHistory, L("Cronologia"), "⧗"),
        new("gitDiff", CommandId.GitDiff, L("Differenze"), "±"),
        new("gitStage", CommandId.GitStage, L("Stage"), "⊕"),
        new("gitUnstage", CommandId.GitUnstage, L("Togli"), "⊖"),
        new("gitCommit", CommandId.GitCommit, L("Commit"), "⊙"),

        new("gitClone", CommandId.GitClone, L("Clona"), "⎘"),
        new("gitInit", CommandId.GitInit, L("Crea repository"), "⎇+"),
        new("gitIgnore", CommandId.GitIgnore, L("Ignora"), "⊘"),
        new("gitFetch", CommandId.GitFetch, L("Fetch"), "⇣"),
        new("gitPull", CommandId.GitPull, L("Pull"), "↓"),
        new("gitPush", CommandId.GitPush, L("Push"), "↑"),

        new("launchAgent", CommandId.LaunchAgent, L("Agente"), "✦"),
        new("openTerminalHere", CommandId.OpenTerminalHere, L("Terminale"), ">_"),
        new("toggleConsole", CommandId.ToggleCommandPane, L("Terminale"), "▃"),

        // Trifora's own: the buttons its toolbar had before it could be arranged.
        new("quickFilter", CommandId.QuickFilter, L("Filtro rapido"), "⧩"),
        new("goToFile", CommandId.GoToFile, L("Vai al file"), "⤳"),
        new("settings", CommandId.Settings, L("Impostazioni"), "⚙"),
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

    public static bool IsSpace(string id) => id is Space or FlexibleSpace;

    /// <summary>
    /// The arrangement to show: the one saved, without what this version does
    /// not know and without a button twice; the defaults when none is saved.
    /// </summary>
    public static IReadOnlyList<string> Arrangement(IReadOnlyList<string>? saved)
    {
        if (saved is null)
        {
            return Defaults;
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return saved.Where(id => IsSpace(id) || (Button(id) is not null && seen.Add(id))).ToList();
    }

    /// <summary>The buttons not on the toolbar, in the order of the list; the spaces are always there to add.</summary>
    public static IReadOnlyList<string> Available(IReadOnlyList<string> arrangement) =>
        [.. All.Select(b => b.Id).Where(id => !arrangement.Contains(id)), Space, FlexibleSpace];

    /// <summary>What a row of Customize Toolbar says for an item.</summary>
    public static string Title(string id) => id switch
    {
        Space => L("Spazio"),
        FlexibleSpace => L("Spazio flessibile"),
        _ => Button(id)?.Label ?? id,
    };

    /// <summary>What an item shows in the list: its glyph, or the mark of a space.</summary>
    public static string Glyph(string id) => id switch
    {
        Space => "␣",
        FlexibleSpace => "↔",
        _ => Button(id) is { } button ? AsText(button.Glyph) : "?",
    };

    /// <summary>
    /// A glyph drawn as text, in the colour of the button, where the system
    /// would otherwise take a coloured emoji for it (◀, ⬆, ✔ on macOS).
    /// </summary>
    public static string AsText(string glyph) =>
        glyph.Length == 1 && !char.IsLetterOrDigit(glyph[0]) ? glyph + "\uFE0E" : glyph;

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
