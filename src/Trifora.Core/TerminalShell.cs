using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Trifora.Core;

/// <summary>How a shell of the terminal under the panels starts: the program, its arguments and what it adds to the environment.</summary>
public sealed record TerminalLaunch(string Executable, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment);

/// <summary>
/// The shell of the terminal under the panels: the user's own, with their
/// files read as always, plus one thing: at each prompt it tells the
/// terminal the folder it is in, so the panel can follow a <c>cd</c>.
/// </summary>
/// <remarks>
/// Bifora's <c>TerminalShell.swift</c>, for the shells of the three systems.
/// zsh starts on a <c>ZDOTDIR</c> of Trifora's whose files each read the
/// user's file of the same name, and the last one puts <c>ZDOTDIR</c> back
/// (OSC 7 from a <c>precmd</c> hook); bash reads a file of Trifora's that
/// reads the user's ones and adds to <c>PROMPT_COMMAND</c>; fish gets an
/// <c>--init-command</c>; PowerShell's <c>prompt</c> and cmd's <c>PROMPT</c>
/// write the folder as OSC 9;9 and mark the prompt with OSC 133, since
/// Windows' pseudo console has no process group to ask.
/// </remarks>
public static class TerminalShell
{
    /// <summary>Where the user's zsh files are, <c>ZDOTDIR</c> of their environment or home.</summary>
    public const string UserFolderVariable = "TRIFORA_USER_ZDOTDIR";

    /// <summary>The name of bash's startup file of Trifora's, in the folder of <see cref="Install"/>.</summary>
    public const string BashStartupFile = "trifora.bashrc";

    /// <summary>The files of Trifora's <c>ZDOTDIR</c>, by name.</summary>
    public static IReadOnlyDictionary<string, string> ZshStartupFiles
    {
        get
        {
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in new[] { ".zshenv", ".zprofile", ".zshrc", ".zlogin" })
            {
                var text = $$"""
                    # Written by Trifora for the terminal under its panels: reads your
                    # {{name}}, then goes on as zsh would.
                    trifora_zdotdir=$ZDOTDIR
                    ZDOTDIR=${{{UserFolderVariable}}:-$HOME}
                    [[ -r $ZDOTDIR/{{name}} ]] && builtin source $ZDOTDIR/{{name}}
                    {{UserFolderVariable}}=$ZDOTDIR
                    ZDOTDIR=$trifora_zdotdir

                    """;
                if (name == ".zshrc")
                {
                    text += ZshFolderReport;
                }
                if (name == ".zlogin")
                {
                    // The last file: ZDOTDIR as the user has it, for the shells started from this one.
                    text += $$"""
                        ZDOTDIR=${{UserFolderVariable}}
                        [[ $ZDOTDIR == $HOME ]] && unset ZDOTDIR
                        unset {{UserFolderVariable}} trifora_zdotdir

                        """;
                }
                files[name] = text.ReplaceLineEndings("\n");
            }
            return files;
        }
    }

    /// <summary>At each prompt of zsh, OSC 7 with the folder as a <c>file://</c> URL.</summary>
    internal const string ZshFolderReport = """
        trifora_report_folder() {
          emulate -L zsh
          local LC_ALL=C p=$PWD out= c i
          for (( i = 1; i <= ${#p}; i++ )); do
            c=${p[i]}
            case $c in
              [-/._~A-Za-z0-9]) out+=$c ;;
              *) out+=$(builtin printf '%%%02X' "'$c") ;;
            esac
          done
          builtin printf '\e]7;file://%s%s\a' "${HOST}" "$out"
        }
        autoload -Uz add-zsh-hook
        add-zsh-hook precmd trifora_report_folder

        """;

    /// <summary>
    /// bash's startup file of Trifora's: the user's files as bash reads them
    /// in a terminal of the system (the login files on macOS, whose terminals
    /// start login shells; <c>~/.bashrc</c> elsewhere), then the folder
    /// reported at each prompt, before what <c>PROMPT_COMMAND</c> already does.
    /// </summary>
    public static string BashStartup => """
        # Written by Trifora for the terminal under its panels: reads your
        # files as bash would, then reports the folder at each prompt.
        if [[ $OSTYPE == darwin* ]]; then
          [[ -r /etc/profile ]] && builtin source /etc/profile
          for trifora_file in ~/.bash_profile ~/.bash_login ~/.profile; do
            [[ -r $trifora_file ]] && { builtin source "$trifora_file"; break; }
          done
          unset trifora_file
        else
          [[ -r /etc/bash.bashrc ]] && builtin source /etc/bash.bashrc
          [[ -r ~/.bashrc ]] && builtin source ~/.bashrc
        fi
        trifora_report_folder() {
          local LC_ALL=C p=$PWD out= c i h n
          for (( i = 0; i < ${#p}; i++ )); do
            c=${p:i:1}
            case $c in
              [-/._~A-Za-z0-9]) out+=$c ;;
              *) builtin printf -v n '%d' "'$c"; builtin printf -v h '%%%02X' $(( n & 255 )); out+=$h ;;
            esac
          done
          builtin printf '\e]7;file://%s%s\a' "${HOSTNAME}" "$out"
        }
        if [[ $(declare -p PROMPT_COMMAND 2>/dev/null) == "declare -a"* ]]; then
          PROMPT_COMMAND=(trifora_report_folder "${PROMPT_COMMAND[@]}")
        else
          PROMPT_COMMAND="trifora_report_folder${PROMPT_COMMAND:+; $PROMPT_COMMAND}"
        fi

        """.ReplaceLineEndings("\n");

    /// <summary>fish: OSC 7 at each prompt, from its <c>--init-command</c>.</summary>
    public const string FishInit =
        "function trifora_report_folder --on-event fish_prompt; printf '\\e]7;file://%s%s\\a' (hostname) (string escape --style=url -- $PWD); end";

    /// <summary>
    /// PowerShell, after the user's profile: their prompt, wrapped so that it
    /// also writes the folder (OSC 9;9) and the marks of the prompt (OSC 133),
    /// and Return marks the start of a command.
    /// </summary>
    public const string PowerShellInit = """
        $global:TriforaPrompt = $function:prompt
        function global:prompt {
          $e = [char]27; $b = [char]7
          $location = $executionContext.SessionState.Path.CurrentLocation
          $text = & $global:TriforaPrompt
          $folder = if ($location.Provider.Name -eq 'FileSystem') { "$e]9;9;`"$($location.ProviderPath)`"$b" } else { '' }
          "$e]133;D$b$e]133;A$b$folder$text$e]133;B$b"
        }
        if (Get-Module PSReadLine) {
          Set-PSReadLineKeyHandler -Chord Enter -ScriptBlock {
            [Microsoft.PowerShell.PSConsoleReadLine]::AcceptLine()
            [Console]::Write("$([char]27)]133;C$([char]7)")
          }
        }
        """;

    /// <summary>cmd's <c>PROMPT</c>: the folder (OSC 9;9) and the marks of the prompt (OSC 133) around the usual one.</summary>
    public const string CmdPrompt = "$e]9;9;$P\a$e]133;A\a$P$G$e]133;B\a";

    /// <summary>Writes Trifora's startup files into <paramref name="folder"/> (made if needed), when they differ.</summary>
    public static void Install(string folder)
    {
        Directory.CreateDirectory(folder);
        var files = new Dictionary<string, string>(ZshStartupFiles, StringComparer.Ordinal) { [BashStartupFile] = BashStartup };
        foreach (var (name, text) in files)
        {
            var path = Path.Combine(folder, name);
            if (!File.Exists(path) || File.ReadAllText(path) != text)
            {
                File.WriteAllText(path, text);
            }
        }
    }

    /// <summary>
    /// How <paramref name="shell"/> starts in the terminal, with the startup
    /// files of <see cref="Install"/> in <paramref name="files"/>; the
    /// environment of the shell is <paramref name="environment"/> with what
    /// <see cref="Launch"/> adds.
    /// </summary>
    public static TerminalLaunch Launch(ShellInfo shell, string files, IReadOnlyDictionary<string, string> environment, string language)
    {
        var name = shell.Name.ToLowerInvariant();
        switch (shell.Family)
        {
            case ShellFamily.PowerShell:
                var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(PowerShellInit));
                return new(shell.Executable, ["-NoLogo", "-NoExit", "-EncodedCommand", encoded], Environment(environment, null, null));
            case ShellFamily.Cmd:
                return new(shell.Executable, ["/k", "prompt", CmdPrompt], Environment(environment, null, null));
        }
        return name switch
        {
            "zsh" => new(shell.Executable, ["-l"], Environment(environment, files, language)),
            "bash" => new(shell.Executable, ["--rcfile", Path.Combine(files, BashStartupFile), "-i"], Environment(environment, null, language)),
            "fish" => new(shell.Executable, ["-l", "--init-command", FishInit], Environment(environment, null, language)),
            _ => new(shell.Executable, ["-i"], Environment(environment, null, language)),
        };
    }

    /// <summary>
    /// What the shell's environment adds to <paramref name="environment"/>, as a
    /// terminal sets it, with Trifora's <c>ZDOTDIR</c> in front of the user's
    /// when <paramref name="zdotdir"/> is given; <c>LANG</c> only where it is
    /// missing, and never on Windows (<paramref name="language"/> null).
    /// </summary>
    public static IReadOnlyDictionary<string, string> Environment(IReadOnlyDictionary<string, string> environment, string? zdotdir, string? language)
    {
        var added = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["TERM"] = "xterm-256color",
            ["COLORTERM"] = "truecolor",
            ["TERM_PROGRAM"] = "Trifora",
        };
        if (language is not null && (!environment.TryGetValue("LANG", out var lang) || lang.Length == 0))
        {
            added["LANG"] = language;
        }
        if (zdotdir is not null)
        {
            if (environment.TryGetValue("ZDOTDIR", out var own) && own.Length > 0)
            {
                added[UserFolderVariable] = own;
            }
            added["ZDOTDIR"] = zdotdir;
        }
        return added;
    }

    /// <summary>
    /// <c>it_IT.UTF-8</c> for the language and region of <paramref name="culture"/>,
    /// <c>en_US.UTF-8</c> failing them or when the system has no such locale
    /// (English in Italy, <c>en_IT</c>, is a region macOS has no locale for).
    /// </summary>
    public static string Language(CultureInfo? culture = null, Func<string, bool>? exists = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        exists ??= name => !OperatingSystem.IsMacOS() || Directory.Exists(Path.Combine("/usr/share/locale", name));
        var parts = culture.Name.Split('-');
        var name = parts.Length >= 2 && parts[0].Length == 2 && parts[^1].Length == 2
            ? $"{parts[0]}_{parts[^1].ToUpperInvariant()}.UTF-8"
            : "en_US.UTF-8";
        return exists(name) ? name : "en_US.UTF-8";
    }

    /// <summary>
    /// The folder of a report: an OSC 7 URL (<c>file://host/a%20b</c>), a bare
    /// path, or on Windows a path with its drive (<c>C:\Users</c>, OSC 9;9, or
    /// <c>/C:/Users</c>, what an OSC 7 URL of Windows leaves).
    /// </summary>
    public static string? FolderFromReport(string report, bool? windows = null)
    {
        var onWindows = windows ?? OperatingSystem.IsWindows();
        report = report.Trim().Trim('"');
        if (report.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            var rest = report["file://".Length..];
            var slash = rest.IndexOf('/', StringComparison.Ordinal);
            if (slash < 0)
            {
                return null;
            }
            report = Uri.UnescapeDataString(rest[slash..]);
        }
        else if (report.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }
        if (onWindows)
        {
            if (report.Length >= 3 && report[0] == '/' && char.IsAsciiLetter(report[1]) && report[2] == ':')
            {
                report = report[1..];
            }
            if (report.Length >= 2 && char.IsAsciiLetter(report[0]) && report[1] == ':')
            {
                return report.Replace('/', '\\');
            }
            return report.StartsWith(@"\\", StringComparison.Ordinal) ? report : null;
        }
        return report.StartsWith('/') ? report : null;
    }

    /// <summary>
    /// What is typed into the shell to go to <paramref name="folder"/>. In a
    /// POSIX shell: the line cleared, then a space first, so that it stays out
    /// of the history where the shell is told to.
    /// </summary>
    public static string ChangeDirectory(string folder, ShellFamily family) => family switch
    {
        ShellFamily.PowerShell => " Set-Location -LiteralPath " + ShellQuote.PowerShell(folder) + "\r",
        ShellFamily.Cmd => " cd /d " + ShellQuote.Cmd(folder) + "\r",
        _ => "\u0015 builtin cd -- " + ShellQuote.Posix(folder) + "\r",
    };

    /// <summary>
    /// <c>docker exec -it</c> in the folder of a container, with bash when the
    /// container has it, <paramref name="command"/> first when given; the
    /// folders where docker's helpers live put in its PATH.
    /// </summary>
    public static TerminalLaunch Container(string tool, string container, string folder, string command, IReadOnlyList<string> pathFolders)
    {
        const string shell = "if command -v bash >/dev/null 2>&1; then exec bash; else exec sh; fi";
        var script = command.Length == 0 ? shell : command + "; " + shell;
        List<string> arguments = ["exec", "-it"];
        if (folder.Length > 0)
        {
            arguments.AddRange(["-w", folder]);
        }
        arguments.AddRange([container, "sh", "-c", script]);
        var environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["TERM"] = "xterm-256color" };
        if (pathFolders.Count > 0)
        {
            environment["PATH"] = string.Join(Path.PathSeparator, pathFolders);
        }
        return new(tool, arguments, environment);
    }
}

/// <summary>The process group in front of a shell's terminal: whether it waits at its prompt.</summary>
public static partial class TerminalProcess
{
    /// <summary>
    /// The foreground process group of the terminal of process <paramref name="pid"/>,
    /// as <c>tcgetpgrp</c> gives it, read from the process (macOS's <c>proc_pidinfo</c>,
    /// Linux's <c>/proc</c>); null where it cannot be known (Windows, a process gone).
    /// </summary>
    public static int? ForegroundGroup(int pid)
    {
        if (pid <= 0)
        {
            return null;
        }
        if (OperatingSystem.IsLinux())
        {
            try
            {
                var stat = File.ReadAllText($"/proc/{pid}/stat");
                var fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
                return fields.Length > 5 && int.TryParse(fields[5], CultureInfo.InvariantCulture, out var group) && group > 0 ? group : null;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }
        if (OperatingSystem.IsMacOS())
        {
            return DarwinForegroundGroup(pid);
        }
        return null;
    }

    /// <summary>Whether the shell <paramref name="pid"/> waits at its prompt: nothing else is in front of its terminal.</summary>
    public static bool IsAtPrompt(int pid) => ForegroundGroup(pid) == pid;

    // struct proc_bsdinfo of <sys/proc_info.h>: e_tpgid at byte 112 of 136.
    [SupportedOSPlatform("macos")]
    private static unsafe int? DarwinForegroundGroup(int pid)
    {
        var info = stackalloc byte[136];
        var size = ProcPidInfo(pid, 3, 0, info, 136);
        if (size < 116)
        {
            return null;
        }
        var group = *(int*)(info + 112);
        return group > 0 ? group : null;
    }

    [LibraryImport("libproc.dylib", EntryPoint = "proc_pidinfo")]
    [SupportedOSPlatform("macos")]
    private static unsafe partial int ProcPidInfo(int pid, int flavor, ulong argument, byte* buffer, int size);
}
