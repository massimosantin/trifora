using System.Diagnostics;
using System.Globalization;

namespace Trifora.Core.Tests;

/// <summary>Bifora's <c>TerminalShellTests.swift</c> and the terminal part of <c>RemoteTerminalTests.swift</c>, for the shells of the three systems.</summary>
public sealed class TerminalShellTests
{
    private static readonly string[] ZshPlaces = ["/bin/zsh", "/usr/bin/zsh"];
    private static readonly string[] BashPlaces = ["/bin/bash", "/usr/bin/bash"];

    [Fact]
    public void Reads_the_folder_of_a_report()
    {
        Assert.Equal("/Users/me/a b", TerminalShell.FolderFromReport("file://mac.local/Users/me/a%20b", windows: false));
        Assert.Equal("/tmp/città", TerminalShell.FolderFromReport("file:///tmp/citt%C3%A0", windows: false));
        Assert.Equal("/plain/path", TerminalShell.FolderFromReport("/plain/path", windows: false));
        Assert.Null(TerminalShell.FolderFromReport("http://example.com/x", windows: false));
        Assert.Null(TerminalShell.FolderFromReport("relative/path", windows: false));
        // Windows: OSC 9;9 gives the path itself, OSC 7 a URL with the drive.
        Assert.Equal(@"C:\Users\me", TerminalShell.FolderFromReport("\"C:\\Users\\me\"", windows: true));
        Assert.Equal(@"C:\Program Files", TerminalShell.FolderFromReport("file://pc/C:/Program%20Files", windows: true));
        Assert.Equal(@"D:\x", TerminalShell.FolderFromReport("/D:/x", windows: true));
        Assert.Equal(@"\\server\share", TerminalShell.FolderFromReport(@"\\server\share", windows: true));
        Assert.Null(TerminalShell.FolderFromReport("/usr", windows: true));
    }

    [Fact]
    public void Types_the_cd_for_each_shell()
    {
        Assert.Equal("\u0015 builtin cd -- '/a b/it'\\''s'\r", TerminalShell.ChangeDirectory("/a b/it's", ShellFamily.Posix));
        Assert.Equal(" Set-Location -LiteralPath 'C:\\a b\\it''s'\r", TerminalShell.ChangeDirectory(@"C:\a b\it's", ShellFamily.PowerShell));
        Assert.Equal(" cd /d \"C:\\a b\"\r", TerminalShell.ChangeDirectory(@"C:\a b", ShellFamily.Cmd));
        Assert.Equal("it_IT.UTF-8", TerminalShell.Language(CultureInfo.GetCultureInfo("it-IT"), _ => true));
        Assert.Equal("en_US.UTF-8", TerminalShell.Language(CultureInfo.GetCultureInfo("en-IT"), name => name != "en_IT.UTF-8"));
        Assert.Equal("en_US.UTF-8", TerminalShell.Language(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Sets_the_environment()
    {
        var plain = TerminalShell.Environment(new Dictionary<string, string> { ["HOME"] = "/Users/me" }, "/tmp/trifora-zsh", "it_IT.UTF-8");
        Assert.Equal("/tmp/trifora-zsh", plain["ZDOTDIR"]);
        Assert.False(plain.ContainsKey(TerminalShell.UserFolderVariable));
        Assert.Equal("xterm-256color", plain["TERM"]);
        Assert.Equal("it_IT.UTF-8", plain["LANG"]);
        var own = TerminalShell.Environment(new Dictionary<string, string> { ["ZDOTDIR"] = "/Users/me/.config/zsh", ["LANG"] = "en_GB.UTF-8" }, "/tmp/trifora-zsh", "x");
        Assert.Equal("/Users/me/.config/zsh", own[TerminalShell.UserFolderVariable]);
        Assert.False(own.ContainsKey("LANG"));
        // Windows: no ZDOTDIR, no LANG.
        var windows = TerminalShell.Environment(new Dictionary<string, string>(), null, null);
        Assert.False(windows.ContainsKey("ZDOTDIR") || windows.ContainsKey("LANG"));
        Assert.Equal("Trifora", windows["TERM_PROGRAM"]);
    }

    [Fact]
    public void Starts_each_shell_with_its_hook()
    {
        var environment = new Dictionary<string, string>();
        var zsh = TerminalShell.Launch(new ShellInfo("/bin/zsh", ["-c"], ShellFamily.Posix), "/x", environment, "en_US.UTF-8");
        Assert.Equal(["-l"], zsh.Arguments);
        Assert.Equal("/x", zsh.Environment["ZDOTDIR"]);
        var bash = TerminalShell.Launch(new ShellInfo("/usr/bin/bash", ["-c"], ShellFamily.Posix), "/x", environment, "en_US.UTF-8");
        Assert.Equal(["--rcfile", Path.Combine("/x", TerminalShell.BashStartupFile), "-i"], bash.Arguments);
        var fish = TerminalShell.Launch(new ShellInfo("/opt/homebrew/bin/fish", ["-c"], ShellFamily.Posix), "/x", environment, "en_US.UTF-8");
        Assert.Contains(TerminalShell.FishInit, fish.Arguments);
        var pwsh = TerminalShell.Launch(new ShellInfo(@"C:\pwsh.exe", ["-Command"], ShellFamily.PowerShell), "/x", environment, "en_US.UTF-8");
        Assert.Equal("-EncodedCommand", pwsh.Arguments[2]);
        Assert.Contains("133;A", System.Text.Encoding.Unicode.GetString(Convert.FromBase64String(pwsh.Arguments[3])), StringComparison.Ordinal);
        Assert.False(pwsh.Environment.ContainsKey("LANG"));
        var cmd = TerminalShell.Launch(new ShellInfo(@"C:\cmd.exe", ["/c"], ShellFamily.Cmd), "/x", environment, "en_US.UTF-8");
        Assert.Equal(["/k", "prompt", TerminalShell.CmdPrompt], cmd.Arguments);
    }

    /// <summary>Bifora's <c>RemoteTerminalTests.opensAShellWithATerminal</c>: <c>docker exec -it</c> in the folder.</summary>
    [Fact]
    public void Opens_a_shell_in_a_container()
    {
        var exec = TerminalShell.Container("/usr/local/bin/docker", "web", "/app", "", ["/usr/local/bin"]);
        Assert.Equal(["exec", "-it", "-w", "/app", "web", "sh", "-c"], exec.Arguments.Take(7));
        Assert.Contains("exec bash", exec.Arguments[^1], StringComparison.Ordinal);
        Assert.Equal("/usr/local/bin", exec.Environment["PATH"]);
        var home = TerminalShell.Container("docker", "web", "", "make", []);
        Assert.Equal(["exec", "-it", "web"], home.Arguments.Take(3));
        Assert.StartsWith("make; ", home.Arguments[^1], StringComparison.Ordinal);
    }

    /// <summary>
    /// A real zsh, login and interactive, on Trifora's files: the user's files
    /// are read in order, the folder is reported at the prompt, and ZDOTDIR is
    /// the user's again at the end.
    /// </summary>
    [Fact]
    public void Zsh_reads_the_user_files_and_reports_the_folder()
    {
        var zsh = OperatingSystem.IsWindows() ? null : ZshPlaces.FirstOrDefault(File.Exists);
        if (zsh is null)
        {
            Assert.Skip("No zsh here.");
        }
        using var box = new Sandbox();
        var trifora = box.PathOf("trifora");
        TerminalShell.Install(trifora);
        box.Dir("user");
        foreach (var name in new[] { ".zshenv", ".zprofile", ".zshrc", ".zlogin" })
        {
            box.File("user/" + name, $"print -rn -- {name[1..]}' '\n");
        }
        var folder = box.Dir("città e spazi");
        var environment = BaseEnvironment(box);
        environment["ZDOTDIR"] = box.PathOf("user");
        foreach (var (key, value) in TerminalShell.Environment(environment, trifora, "en_US.UTF-8"))
        {
            environment[key] = value;
        }
        environment["PS1"] = "";
        var text = Run(zsh, ["-l", "-i", "-c", $"cd {ShellQuote.Posix(folder)}; trifora_report_folder; print; print -r -- \"Z=${{ZDOTDIR-unset}}\""], environment);
        Assert.StartsWith("zshenv zprofile zshrc zlogin ", text, StringComparison.Ordinal);
        Assert.Equal(folder, TerminalShell.FolderFromReport(Report(text), windows: false));
        Assert.Contains("Z=" + box.PathOf("user"), text, StringComparison.Ordinal);
    }

    /// <summary>A real bash on Trifora's file: the user's file read, the folder reported by PROMPT_COMMAND, the user's own command kept.</summary>
    [Fact]
    public void Bash_reads_the_user_file_and_reports_the_folder()
    {
        var bash = OperatingSystem.IsWindows() ? null : BashPlaces.FirstOrDefault(File.Exists);
        if (bash is null)
        {
            Assert.Skip("No bash here.");
        }
        using var box = new Sandbox();
        var trifora = box.PathOf("trifora");
        TerminalShell.Install(trifora);
        // The file bash reads for a terminal of this system.
        var own = OperatingSystem.IsMacOS() ? ".bash_profile" : ".bashrc";
        box.File(own, "echo -n 'user-file '\nPROMPT_COMMAND='echo -n mine'\n");
        var folder = box.Dir("città e spazi");
        var environment = BaseEnvironment(box);
        var text = Run(bash, ["--rcfile", Path.Combine(trifora, TerminalShell.BashStartupFile), "-i", "-c",
            $"cd {ShellQuote.Posix(folder)}; eval \"$PROMPT_COMMAND\"; echo"], environment);
        Assert.Contains("user-file ", text, StringComparison.Ordinal);
        Assert.Equal(folder, TerminalShell.FolderFromReport(Report(text), windows: false));
        Assert.Contains("mine", text, StringComparison.Ordinal);
    }

    /// <summary>The foreground process group of a shell in a terminal: the shell itself at its prompt, the command while it runs.</summary>
    [Fact]
    public void Knows_whether_a_shell_waits_at_its_prompt()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Null(TerminalProcess.ForegroundGroup(Environment.ProcessId));
            return;
        }
        // A process with no terminal has no foreground group of its own to give, or not this one.
        Assert.Null(TerminalProcess.ForegroundGroup(0));
        Assert.False(TerminalProcess.IsAtPrompt(int.MaxValue));
    }

    private static Dictionary<string, string> BaseEnvironment(Sandbox box)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            environment[(string)entry.Key] = (string?)entry.Value ?? "";
        }
        environment["HOME"] = box.Root;
        environment.Remove("ZDOTDIR");
        environment.Remove("PROMPT_COMMAND");
        environment.Remove("BASH_ENV");
        environment.Remove("ENV");
        return environment;
    }

    /// <summary>What OSC 7 says in <paramref name="text"/>.</summary>
    private static string Report(string text)
    {
        var start = text.IndexOf("\u001b]7;", StringComparison.Ordinal);
        Assert.True(start >= 0, "No OSC 7 in: " + text);
        var end = text.IndexOf('\a', start);
        return text[(start + 4)..end];
    }

    private static string Run(string program, IReadOnlyList<string> arguments, Dictionary<string, string> environment)
    {
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        start.Environment.Clear();
        foreach (var (key, value) in environment)
        {
            start.Environment[key] = value;
        }
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        _ = process.StandardError.ReadToEndAsync();
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit(20_000);
        return text;
    }
}
