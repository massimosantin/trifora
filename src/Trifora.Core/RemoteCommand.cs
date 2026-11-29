using System.Diagnostics;
using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>A command of the command line while it runs, here or elsewhere: what the window needs to stop it.</summary>
/// <remarks>Bifora's <c>ConsoleCommand</c>.</remarks>
public interface IConsoleCommand
{
    void Terminate();
}

/// <summary>A piece of what a program writes, as it comes.</summary>
public delegate void RemoteBytes(ReadOnlySpan<byte> bytes);

/// <summary>How a program is started on this computer to reach a server or a container: <c>ssh</c> or <c>docker exec</c>, with what they need.</summary>
/// <remarks>Bifora's <c>RemoteLaunch.swift</c>.</remarks>
/// <param name="Environment">Added to the environment of the program.</param>
public sealed record RemoteLaunch(string Executable, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment)
{
    /// <summary>The same, as a line for the shell <paramref name="family"/> of this computer.</summary>
    public string CommandLine(ShellFamily family) =>
        string.Join(' ', new[] { Executable }.Concat(Arguments).Select(a => ShellQuote.For(family, a)));
}

/// <summary>
/// Where the command line can run commands: a server (over its SSH
/// connection) or a container (with <c>docker exec</c>). Every call but
/// <see cref="AcceptsCommands"/> and <see cref="TerminalLaunch"/> may block.
/// </summary>
public interface IRemoteCommands
{
    /// <summary>Whether commands run there; null until known (a server that offers only SFTP takes none).</summary>
    bool? AcceptsCommands { get; }

    /// <summary>Learns whether commands run there, connecting if needed.</summary>
    bool CheckCommands();

    /// <summary>
    /// Runs <c>sh -s</c> there with <paramref name="script"/> as its input: what it
    /// writes goes to <paramref name="onOutput"/> as it comes, its errors to
    /// <paramref name="onErrors"/>. The exit status; null when none came.
    /// </summary>
    int? RunScript(string script, RemoteBytes onOutput, RemoteBytes onErrors, CancellationToken cancel);

    /// <summary>The program that opens a shell there with a terminal, in <paramref name="folder"/>, after running <paramref name="command"/> if there is one.</summary>
    RemoteLaunch TerminalLaunch(string folder, string command);
}

/// <summary>
/// The script that runs a line of the command line in a folder of a server,
/// with <c>sh</c>: what comes before its start mark (what the login shell prints
/// on starting) is left out, and at the end it tells the folder it ended in,
/// so that a <c>cd</c> moves the panel.
/// </summary>
/// <remarks>Ported from Bifora's <c>RemoteCommandScript</c> in <c>RemoteCommand.swift</c>.</remarks>
public static class RemoteCommandScript
{
    internal const string Start = "\u0001TRIFORA-START\u0001";
    internal const string FolderMark = "\u0001TRIFORA-PWD:";
    internal const string End = "\u0001";

    public static string Make(string command, string folder) => $"""
        printf '\001TRIFORA-START\001'
        exec 2>&1
        TERM=dumb; export TERM
        cd {ShellScript.Quote(folder.Length == 0 ? "." : folder)} || exit 1
        {"{"} {command}
        {"}"} </dev/null 2>&1
        trifora_status=$?
        printf '\001TRIFORA-PWD:%s\001' "$PWD"
        exit $trifora_status

        """;

    /// <summary>Takes the output as it comes and gives back what the user should see; <see cref="Finish"/> gives the rest and the folder the command ended in.</summary>
    public sealed class Filter
    {
        private string _held = "";
        private bool _started;

        /// <summary>Whether the start mark has come: what came before it was not the command's.</summary>
        public bool Started => _started;

        public string Take(string text)
        {
            _held += text;
            if (!_started)
            {
                var at = _held.IndexOf(Start, StringComparison.Ordinal);
                if (at < 0)
                {
                    return "";
                }
                _started = true;
                _held = _held[(at + Start.Length)..];
            }
            // Everything up to a mark, or to what may be the start of one.
            var mark = _held.IndexOf(FolderMark, StringComparison.Ordinal);
            if (mark >= 0)
            {
                var before = _held[..mark];
                _held = _held[mark..];
                return before;
            }
            var control = _held.LastIndexOf('\u0001');
            if (control >= 0)
            {
                var before = _held[..control];
                _held = _held[control..];
                return before;
            }
            var shown = _held;
            _held = "";
            return shown;
        }

        /// <summary>What is left, and the folder; when the start was never seen (the server could not be reached, say), all that was written, to say why.</summary>
        public (string Text, string? Folder) Finish()
        {
            var held = _held;
            _held = "";
            var mark = held.IndexOf(FolderMark, StringComparison.Ordinal);
            if (!_started || mark < 0)
            {
                return (held, null);
            }
            var before = held[..mark];
            var rest = held[(mark + FolderMark.Length)..];
            var end = rest.IndexOf(End, StringComparison.Ordinal);
            if (end < 0)
            {
                return (before, null);
            }
            var folder = rest[..end];
            return (before + rest[(end + End.Length)..], folder.StartsWith('/') ? folder : null);
        }
    }
}

/// <summary>
/// A line of the command line run with <c>sh</c> in a folder of a server or
/// of a container. As <see cref="ShellCommand"/>, output and errors arrive
/// together and there is no terminal: what needs one goes to the terminal
/// (Shift+Return). The folder it ended in comes back as
/// <see cref="ShellCommand.Result.Directory"/>, a path there.
/// </summary>
/// <remarks>Ported from Bifora's <c>RemoteCommand</c>.</remarks>
public sealed class RemoteCommand : IConsoleCommand
{
    private readonly string _script;
    private readonly Func<IRemoteCommands> _prepare;
    private readonly Lock _gate = new();
    private Action? _stop;
    private volatile bool _terminated;

    /// <param name="prepare">Connects, on a background thread, and gives where to run.</param>
    public RemoteCommand(string command, string folder, Func<IRemoteCommands> prepare)
    {
        _script = RemoteCommandScript.Make(command, folder);
        _prepare = prepare;
    }

    /// <summary>Called on a worker thread with each piece of output.</summary>
    public Action<string>? OnOutput { get; set; }

    /// <summary>Called once on the same thread, after the last <see cref="OnOutput"/>.</summary>
    public Action<ShellCommand.Result>? OnExit { get; set; }

    public void Start() => new Thread(Run) { IsBackground = true, Name = "Remote command" }.Start();

    public void Terminate()
    {
        lock (_gate)
        {
            _terminated = true;
            _stop?.Invoke();
        }
    }

    private void Run()
    {
        using var cancel = new CancellationTokenSource();
        lock (_gate)
        {
            _stop = cancel.Cancel;
            if (_terminated)
            {
                cancel.Cancel();
            }
        }
        try
        {
            Run(cancel.Token);
        }
        finally
        {
            lock (_gate)
            {
                _stop = null;
            }
        }
    }

    private void Run(CancellationToken token)
    {
        var filter = new RemoteCommandScript.Filter();
        var decoder = Encoding.UTF8.GetDecoder();
        var errors = new StringBuilder();
        int? status;
        try
        {
            var place = _prepare();
            if (place.AcceptsCommands == false || !place.CheckCommands())
            {
                throw new RemoteException(RemoteException.Reason.Failed, L("Questo server offre solo SFTP: niente comandi"));
            }
            status = place.RunScript(_script, bytes =>
            {
                var chars = new char[decoder.GetCharCount(bytes, flush: false)];
                decoder.GetChars(bytes, chars, flush: false);
                if (filter.Take(new string(chars)) is { Length: > 0 } shown)
                {
                    OnOutput?.Invoke(shown);
                }
            }, bytes => errors.Append(Encoding.UTF8.GetString(bytes)), token);
        }
        catch (RemoteException e)
        {
            if (!e.IsCancelled)
            {
                OnOutput?.Invoke(e.Message + "\n");
            }
            OnExit?.Invoke(new ShellCommand.Result(255, _terminated, null));
            return;
        }
        var (rest, folder) = filter.Finish();
        if (!filter.Started && errors.Length > 0)
        {
            // It never started: what the server or the tool said is why.
            rest += errors.ToString();
        }
        if (rest.Length > 0)
        {
            OnOutput?.Invoke(rest);
        }
        OnExit?.Invoke(new ShellCommand.Result(status ?? 255, _terminated, _terminated ? null : folder));
    }
}

/// <summary>
/// An interactive shell on a server, with a terminal of a given size: what
/// the built-in terminal shows for a panel on a server. Read and write
/// <see cref="Stream"/>; <see cref="Resize"/> when the view changes size.
/// </summary>
public sealed class RemoteShell : IDisposable
{
    private readonly ShellStream _stream;

    internal RemoteShell(ShellStream stream)
    {
        _stream = stream;
        _stream.Closed += (_, _) => Closed?.Invoke();
    }

    /// <summary>What the shell writes (escape sequences and all), and where what is typed goes.</summary>
    public Stream Stream => _stream;

    /// <summary>Raised, on a thread of SSH.NET, when the shell has ended or the connection is gone.</summary>
    public event Action? Closed;

    public void Resize(int columns, int rows) => _stream.ChangeWindowSize((uint)columns, (uint)rows, 0, 0);

    public void Dispose() => _stream.Dispose();
}

/// <summary>Commands on a server: sh over the SSH connection, the terminal with ssh, the interactive shell of the built-in terminal.</summary>
/// <remarks>As the <c>scriptLaunch</c> and <c>terminalLaunch</c> of Bifora's <c>RemoteFileSystem.swift</c>, with SSH.NET's exec channels instead of ssh.</remarks>
public sealed partial class SftpConnection : IRemoteCommands
{
    private int _triedQuietly;

    /// <summary>Whether the server runs commands (one that offers only SFTP does not); null until asked. Shared with the siblings.</summary>
    public bool? AcceptsCommands
    {
        get
        {
            lock (_login.Gate)
            {
                return _login.AcceptsCommands;
            }
        }
        private set
        {
            lock (_login.Gate)
            {
                _login.AcceptsCommands = value;
            }
        }
    }

    /// <summary>Asks sh to answer: a server with <c>ForceCommand internal-sftp</c> runs its SFTP instead, and says nothing.</summary>
    public bool CheckCommands()
    {
        if (AcceptsCommands is { } known)
        {
            return known;
        }
        bool answers;
        try
        {
            var result = Exec(ShellScript.ProbeCommand, null, null, TimeSpan.FromSeconds(30));
            answers = result.Status == 0 && Encoding.UTF8.GetString(result.Output).Contains(ShellScript.ProbeAnswer, StringComparison.Ordinal);
        }
        catch (RemoteException e) when (e.Kind is RemoteException.Reason.Timeout or RemoteException.Reason.Failed && IsConnected)
        {
            answers = false;
        }
        AcceptsCommands = answers;
        return answers;
    }

    /// <summary>
    /// <see cref="CheckCommands"/> without asking the user anything: a server
    /// that would want a password typed again, say, is left unknown (null).
    /// </summary>
    public bool? CheckCommandsQuietly()
    {
        if (AcceptsCommands is { } known)
        {
            return known;
        }
        // Once: a server that wants something typed is not tried again at every listing.
        if (Interlocked.Exchange(ref _triedQuietly, 1) == 1)
        {
            return null;
        }
        try
        {
            ShellClient(quiet: true);
            return CheckCommands();
        }
        catch (RemoteException)
        {
            return AcceptsCommands;
        }
    }

    public int? RunScript(string script, RemoteBytes onOutput, RemoteBytes onErrors, CancellationToken cancel)
    {
        var result = Exec(ShellScript.Command, input => input.Write(Encoding.UTF8.GetBytes(script)), chunk => onOutput(chunk), cancel: cancel);
        if (result.Errors.Length > 0)
        {
            onErrors(Encoding.UTF8.GetBytes(result.Errors));
        }
        return result.Status;
    }

    /// <summary>The ssh of this system.</summary>
    internal static string SshProgram()
    {
        if (OperatingSystem.IsWindows())
        {
            var system = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH", "ssh.exe");
            return File.Exists(system) ? system : "ssh";
        }
        return File.Exists("/usr/bin/ssh") ? "/usr/bin/ssh" : "ssh";
    }

    /// <summary>ssh with a terminal, in the folder, then the login shell; the keys and files of this connection given to it.</summary>
    public RemoteLaunch TerminalLaunch(string folder, string command)
    {
        var remote = folder.Length == 0 ? "" : "cd " + ShellScript.Quote(folder) + " && ";
        if (command.Length > 0)
        {
            remote += command + "; ";
        }
        remote += "exec \"$SHELL\" -l";
        var defaults = new SshOptions();
        List<string> arguments = ["-t"];
        if (Server.Port is { } port)
        {
            arguments.AddRange(["-p", port.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        }
        foreach (var key in _options.IdentityFiles)
        {
            arguments.AddRange(["-i", key]);
        }
        if (_options.ConfigFile != defaults.ConfigFile)
        {
            arguments.AddRange(["-F", _options.ConfigFile]);
        }
        if (_options.KnownHostsFile != defaults.KnownHostsFile)
        {
            arguments.AddRange(["-o", "UserKnownHostsFile=" + _options.KnownHostsFile]);
        }
        arguments.AddRange(["--", Server.Destination, remote]);
        return new RemoteLaunch(SshProgram(), arguments, new Dictionary<string, string>(StringComparer.Ordinal));
    }

    /// <summary>
    /// For the built-in terminal: an interactive shell on the server with a
    /// terminal of <paramref name="columns"/> by <paramref name="rows"/>, over this
    /// connection's SSH session, moved into <paramref name="folder"/> (a line
    /// <c> cd 'folder'</c> is typed first, with a space so that shells leave it
    /// out of their history). Throws <see cref="RemoteException"/> when the
    /// server cannot be reached or takes no commands.
    /// </summary>
    public RemoteShell OpenShell(string folder, int columns, int rows, string terminal = "xterm-256color")
    {
        if (!CheckCommands())
        {
            throw new RemoteException(RemoteException.Reason.Failed, L("Questo server offre solo SFTP: niente comandi"));
        }
        try
        {
            var stream = ShellClient().CreateShellStream(terminal, (uint)columns, (uint)rows, 0, 0, 1 << 16);
            if (folder.Length > 0)
            {
                stream.Write(" cd " + ShellScript.Quote(folder) + "\n");
                stream.Flush();
            }
            return new RemoteShell(stream);
        }
        catch (Exception e) when (e is SshException or ObjectDisposedException or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            throw Translate(e, null);
        }
    }
}

/// <summary>Commands in a container: <c>docker exec -i … sh -s</c>, and <c>docker exec -it</c> in the terminal.</summary>
/// <remarks>As the <c>scriptLaunch</c> and <c>terminalLaunch</c> of Bifora's <c>DockerConnection</c>.</remarks>
public sealed partial class DockerConnection : IRemoteCommands
{
    public bool? AcceptsCommands => Tool is not null;

    public bool CheckCommands() => Tool is not null;

    private static Dictionary<string, string> ToolEnvironment() => new(StringComparer.Ordinal)
    {
        ["PATH"] = string.Join(System.IO.Path.PathSeparator, DockerTool.CandidateFolders(Environment.GetEnvironmentVariable("PATH"), Paths.Home, OperatingSystem.IsWindows())),
    };

    public int? RunScript(string script, RemoteBytes onOutput, RemoteBytes onErrors, CancellationToken cancel)
    {
        if (Tool is null)
        {
            throw new RemoteException(RemoteException.Reason.NoTool, L("Non trovo docker né podman su questo computer."));
        }
        var start = new ProcessStartInfo(Tool)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "exec", "-i", Server.Host, "sh", "-s" })
        {
            start.ArgumentList.Add(argument);
        }
        foreach (var (name, value) in ToolEnvironment())
        {
            start.Environment[name] = value;
        }
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new RemoteException(RemoteException.Reason.NoTool, e.Message, e);
        }
        using var stop = cancel.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
            }
        });
        var errors = Task.Run(() => Pump(process.StandardError.BaseStream, onErrors), CancellationToken.None);
        try
        {
            process.StandardInput.BaseStream.Write(Encoding.UTF8.GetBytes(script));
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // The tool ended before reading it all: how it ended says why.
        }
        Pump(process.StandardOutput.BaseStream, onOutput);
        errors.Wait(CancellationToken.None);
        process.WaitForExit();
        return process.ExitCode;
    }

    private static void Pump(Stream stream, RemoteBytes onBytes)
    {
        var buffer = new byte[16_384];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            onBytes(buffer.AsSpan(0, read));
        }
    }

    /// <summary><c>exec -it</c> in the folder, with bash when the container has it.</summary>
    public RemoteLaunch TerminalLaunch(string folder, string command)
    {
        const string shell = "if command -v bash >/dev/null 2>&1; then exec bash; else exec sh; fi";
        var script = command.Length == 0 ? shell : command + "; " + shell;
        List<string> arguments = ["exec", "-it"];
        if (folder.Length > 0)
        {
            arguments.AddRange(["-w", folder]);
        }
        arguments.AddRange([Server.Host, "sh", "-c", script]);
        return new RemoteLaunch(Tool ?? "docker", arguments, ToolEnvironment());
    }
}
