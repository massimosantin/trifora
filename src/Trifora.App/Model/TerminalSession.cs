using System.Text;
using Porta.Pty;
using Renci.SshNet;
using Trifora.Core;

namespace Trifora.App.Model;

/// <summary>Where a shell of the terminal runs: this computer (no server), a server or a container.</summary>
public sealed record TerminalPlace(RemoteLocation? Server)
{
    public static TerminalPlace Local { get; } = new((RemoteLocation?)null);

    public bool IsLocal => Server is null;
}

/// <summary>Where the shell of a place waits for its input, as far as Trifora can tell.</summary>
public enum ShellMark { Unknown, Prompt, Input, Running }

/// <summary>
/// How the shell of a place is opened: a program in a pseudo-terminal of
/// this computer (the user's shell, <c>docker exec -it</c>), or a stream with
/// a terminal at the other end (an SSH shell). The screen reads and writes
/// the connection it gives.
/// </summary>
public interface ITerminalBackend
{
    /// <summary>What the bar of the terminal says: <c>zsh — ~/src</c>, <c>ssh me@nas</c>, <c>docker exec web</c>.</summary>
    string Title(string? folder);

    /// <summary>
    /// Whether the shell reports its folder and takes a <c>cd</c> when the panel
    /// moves: the shell of this computer. A shell elsewhere is never known to
    /// wait at its prompt, as in Bifora.
    /// </summary>
    bool FollowsPanel { get; }

    /// <summary>The kind of shell, for the <c>cd</c> typed into it.</summary>
    ShellFamily Family { get; }

    /// <summary>Opens the shell in <paramref name="folder"/>, <paramref name="columns"/> by <paramref name="rows"/>.</summary>
    Task<IPtyConnection> OpenAsync(string folder, int columns, int rows, CancellationToken cancel);
}

/// <summary>The user's shell on this computer, in a pseudo-terminal, with Trifora's startup files.</summary>
public sealed class LocalShellBackend(ShellInfo shell, string files, IReadOnlyDictionary<string, string>? overrides = null) : ITerminalBackend
{
    public ShellInfo Shell { get; } = shell;

    public bool FollowsPanel => true;

    public ShellFamily Family => Shell.Family;

    public string Title(string? folder) => Shell.Name + (folder is null ? "" : " — " + Abbreviate(folder));

    /// <summary><paramref name="folder"/> with the home folder written <c>~</c>, on macOS and Linux.</summary>
    public static string Abbreviate(string folder) =>
        !OperatingSystem.IsWindows() && Paths.IsInside(folder, Paths.Home) ? "~" + folder[Paths.Home.TrimEnd('/').Length..] : folder;

    public async Task<IPtyConnection> OpenAsync(string folder, int columns, int rows, CancellationToken cancel)
    {
        if (Shell.Family == ShellFamily.Posix)
        {
            TerminalShell.Install(files);
        }
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in System.Environment.GetEnvironmentVariables())
        {
            environment[(string)entry.Key] = (string?)entry.Value ?? "";
        }
        foreach (var (key, value) in overrides ?? new Dictionary<string, string>())
        {
            environment[key] = value;
        }
        var language = OperatingSystem.IsWindows() ? "" : TerminalShell.Language();
        var launch = TerminalShell.Launch(Shell, files, environment, language);
        var start = Directory.Exists(folder) ? folder : Paths.Home;
        // The folder as the panel names it, not through its links (/var rather than /private/var), as a terminal says it.
        var added = new Dictionary<string, string>(launch.Environment, StringComparer.Ordinal) { ["PWD"] = start };
        return await PtyProvider.SpawnAsync(new PtyOptions
        {
            Name = "Trifora",
            App = launch.Executable,
            CommandLine = [.. launch.Arguments],
            Cwd = start,
            Cols = columns,
            Rows = rows,
            // The variables given over this process's ones, then the shell's own (its ZDOTDIR before the one given).
            Environment = new Dictionary<string, string>((overrides ?? new Dictionary<string, string>()).Concat(added)
                .GroupBy(pair => pair.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal)),
        }, cancel).ConfigureAwait(false);
    }
}

/// <summary>A shell in a container: <c>docker exec -it</c> (or podman) in a pseudo-terminal of this computer.</summary>
public sealed class ContainerShellBackend(string tool, string container) : ITerminalBackend
{
    public bool FollowsPanel => false;

    public ShellFamily Family => ShellFamily.Posix;

    public string Title(string? folder) => "docker exec " + container;

    public async Task<IPtyConnection> OpenAsync(string folder, int columns, int rows, CancellationToken cancel)
    {
        var path = DockerTool.CandidateFolders(System.Environment.GetEnvironmentVariable("PATH"), Paths.Home, OperatingSystem.IsWindows());
        var launch = TerminalShell.Container(tool, container, folder, "", path);
        return await PtyProvider.SpawnAsync(new PtyOptions
        {
            Name = "Trifora",
            App = launch.Executable,
            CommandLine = [.. launch.Arguments],
            Cwd = Paths.Home,
            Cols = columns,
            Rows = rows,
            Environment = new Dictionary<string, string>(launch.Environment),
        }, cancel).ConfigureAwait(false);
    }
}

/// <summary>
/// A shell started by a program of this computer in a pseudo-terminal, as
/// <paramref name="launch"/> says for a folder: <c>kubectl exec -it</c> in a
/// container of a pod.
/// </summary>
public sealed class LaunchShellBackend(string title, Func<string, RemoteLaunch> launch) : ITerminalBackend
{
    public bool FollowsPanel => false;

    public ShellFamily Family => ShellFamily.Posix;

    public string Title(string? folder) => title;

    public async Task<IPtyConnection> OpenAsync(string folder, int columns, int rows, CancellationToken cancel)
    {
        // Finding kubectl may read the login shell: not on the UI thread.
        var program = await Task.Run(() => launch(folder), cancel).ConfigureAwait(false);
        return await PtyProvider.SpawnAsync(new PtyOptions
        {
            Name = "Trifora",
            App = program.Executable,
            CommandLine = [.. program.Arguments],
            Cwd = Paths.Home,
            Cols = columns,
            Rows = rows,
            Environment = new Dictionary<string, string>(program.Environment),
        }, cancel).ConfigureAwait(false);
    }
}

/// <summary>
/// A shell on an SSH server: a shell stream with a terminal (SSH.NET), opened
/// over the connection of the panel by <paramref name="open"/>.
/// </summary>
/// <remarks>
/// The way in for the SFTP panels: <see cref="Workspace.SshTerminal"/> gives
/// one of these for a server, made with the panel's own SSH connection.
/// </remarks>
public sealed class SshShellBackend(RemoteLocation server, Func<string, int, int, CancellationToken, Task<RemoteShell>> open) : ITerminalBackend
{
    public bool FollowsPanel => false;

    public ShellFamily Family => ShellFamily.Posix;

    public string Title(string? folder) => "ssh " + server.Title;

    public async Task<IPtyConnection> OpenAsync(string folder, int columns, int rows, CancellationToken cancel) =>
        new ShellStreamConnection(await open(folder, columns, rows, cancel).ConfigureAwait(false));
}

/// <summary>A shell on a server (SSH.NET's shell stream) as the connection of a terminal: no process here, so no pid and no process group.</summary>
public sealed class ShellStreamConnection : IPtyConnection
{
    private readonly RemoteShell _shell;
    private int _exited;

    public ShellStreamConnection(RemoteShell shell)
    {
        _shell = shell;
        _shell.Closed += Exit;
    }

    public event EventHandler<PtyExitedEventArgs>? ProcessExited;

    public Stream ReaderStream => _shell.Stream;

    public Stream WriterStream => _shell.Stream;

    public int Pid => 0;

    public int ExitCode => 0;

    public bool WaitForExit(int milliseconds)
    {
        var until = Environment.TickCount64 + milliseconds;
        while (Volatile.Read(ref _exited) == 0 && Environment.TickCount64 < until)
        {
            Thread.Sleep(10);
        }
        return Volatile.Read(ref _exited) != 0;
    }

    public void Kill()
    {
        _shell.Dispose();
        Exit();
    }

    public void Resize(int cols, int rows) => _shell.Resize(cols, rows);

    public void Dispose() => _shell.Dispose();

    private void Exit()
    {
        if (Interlocked.Exchange(ref _exited, 1) == 0)
        {
            // Porta.Pty makes its arguments itself: its constructor is internal.
            var exited = (PtyExitedEventArgs)Activator.CreateInstance(typeof(PtyExitedEventArgs),
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, [0], null)!;
            ProcessExited?.Invoke(this, exited);
        }
    }
}

/// <summary>
/// One shell of the terminal: started when first needed, kept until it ends.
/// It knows whether the shell waits at its prompt (its process group on
/// macOS and Linux, the OSC 133 marks on Windows), the folder it reported
/// last, and types into it. The screen that shows it attaches to <see cref="Connection"/>.
/// </summary>
/// <remarks>The model part of Bifora's <c>TerminalSession</c> in <c>EmbeddedTerminal.swift</c>.</remarks>
public sealed class TerminalSession(TerminalPlace place, ITerminalBackend backend, Action<Action> post) : IDisposable
{
    private bool _lineSent;
    private bool _starting;
    private volatile bool _closed;

    public TerminalPlace Place { get; } = place;

    public ITerminalBackend Backend { get; } = backend;

    public IPtyConnection? Connection { get; private set; }

    /// <summary>Started and not ended.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>The folder the shell reported last (the shell of this computer only).</summary>
    public string? Folder { get; private set; }

    /// <summary>Where the shell is, from its OSC 133 marks; Unknown for a shell without them.</summary>
    public ShellMark Mark { get; private set; }

    public string Title => Backend.Title(Folder);

    /// <summary>A folder the shell reported: a <c>cd</c> there.</summary>
    public event Action<TerminalSession, string>? FolderReported;

    /// <summary>The shell ended.</summary>
    public event Action<TerminalSession>? Ended;

    /// <summary>Opens the shell in <paramref name="folder"/>, unless it runs or is opening already.</summary>
    public async Task StartAsync(string folder, int columns = 100, int rows = 24)
    {
        if (IsRunning || _starting)
        {
            return;
        }
        _starting = true;
        try
        {
            var connection = await Backend.OpenAsync(folder, columns, rows, CancellationToken.None).ConfigureAwait(true);
            Connection = connection;
            IsRunning = true;
            if (Backend.FollowsPanel)
            {
                Folder = folder;
            }
            // Nothing is posted once the session is closed: the window, and maybe the application, are gone.
            connection.ProcessExited += (_, _) =>
            {
                if (!_closed)
                {
                    post(OnExited);
                }
            };
            if (_closed)
            {
                Close();
            }
        }
        finally
        {
            _starting = false;
        }
    }

    /// <summary>
    /// Whether the shell waits at its prompt with nothing running: on macOS and
    /// Linux what is in front of its terminal is its own process group; on
    /// Windows its last mark is the prompt and no line went since. A shell
    /// elsewhere is never known idle.
    /// </summary>
    public bool IsIdle
    {
        get
        {
            if (!IsRunning || !Backend.FollowsPanel || Connection is not { } connection)
            {
                return false;
            }
            if (OperatingSystem.IsWindows())
            {
                return !_lineSent && Mark is ShellMark.Prompt or ShellMark.Input;
            }
            return TerminalProcess.IsAtPrompt(connection.Pid);
        }
    }

    /// <summary>Types <paramref name="text"/> into the shell.</summary>
    public void Send(string text)
    {
        if (Connection is not { } connection || !IsRunning)
        {
            return;
        }
        try
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            connection.WriterStream.Write(bytes);
            connection.WriterStream.Flush();
        }
        catch (IOException)
        {
            // The shell is going: its end is on its way.
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Types a line and Return; until the next prompt the shell is not idle.</summary>
    public void SendLine(string line)
    {
        _lineSent = true;
        Send(line + "\r");
    }

    /// <summary>What the screen read: a folder (OSC 7 or OSC 9;9).</summary>
    public void Report(string report)
    {
        if (!Backend.FollowsPanel || TerminalShell.FolderFromReport(report) is not { } folder)
        {
            return;
        }
        Folder = folder;
        FolderReported?.Invoke(this, folder);
    }

    /// <summary>What the screen read: a mark of the prompt (OSC 133).</summary>
    public void Marked(ShellMark mark)
    {
        Mark = mark;
        if (mark is ShellMark.Prompt or ShellMark.Input)
        {
            _lineSent = false;
        }
    }

    /// <summary>The process ended: the next use opens a new shell.</summary>
    public void OnExited()
    {
        if (!IsRunning)
        {
            return;
        }
        IsRunning = false;
        Ended?.Invoke(this);
    }

    /// <summary>Ends the shell and what runs in it.</summary>
    public void Terminate()
    {
        if (Connection is { } connection && IsRunning)
        {
            try
            {
                _ = connection.KillAsync();
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Gone already.
            }
        }
    }

    /// <summary>Ends the shell for good, without telling anyone: its window or Trifora is closing.</summary>
    public void Close()
    {
        _closed = true;
        Terminate();
        IsRunning = false;
    }

    public void Dispose()
    {
        Close();
        Connection?.Dispose();
    }
}
