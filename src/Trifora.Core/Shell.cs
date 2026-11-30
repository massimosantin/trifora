using System.Diagnostics;
using System.Text;

namespace Trifora.Core;

public enum ShellFamily { Posix, PowerShell, Cmd }

/// <summary>A shell and the arguments that make it run one command and exit.</summary>
public sealed record ShellInfo(string Executable, IReadOnlyList<string> CommandArguments, ShellFamily Family)
{
    /// <summary>The program's name without folder and extension: zsh, bash, pwsh…</summary>
    public string Name => Path.GetFileNameWithoutExtension(Executable);
}

/// <summary>The shells of Windows.</summary>
public static class WindowsShells
{
    /// <summary>
    /// PowerShell 7 wherever it was installed: by its own installer in Program
    /// Files (the stable version before a preview), or from the Microsoft
    /// Store, winget, Scoop or as a .NET tool, which put pwsh on the PATH or
    /// among the app aliases; null when there is none.
    /// </summary>
    public static string? PowerShell7(ProgramLocator locator) =>
        locator.Expand(@"%ProgramFiles%\PowerShell\7\pwsh.exe")
        ?? locator.Expand(@"%ProgramFiles%\PowerShell\*\pwsh.exe")
        ?? locator.OnPath("pwsh")
        ?? locator.Expand(@"%LOCALAPPDATA%\Microsoft\WindowsApps\pwsh.exe");
}

/// <summary>Quoting of file names typed into the command line.</summary>
/// <remarks>Ported from Bifora's <c>ShellCommand.swift</c>, with PowerShell and cmd added.</remarks>
public static class ShellQuote
{
    /// <summary>
    /// <paramref name="text"/> as a single word of a POSIX shell: unchanged when
    /// it has nothing the shell would interpret, otherwise in single quotes.
    /// </summary>
    public static string Posix(string text)
    {
        if (text.Length > 0 && text.All(IsSafe))
        {
            return text;
        }
        return "'" + text.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
    }

    /// <summary>A single argument for PowerShell: single quotes, with '' inside.</summary>
    public static string PowerShell(string text)
    {
        if (text.Length > 0 && text.All(c => IsSafe(c) && c is not ('@' or ',')))
        {
            return text;
        }
        return "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";
    }

    /// <summary>A single argument for cmd.exe: double quotes when needed.</summary>
    public static string Cmd(string text) =>
        text.Length > 0 && text.All(c => IsSafe(c) || c == '\\') ? text : "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    public static string For(ShellFamily family, string text) => family switch
    {
        ShellFamily.PowerShell => PowerShell(text),
        ShellFamily.Cmd => Cmd(text),
        _ => Posix(text),
    };

    private static bool IsSafe(char c) => char.IsLetterOrDigit(c) || "_@%+:,./-".Contains(c, StringComparison.Ordinal);
}

/// <summary>Turns what a program wrote for a terminal into plain text.</summary>
public static class TerminalText
{
    /// <summary>
    /// Removes escape sequences (colours, cursor movement, window titles) and
    /// control characters; carriage returns become line breaks.
    /// </summary>
    public static string Plain(string text)
    {
        var result = new StringBuilder(text.Length);
        var previousWasReturn = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var wasReturn = previousWasReturn;
            previousWasReturn = false;
            switch (c)
            {
                case '\u001B':
                    i = SkipEscape(text, i);
                    break;
                case '\r':
                    result.Append('\n');
                    previousWasReturn = true;
                    break;
                case '\n':
                    if (!wasReturn)
                    {
                        result.Append('\n');
                    }
                    break;
                case '\t':
                    result.Append(c);
                    break;
                default:
                    if (c >= 0x20 && c != 0x7F)
                    {
                        result.Append(c);
                    }
                    break;
            }
        }
        return result.ToString();
    }

    /// <returns>The index of the last character of the sequence.</returns>
    private static int SkipEscape(string text, int start)
    {
        var i = start + 1;
        if (i >= text.Length)
        {
            return start;
        }
        switch (text[i])
        {
            case '[':
                // CSI: parameters, then one final byte in @…~
                for (i++; i < text.Length; i++)
                {
                    if (text[i] is >= '@' and <= '~')
                    {
                        return i;
                    }
                }
                return text.Length - 1;
            case ']' or 'P' or 'X' or '^' or '_':
                // OSC and friends: up to BEL or ESC \
                for (i++; i < text.Length; i++)
                {
                    if (text[i] == '\u0007')
                    {
                        return i;
                    }
                    if (text[i] == '\u001B')
                    {
                        return Math.Min(i + 1, text.Length - 1);
                    }
                }
                return text.Length - 1;
            case '(' or ')' or '*' or '+' or '#' or '%':
                return Math.Min(i + 1, text.Length - 1);
            default:
                return i;
        }
    }
}

/// <summary>The commands typed so far, with the cursor used to walk back through them.</summary>
public sealed class CommandHistory
{
    private readonly List<string> _entries;
    private readonly int _limit;
    private int? _position;
    private string _draft = "";

    public CommandHistory(IEnumerable<string>? entries = null, int limit = 200)
    {
        _limit = Math.Max(1, limit);
        var list = (entries ?? []).ToList();
        _entries = list.Skip(Math.Max(0, list.Count - _limit)).ToList();
    }

    public IReadOnlyList<string> Entries => _entries;

    /// <summary>Records a command as the most recent one; a repeated command moves to the end.</summary>
    public void Add(string command)
    {
        var trimmed = command.Trim();
        ResetBrowsing();
        if (trimmed.Length == 0)
        {
            return;
        }
        _entries.Remove(trimmed);
        _entries.Add(trimmed);
        if (_entries.Count > _limit)
        {
            _entries.RemoveRange(0, _entries.Count - _limit);
        }
    }

    /// <summary>
    /// The command before the one shown, or null at the oldest. <paramref name="current"/>
    /// is what is on the line now: it is kept so that <see cref="Next"/> can return to it.
    /// </summary>
    public string? Previous(string current)
    {
        if (_entries.Count == 0)
        {
            return null;
        }
        if (_position is not { } index)
        {
            _draft = current;
            _position = _entries.Count - 1;
            return _entries[^1];
        }
        if (index == 0)
        {
            return null;
        }
        _position = index - 1;
        return _entries[index - 1];
    }

    /// <summary>The command after the one shown; past the newest, the line that was being typed.</summary>
    public string? Next()
    {
        if (_position is not { } index)
        {
            return null;
        }
        if (index + 1 < _entries.Count)
        {
            _position = index + 1;
            return _entries[index + 1];
        }
        _position = null;
        return _draft;
    }

    public void ResetBrowsing()
    {
        _position = null;
        _draft = "";
    }
}

/// <summary>
/// One command line run by the user's shell in a directory.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>ShellCommand.swift</c>. The command goes to a real
/// shell (zsh, bash, fish on macOS and Linux; PowerShell or cmd on Windows),
/// so pipes, variables and, with the user's configuration, aliases work as in
/// a terminal. When the shell exits it reports the directory it ended in, so
/// that <c>cd</c> in any form can move the panel. There is no terminal behind
/// it: standard input is empty, and output and errors arrive through
/// <see cref="OnOutput"/>.
/// </remarks>
public sealed class ShellCommand : IConsoleCommand
{
    /// <param name="ExitCode">Exit status; 128 + signal number when a signal ended the shell.</param>
    /// <param name="WasTerminated">True when <see cref="Terminate"/> was called before the shell ended.</param>
    /// <param name="Directory">Where the shell was when it exited; null if it could not tell.</param>
    public sealed record Result(int ExitCode, bool WasTerminated, string? Directory);

    public const string DirectoryFileVariable = "TRIFORA_PWD_FILE";

    private readonly string _command;
    private readonly string _directory;
    private readonly ShellInfo _shell;
    private readonly bool _loadsUserConfiguration;
    private readonly string _directoryFile = Path.Combine(Path.GetTempPath(), $"trifora-pwd-{Guid.NewGuid():N}");
    private readonly Lock _gate = new();
    private Process? _process;
    private bool _terminated;
    private bool _bashNoiseChecked;

    public ShellCommand(string command, string directory, ShellInfo shell, bool loadsUserConfiguration = true)
    {
        _command = command;
        _directory = directory;
        _shell = shell;
        _loadsUserConfiguration = loadsUserConfiguration;
    }

    /// <summary>Called on a worker thread with each piece of decoded output, one at a time.</summary>
    public Action<string>? OnOutput { get; set; }

    /// <summary>Called once on a worker thread, after the last <see cref="OnOutput"/>.</summary>
    public Action<Result>? OnExit { get; set; }

    /// <summary>The program and arguments that run <paramref name="command"/>, for tests and for the terminal.</summary>
    internal (string Program, string? RawArguments, IReadOnlyList<string> Arguments) Invocation(string command)
    {
        switch (_shell.Family)
        {
            case ShellFamily.PowerShell:
                List<string> ps = ["-NoLogo", "-NonInteractive"];
                if (!_loadsUserConfiguration)
                {
                    ps.Add("-NoProfile");
                }
                ps.Add("-Command");
                ps.Add(
                    "[Console]::OutputEncoding = [Text.Encoding]::UTF8; $__triforaOk = $true; " +
                    $"try {{ {command}\n; $__triforaOk = $? }} " +
                    $"finally {{ [IO.File]::WriteAllText($env:{DirectoryFileVariable}, (Get-Location).ProviderPath) }}; " +
                    "if ($LASTEXITCODE) { exit $LASTEXITCODE } elseif (-not $__triforaOk) { exit 1 }");
                return (_shell.Executable, null, ps);
            case ShellFamily.Cmd:
                // Delayed expansion reads the exit code after the command ran.
                var script = $"{command} & set TRIFORA_RC=!errorlevel! & cd > \"%{DirectoryFileVariable}%\" & exit !TRIFORA_RC!";
                return (_shell.Executable, $"/v:on /d /s /c \"{script}\"", []);
            default:
                List<string> posix = [];
                var name = _shell.Name;
                if (_loadsUserConfiguration)
                {
                    posix.AddRange(name == "fish" ? ["-l"] : ["-l", "-i"]);
                }
                else if (name == "zsh")
                {
                    posix.Add("-f");
                }
                else if (name == "bash")
                {
                    posix.AddRange(["--norc", "--noprofile"]);
                }
                posix.Add("-c");
                posix.Add(PosixScript(name, command));
                return (_shell.Executable, null, posix);
        }
    }

    /// <summary>
    /// The command, preceded on the same line (so that error messages keep
    /// saying line 1) by a trap that writes the final directory where the app
    /// can read it, and by sending errors to the same stream as the output, so
    /// that they arrive in order.
    /// </summary>
    internal static string PosixScript(string shellName, string command) => shellName == "fish"
        ? $"function __trifora_pwd --on-event fish_exit; printf %s $PWD > ${DirectoryFileVariable}; end; " + command
        : $"trap 'printf %s \"$PWD\" >| \"${DirectoryFileVariable}\"' EXIT; exec 2>&1; " + command;

    public void Start()
    {
        if (!Directory.Exists(_directory))
        {
            throw new DirectoryNotFoundException(_directory);
        }
        var (program, raw, arguments) = Invocation(_command);
        var info = new ProcessStartInfo(program)
        {
            WorkingDirectory = _directory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (raw is not null)
        {
            info.Arguments = raw;
        }
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        info.Environment["PWD"] = _directory;
        info.Environment["TERM"] = "dumb";
        info.Environment[DirectoryFileVariable] = _directoryFile;
        info.Environment.Remove("OLDPWD");

        var process = Process.Start(info) ?? throw new InvalidOperationException("The shell did not start.");
        lock (_gate)
        {
            _process = process;
        }
        process.StandardInput.Close();
        var output = Pump(process.StandardOutput);
        var errors = Pump(process.StandardError);
        _ = Task.Run(async () =>
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            // A background job may keep the pipes open for ever: collect what
            // is already there and stop listening.
            try
            {
                await Task.WhenAll(output, errors).WaitAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Still open: the background job keeps it.
            }
            Finish(process);
        });
    }

    private Task Pump(StreamReader reader) => Task.Run(async () =>
    {
        var buffer = new char[16384];
        try
        {
            int count;
            while ((count = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                Deliver(new string(buffer, 0, count));
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The pipe went away with the process.
        }
    });

    private void Deliver(string text)
    {
        lock (_gate)
        {
            if (!_bashNoiseChecked && _shell.Name == "bash" && _loadsUserConfiguration)
            {
                // bash -i without a terminal says so twice; that is not the command's output.
                text = string.Join('\n', text.Split('\n').Where(line =>
                    !line.StartsWith("bash: cannot set terminal process group", StringComparison.Ordinal) &&
                    !line.StartsWith("bash: no job control in this shell", StringComparison.Ordinal)));
                _bashNoiseChecked = true;
                if (text.Length == 0)
                {
                    return;
                }
            }
            OnOutput?.Invoke(text);
        }
    }

    /// <summary>Stops the command and everything it started. Safe from any thread.</summary>
    public void Terminate()
    {
        Process? process;
        lock (_gate)
        {
            process = _process;
            if (process is null)
            {
                return;
            }
            _terminated = true;
        }
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Already gone.
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    private void Finish(Process process)
    {
        string? finalDirectory = null;
        try
        {
            if (File.Exists(_directoryFile))
            {
                var path = File.ReadAllText(_directoryFile).Trim();
                if (Path.IsPathFullyQualified(path))
                {
                    finalDirectory = path;
                }
                File.Delete(_directoryFile);
            }
        }
        catch (IOException)
        {
        }
        int exitCode;
        bool terminated;
        lock (_gate)
        {
            exitCode = process.ExitCode;
            terminated = _terminated;
            _process = null;
            OnExit?.Invoke(new Result(exitCode, terminated, finalDirectory));
            OnOutput = null;
            OnExit = null;
        }
        process.Dispose();
    }
}
