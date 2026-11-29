using System.Diagnostics;

namespace Trifora.Core.Tests;

/// <summary>Runs commands with a bare shell (no user configuration): sh on macOS and Linux, PowerShell on Windows.</summary>
internal static class Shells
{
    public static ShellInfo Bare => OperatingSystem.IsWindows()
        ? new ShellInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"), [], ShellFamily.PowerShell)
        : new ShellInfo("/bin/sh", [], ShellFamily.Posix);

    public static (string Output, ShellCommand.Result Result, TimeSpan Elapsed) Run(
        string command, string directory, TimeSpan? terminateAfter = null, ShellInfo? shell = null)
    {
        var output = new System.Text.StringBuilder();
        ShellCommand.Result? result = null;
        using var done = new ManualResetEventSlim();
        var command1 = new ShellCommand(command, directory, shell ?? Bare, loadsUserConfiguration: false)
        {
            OnOutput = text => output.Append(text),
        };
        command1.OnExit = r =>
        {
            result = r;
            done.Set();
        };
        var watch = Stopwatch.StartNew();
        command1.Start();
        if (terminateAfter is { } delay)
        {
            // A thread of its own: the pool may be busy with the other tests' shells.
            new Thread(() =>
            {
                Thread.Sleep(delay);
                command1.Terminate();
            }) { IsBackground = true }.Start();
        }
        if (!done.Wait(TimeSpan.FromSeconds(30)))
        {
            command1.Terminate();
            throw new TimeoutException(command);
        }
        return (output.ToString(), result!, watch.Elapsed);
    }
}

public class ShellQuoteTests
{
    [Fact]
    public void Leaves_plain_names_alone()
    {
        Assert.Equal("report-2026_v1.txt", ShellQuote.Posix("report-2026_v1.txt"));
        Assert.Equal("/Users/me/Città/è.txt", ShellQuote.Posix("/Users/me/Città/è.txt"));
    }

    [Fact]
    public void Quotes_what_the_shell_would_interpret()
    {
        Assert.Equal("'My File.txt'", ShellQuote.Posix("My File.txt"));
        Assert.Equal("'a$b'", ShellQuote.Posix("a$b"));
        Assert.Equal("'*.jpg'", ShellQuote.Posix("*.jpg"));
        Assert.Equal("'~backup'", ShellQuote.Posix("~backup"));
        Assert.Equal("'=ls'", ShellQuote.Posix("=ls"));
        Assert.Equal("''", ShellQuote.Posix(""));
        Assert.Equal("'l'\\''altro file'", ShellQuote.Posix("l'altro file"));
        Assert.Equal("'l''altro file'", ShellQuote.PowerShell("l'altro file"));
        Assert.Equal("\"My File.txt\"", ShellQuote.Cmd("My File.txt"));
    }

    [Fact]
    public void Quoted_names_reach_the_command_intact()
    {
        using var box = new Sandbox();
        string[] names = OperatingSystem.IsWindows()
            ? ["My File.txt", "l'altro $HOME.txt", "a;b&c|d", "x`y"]
            : ["My File.txt", "l'altro $HOME.txt", "*.jpg", "a;b&c|d", "tab\there"];
        foreach (var name in names)
        {
            var command = OperatingSystem.IsWindows()
                ? $"[Console]::Out.Write({ShellQuote.PowerShell(name)})"
                : $"printf %s {ShellQuote.Posix(name)}";
            var (output, result, _) = Shells.Run(command, box.Root);
            Assert.Equal(name, output);
            Assert.Equal(0, result.ExitCode);
        }
    }
}

public class TerminalTextTests
{
    [Fact]
    public void Strips_escape_sequences()
    {
        Assert.Equal("rosso", TerminalText.Plain("\u001B[1;31mrosso\u001B[0m"));
        Assert.Equal("ciao", TerminalText.Plain("\u001B]1337;CurrentDir=/tmp\u0007ciao"));
        Assert.Equal("ciao", TerminalText.Plain("\u001B]0;titolo\u001B\\ciao"));
        Assert.Equal("ab", TerminalText.Plain("a\u0008b\u0007"));
    }

    [Fact]
    public void Normalises_line_endings()
    {
        Assert.Equal("uno\ndue\n", TerminalText.Plain("uno\r\ndue\n"));
        Assert.Equal("10%\n50%\n", TerminalText.Plain("10%\r50%\r"));
        Assert.Equal("a\tb", TerminalText.Plain("a\tb"));
    }
}

public class ShellCommandTests
{
    private static string Normal(string output) => output.Replace("\r\n", "\n", StringComparison.Ordinal);

    [Fact]
    public void Captures_output_and_exit_code()
    {
        using var box = new Sandbox();
        box.File("a.txt");
        box.File("b.txt");
        var command = OperatingSystem.IsWindows()
            ? "Get-ChildItem *.txt | ForEach-Object Name; exit 3"
            : "for f in *.txt; do echo $f; done; echo errore >&2; exit 3";
        var (output, result, _) = Shells.Run(command, box.Root);
        Assert.Equal(OperatingSystem.IsWindows() ? "a.txt\nb.txt\n" : "a.txt\nb.txt\nerrore\n", Normal(output));
        Assert.Equal(3, result.ExitCode);
        Assert.False(result.WasTerminated);
    }

    [Fact]
    public void Runs_in_the_given_directory()
    {
        using var box = new Sandbox();
        var sub = box.Dir("sub");
        var (_, result, _) = Shells.Run(OperatingSystem.IsWindows() ? "New-Item created.txt | Out-Null" : "touch created.txt", sub);
        Assert.True(box.Exists("sub/created.txt"));
        Assert.Equal(TransferPlan.RealPath(sub), TransferPlan.RealPath(result.Directory!));
    }

    [Fact]
    public void Reports_the_directory_left_by_cd()
    {
        using var box = new Sandbox();
        box.Dir("sub/deep");
        var (output, result, _) = Shells.Run(OperatingSystem.IsWindows() ? "cd sub/deep; 'ok'" : "cd sub/deep && echo ok", box.Root);
        Assert.Equal("ok\n", Normal(output));
        Assert.Equal(TransferPlan.RealPath(box.PathOf("sub/deep")), TransferPlan.RealPath(result.Directory!));

        var up = Shells.Run("cd ..", box.PathOf("sub/deep")).Result;
        Assert.Equal(TransferPlan.RealPath(box.PathOf("sub")), TransferPlan.RealPath(up.Directory!));

        var exited = Shells.Run("cd sub; exit 7", box.Root).Result;
        Assert.Equal(7, exited.ExitCode);
        Assert.Equal(TransferPlan.RealPath(box.PathOf("sub")), TransferPlan.RealPath(exited.Directory!));
    }

    [Fact]
    public void A_failed_cd_stays_put()
    {
        using var box = new Sandbox();
        var (output, result, _) = Shells.Run("cd nowhere", box.Root);
        Assert.Contains("nowhere", output, StringComparison.Ordinal);
        Assert.NotEqual(0, result.ExitCode);
        Assert.Equal(TransferPlan.RealPath(box.Root), TransferPlan.RealPath(result.Directory!));
    }

    [Fact]
    public void Reports_a_missing_command()
    {
        using var box = new Sandbox();
        var (output, result, _) = Shells.Run("no-such-command-here", box.Root);
        Assert.Contains("no-such-command-here", output, StringComparison.Ordinal);
        Assert.NotEqual(0, result.ExitCode);
    }

    [Fact]
    public void Standard_input_is_empty()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "cat is a POSIX test");
        using var box = new Sandbox();
        var (output, result, elapsed) = Shells.Run("cat; echo done", box.Root);
        Assert.Equal("done\n", output);
        Assert.Equal(0, result.ExitCode);
        Assert.True(elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Delivers_large_and_non_ASCII_output_whole()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX loop");
        using var box = new Sandbox();
        var (output, _, _) = Shells.Run("i=0; while [ $i -lt 30000 ]; do echo 'però € 0123456789'; i=$((i+1)); done", box.Root);
        Assert.Equal(30000 * "però € 0123456789\n".Length, output.Length);
        Assert.DoesNotContain('�', output);
    }

    [Fact]
    public void Terminate_stops_the_whole_command()
    {
        using var box = new Sandbox();
        var command = OperatingSystem.IsWindows()
            ? "'start'; Start-Sleep 30; 'after'"
            : "echo start; sleep 30; echo after; sleep 30";
        var (output, result, elapsed) = Shells.Run(command, box.Root, TimeSpan.FromSeconds(1));
        Assert.Equal("start\n", Normal(output));
        Assert.True(result.WasTerminated);
        Assert.NotEqual(0, result.ExitCode);
        // Not the 30 s of the sleep: stopped, even on a busy machine.
        Assert.True(elapsed < TimeSpan.FromSeconds(20), $"{elapsed}");
    }

    [Fact]
    public void Does_not_wait_for_background_jobs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX job control");
        using var box = new Sandbox();
        var (output, result, elapsed) = Shells.Run("sleep 6 & echo started", box.Root);
        Assert.Equal("started\n", output);
        Assert.Equal(0, result.ExitCode);
        Assert.True(elapsed < TimeSpan.FromSeconds(4));
    }

    [Fact]
    public void A_missing_directory_fails_to_start()
    {
        using var box = new Sandbox();
        var shell = new ShellCommand("true", box.PathOf("gone"), Shells.Bare, loadsUserConfiguration: false);
        Assert.Throws<DirectoryNotFoundException>(shell.Start);
    }
}

public class CommandHistoryTests
{
    [Fact]
    public void Remembers_commands_without_duplicates()
    {
        var history = new CommandHistory(limit: 3);
        history.Add("ls");
        history.Add("  pwd  ");
        history.Add("");
        history.Add("ls");
        Assert.Equal(["pwd", "ls"], history.Entries);
        history.Add("a");
        history.Add("b");
        Assert.Equal(["ls", "a", "b"], history.Entries);
    }

    [Fact]
    public void Walks_back_and_returns_to_the_draft()
    {
        var history = new CommandHistory(["one", "two", "three"]);
        Assert.Null(history.Next());
        Assert.Equal("three", history.Previous("dra"));
        Assert.Equal("two", history.Previous("three"));
        Assert.Equal("one", history.Previous("two"));
        Assert.Null(history.Previous("one"));
        Assert.Equal("two", history.Next());
        Assert.Equal("three", history.Next());
        Assert.Equal("dra", history.Next());
        Assert.Null(history.Next());
    }

    [Fact]
    public void Adding_restarts_browsing()
    {
        var history = new CommandHistory(["one", "two"]);
        history.Previous("");
        history.Previous("");
        history.Add("three");
        Assert.Equal("three", history.Previous("x"));
        Assert.Null(new CommandHistory().Previous("x"));
    }
}
