using Avalonia.Input;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>Every command of the menus, the toolbar, the function keys and the shortcuts.</summary>
public enum CommandId
{
    // File
    Open, View, Edit, CompareFiles, NewFolder, NewFile, Copy, Move, Rename, Trash, TrashAlternate, Delete, DeleteAlternate,
    CopyPath, Reveal, Pack, PackWithPassword, Unpack, EnterArchive,
    MultiRename,
    OpenFolderInEditor,
    // Edit
    CopyFiles, PasteFiles,
    // Tools
    FindFiles, FindFilesAlternate, SearchInFiles, CompareFolders, SynchronizeFolders,
    DiskUsage, CleanUpBuildFolders, ChangeAttributes, Checksums, MakeSymbolicLink, ToggleExecutable,
    // Selection
    MarkGroup, UnmarkGroup, InvertMarks, MarkAll, UnmarkAll,
    // View
    Refresh, QuickFilter, ToggleHidden, SortByName, SortByExtension, SortByDate, SortBySize, CalculateFolderSizes, ToggleToolbar,
    // Panels
    NewTab, OpenInNewTab, CloseTab, CloseOtherTabs, ReopenClosedTab, NextTab, PreviousTab, SwitchPanel, SwapPanels, TargetEqualsSource,
    // Commands
    FocusCommandLine, InsertName, InsertPath, InsertDirectory, RunCommand, RunInTerminal, StopCommand, StopCommandAlternate,
    ToggleOutput, ClearOutput, OpenTerminalHere, ToggleTypeIntoCommandLine,
    RepeatProjectCommand, UserCommand1, UserCommand2, UserCommand3, UserCommand4, UserCommand5, UserCommand6, UserCommand7, UserCommand8, UserCommand9,
    // Go
    LeftVolumes, RightVolumes, Back, Forward, Parent, GoHome, GoDesktop, GoDocuments, GoDownloads, GoApplications, GoRoot,
    GoToFolder, RecentFolders, Bookmarks, AddBookmark,
    GoToFile,
    // Go: servers and containers
    ConnectSftp, OpenContainer, Disconnect,
    // Go → Open a Kubernetes Pod, and Commands → Kubernetes
    OpenPod, PodLog, PreviousPodLog, ConfigMapsAndSecrets, RenderKustomize, RenderHelm, DiffWithCluster, ApplyToCluster, PortForward,
    // App
    Settings, Quit, About, Shortcuts, Operations,
    // Help and updates
    CheckForUpdates, Manual, WhatsNew, Repository, ReportProblem, Acknowledgements,
    // Agents
    CopyAsContext, LaunchAgent,
    // Git, and the recent changes of the View menu
    GitInit, GitClone, GitStage, GitUnstage, GitStageAll, GitIgnore, GitCommit, GitStatus, GitDiff, GitShowChanges, GitHistory,
    GitCompare, GitResolveConflict, GitFetch, GitPull, GitPush, GitDiscard, GitUntrack, GitContinue, GitAbort,
    GitStashChosen, GitBlame, GitOpenOnSite, ToggleRecentMark,
    // View: the toolbar's own window
    CustomizeToolbar,
    // Commands: the terminal under the panels, and the toolbar's button for the pane of the command line
    ToggleTerminal, TerminalOrPanels, TerminalFullWindow, DetachTerminal, ToggleCommandPane,
}

/// <summary>A command's title, and its shortcut on macOS (Bifora's) and on Windows and Linux (Total Commander's style).</summary>
public sealed record CommandInfo(CommandId Id, string Title, KeyGesture? Mac, KeyGesture? Pc, bool Hidden = false)
{
    public KeyGesture? Gesture => OperatingSystem.IsMacOS() ? Mac : Pc;
}

/// <summary>An entry of a menu: a command, a separator, or a submenu.</summary>
public abstract record MenuEntry;
public sealed record CommandEntry(CommandId Id) : MenuEntry;
public sealed record SeparatorEntry : MenuEntry;
public sealed record SubmenuEntry(string Title, IReadOnlyList<MenuEntry> Items) : MenuEntry;
public sealed record MenuDefinition(string Title, IReadOnlyList<MenuEntry> Items);

/// <summary>
/// The commands and their keys. On macOS the keys are Bifora's; on Windows
/// and Linux they follow Total Commander where it has one, and the choices
/// made where Bifora's would clash are listed in docs/DECISIONS.md.
/// </summary>
public static class Commands
{
    private const KeyModifiers None = KeyModifiers.None;
    private const KeyModifiers Cmd = KeyModifiers.Meta;
    private const KeyModifiers Ctrl = KeyModifiers.Control;
    private const KeyModifiers Shift = KeyModifiers.Shift;
    private const KeyModifiers Alt = KeyModifiers.Alt;

    private static KeyGesture G(Key key, KeyModifiers modifiers = None) => new(key, modifiers);

    private static IReadOnlyDictionary<CommandId, CommandInfo>? _all;

    /// <summary>Every command; titles are read in the language of the interface, so this is built once it is chosen.</summary>
    public static IReadOnlyDictionary<CommandId, CommandInfo> All => _all ??= Build().ToDictionary(c => c.Id);

    /// <summary>Forgets the titles, after the language changes (tests).</summary>
    public static void Reset() => _all = null;

    /// <summary>
    /// Whether the command line types into the terminal (the default): Ctrl+O
    /// shows the pane it writes into and the second key the other one, so the
    /// keys of Show Terminal and Show Command Output swap with the setting.
    /// </summary>
    public static bool CommandLineInTerminal { get; set; } = true;

    public static CommandInfo Info(CommandId id) => All[id];

    private static IEnumerable<CommandInfo> Build()
    {
        // File
        yield return new(CommandId.Open, L("Apri"), G(Key.Down, Cmd), null);
        yield return new(CommandId.View, L("Visualizza"), G(Key.F3), G(Key.F3));
        yield return new(CommandId.Edit, L("Modifica"), G(Key.F4), G(Key.F4));
        yield return new(CommandId.CompareFiles, L("Confronta file"), G(Key.F3, Shift), G(Key.F3, Shift));
        yield return new(CommandId.NewFolder, L("Nuova cartella…"), G(Key.F7), G(Key.F7));
        yield return new(CommandId.NewFile, L("Nuovo file…"), G(Key.F4, Shift), G(Key.F4, Shift));
        yield return new(CommandId.Copy, L("Copia…"), G(Key.F5), G(Key.F5));
        yield return new(CommandId.Move, L("Sposta/Rinomina…"), G(Key.F6), G(Key.F6));
        yield return new(CommandId.Rename, L("Rinomina…"), G(Key.F6, Shift), G(Key.F6, Shift));
        yield return new(CommandId.Trash, TrashTitle, G(Key.F8), G(Key.F8));
        yield return new(CommandId.TrashAlternate, TrashTitle, G(Key.Back, Cmd), G(Key.Delete), Hidden: true);
        yield return new(CommandId.Delete, L("Elimina definitivamente…"), G(Key.F8, Shift), G(Key.F8, Shift));
        yield return new(CommandId.DeleteAlternate, L("Elimina definitivamente…"), null, G(Key.Delete, Shift), Hidden: true);
        yield return new(CommandId.CopyPath, L("Copia percorso"), G(Key.C, Cmd | Alt), G(Key.C, Ctrl | Shift));
        yield return new(CommandId.Pack, L("Comprimi…"), G(Key.F5, Alt), G(Key.F5, Alt));
        yield return new(CommandId.PackWithPassword, L("Comprimi con password…"), null, null);
        yield return new(CommandId.Unpack, L("Estrai…"), G(Key.F9, Alt), G(Key.F9, Alt));
        // Bifora's Shift+Cmd+Down; Ctrl+Page Down too on every system, as in Total Commander.
        yield return new(CommandId.EnterArchive, L("Apri come archivio"), G(Key.Down, Cmd | Shift), G(Key.PageDown, Ctrl));
        yield return new(CommandId.Reveal, RevealTitle, G(Key.R, Cmd | Shift), G(Key.R, Ctrl | Shift));
        yield return new(CommandId.MultiRename, L("Rinomina multipla…"), G(Key.M, Ctrl), G(Key.M, Ctrl));
        yield return new(CommandId.OpenFolderInEditor, L("Apri la cartella nell'editor"), G(Key.F4, Alt), G(Key.F4, Ctrl | Shift));
        // Edit
        yield return new(CommandId.CopyFiles, L("Copia"), G(Key.C, Cmd), G(Key.C, Ctrl));
        yield return new(CommandId.PasteFiles, L("Incolla"), G(Key.V, Cmd), G(Key.V, Ctrl));
        // Tools
        yield return new(CommandId.FindFiles, L("Cerca file…"), G(Key.F, Cmd), G(Key.F7, Alt));
        yield return new(CommandId.FindFilesAlternate, L("Cerca file…"), G(Key.F7, Alt), G(Key.F, Ctrl), Hidden: true);
        yield return new(CommandId.SearchInFiles, L("Cerca nel testo…"), G(Key.F, Cmd | Shift), G(Key.F, Ctrl | Shift));
        yield return new(CommandId.CompareFolders, L("Confronta cartelle"), G(Key.F2, Shift), G(Key.F2, Shift));
        yield return new(CommandId.SynchronizeFolders, L("Sincronizza cartelle…"), G(Key.S, Cmd | Alt), G(Key.S, Ctrl | Alt));
        yield return new(CommandId.DiskUsage, L("Cosa occupa spazio…"), null, null);
        yield return new(CommandId.CleanUpBuildFolders, L("Pulisci le cartelle di build…"), null, null);
        yield return new(CommandId.ChangeAttributes, L("Modifica attributi…"), G(Key.I, Cmd), G(Key.Enter, Alt));
        yield return new(CommandId.Checksums, L("Checksum…"), null, null);
        yield return new(CommandId.MakeSymbolicLink, L("Crea collegamento simbolico…"), G(Key.F5, Ctrl | Shift), G(Key.F5, Ctrl | Shift));
        yield return new(CommandId.ToggleExecutable, L("Rendi eseguibile o no"), null, null);
        // Selection
        yield return new(CommandId.MarkGroup, L("Seleziona gruppo…"), G(Key.OemPlus, Cmd), G(Key.OemPlus, Ctrl));
        yield return new(CommandId.UnmarkGroup, L("Deseleziona gruppo…"), G(Key.OemMinus, Cmd), G(Key.OemMinus, Ctrl));
        yield return new(CommandId.InvertMarks, L("Inverti selezione"), null, null);
        yield return new(CommandId.MarkAll, L("Seleziona tutto"), G(Key.A, Cmd), G(Key.A, Ctrl));
        yield return new(CommandId.UnmarkAll, L("Deseleziona tutto"), G(Key.A, Cmd | Shift), G(Key.A, Ctrl | Shift));
        // View
        yield return new(CommandId.Refresh, L("Aggiorna"), G(Key.R, Cmd), G(Key.R, Ctrl));
        yield return new(CommandId.QuickFilter, L("Filtro rapido"), G(Key.F, Cmd | Alt), G(Key.S, Ctrl));
        yield return new(CommandId.ToggleHidden, L("Mostra file nascosti"), G(Key.OemPeriod, Cmd | Shift), G(Key.H, Ctrl));
        yield return new(CommandId.SortByName, L("Ordina per nome"), G(Key.F3, Ctrl), G(Key.F3, Ctrl));
        yield return new(CommandId.SortByExtension, L("Ordina per estensione"), G(Key.F4, Ctrl), G(Key.F4, Ctrl));
        yield return new(CommandId.SortByDate, L("Ordina per data"), G(Key.F5, Ctrl), G(Key.F5, Ctrl));
        yield return new(CommandId.SortBySize, L("Ordina per dimensione"), G(Key.F6, Ctrl), G(Key.F6, Ctrl));
        yield return new(CommandId.CalculateFolderSizes, L("Calcola le dimensioni delle cartelle"), G(Key.Enter, Cmd | Alt), G(Key.Enter, Alt | Shift));
        yield return new(CommandId.ToggleToolbar, L("Mostra barra strumenti"), null, null);
        yield return new(CommandId.CustomizeToolbar, L("Personalizza barra strumenti…"), null, null);
        // Panels
        yield return new(CommandId.NewTab, L("Nuova scheda"), G(Key.T, Cmd), G(Key.T, Ctrl));
        yield return new(CommandId.OpenInNewTab, L("Apri cartella in una nuova scheda"), G(Key.Enter, Cmd), G(Key.Up, Ctrl));
        yield return new(CommandId.CloseTab, L("Chiudi scheda"), G(Key.W, Cmd), G(Key.W, Ctrl));
        yield return new(CommandId.CloseOtherTabs, L("Chiudi le altre schede"), G(Key.W, Cmd | Alt), G(Key.W, Ctrl | Shift));
        yield return new(CommandId.ReopenClosedTab, L("Riapri la scheda chiusa"), G(Key.T, Cmd | Shift), G(Key.T, Ctrl | Shift));
        yield return new(CommandId.NextTab, L("Scheda successiva"), G(Key.Tab, Ctrl), G(Key.Tab, Ctrl));
        yield return new(CommandId.PreviousTab, L("Scheda precedente"), G(Key.Tab, Ctrl | Shift), G(Key.Tab, Ctrl | Shift));
        yield return new(CommandId.SwitchPanel, L("Cambia pannello"), null, null);
        yield return new(CommandId.SwapPanels, L("Scambia pannelli"), G(Key.U, Cmd), G(Key.U, Ctrl));
        yield return new(CommandId.TargetEqualsSource, L("Destinazione = origine"), G(Key.E, Cmd), G(Key.E, Ctrl));
        // Commands
        yield return new(CommandId.FocusCommandLine, L("Riga di comando"), G(Key.L, Cmd), G(Key.L, Ctrl));
        yield return new(CommandId.InsertName, L("Inserisci nome del file"), G(Key.Enter, Ctrl), G(Key.Enter, Ctrl));
        yield return new(CommandId.InsertPath, L("Inserisci percorso del file"), G(Key.Enter, Ctrl | Shift), G(Key.Enter, Ctrl | Shift));
        yield return new(CommandId.InsertDirectory, L("Inserisci cartella corrente"), G(Key.P, Ctrl), G(Key.P, Ctrl));
        yield return new(CommandId.RunCommand, L("Esegui"), null, null);
        yield return new(CommandId.RunInTerminal, RunInTerminalTitle, null, null);
        yield return new(CommandId.StopCommand, L("Interrompi comando"), G(Key.C, Ctrl), G(Key.Pause, Ctrl));
        yield return new(CommandId.StopCommandAlternate, L("Interrompi comando"), null, G(Key.Cancel, Ctrl), Hidden: true);
        // The pane the command line writes into on Ctrl+O, the other one on Ctrl+Shift+O (Alt+Shift+O on
        // Windows and Linux, where Ctrl+Shift+O is Documents); the terminal's own keys as in Bifora, Alt and F11 elsewhere.
        var first = (Mac: G(Key.O, Ctrl), Pc: G(Key.O, Ctrl));
        var second = (Mac: G(Key.O, Ctrl | Shift), Pc: G(Key.O, Alt | Shift));
        var terminal = CommandLineInTerminal ? first : second;
        var output = CommandLineInTerminal ? second : first;
        yield return new(CommandId.ToggleTerminal, L("Mostra il terminale"), terminal.Mac, terminal.Pc);
        yield return new(CommandId.TerminalOrPanels, L("Terminale o pannelli"), G(Key.O, Ctrl | Cmd), G(Key.O, Alt));
        yield return new(CommandId.TerminalFullWindow, L("Terminale a tutta finestra"), G(Key.O, Ctrl | Alt), G(Key.F11));
        yield return new(CommandId.DetachTerminal, L("Stacca il terminale in una finestra"), G(Key.O, Ctrl | Alt | Cmd), G(Key.O, Ctrl | Alt | Shift));
        yield return new(CommandId.ToggleOutput, L("Mostra output dei comandi"), output.Mac, output.Pc);
        yield return new(CommandId.ToggleCommandPane, CommandPaneTitle, null, null, Hidden: true);
        yield return new(CommandId.ClearOutput, L("Cancella output"), G(Key.K, Cmd), G(Key.K, Ctrl));
        yield return new(CommandId.OpenTerminalHere, OpenTerminalTitle, G(Key.T, Cmd | Alt), G(Key.T, Alt | Shift));
        yield return new(CommandId.ToggleTypeIntoCommandLine, L("Scrivi nella riga di comando dai pannelli"), null, null);
        foreach (var info in UserCommandKeys.Infos())
        {
            yield return info;
        }
        yield return new(CommandId.RepeatProjectCommand, L("Ripeti l'ultimo comando del progetto"), G(Key.R, Cmd | Ctrl), G(Key.R, Ctrl | Alt));
        // Go
        yield return new(CommandId.LeftVolumes, L("Volumi del pannello sinistro"), G(Key.F1, Alt), G(Key.F1, Alt));
        yield return new(CommandId.RightVolumes, L("Volumi del pannello destro"), G(Key.F2, Alt), G(Key.F2, Alt));
        yield return new(CommandId.Back, L("Indietro"), G(Key.Left, Alt), G(Key.Left, Alt));
        yield return new(CommandId.Forward, L("Avanti"), G(Key.Right, Alt), G(Key.Right, Alt));
        yield return new(CommandId.Parent, L("Cartella superiore"), G(Key.Up, Cmd), G(Key.PageUp, Ctrl));
        yield return new(CommandId.GoHome, L("Inizio"), G(Key.H, Cmd | Shift), G(Key.H, Ctrl | Shift));
        yield return new(CommandId.GoDesktop, L("Scrivania"), G(Key.D, Cmd | Shift), G(Key.D, Ctrl | Shift));
        yield return new(CommandId.GoDocuments, L("Documenti"), G(Key.O, Cmd | Shift), G(Key.O, Ctrl | Shift));
        yield return new(CommandId.GoDownloads, L("Download"), G(Key.L, Cmd | Alt), G(Key.L, Ctrl | Shift));
        yield return new(CommandId.GoApplications, L("Applicazioni"), G(Key.A, Cmd | Alt), null, Hidden: !OperatingSystem.IsMacOS());
        yield return new(CommandId.GoRoot, L("Radice del disco"), G(Key.Oem2, Cmd), G(Key.Oem5, Ctrl));
        yield return new(CommandId.GoToFolder, L("Vai alla cartella…"), G(Key.G, Cmd | Shift), G(Key.G, Ctrl | Shift));
        yield return new(CommandId.RecentFolders, L("Cartelle recenti…"), G(Key.Down, Alt), G(Key.Down, Alt));
        yield return new(CommandId.Bookmarks, L("Segnalibri"), G(Key.D, Ctrl), G(Key.D, Ctrl));
        yield return new(CommandId.AddBookmark, L("Aggiungi ai segnalibri"), G(Key.D, Cmd), G(Key.B, Ctrl | Shift));
        yield return new(CommandId.GoToFile, L("Vai al file…"), G(Key.P, Cmd), G(Key.P, Ctrl | Shift));
        yield return new(CommandId.ConnectSftp, L("Connetti a un server SFTP…"), G(Key.K, Cmd | Ctrl), G(Key.N, Ctrl));
        yield return new(CommandId.OpenContainer, L("Apri un contenitore Docker…"), null, null);
        yield return new(CommandId.OpenPod, L("Apri un pod Kubernetes…"), null, null);
        yield return new(CommandId.Disconnect, L("Disconnetti dal server"), null, null);
        // Commands → Kubernetes
        yield return new(CommandId.PodLog, L("Log del contenitore"), null, null);
        yield return new(CommandId.PreviousPodLog, L("Log del contenitore precedente"), null, null);
        yield return new(CommandId.ConfigMapsAndSecrets, L("ConfigMap e Secret…"), null, null);
        yield return new(CommandId.RenderKustomize, L("Render con Kustomize"), null, null);
        yield return new(CommandId.RenderHelm, L("Render con Helm"), null, null);
        yield return new(CommandId.DiffWithCluster, L("Confronta col cluster"), null, null);
        yield return new(CommandId.ApplyToCluster, L("Applica al cluster…"), null, null);
        yield return new(CommandId.PortForward, L("Port-forward…"), null, null);
        // App
        yield return new(CommandId.Settings, L("Impostazioni…"), G(Key.OemComma, Cmd), G(Key.OemComma, Ctrl));
        yield return new(CommandId.Quit, L("Esci da Trifora"), G(Key.Q, Cmd), G(Key.Q, Ctrl));
        yield return new(CommandId.About, L("Informazioni su Trifora"), null, null);
        yield return new(CommandId.Shortcuts, L("Scorciatoie da tastiera"), null, G(Key.F1));
        yield return new(CommandId.Operations, L("Operazioni in corso"), G(Key.O, Cmd | Alt), G(Key.O, Ctrl | Alt));
        // Help and updates: the manual is ⌘? as in Bifora; F1 is already the list of keys on Windows and Linux.
        yield return new(CommandId.CheckForUpdates, L("Controlla aggiornamenti…"), null, null);
        yield return new(CommandId.Manual, L("Manuale di Trifora"), G(Key.Oem2, Cmd | Shift), null);
        yield return new(CommandId.WhatsNew, L("Novità di questa versione"), null, null);
        yield return new(CommandId.Repository, L("Trifora su GitHub"), null, null);
        yield return new(CommandId.ReportProblem, L("Segnala un problema…"), null, null);
        yield return new(CommandId.Acknowledgements, L("Riconoscimenti"), null, null);
        // Agents
        yield return new(CommandId.CopyAsContext, L("Copia come contesto"), G(Key.C, Cmd | Alt | Shift), G(Key.C, Ctrl | Alt | Shift));
        yield return new(CommandId.LaunchAgent, L("Avvia l'agente qui"), G(Key.A, Cmd | Ctrl), G(Key.A, Alt | Shift));
        // Git: on Windows and Linux Bifora's Control keys belong to Total Commander's commands (see DECISIONS.md).
        yield return new(CommandId.GitInit, L("Crea repository…"), null, null);
        yield return new(CommandId.GitClone, L("Clona repository…"), null, null);
        yield return new(CommandId.GitStage, L("Aggiungi allo stage"), G(Key.S, Ctrl), G(Key.S, Alt | Shift));
        yield return new(CommandId.GitUnstage, L("Togli dallo stage"), G(Key.U, Ctrl), G(Key.U, Alt | Shift));
        yield return new(CommandId.GitStageAll, L("Aggiungi tutto allo stage"), null, null);
        yield return new(CommandId.GitIgnore, L("Aggiungi a .gitignore"), null, null);
        yield return new(CommandId.GitCommit, L("Commit…"), G(Key.K, Cmd | Shift), G(Key.K, Ctrl | Shift));
        yield return new(CommandId.GitStatus, L("Stato"), G(Key.T, Ctrl), G(Key.I, Alt | Shift));
        yield return new(CommandId.GitDiff, L("Mostra differenze"), G(Key.F3, Alt), G(Key.F3, Alt));
        yield return new(CommandId.GitShowChanges, L("Mostra file modificati"), G(Key.G, Ctrl), G(Key.G, Alt | Shift));
        yield return new(CommandId.GitHistory, L("Mostra cronologia"), G(Key.L, Ctrl), G(Key.L, Alt | Shift));
        yield return new(CommandId.GitCompare, L("Confronta con un branch o un commit…"), null, null);
        yield return new(CommandId.GitResolveConflict, L("Risolvi conflitto…"), null, null);
        yield return new(CommandId.GitFetch, L("Fetch"), null, null);
        yield return new(CommandId.GitPull, L("Pull"), null, null);
        yield return new(CommandId.GitPush, L("Push"), null, null);
        yield return new(CommandId.GitDiscard, L("Scarta le modifiche…"), null, null);
        yield return new(CommandId.GitUntrack, L("Smetti di tracciare…"), null, null);
        yield return new(CommandId.GitStashChosen, L("Metti da parte i file scelti…"), null, null);
        yield return new(CommandId.GitBlame, L("Mostra gli autori delle righe (blame)"), null, null);
        yield return new(CommandId.GitOpenOnSite, L("Apri sul sito del remote"), null, null);
        // Named after what stopped, while something is (Workspace.GitTitle).
        yield return new(CommandId.GitContinue, GitTexts.ContinueTitle(null), null, null);
        yield return new(CommandId.GitAbort, GitTexts.AbortTitle(null), null, null);
        yield return new(CommandId.ToggleRecentMark, L("Evidenzia le modifiche da adesso"), null, null);
    }

    private static string TrashTitle => OperatingSystem.IsWindows() ? L("Sposta nel Cestino di Windows") : L("Sposta nel Cestino");

    private static string RevealTitle => OperatingSystem.IsMacOS() ? L("Mostra nel Finder")
        : OperatingSystem.IsWindows() ? L("Mostra in Esplora file") : L("Mostra nel gestore dei file");

    private static string RunInTerminalTitle => OperatingSystem.IsMacOS() ? L("Esegui nel Terminale") : L("Esegui in un terminale");

    private static string CommandPaneTitle => OperatingSystem.IsMacOS()
        ? L("Mostra o nasconde il terminale o l'output, dove scrive la riga di comando (⌃O)")
        : L("Mostra o nasconde il terminale o l'output, dove scrive la riga di comando (⌃O)").Replace("⌃O", "Ctrl+O", StringComparison.Ordinal);

    private static string OpenTerminalTitle => OperatingSystem.IsMacOS() ? L("Apri il Terminale qui") : L("Apri un terminale qui");

    /// <summary>
    /// The menu bar, with only the commands Trifora has so far. What Settings →
    /// Containers turns off is not there: Open a Docker Container without
    /// <paramref name="docker"/>, Open a Kubernetes Pod and Commands →
    /// Kubernetes without <paramref name="kubernetes"/>. Nor is the Git menu
    /// without <paramref name="git"/> (Settings → For Developers).
    /// </summary>
    public static IReadOnlyList<MenuDefinition> Menus(bool docker = true, bool kubernetes = false, bool git = true)
    {
        static CommandEntry C(CommandId id) => new(id);
        var separator = new SeparatorEntry();
        List<MenuEntry> file =
        [
            C(CommandId.Open), C(CommandId.EnterArchive), separator, C(CommandId.View), C(CommandId.Edit), C(CommandId.OpenFolderInEditor), C(CommandId.CompareFiles), separator,
            C(CommandId.NewFolder), C(CommandId.NewFile), C(CommandId.Copy), C(CommandId.Move), C(CommandId.Rename), C(CommandId.MultiRename), separator,
            C(CommandId.Trash), C(CommandId.Delete), separator,
            new SubmenuEntry(L("Archivio"), [C(CommandId.Pack), C(CommandId.PackWithPassword), C(CommandId.Unpack)]),
            new SubmenuEntry(L("Copia negli appunti"), [C(CommandId.CopyPath), C(CommandId.CopyAsContext)]),
            C(CommandId.Reveal),
        ];
        if (!OperatingSystem.IsMacOS())
        {
            file.Add(separator);
            file.Add(C(CommandId.Settings));
            file.Add(separator);
            file.Add(C(CommandId.Quit));
        }
        List<MenuDefinition> menus =
        [
            new(L("File"), file),
            new(L("Composizione"), [C(CommandId.CopyFiles), C(CommandId.PasteFiles)]),
            new(L("Selezione"), [C(CommandId.MarkGroup), C(CommandId.UnmarkGroup), C(CommandId.InvertMarks), separator, C(CommandId.MarkAll), C(CommandId.UnmarkAll)]),
            new(L("Vista"),
            [
                C(CommandId.Refresh), C(CommandId.QuickFilter), C(CommandId.ToggleHidden), separator,
                C(CommandId.SortByName), C(CommandId.SortByExtension), C(CommandId.SortByDate), C(CommandId.SortBySize),
                C(CommandId.CalculateFolderSizes), separator, C(CommandId.ToggleRecentMark), separator, C(CommandId.ToggleToolbar), C(CommandId.CustomizeToolbar),
            ]),
            new(L("Pannelli"),
            [
                C(CommandId.NewTab), C(CommandId.OpenInNewTab), C(CommandId.CloseTab), C(CommandId.CloseOtherTabs), C(CommandId.ReopenClosedTab),
                C(CommandId.NextTab), C(CommandId.PreviousTab), separator,
                C(CommandId.SwitchPanel), C(CommandId.SwapPanels), C(CommandId.TargetEqualsSource),
            ]),
            new(L("Strumenti"),
            [
                C(CommandId.FindFiles), C(CommandId.SearchInFiles), separator, C(CommandId.CompareFolders), C(CommandId.SynchronizeFolders), separator,
                C(CommandId.DiskUsage), C(CommandId.CleanUpBuildFolders), separator,
                C(CommandId.ChangeAttributes), C(CommandId.Checksums), C(CommandId.MakeSymbolicLink), C(CommandId.ToggleExecutable),
            ]),
            new(L("Comandi"),
            [
                C(CommandId.FocusCommandLine), C(CommandId.InsertName), C(CommandId.InsertPath), C(CommandId.InsertDirectory), separator,
                C(CommandId.RunCommand), C(CommandId.RunInTerminal), C(CommandId.StopCommand), separator,
                C(CommandId.ToggleTerminal), C(CommandId.TerminalOrPanels), C(CommandId.TerminalFullWindow), C(CommandId.DetachTerminal),
                C(CommandId.ToggleOutput), C(CommandId.ClearOutput), separator,
                .. kubernetes
                    ? new MenuEntry[]
                    {
                        new SubmenuEntry("Kubernetes",
                        [
                            C(CommandId.PodLog), C(CommandId.PreviousPodLog), C(CommandId.ConfigMapsAndSecrets), separator,
                            C(CommandId.RenderKustomize), C(CommandId.RenderHelm), C(CommandId.DiffWithCluster), C(CommandId.ApplyToCluster), separator,
                            C(CommandId.PortForward), new DynamicSubmenuEntry(L("Port-forward attivi"), DynamicMenu.PortForwards),
                        ]),
                    }
                    : [],
                new DynamicSubmenuEntry(L("Comandi personali"), DynamicMenu.UserCommands),
                new DynamicSubmenuEntry(L("Comandi del progetto"), DynamicMenu.ProjectCommands), C(CommandId.RepeatProjectCommand), separator,
                C(CommandId.OpenTerminalHere), C(CommandId.LaunchAgent), separator, C(CommandId.ToggleTypeIntoCommandLine),
            ]),
            new("Git",
            [
                C(CommandId.GitInit), C(CommandId.GitClone), separator,
                C(CommandId.GitStage), C(CommandId.GitUnstage), C(CommandId.GitStageAll), C(CommandId.GitDiscard),
                C(CommandId.GitIgnore), C(CommandId.GitUntrack), separator,
                C(CommandId.GitCommit), C(CommandId.GitContinue), C(CommandId.GitAbort), separator,
                C(CommandId.GitStatus), C(CommandId.GitDiff), C(CommandId.GitShowChanges), C(CommandId.GitHistory), C(CommandId.GitBlame),
                C(CommandId.GitCompare), C(CommandId.GitResolveConflict), separator,
                C(CommandId.GitFetch), C(CommandId.GitPull), C(CommandId.GitPush), C(CommandId.GitOpenOnSite), separator,
                new GitListEntry(L("Branch"), GitList.Branches), new GitListEntry(L("Stash"), GitList.Stashes), new GitListEntry(L("Tag"), GitList.Tags),
                new GitListEntry(L("Remote"), GitList.Remotes), new GitListEntry(L("Worktree"), GitList.Worktrees),
            ]),
            new(L("Vai"),
            [
                C(CommandId.LeftVolumes), C(CommandId.RightVolumes), separator,
                C(CommandId.Back), C(CommandId.Forward), C(CommandId.Parent), separator,
                C(CommandId.GoHome), C(CommandId.GoDesktop), C(CommandId.GoDocuments), C(CommandId.GoDownloads),
                .. OperatingSystem.IsMacOS() ? new MenuEntry[] { C(CommandId.GoApplications) } : [],
                C(CommandId.GoRoot), separator,
                C(CommandId.GoToFolder), C(CommandId.GoToFile), C(CommandId.RecentFolders), separator,
                C(CommandId.ConnectSftp),
                .. docker ? new MenuEntry[] { C(CommandId.OpenContainer) } : [],
                .. kubernetes ? new MenuEntry[] { C(CommandId.OpenPod) } : [],
                C(CommandId.Disconnect), separator,
                C(CommandId.Bookmarks), C(CommandId.AddBookmark),
            ]),
            new(L("Finestra"), [C(CommandId.Operations)]),
            new(L("Aiuto"),
            [
                C(CommandId.Manual), C(CommandId.Shortcuts), separator,
                C(CommandId.WhatsNew), C(CommandId.Repository), C(CommandId.ReportProblem), separator,
                C(CommandId.Acknowledgements),
                // On macOS these two are in the application's menu, as in Bifora.
                .. OperatingSystem.IsMacOS() ? Array.Empty<MenuEntry>() : [separator, C(CommandId.CheckForUpdates), C(CommandId.About)],
            ]),
        ];
        if (!git)
        {
            menus.RemoveAll(m => m.Title == "Git");
        }
        return menus;
    }

    /// <summary>The command a key gesture stands for on this system, if any; those of git only with <paramref name="git"/>.</summary>
    public static CommandId? ForGesture(Key key, KeyModifiers modifiers, bool git = true)
    {
        foreach (var info in All.Values)
        {
            if (info.Gesture is { } gesture && gesture.Key == key && gesture.KeyModifiers == modifiers && (git || !Workspace.IsGitFeature(info.Id)))
            {
                return info.Id;
            }
        }
        // The keypad's plus and minus, and the main keyboard's, both mark groups.
        return (key, modifiers) switch
        {
            (Key.Add, KeyModifiers.Control or KeyModifiers.Meta) => CommandId.MarkGroup,
            (Key.Subtract, KeyModifiers.Control or KeyModifiers.Meta) => CommandId.UnmarkGroup,
            _ => null,
        };
    }

    /// <summary>A gesture as shown in menus and in the list of shortcuts: ⌘⇧T on macOS, Ctrl+Shift+T elsewhere.</summary>
    public static string Describe(KeyGesture gesture)
    {
        var key = gesture.Key switch
        {
            Key.Enter => OperatingSystem.IsMacOS() ? "↩" : "Enter",
            Key.Back => OperatingSystem.IsMacOS() ? "⌫" : "Backspace",
            Key.Delete => OperatingSystem.IsMacOS() ? "⌦" : L("Canc"),
            Key.Up => "↑",
            Key.Down => "↓",
            Key.Left => "←",
            Key.Right => "→",
            Key.Tab => OperatingSystem.IsMacOS() ? "⇥" : "Tab",
            Key.PageUp => OperatingSystem.IsMacOS() ? "⇞" : "PgUp",
            Key.PageDown => OperatingSystem.IsMacOS() ? "⇟" : "PgDn",
            Key.OemPlus or Key.Add => "+",
            Key.OemMinus or Key.Subtract => "-",
            Key.OemPeriod => ".",
            Key.OemComma => ",",
            Key.Oem2 => "/",
            Key.Oem5 => "\\",
            Key.Pause => "Pausa",
            Key.Cancel => "Break",
            >= Key.D0 and <= Key.D9 => ((int)(gesture.Key - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => gesture.Key.ToString(),
        };
        var m = gesture.KeyModifiers;
        if (OperatingSystem.IsMacOS())
        {
            return (m.HasFlag(KeyModifiers.Control) ? "⌃" : "") + (m.HasFlag(KeyModifiers.Alt) ? "⌥" : "")
                + (m.HasFlag(KeyModifiers.Shift) ? "⇧" : "") + (m.HasFlag(KeyModifiers.Meta) ? "⌘" : "") + key;
        }
        var parts = new List<string>();
        if (m.HasFlag(KeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }
        if (m.HasFlag(KeyModifiers.Alt))
        {
            parts.Add("Alt");
        }
        if (m.HasFlag(KeyModifiers.Shift))
        {
            parts.Add(L("Maiusc"));
        }
        parts.Add(key);
        return string.Join('+', parts);
    }
}
