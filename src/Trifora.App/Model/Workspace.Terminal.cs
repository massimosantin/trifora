using Trifora.Core;

namespace Trifora.App.Model;

/// <summary>Where the command line runs its lines: Settings → Terminal → Command line.</summary>
public enum CommandLineMode
{
    /// <summary>Typed into the terminal under the panels, a real shell kept open (the default, as in Bifora).</summary>
    Terminal,

    /// <summary>Each line run on its own, its output and exit code in the output pane.</summary>
    Output,
}

/// <summary>
/// The terminal under the panels: the shell of the place the active panel is
/// in, each kept while it runs; the command line typed into it; a <c>cd</c>
/// there moving the panel and the panel typing a <c>cd</c> at its prompt;
/// shown under the panels, over the whole window, or detached.
/// </summary>
/// <remarks>The terminal parts of Bifora's <c>MainWindowController.swift</c>, without the controls.</remarks>
public sealed partial class Workspace
{
    private readonly Dictionary<TerminalPlace, TerminalSession> _terminals = [];
    private string? _terminalFolderSent;
    private Timer? _terminalWatch;
    private readonly List<Timer> _terminalTimers = [];
    private volatile bool _terminalsClosed;
    private (Side Side, string Directory)? _terminalFollowed;

    /// <summary>The terminal is shown under the panels (or over the whole window).</summary>
    public bool TerminalVisible { get; private set; }

    /// <summary>The panels hidden, the terminal over the whole window.</summary>
    public bool TerminalFullWindow { get; private set; }

    /// <summary>The shell shown, if any.</summary>
    public TerminalSession? CurrentTerminal { get; private set; }

    /// <summary>
    /// Whether a window shows the terminal: without one (the tests of the
    /// workspace alone) the command line runs in the output, as before.
    /// </summary>
    public bool HasTerminalScreen { get; set; }

    /// <summary>Whether the keyboard is in the terminal; the window says so.</summary>
    public bool TerminalHasFocus { get; set; }

    /// <summary>
    /// The shell of an SFTP server, over the panel's connection (an SSH.NET
    /// shell stream with a terminal, <see cref="SshShellBackend"/>); null, or
    /// null for a server, and the terminal is this computer's in the home folder.
    /// </summary>
    public Func<RemoteLocation, ITerminalBackend?>? SshTerminal { get; set; }

    /// <summary>
    /// The shell of a server panel: over the panel's own SSH connection, with a
    /// terminal of the view's size, in the folder; null for a server that
    /// offers only SFTP, whose terminal is this computer's.
    /// </summary>
    private ITerminalBackend? ServerTerminal(RemoteLocation server)
    {
        if (!Remote.IsOpen(server) || Remote.Connection(server) is not SftpConnection { AcceptsCommands: not false } connection)
        {
            return null;
        }
        return new SshShellBackend(server, (folder, columns, rows, cancel) =>
            Task.Run(() => connection.OpenShell(folder, columns, rows), cancel));
    }

    /// <summary>Where the command line runs.</summary>
    public CommandLineMode CommandLineMode => Settings.CommandLineMode;

    /// <summary>Whether a line of the command line goes to the terminal.</summary>
    public bool RunsInTerminal => Settings.CommandLineMode == CommandLineMode.Terminal && HasTerminalScreen;

    /// <summary>Whether the pane under the panels shows something: the terminal or the output.</summary>
    public bool BottomVisible => TerminalVisible || OutputVisible;

    /// <summary>The terminal was shown, hidden, zoomed, or shows another shell: the window follows.</summary>
    public event Action? TerminalChanged;

    /// <summary>Asks the window to give the keyboard to the terminal (true) or to the panels (false).</summary>
    public event Action<bool>? TerminalFocusRequested;

    /// <summary>The shell taken out of the pane, to go on in a window of its own.</summary>
    public event Action<TerminalSession>? TerminalDetached;

    /// <summary>The shell shown ended.</summary>
    public event Action<TerminalSession>? TerminalEnded;

    /// <summary>The keys of the menus changed with the place of the command line.</summary>
    public event Action? CommandKeysChanged;

    /// <summary>The keys as the settings want them; the panels and the pane kept apart.</summary>
    private void InitTerminal()
    {
        // A server panel's terminal is a shell there, over the panel's SSH connection.
        SshTerminal ??= ServerTerminal;
        var inTerminal = Settings.CommandLineMode == CommandLineMode.Terminal;
        if (Commands.CommandLineInTerminal != inTerminal)
        {
            Commands.CommandLineInTerminal = inTerminal;
            Commands.Reset();
        }
        // The pane under the panels shows one thing: the output shown hides the terminal.
        Requested += request =>
        {
            if (request == UiRequest.OutputChanged && OutputVisible && TerminalVisible)
            {
                TerminalVisible = false;
                TerminalFullWindow = false;
                TerminalChanged?.Invoke();
            }
        };
        Changed += FollowActivePanel;
        Left.Changed += FollowActivePanel;
        Right.Changed += FollowActivePanel;
    }

    /// <summary>Settings → Terminal → Command line.</summary>
    public void SetCommandLineMode(CommandLineMode mode)
    {
        if (Settings.CommandLineMode == mode)
        {
            return;
        }
        Settings.CommandLineMode = mode;
        Commands.CommandLineInTerminal = mode == CommandLineMode.Terminal;
        Commands.Reset();
        CommandKeysChanged?.Invoke();
        Changed?.Invoke();
    }

    // Places

    /// <summary>
    /// Where the shell of <paramref name="panel"/> runs and in which folder: its
    /// container or its server (when it can be reached), else this computer,
    /// in the folder of the panel (the nearest one there is, for an archive).
    /// </summary>
    private (TerminalPlace Place, string Folder, Func<ITerminalBackend> Backend) TerminalPlaceFor(FilePanel panel)
    {
        if (RemoteLocation.IsAddress(panel.Directory) && RemoteLocation.Parse(panel.Directory) is { } remote)
        {
            if (remote.IsKubernetesConfig)
            {
                return (TerminalPlace.Local, Paths.Home, LocalTerminalBackend);
            }
            if (remote.IsKubernetes && Remote.Connection(remote) is KubernetesConnection pod)
            {
                return (new TerminalPlace(remote.Server), remote.Path, () => new LaunchShellBackend("kubectl exec " + remote.Title, folder => pod.TerminalLaunch(folder, "")));
            }
            if (remote.IsContainer && Remote.DockerTool is { } tool)
            {
                return (new TerminalPlace(remote.Server), remote.Path, () => new ContainerShellBackend(tool, remote.Host));
            }
            if (!remote.IsContainer && SshTerminal?.Invoke(remote.Server) is { } ssh)
            {
                return (new TerminalPlace(remote.Server), remote.Path, () => ssh);
            }
            return (TerminalPlace.Local, Paths.Home, LocalTerminalBackend);
        }
        var folder = panel.Directory;
        while (!Directory.Exists(folder) && Paths.Parent(folder) is { } parent)
        {
            folder = parent;
        }
        return (TerminalPlace.Local, Directory.Exists(folder) ? folder : Paths.Home, LocalTerminalBackend);
    }

    private ITerminalBackend LocalTerminalBackend() => new LocalShellBackend(Shell, Path.Combine(AppSettings.Folder, "terminal"), TerminalEnvironment);

    /// <summary>The size of the screen of the terminal, in characters, as the window lays it out; null when it cannot tell.</summary>
    public Func<(int Columns, int Rows)?>? TerminalSize { get; set; }

    /// <summary>Variables given to the shells of this computer over Trifora's own environment (the tests' HOME and ZDOTDIR).</summary>
    public IReadOnlyDictionary<string, string>? TerminalEnvironment { get; set; }

    private TerminalSession TerminalFor(TerminalPlace place, Func<ITerminalBackend> backend)
    {
        if (_terminals.TryGetValue(place, out var session))
        {
            return session;
        }
        session = new TerminalSession(place, backend(), _post);
        session.FolderReported += (reporting, folder) =>
        {
            if (reporting == CurrentTerminal)
            {
                TerminalChangedFolder(folder);
                TerminalChanged?.Invoke();
            }
        };
        session.Ended += ended =>
        {
            // The next use starts a new shell.
            if (_terminals.TryGetValue(ended.Place, out var kept) && kept == ended)
            {
                _terminals.Remove(ended.Place);
            }
            if (ended == CurrentTerminal)
            {
                TerminalEnded?.Invoke(ended);
                TerminalChanged?.Invoke();
            }
        };
        _terminals[place] = session;
        return session;
    }

    /// <summary>Whether the shell of the active panel's place has started and still runs.</summary>
    private bool TerminalRunning(TerminalPlace place) => _terminals.TryGetValue(place, out var session) && session.IsRunning;

    // Showing

    /// <summary>The terminal of the active panel, shown, and started if needed.</summary>
    public TerminalSession ShowTerminal()
    {
        var (place, folder, backend) = TerminalPlaceFor(Active);
        var session = TerminalFor(place, backend);
        CurrentTerminal = session;
        if (OutputVisible)
        {
            OutputVisible = false;
            Requested?.Invoke(UiRequest.OutputChanged);
        }
        TerminalVisible = true;
        // Shown first, so that the shell starts with the size of its screen.
        TerminalChanged?.Invoke();
        if (!session.IsRunning)
        {
            _ = StartTerminal(session, folder);
        }
        return session;
    }

    private async Task StartTerminal(TerminalSession session, string folder)
    {
        try
        {
            var (columns, rows) = TerminalSize?.Invoke() ?? (100, 24);
            await session.StartAsync(folder, columns, rows);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException
            or PlatformNotSupportedException or System.ComponentModel.Win32Exception or Renci.SshNet.Common.SshException)
        {
            _terminals.Remove(session.Place);
            await _dialogs.ShowError(e.Message);
            return;
        }
        TerminalChanged?.Invoke();
    }

    /// <summary>Hides the pane under the panels, whatever it shows; the panels get the keyboard back.</summary>
    public void HideBottom()
    {
        if (TerminalVisible)
        {
            HideTerminal();
        }
        ShowOutput(false);
    }

    private void HideTerminal()
    {
        var hadFocus = TerminalHasFocus;
        TerminalFullWindow = false;
        TerminalVisible = false;
        TerminalChanged?.Invoke();
        if (hadFocus)
        {
            TerminalFocusRequested?.Invoke(false);
        }
    }

    /// <summary>Commands → Show Terminal (Ctrl+O): the shell, with the keyboard; again (or Ctrl+O at its prompt), back to the panels.</summary>
    public void ToggleTerminal()
    {
        if (TerminalVisible)
        {
            HideTerminal();
            TerminalFocusRequested?.Invoke(false);
            return;
        }
        ShowTerminal();
        SyncTerminalFolder();
        TerminalFocusRequested?.Invoke(true);
    }

    /// <summary>Commands → Terminal or Panels: the keyboard to the terminal, or back to the panels, whatever runs there.</summary>
    public void SwitchTerminalFocus()
    {
        if (TerminalVisible && TerminalHasFocus)
        {
            TerminalFocusRequested?.Invoke(false);
            return;
        }
        if (!TerminalVisible)
        {
            ShowTerminal();
            SyncTerminalFolder();
        }
        TerminalFocusRequested?.Invoke(true);
    }

    /// <summary>Commands → Terminal in the Whole Window, and the zoom button of the terminal's bar.</summary>
    public void ToggleTerminalFullWindow()
    {
        if (TerminalFullWindow)
        {
            TerminalFullWindow = false;
            TerminalChanged?.Invoke();
            TerminalFocusRequested?.Invoke(false);
            return;
        }
        if (!TerminalVisible)
        {
            ShowTerminal();
            SyncTerminalFolder();
        }
        TerminalFullWindow = true;
        TerminalChanged?.Invoke();
        TerminalFocusRequested?.Invoke(true);
    }

    /// <summary>
    /// Commands → Detach Terminal into a Window: the shell shown goes on in a
    /// window of its own, no longer tied to a panel, and another one starts here.
    /// </summary>
    public void DetachTerminal()
    {
        if (!TerminalVisible)
        {
            ShowTerminal();
        }
        if (CurrentTerminal is not { IsRunning: true } session)
        {
            return;
        }
        StopWatchingTerminal();
        _terminals.Remove(session.Place);
        CurrentTerminal = null;
        TerminalDetached?.Invoke(session);
        ShowTerminal();
        TerminalFocusRequested?.Invoke(true);
    }

    /// <summary>The toolbar's button: the pane the command line writes into.</summary>
    public void ToggleCommandPane()
    {
        if (Settings.CommandLineMode == CommandLineMode.Terminal)
        {
            ToggleTerminal();
        }
        else
        {
            ShowOutput(!OutputVisible);
        }
    }

    /// <summary>Ctrl+O at the prompt of the terminal: back to the panels.</summary>
    public void LeaveTerminal()
    {
        if (TerminalVisible)
        {
            HideTerminal();
        }
        TerminalFocusRequested?.Invoke(false);
    }

    /// <summary>Ends every shell: the window is closing.</summary>
    public void TerminateTerminals()
    {
        _terminalsClosed = true;
        StopWatchingTerminal();
        foreach (var timer in _terminalTimers)
        {
            timer.Dispose();
        }
        _terminalTimers.Clear();
        foreach (var session in _terminals.Values.ToList())
        {
            session.Close();
        }
        _terminals.Clear();
    }

    /// <summary>A timer that calls <paramref name="tick"/> on the UI thread until the terminals close.</summary>
    private Timer Every(TimeSpan period, Action tick)
    {
        var timer = new Timer(_ =>
        {
            if (!_terminalsClosed)
            {
                _post(() =>
                {
                    if (!_terminalsClosed)
                    {
                        tick();
                    }
                });
            }
        }, null, period, period);
        _terminalTimers.Add(timer);
        return timer;
    }

    private void Forget(Timer? timer)
    {
        if (timer is not null)
        {
            timer.Dispose();
            _terminalTimers.Remove(timer);
        }
    }

    private bool ExecuteTerminal(CommandId id)
    {
        switch (id)
        {
            case CommandId.ToggleTerminal:
                ToggleTerminal();
                return true;
            case CommandId.TerminalOrPanels:
                SwitchTerminalFocus();
                return true;
            case CommandId.TerminalFullWindow:
                ToggleTerminalFullWindow();
                return true;
            case CommandId.DetachTerminal:
                DetachTerminal();
                return true;
            case CommandId.ToggleCommandPane:
                ToggleCommandPane();
                return true;
            default:
                return false;
        }
    }

    private bool IsTerminalChecked(CommandId id) => id switch
    {
        CommandId.ToggleTerminal => TerminalVisible,
        CommandId.TerminalFullWindow => TerminalFullWindow,
        CommandId.ToggleCommandPane => Settings.CommandLineMode == CommandLineMode.Terminal ? TerminalVisible : OutputVisible,
        _ => false,
    };

    // The command line in the terminal

    /// <summary>
    /// A line of the command line, typed into the shell of the active panel.
    /// False when a program is running there: the line stays, and the
    /// terminal gets the keyboard.
    /// </summary>
    public bool SendToTerminal(string command)
    {
        var (place, _, _) = TerminalPlaceFor(Active);
        var wasRunning = TerminalRunning(place);
        var session = ShowTerminal();
        if (wasRunning && session.Backend.FollowsPanel)
        {
            if (!session.IsIdle)
            {
                _dialogs.Beep();
                TerminalFocusRequested?.Invoke(true);
                return false;
            }
            SyncTerminalFolder();
        }
        if (!wasRunning)
        {
            // A shell just started reads the line once it is at its prompt:
            // typed earlier, the terminal would show it twice.
            WhenTerminalReady(session, TimeSpan.FromSeconds(5), () =>
            {
                session.SendLine(command);
                WatchTerminal(session);
            });
            return true;
        }
        session.SendLine(command);
        WatchTerminal(session);
        return true;
    }

    /// <summary>Runs <paramref name="then"/> once the shell is up and, if it can tell, waits at its prompt; or after <paramref name="within"/>.</summary>
    private void WhenTerminalReady(TerminalSession session, TimeSpan within, Action then)
    {
        var deadline = DateTime.UtcNow + within;
        Timer? timer = null;
        var done = false;
        timer = Every(TimeSpan.FromMilliseconds(100), () =>
        {
            if (done)
            {
                return;
            }
            var ready = session.IsRunning && (!session.Backend.FollowsPanel || session.IsIdle);
            if (!ready && DateTime.UtcNow < deadline)
            {
                return;
            }
            done = true;
            Forget(timer);
            if (session.IsRunning)
            {
                then();
            }
        });
    }

    /// <summary>
    /// After a line is sent: a program still running after half a second gets
    /// the keyboard (vi, top, a question); when the shell is back at its prompt
    /// the panels are read again, and get the keyboard back if the program had
    /// it. A shell elsewhere cannot be followed: it gets the keyboard at once.
    /// </summary>
    private void WatchTerminal(TerminalSession session)
    {
        StopWatchingTerminal();
        if (!session.Backend.FollowsPanel)
        {
            TerminalFocusRequested?.Invoke(true);
            return;
        }
        var ticks = 0;
        var tookKeyboard = false;
        Timer? watch = null;
        watch = Every(TimeSpan.FromMilliseconds(250), () =>
        {
            if (_terminalWatch != watch)
            {
                return;
            }
            if (!session.IsRunning)
            {
                StopWatchingTerminal();
                return;
            }
            ticks++;
            if (ticks < 2)
            {
                return;
            }
            if (session.IsIdle)
            {
                StopWatchingTerminal();
                Left.Refresh();
                Right.Refresh();
                if (tookKeyboard && TerminalHasFocus)
                {
                    TerminalFocusRequested?.Invoke(false);
                }
                TerminalCommandFinished?.Invoke();
            }
            else if (!tookKeyboard)
            {
                tookKeyboard = true;
                if (!TerminalHasFocus)
                {
                    TerminalFocusRequested?.Invoke(true);
                }
            }
        });
        _terminalWatch = watch;
    }

    /// <summary>A line sent to the terminal ended, the shell back at its prompt: lets the tests wait for it.</summary>
    public event Action? TerminalCommandFinished;

    /// <summary>Whether a line sent to the terminal is still being followed.</summary>
    public bool WatchingTerminal => _terminalWatch is not null;

    private void StopWatchingTerminal()
    {
        Forget(_terminalWatch);
        _terminalWatch = null;
    }

    // Folders

    /// <summary>The panel moved: the shell follows it, if it waits at its prompt.</summary>
    private void SyncTerminalFolder()
    {
        if (!TerminalVisible || CurrentTerminal is not { IsRunning: true } session || !session.Backend.FollowsPanel
            || RemoteLocation.IsAddress(Active.Directory) || !Directory.Exists(Active.Directory) || !session.IsIdle)
        {
            return;
        }
        var folder = TransferPlan.RealPath(Active.Directory);
        if (session.Folder is not { } shellFolder || string.Equals(TransferPlan.RealPath(shellFolder), folder, Paths.Comparison)
            || string.Equals(_terminalFolderSent, folder, Paths.Comparison))
        {
            return;
        }
        _terminalFolderSent = folder;
        session.Send(TerminalShell.ChangeDirectory(Active.Directory, session.Backend.Family));
    }

    /// <summary>The shell went somewhere else: the active panel follows it.</summary>
    private void TerminalChangedFolder(string folder)
    {
        _terminalFolderSent = null;
        if (RemoteLocation.IsAddress(Active.Directory) || !Directory.Exists(folder))
        {
            return;
        }
        if (!string.Equals(TransferPlan.RealPath(folder), TransferPlan.RealPath(Active.Directory), Paths.Comparison))
        {
            Active.Navigate(folder);
        }
    }

    /// <summary>The terminal shows the shell of the active panel, when it is open, and types a cd when the panel moved.</summary>
    private void FollowActivePanel()
    {
        var now = (ActiveSide, Active.Directory);
        if (_terminalFollowed == now)
        {
            return;
        }
        _terminalFollowed = now;
        if (!TerminalVisible)
        {
            return;
        }
        var (place, folder, backend) = TerminalPlaceFor(Active);
        if (CurrentTerminal?.Place != place)
        {
            var session = TerminalFor(place, backend);
            CurrentTerminal = session;
            TerminalChanged?.Invoke();
            if (!session.IsRunning)
            {
                _ = StartTerminal(session, folder);
            }
        }
        else
        {
            SyncTerminalFolder();
        }
    }
}
