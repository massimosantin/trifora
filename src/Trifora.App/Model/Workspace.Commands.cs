using System.Text;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>What to do with files that may hold secrets.</summary>
public enum SecretsChoice { Cancel, Proceed, Exclude }

/// <summary>
/// Project commands, the user's own commands, the editor and the terminal of
/// the settings, the question about secrets, Go to File.
/// </summary>
/// <remarks>
/// As Bifora's <c>ProjectCommandsMenu.swift</c>, <c>UserCommandsUI.swift</c>,
/// <c>EditorLauncher.swift</c>, <c>Terminal.swift</c>, <c>SecretsWarning.swift</c>
/// and <c>QuickOpen.swift</c>, and their actions in <c>MainWindowController.swift</c>.
/// </remarks>
public sealed partial class Workspace
{
    private IProgramLauncher? _launcher;

    /// <summary>Starts editors and terminals; the tests put one in its place that only remembers.</summary>
    public IProgramLauncher Launcher
    {
        get => _launcher ??= new SystemLauncher(Platform);
        set => _launcher = value;
    }

    /// <summary>Finds the editors and terminals installed.</summary>
    public ProgramLocator Locator { get; set; } = ProgramLocator.ForThisComputer();

    private bool CanExecuteCommands(CommandId id) => id switch
    {
        CommandId.RepeatProjectCommand => LastProjectCommand is not null && !CommandRunning,
        CommandId.GoToFile => !Active.InArchive,
        _ when UserCommandKeys.Index(id) is { } index => index < UserCommands.Count && !Active.InArchive,
        _ => true,
    };

    private async Task ExecuteCommands(CommandId id)
    {
        switch (id)
        {
            case CommandId.OpenFolderInEditor:
                await OpenFolderInEditor();
                break;
            case CommandId.RepeatProjectCommand when LastProjectCommand is { } last:
                RunProjectCommand(last);
                break;
            case CommandId.GoToFile:
                GoToFile();
                break;
            default:
                if (UserCommandKeys.Index(id) is { } index)
                {
                    await RunUserCommand(index);
                }
                break;
        }
    }

    // Editor

    /// <summary>The editor chosen in the settings; null for the system's text editor.</summary>
    public EditorApp? ChosenEditor => Settings.Editor is { Length: > 0 } id ? EditorApp.With(id) : null;

    /// <summary>Where an editor is installed; null when it is not, or no longer.</summary>
    public string? EditorLocation(EditorApp editor) =>
        editor.IsCustom ? (Locator.FileExists(editor.Id) || Directory.Exists(editor.Id) ? editor.Id : null) : editor.Locate(Locator);

    /// <summary>
    /// Opens files in the chosen editor, a single one at <paramref name="line"/>
    /// when it is given and the editor takes it; in the system's text editor
    /// when none is chosen or it is no longer installed.
    /// </summary>
    public void OpenInEditor(IReadOnlyList<string> files, int? line = null)
    {
        if (files.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        try
        {
            if (ChosenEditor is { } editor && EditorLocation(editor) is { } location)
            {
                Launcher.Start(editor.Launch(Locator.System, location, files, line));
                return;
            }
            foreach (var file in files)
            {
                Launcher.EditWithSystem(file);
            }
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _ = _dialogs.ShowError(e.Message);
        }
    }

    /// <summary>F4: the marked files, or the one under the cursor, in the editor.</summary>
    private void EditTargets()
    {
        var panel = Active;
        var marked = panel.Items.Where(i => !i.IsParentEntry && !i.IsDirectory && panel.Marked.Contains(i.Name)).Select(i => i.Path).ToList();
        if (marked.Count == 0 && panel.CursorItem is { IsParentEntry: false, IsDirectory: false } item)
        {
            marked.Add(item.Path);
        }
        if (panel.InArchive || marked.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        OpenInEditor(marked);
    }

    /// <summary>
    /// Alt+F4 (Ctrl+Shift+F4 on Windows and Linux): a folder as a project in
    /// the chosen editor: the one under the cursor, else the repository the
    /// panel is in, else the folder shown.
    /// </summary>
    private async Task OpenFolderInEditor()
    {
        var panel = Active;
        var folder = panel.Directory;
        if (!panel.InArchive && !panel.InResults && panel.CursorItem is { IsDirectory: true, IsParentEntry: false } item)
        {
            folder = item.Path;
        }
        else if (ProjectCommands.RepositoryRoot(folder) is { } root)
        {
            folder = root;
        }
        if (ChosenEditor is not { } editor || EditorLocation(editor) is not { } location)
        {
            await _dialogs.Inform(L("Nessun editor scelto"),
                L("Scegli l'editor in Impostazioni → Per sviluppatori: l'editor di testo del sistema non apre le cartelle."));
            return;
        }
        try
        {
            Launcher.Start(editor.Launch(Locator.System, location, [folder], null));
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            await _dialogs.ShowError(e.Message);
        }
    }

    // Terminal

    /// <summary>The terminal of the settings and where it is; the system's own when none is chosen or it is not installed.</summary>
    public (TerminalApp Terminal, string Location)? TerminalToUse()
    {
        if (Settings.Terminal is { Length: > 0 } id && TerminalApp.With(id, Locator.System) is var chosen && chosen.Locate(Locator) is { } location)
        {
            return (chosen, location);
        }
        return TerminalApp.Default(Locator, Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")) is { } fallback && fallback.Locate(Locator) is { } found
            ? (fallback, found)
            : null;
    }

    /// <summary>
    /// A window of the terminal of the settings in <paramref name="directory"/>,
    /// running <paramref name="command"/> if one is given; the window stays open.
    /// </summary>
    public void OpenInTerminal(string? command, string directory)
    {
        if (TerminalToUse() is not var (terminal, location))
        {
            _ = _dialogs.ShowError(L("Nessun terminale trovato."));
            return;
        }
        string? script = null;
        try
        {
            ProgramStart start;
            if (Locator.System == HostSystem.Windows)
            {
                start = terminal.Launch(location, directory, null, TerminalApp.WindowsRun(Shell, command));
            }
            else
            {
                script = TerminalScript.NewPath(Locator.System);
                File.WriteAllText(script, TerminalScript.Make(command, directory, Shell.Executable));
                if (!OperatingSystem.IsWindows())
                {
                    File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
                start = terminal.Launch(location, directory, script, null);
            }
            Launcher.Start(start);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            if (script is not null)
            {
                File.Delete(script);
            }
            _ = _dialogs.ShowError(e.Message);
        }
    }

    // Project commands

    /// <summary>The last project command run, for Repeat Last Project Command.</summary>
    public ProjectCommand? LastProjectCommand { get; private set; }

    /// <summary>The project commands around the active panel: none inside an archive.</summary>
    public IReadOnlyList<ProjectCommandGroup> ProjectCommandGroups()
    {
        if (Active.InArchive)
        {
            return [];
        }
        var folder = Active.Directory;
        return ProjectCommands.Groups(folder, ProjectCommands.RepositoryRoot(folder), Quote);
    }

    /// <summary>In the output pane, in the folder of its project file; the panel stays where it is.</summary>
    public void RunProjectCommand(ProjectCommand command)
    {
        if (CommandRunning)
        {
            _dialogs.Beep();
            return;
        }
        LastProjectCommand = command;
        History.Add(command.Command);
        RunInConsole(command.Command, command.Directory, Active);
    }

    public void RunProjectCommandInTerminal(ProjectCommand command)
    {
        LastProjectCommand = command;
        History.Add(command.Command);
        OpenInTerminal(command.Command, command.Directory);
        Changed?.Invoke();
    }

    /// <summary>The title of a group: its file and tool, and the folder when it is above the panel's.</summary>
    private string GroupTitle(ProjectCommandGroup group)
    {
        var title = group.Source + (group.Tool is "make" or "just" ? "" : " · " + group.Tool);
        if (!Paths.Same(group.Directory, Active.Directory))
        {
            title += " — " + Paths.LastComponent(group.Directory) + "/";
        }
        return title;
    }

    private IReadOnlyList<MenuAction> ProjectCommandItems()
    {
        var items = new List<MenuAction>();
        var mac = Locator.System == HostSystem.MacOS;
        foreach (var group in ProjectCommandGroups())
        {
            if (items.Count > 0)
            {
                items.Add(MenuAction.Separator);
            }
            items.Add(new MenuAction(GroupTitle(group), IsHeader: true, Enabled: false));
            var commands = group.Commands.Take(60).ToList();
            foreach (var command in commands)
            {
                items.Add(new MenuAction(command.Title, () => { RunProjectCommand(command); return Task.CompletedTask; },
                    Tip(command), Enabled: !CommandRunning));
            }
            items.Add(new MenuAction(mac ? L("Nel Terminale") : L("In un terminale"), Items: commands.Select(command => new MenuAction(
                mac ? L("%@ nel Terminale", command.Title) : L("%@ in un terminale", command.Title),
                () => { RunProjectCommandInTerminal(command); return Task.CompletedTask; }, Tip(command))).ToList()));
        }
        if (items.Count == 0)
        {
            items.Add(new MenuAction(L("Nessun file di progetto qui"), Enabled: false));
        }
        return items;

        static string Tip(ProjectCommand command) => command.Command + (command.Detail is { } detail ? "\n" + detail : "");
    }

    // The user's own commands

    private IReadOnlyList<UserCommand>? _userCommands;

    /// <summary>Where the user's commands are kept: commands.json in the settings folder, as Bifora's JSON.</summary>
    public string UserCommandsFile
    {
        get => field ??= Path.Combine(AppSettings.Folder, "commands.json");
        set
        {
            field = value;
            _userCommands = null;
        }
    }

    /// <summary>The user's commands, the first nine on ⌃⌥1…9 (Alt+Shift+1…9 on Windows and Linux).</summary>
    public IReadOnlyList<UserCommand> UserCommands => _userCommands ??= UserCommand.Load(UserCommandsFile);

    /// <summary>Raised when the list of the user's commands changes.</summary>
    public event Action? UserCommandsChanged;

    public void SetUserCommands(IReadOnlyList<UserCommand> commands)
    {
        _userCommands = commands.ToList();
        UserCommand.Save(_userCommands, UserCommandsFile);
        UserCommandsChanged?.Invoke();
        Changed?.Invoke();
    }

    /// <summary>What the placeholders stand for, from the panels as they are.</summary>
    public UserCommandContext UserCommandContext()
    {
        var panel = Active;
        var other = Other;
        static string? PathOf(FileItem? item) => item is { IsParentEntry: false, InArchive: false } ? item.Path : null;
        var marked = panel.Items.Where(i => panel.Marked.Contains(i.Name)).Select(PathOf).OfType<string>().ToList();
        var cursor = PathOf(panel.CursorItem);
        return new UserCommandContext(
            marked.Count == 0 ? (cursor is null ? [] : [cursor]) : marked,
            cursor ?? marked.FirstOrDefault(),
            panel.Directory,
            other.InArchive ? null : other.Directory,
            other.InArchive ? null : PathOf(other.CursorItem),
            ProjectCommands.RepositoryRoot(panel.Directory));
    }

    /// <summary>
    /// Fills in the command, asks what <c>{ask:…}</c> wants and, if the command
    /// says so, whether to run it; then runs it where it says.
    /// </summary>
    public async Task RunUserCommand(int index)
    {
        var commands = UserCommands;
        if (index < 0 || index >= commands.Count || Active.InArchive)
        {
            _dialogs.Beep();
            return;
        }
        var command = commands[index];
        var name = command.Title;
        string line;
        try
        {
            line = await UserCommandTemplate.ExpandAsync(command.Command, UserCommandContext(), Quote,
                question => _dialogs.AskText(name, question, "", L("Esegui")));
        }
        catch (UserCommandException e) when (e.Kind == UserCommandException.Reason.Cancelled)
        {
            return;
        }
        catch (UserCommandException e)
        {
            await _dialogs.Inform(L("Impossibile eseguire «%@»", name), e.Message);
            return;
        }
        if (command.AsksFirst && !await _dialogs.Confirm(L("Eseguire «%@»?", name), line, L("Esegui")))
        {
            return;
        }
        var directory = Active.Directory;
        switch (command.Mode)
        {
            case UserCommandMode.Console:
                if (CommandRunning)
                {
                    _dialogs.Beep();
                    return;
                }
                History.Add(line);
                RunInConsole(line, directory, Active);
                break;
            case UserCommandMode.Terminal:
                History.Add(line);
                OpenInTerminal(line, directory);
                break;
            case UserCommandMode.Background:
                RunInBackground(line, name, directory);
                break;
        }
    }

    /// <summary>Raised when a command of the user's ends in the background: lets the tests wait for it.</summary>
    public event Action? BackgroundCommandFinished;

    /// <summary>The user's commands still running in the background: they end with Trifora.</summary>
    private readonly List<ShellCommand> _background = [];

    /// <summary>How many of the user's commands are running in the background (tests).</summary>
    internal int BackgroundCommandCount
    {
        get
        {
            lock (_background)
            {
                return _background.Count;
            }
        }
    }

    /// <summary>Trifora is closing: the user's commands still running in the background end at once, with what they started (Bifora bc73d27).</summary>
    private void StopBackgroundCommands()
    {
        List<ShellCommand> running;
        lock (_background)
        {
            running = [.. _background];
            _background.Clear();
        }
        foreach (var command in running)
        {
            command.Terminate();
        }
    }

    /// <summary>Out of sight; the panels are read again when it ends, and only a failure is shown, with the end of what it wrote.</summary>
    private void RunInBackground(string line, string name, string directory)
    {
        var shell = new ShellCommand(line, directory, Shell);
        var tail = new OutputTail();
        shell.OnOutput = tail.Append;
        shell.OnExit = result => _post(async () =>
        {
            lock (_background)
            {
                _background.Remove(shell);
            }
            RefreshPanels();
            if (result.ExitCode == 0)
            {
                ShowNotice(L("«%@» eseguito", name));
            }
            else if (!result.WasTerminated)
            {
                var failed = L("«%@» non è riuscito (codice %d)", name, result.ExitCode);
                ShowNotice(failed);
                BackgroundCommandFinished?.Invoke();
                await _dialogs.Inform(failed, line + "\n\n" + tail.Text);
                return;
            }
            BackgroundCommandFinished?.Invoke();
        });
        try
        {
            lock (_background)
            {
                _background.Add(shell);
            }
            shell.Start();
            ShowNotice(L("«%@» in esecuzione…", name));
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            lock (_background)
            {
                _background.Remove(shell);
            }
            _ = _dialogs.ShowError(e.Message);
        }
    }

    /// <summary>The last lines a background command wrote.</summary>
    private sealed class OutputTail
    {
        private readonly Lock _gate = new();
        private readonly StringBuilder _buffer = new();

        public void Append(string text)
        {
            lock (_gate)
            {
                _buffer.Append(TerminalText.Plain(text));
                if (_buffer.Length > 4000)
                {
                    _buffer.Remove(0, _buffer.Length - 3000);
                }
            }
        }

        public string Text
        {
            get
            {
                lock (_gate)
                {
                    return string.Join('\n', _buffer.ToString().TrimEnd('\n').Split('\n').TakeLast(15));
                }
            }
        }
    }

    private IReadOnlyList<MenuAction> UserCommandItems()
    {
        var items = new List<MenuAction>();
        var commands = UserCommands;
        for (var i = 0; i < commands.Count; i++)
        {
            var index = i;
            var gesture = UserCommandKeys.Command(i) is { } id ? Commands.Info(id).Gesture : null;
            items.Add(new MenuAction(commands[i].Title, () => RunUserCommand(index), commands[i].Command, gesture, Enabled: !Active.InArchive));
        }
        if (items.Count == 0)
        {
            items.Add(new MenuAction(L("Nessun comando personale"), Enabled: false));
        }
        items.Add(MenuAction.Separator);
        items.Add(new MenuAction(L("Modifica i comandi…"), () =>
        {
            Requested?.Invoke(UiRequest.EditUserCommands);
            return Task.CompletedTask;
        }));
        return items;
    }

    /// <summary>The items of a menu made when it opens.</summary>
    public IReadOnlyList<MenuAction> MenuItems(DynamicMenu menu) => menu switch
    {
        DynamicMenu.UserCommands => UserCommandItems(),
        DynamicMenu.PortForwards => PortForwardItems(),
        _ => ProjectCommandItems(),
    };

    // The output pane

    /// <summary>
    /// Runs a command in the output pane, in <paramref name="directory"/>. As
    /// in Bifora, <c>cd</c> in the command moves <paramref name="panel"/>; the
    /// folder it ran in does not.
    /// </summary>
    internal void RunInConsole(string command, string directory, FilePanel panel)
    {
        if (CommandRunning)
        {
            _dialogs.Beep();
            return;
        }
        var shell = new ShellCommand(command, directory, Shell);
        AppendOutput(new OutputPiece(Prompt(directory) + command + "\n", OutputKind.Command));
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
            if (result.Directory is { } final && Directory.Exists(final)
                && !string.Equals(TransferPlan.RealPath(final), TransferPlan.RealPath(directory), Paths.Comparison))
            {
                panel.Navigate(final);
            }
            RefreshPanels();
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

    // Secrets

    /// <summary>
    /// Before files leave this computer (an archive, a server, a language
    /// model) or go into git: the files among <paramref name="paths"/> that may
    /// hold secrets, and what the user wants done with them. Without any, or
    /// with the protection off, the answer is to go on.
    /// </summary>
    /// <param name="action">What is about to happen, to finish the sentence "Before …": "metterli in un archivio".</param>
    /// <param name="offersExclude">Whether the files can be left out instead.</param>
    public async Task<(SecretsChoice Choice, IReadOnlyList<SecretFile> Found)> AskAboutSecrets(IEnumerable<string> paths, string action, bool offersExclude)
    {
        if (!Settings.ProtectsSecrets)
        {
            return (SecretsChoice.Proceed, []);
        }
        var list = paths.ToList();
        var found = await Task.Run(() => Secrets.Scan(list));
        if (found.Count == 0)
        {
            return (SecretsChoice.Proceed, found);
        }
        var title = found.Count == 1
            ? L("«%@» potrebbe contenere segreti", Path.GetFileName(found[0].Path))
            : L("%@ file potrebbero contenere segreti", found.Count.ToString(System.Globalization.CultureInfo.CurrentCulture));
        var lines = found.Take(8).Select(f => $"{Path.GetFileName(f.Path)} — {f.Reason.Kind}").ToList();
        if (found.Count > 8)
        {
            lines.Add(L("… e altri %d", found.Count - 8));
        }
        var message = string.Join('\n', lines) + "\n\n" + L("Prima di %@, controlla che possano davvero uscire da qui.", action);
        if (offersExclude)
        {
            var answer = await _dialogs.Choose(title, message, [L("Lasciali fuori"), L("Includili comunque"), L("Annulla")]);
            return (answer switch { 0 => SecretsChoice.Exclude, 1 => SecretsChoice.Proceed, _ => SecretsChoice.Cancel }, found);
        }
        var chosen = await _dialogs.Choose(title, message, [L("Annulla"), L("Continua comunque")]);
        return (chosen == 1 ? SecretsChoice.Proceed : SecretsChoice.Cancel, found);
    }

    // Go to File

    /// <summary>The Go to File asked for last, for its window.</summary>
    public GoToFileSession? GoToFileSession { get; private set; }

    /// <summary>
    /// Go → Go to File (⌘P, Ctrl+Shift+P on Windows and Linux): any file of
    /// the repository the active panel is in, or of its folder outside one,
    /// found by a few letters.
    /// </summary>
    private void GoToFile()
    {
        var folder = Active.Directory;
        GoToFileSession = new GoToFileSession(this, ProjectCommands.RepositoryRoot(folder) ?? folder);
        Requested?.Invoke(UiRequest.GoToFile);
    }

    /// <summary>Shows a file in the active panel: its folder, the cursor on it; hidden files shown if it is one.</summary>
    internal void Reveal(string path)
    {
        if (Path.GetFileName(path).StartsWith('.') && !Settings.ShowHidden)
        {
            Settings.ShowHidden = true;
            foreach (var panel in new[] { Left, Right })
            {
                panel.ShowHidden = true;
                panel.Refresh();
            }
        }
        RevealInPanel(path);
        Requested?.Invoke(UiRequest.FocusPanel);
    }
}
