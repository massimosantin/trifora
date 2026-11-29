using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>
/// Bifora's TESTING.md, 12t. Terminal under the panels, with a real shell of
/// this computer in a pseudo-terminal: its own HOME and ZDOTDIR, so the
/// user's startup files are never read.
/// </summary>
public class TerminalTests
{
    private static MainWindow Open(Bench bench)
    {
        var home = bench.Dir("home");
        bench.Workspace.TerminalEnvironment = new Dictionary<string, string>
        {
            ["HOME"] = home,
            ["ZDOTDIR"] = home,
            ["XDG_CONFIG_HOME"] = Path.Combine(home, ".config"),
            ["HISTFILE"] = Path.Combine(home, ".history"),
        };
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static string Screen(MainWindow window) => window.TerminalPane.CurrentView?.Text ?? "";

    /// <summary>Whether the shell of this computer reports its folder: zsh, bash, fish, PowerShell, cmd.</summary>
    private static bool ReportsFolders(Workspace workspace) =>
        workspace.Shell.Family != ShellFamily.Posix || workspace.Shell.Name is "zsh" or "bash" or "fish";

    private static string Echo(string text) => "echo " + text;

    /// <summary>Waits until the shell of the terminal is up and waits at its prompt.</summary>
    private static Task Ready(Workspace workspace) =>
        Bench.WaitFor(() => workspace.CurrentTerminal is { IsRunning: true } session && (session.IsIdle || !ReportsFolders(workspace)), 20);

    /// <summary>T-01, T-02: a line of the command line runs in the terminal, the panels keep the keyboard, and a cd moves the panel.</summary>
    [AvaloniaFact]
    public async Task The_command_line_types_into_the_terminal_and_a_cd_moves_the_panel()
    {
        using var bench = new Bench(b => b.Dir("left/sub dir"));
        var window = Open(bench);
        var workspace = bench.Workspace;
        window.LeftPane.List.Focus();
        workspace.CommandText = Echo("first-line");
        workspace.RunCommandLine();
        Dispatcher.UIThread.RunJobs();
        Assert.True(workspace.TerminalVisible);
        Assert.True(window.TerminalPane.IsVisible);
        Assert.False(window.OutputPane.IsVisible);
        Assert.Equal("", workspace.CommandText);
        await Bench.WaitFor(() => Screen(window).Contains("first-line\n", StringComparison.Ordinal) || Screen(window).EndsWith("first-line", StringComparison.Ordinal), 20);
        await Bench.WaitFor(() => !workspace.WatchingTerminal, 20);
        Assert.False(workspace.TerminalHasFocus);
        // The line was not shown twice: typed when the shell was at its prompt. (Where the
        // shell redraws its prompt, as PowerShell on GitHub's machines, it may show none.)
        Assert.True(System.Text.RegularExpressions.Regex.Count(Screen(window), "echo first-line") <= 1, Screen(window));
        if (!ReportsFolders(workspace))
        {
            return;
        }
        workspace.CommandText = "cd 'sub dir'";
        workspace.RunCommandLine();
        await Bench.WaitFor(() => Paths.Same(bench.Left.Directory, bench.PathOf("left/sub dir")), 20);
        Assert.Contains(Paths.LastComponent(bench.PathOf("left/sub dir")), window.TerminalPane.Title, StringComparison.Ordinal);

        // T-02, the other way: the panel moves, and the shell at its prompt follows.
        await Ready(workspace);
        bench.Left.Navigate(bench.PathOf("right"));
        await Bench.WaitFor(() => workspace.CurrentTerminal?.Folder is { } folder
            && Paths.Same(TransferPlan.RealPath(folder), TransferPlan.RealPath(bench.PathOf("right"))), 20);
        Assert.Contains("cd ", Screen(window), StringComparison.Ordinal);
        window.Close();
    }

    /// <summary>
    /// Bifora's RemoteTerminalTests: in a container the shell is <c>docker exec -it</c>
    /// in the folder, in a pseudo-terminal of this computer (a stand-in for docker here),
    /// and a shell elsewhere is never known to wait at its prompt.
    /// </summary>
    [AvaloniaFact]
    public async Task A_container_shell_is_docker_exec_in_a_pseudo_terminal()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("The stand-in for docker is a shell script.");
        }
        using var bench = new Bench();
        var tool = bench.File("tools/docker", "#!/bin/sh\necho \"tool: $*\"\nexec /bin/sh\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        var backend = new ContainerShellBackend(tool, "web");
        Assert.Equal("docker exec web", backend.Title("/app"));
        using var session = new TerminalSession(new TerminalPlace(RemoteLocation.Container("web")), backend, action => Dispatcher.UIThread.Post(action));
        await session.StartAsync("/app", 80, 24);
        Assert.True(session.IsRunning);
        var output = new System.Text.StringBuilder();
        var reading = Task.Run(() =>
        {
            var buffer = new byte[4096];
            int read;
            while ((read = session.Connection!.ReaderStream.Read(buffer, 0, buffer.Length)) > 0)
            {
                lock (output)
                {
                    output.Append(System.Text.Encoding.UTF8.GetString(buffer, 0, read));
                }
            }
        });
        await Bench.WaitFor(() =>
        {
            lock (output)
            {
                return output.ToString().Contains("tool: exec -it -w /app web sh -c", StringComparison.Ordinal);
            }
        });
        Assert.False(session.IsIdle);
        session.Close();
        Assert.False(session.IsRunning);
    }

    /// <summary>On Windows cmd.exe, chosen in the settings, reports its folder through its PROMPT and follows the panel too.</summary>
    [AvaloniaFact]
    public async Task Cmd_reports_its_folder_and_follows_the_panel()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("cmd.exe is Windows'.");
        }
        using var bench = new Bench(b => b.Dir("left/sub dir"));
        bench.Workspace.Settings.WindowsShell = "cmd";
        var window = Open(bench);
        var workspace = bench.Workspace;
        workspace.CommandText = "cd \"sub dir\"";
        workspace.RunCommandLine();
        await Bench.WaitFor(() => Paths.Same(bench.Left.Directory, bench.PathOf("left/sub dir")), 20);
        await Ready(workspace);
        bench.Left.Navigate(bench.PathOf("right"));
        await Bench.WaitFor(() => workspace.CurrentTerminal?.Folder is { } folder && Paths.Same(folder, bench.PathOf("right")), 20);
        window.Close();
    }

    /// <summary>T-03: a program that keeps running gets the keyboard and gives it back at the prompt; the panels are read again.</summary>
    [AvaloniaFact]
    public async Task A_running_program_takes_the_keyboard_and_gives_it_back()
    {
        using var bench = new Bench();
        var window = Open(bench);
        var workspace = bench.Workspace;
        if (!ReportsFolders(workspace))
        {
            Assert.Skip("The shell here cannot tell when it waits at its prompt.");
        }
        window.LeftPane.List.Focus();
        workspace.ShowTerminal();
        await Ready(workspace);
        workspace.TerminalFocusRequested += _ => { };
        var file = bench.PathOf("left/made-by-the-shell.txt");
        workspace.CommandText = OperatingSystem.IsWindows()
            ? $"Start-Sleep 2; New-Item -ItemType File '{file}' | Out-Null"
            : $"sleep 2; touch '{file}'";
        workspace.RunCommandLine();
        await Bench.WaitFor(() => workspace.TerminalHasFocus, 10);
        // While it runs, another line stays in the command line.
        workspace.CommandText = Echo("later");
        workspace.RunCommandLine();
        Assert.Equal(Echo("later"), workspace.CommandText);
        await Bench.WaitFor(() => !workspace.WatchingTerminal, 20);
        await Bench.WaitFor(() => !workspace.TerminalHasFocus, 5);
        await Bench.WaitFor(() => Bench.Names(bench.Left).Contains("made-by-the-shell.txt"), 10);
        window.Close();
    }

    /// <summary>T-04: Ctrl+O shows the terminal with the keyboard; Ctrl+O at its prompt goes back; Terminal or Panels moves the keyboard.</summary>
    [AvaloniaFact]
    public async Task The_terminal_keys_show_it_and_move_the_keyboard()
    {
        using var bench = new Bench();
        var window = Open(bench);
        var workspace = bench.Workspace;
        window.LeftPane.List.Focus();
        await workspace.Execute(CommandId.ToggleTerminal);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.TerminalPane.IsVisible);
        await Bench.WaitFor(() => workspace.TerminalHasFocus, 5);
        await Ready(workspace);
        if (ReportsFolders(workspace))
        {
            // Ctrl+O in the terminal, at its prompt: back to the panels, the terminal hidden.
            window.KeyPress(Key.O, RawInputModifiers.Control, PhysicalKey.O, "o");
            await Bench.WaitFor(() => !workspace.TerminalVisible && !workspace.TerminalHasFocus, 5);
            Assert.False(window.TerminalPane.IsVisible);
        }
        else
        {
            await workspace.Execute(CommandId.ToggleTerminal);
        }
        // Terminal or Panels, by its key: the keyboard to the terminal and back, the terminal staying.
        var key = Commands.Info(CommandId.TerminalOrPanels).Gesture!;
        window.KeyPress(key.Key, Raw(key.KeyModifiers), PhysicalKey.O, "o");
        await Bench.WaitFor(() => workspace.TerminalVisible && workspace.TerminalHasFocus, 5);
        window.KeyPress(key.Key, Raw(key.KeyModifiers), PhysicalKey.O, "o");
        await Bench.WaitFor(() => !workspace.TerminalHasFocus, 5);
        Assert.True(workspace.TerminalVisible);
        // Esc in the panels hides it.
        window.LeftPane.List.Focus();
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(workspace.TerminalVisible);
        window.Close();
    }

    /// <summary>T-04, T-09: the whole window, by its key and by the zoom button of the bar, and back.</summary>
    [AvaloniaFact]
    public async Task The_terminal_fills_the_window_and_goes_back()
    {
        using var bench = new Bench();
        var window = Open(bench);
        var workspace = bench.Workspace;
        var key = Commands.Info(CommandId.TerminalFullWindow).Gesture!;
        window.LeftPane.List.Focus();
        window.KeyPress(key.Key, Raw(key.KeyModifiers), key.Key == Key.F11 ? PhysicalKey.F11 : PhysicalKey.O, null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(workspace.TerminalFullWindow);
        Assert.False(window.Panes.IsVisible);
        Assert.Equal("⤡", window.TerminalPane.ZoomButton.Content);
        Assert.True(workspace.IsChecked(CommandId.TerminalFullWindow));
        // The zoom button, from the terminal: the panels come back.
        window.TerminalPane.ZoomButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.False(workspace.TerminalFullWindow);
        Assert.True(window.Panes.IsVisible);
        Assert.True(workspace.TerminalVisible);
        Assert.Equal("⤢", window.TerminalPane.ZoomButton.Content);
        // And back again with the button.
        window.TerminalPane.ZoomButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.Panes.IsVisible);
        // The key works from inside the terminal too.
        await Bench.WaitFor(() => workspace.TerminalHasFocus, 5);
        window.KeyPress(key.Key, Raw(key.KeyModifiers), key.Key == Key.F11 ? PhysicalKey.F11 : PhysicalKey.O, null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(workspace.TerminalFullWindow);
        Assert.True(window.Panes.IsVisible);
        window.Close();
    }

    /// <summary>T-08: the arrow of the bar moves the shell, with what it shows, to a window of its own; another starts here; closing the window ends its shell.</summary>
    [AvaloniaFact]
    public async Task Detach_moves_the_shell_to_a_window_of_its_own()
    {
        using var bench = new Bench();
        var window = Open(bench);
        var workspace = bench.Workspace;
        workspace.CommandText = Echo("detached-shell");
        workspace.RunCommandLine();
        await Bench.WaitFor(() => Screen(window).Contains("detached-shell\n", StringComparison.Ordinal), 20);
        var first = workspace.CurrentTerminal!;
        window.TerminalPane.DetachButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        var detached = Assert.Single(DetachedTerminalWindow.All);
        Assert.Same(first, detached.View.Session);
        Assert.Contains("detached-shell", detached.View.Text, StringComparison.Ordinal);
        Assert.Equal(first.Title, detached.Title);
        // Under the panels, a new shell.
        Assert.NotSame(first, workspace.CurrentTerminal);
        await Bench.WaitFor(() => workspace.CurrentTerminal is { IsRunning: true }, 20);
        Assert.True(first.IsRunning);
        detached.Close();
        Dispatcher.UIThread.RunJobs();
        await Bench.WaitFor(() => !first.IsRunning, 10);
        Assert.Empty(DetachedTerminalWindow.All);
        window.Close();
    }

    /// <summary>T-06: exit ends the shell, which says so; the next line opens a new one.</summary>
    [AvaloniaFact]
    public async Task A_shell_that_ends_says_so_and_the_next_line_opens_another()
    {
        using var bench = new Bench();
        var window = Open(bench);
        var workspace = bench.Workspace;
        workspace.ShowTerminal();
        await Ready(workspace);
        var first = workspace.CurrentTerminal!;
        first.SendLine("exit");
        await Bench.WaitFor(() => !first.IsRunning, 10);
        await Bench.WaitFor(() => Screen(window).Contains(L("Shell terminata: Invio nella riga di comando ne apre un'altra"), StringComparison.Ordinal), 10);
        workspace.CommandText = Echo("second-shell");
        workspace.RunCommandLine();
        await Bench.WaitFor(() => Screen(window).Contains("second-shell\n", StringComparison.Ordinal), 20);
        Assert.NotSame(first, workspace.CurrentTerminal);
        window.Close();
    }

    /// <summary>
    /// T-10, T-07: in the output mode each line runs on its own with its exit
    /// code; Ctrl+O shows the pane the command line writes into and the other
    /// key the other one; the output shown hides the terminal.
    /// </summary>
    [AvaloniaFact]
    public async Task The_command_line_can_run_in_the_output_and_the_keys_swap()
    {
        using var bench = new Bench();
        var window = Open(bench);
        var workspace = bench.Workspace;
        var ctrlO = new KeyGesture(Key.O, KeyModifiers.Control);
        try
        {
            Assert.Equal(ctrlO, Commands.Info(CommandId.ToggleTerminal).Gesture);
            var other = Commands.Info(CommandId.ToggleOutput).Gesture;
            workspace.SetCommandLineMode(CommandLineMode.Output);
            Assert.Equal(ctrlO, Commands.Info(CommandId.ToggleOutput).Gesture);
            Assert.Equal(other, Commands.Info(CommandId.ToggleTerminal).Gesture);
            var finished = 0;
            workspace.CommandFinished += () => finished++;
            workspace.CommandText = OperatingSystem.IsWindows() ? "Write-Output classico; exit 1" : "echo classico; false";
            workspace.RunCommandLine();
            await Bench.WaitFor(() => finished == 1);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.OutputPane.IsVisible);
            Assert.False(workspace.TerminalVisible);
            Assert.Contains("classico", workspace.OutputText(), StringComparison.Ordinal);
            Assert.Contains(L("Codice di uscita %d", 1), workspace.OutputText(), StringComparison.Ordinal);
            // The toolbar's button follows the pane of the command line.
            await workspace.Execute(CommandId.ToggleCommandPane);
            Assert.False(workspace.OutputVisible);
            await workspace.Execute(CommandId.ToggleCommandPane);
            Assert.True(workspace.OutputVisible);
            // The terminal shown hides the output, and the output shown hides the terminal.
            await workspace.Execute(CommandId.ToggleTerminal);
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.TerminalPane.IsVisible);
            Assert.False(window.OutputPane.IsVisible);
            workspace.ShowOutput(true);
            Dispatcher.UIThread.RunJobs();
            Assert.False(workspace.TerminalVisible);
            Assert.True(window.OutputPane.IsVisible);
        }
        finally
        {
            workspace.SetCommandLineMode(CommandLineMode.Terminal);
        }
        Assert.Equal(ctrlO, Commands.Info(CommandId.ToggleTerminal).Gesture);
        Assert.Equal(CommandId.ToggleCommandPane, ToolbarItems.All.First(b => b.Id == "toggleConsole").Command);
        window.Close();
    }

    /// <summary>T-10: Settings → Terminal → Command line chooses where the command line runs, and the keys follow.</summary>
    [AvaloniaFact]
    public void The_settings_page_chooses_where_the_command_line_runs()
    {
        using var bench = new Bench();
        var window = new SettingsWindow(bench.Workspace, () => { });
        window.Show();
        window.ShowPage("terminal");
        Dispatcher.UIThread.RunJobs();
        var choice = window.GetVisualDescendants().OfType<ComboBox>()
            .First(c => c.Items.Cast<object>().Contains(L("Nel terminale integrato")));
        Assert.Equal(0, choice.SelectedIndex);
        try
        {
            choice.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(CommandLineMode.Output, bench.Workspace.Settings.CommandLineMode);
            Assert.Equal(new KeyGesture(Key.O, KeyModifiers.Control), Commands.Info(CommandId.ToggleOutput).Gesture);
            choice.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(CommandLineMode.Terminal, bench.Workspace.Settings.CommandLineMode);
            Assert.Equal(new KeyGesture(Key.O, KeyModifiers.Control), Commands.Info(CommandId.ToggleTerminal).Gesture);
        }
        finally
        {
            bench.Workspace.SetCommandLineMode(CommandLineMode.Terminal);
            window.Close();
        }
    }

    /// <summary>No two commands share a key, whichever pane the command line writes into.</summary>
    [AvaloniaFact]
    public void No_two_commands_share_a_key_in_either_mode()
    {
        foreach (var inTerminal in new[] { false, true })
        {
            Commands.CommandLineInTerminal = inTerminal;
            Commands.Reset();
            foreach (var keys in new Func<CommandInfo, KeyGesture?>[] { c => c.Mac, c => c.Pc })
            {
                var shared = Commands.All.Values.Where(c => keys(c) is not null).GroupBy(c => (keys(c)!.Key, keys(c)!.KeyModifiers))
                    .Where(g => g.Count() > 1).ToList();
                Assert.True(shared.Count == 0, string.Join(", ", shared.Select(g => string.Join("/", g.Select(c => c.Id)))));
            }
        }
        Assert.True(Commands.CommandLineInTerminal);
    }

    /// <summary>T-05: in the terminal the keys go to the program, those of the menus included; Trifora keeps its own.</summary>
    [AvaloniaFact]
    public void The_terminal_takes_every_key_but_the_apps_own()
    {
        Assert.False(TerminalKeys.BelongToApp(Key.F5, KeyModifiers.None));
        Assert.False(TerminalKeys.BelongToApp(Key.C, KeyModifiers.Control));
        Assert.False(TerminalKeys.BelongToApp(Key.Escape, KeyModifiers.None));
        Assert.False(TerminalKeys.BelongToApp(Key.O, KeyModifiers.Control));
        Assert.False(TerminalKeys.BelongToApp(Key.R, KeyModifiers.Control));
        foreach (var id in new[] { CommandId.TerminalOrPanels, CommandId.TerminalFullWindow, CommandId.DetachTerminal, CommandId.ToggleOutput })
        {
            var gesture = Commands.Info(id).Gesture!;
            Assert.True(TerminalKeys.BelongToApp(gesture.Key, gesture.KeyModifiers), id.ToString());
        }
        if (OperatingSystem.IsMacOS())
        {
            Assert.True(TerminalKeys.BelongToApp(Key.T, KeyModifiers.Meta));
            Assert.True(TerminalKeys.BelongToApp(Key.C, KeyModifiers.Meta));
            // Option is not Meta: Option+5 on an Italian keyboard types "[".
            Assert.Equal("[", TerminalKeys.OptionText(Key.D5, KeyModifiers.Alt, "["));
            Assert.Null(TerminalKeys.OptionText(Key.E, KeyModifiers.Alt, ""));
            Assert.Null(TerminalKeys.OptionText(Key.Left, KeyModifiers.Alt, null));
        }
        else
        {
            Assert.True(TerminalKeys.BelongToApp(Key.T, KeyModifiers.Control | KeyModifiers.Shift));
            Assert.False(TerminalKeys.BelongToApp(Key.C, KeyModifiers.Control | KeyModifiers.Shift));
            Assert.False(TerminalKeys.BelongToApp(Key.V, KeyModifiers.Control | KeyModifiers.Shift));
            Assert.Null(TerminalKeys.OptionText(Key.D5, KeyModifiers.Alt, "["));
        }
    }

    /// <summary>Esc on the empty command line hides the terminal, as it hides the output.</summary>
    [AvaloniaFact]
    public void Esc_on_the_empty_command_line_hides_the_terminal()
    {
        using var bench = new Bench();
        var window = Open(bench);
        bench.Workspace.ShowTerminal();
        Dispatcher.UIThread.RunJobs();
        window.CommandLinePane.Box.Focus();
        window.CommandLinePane.Box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        Dispatcher.UIThread.RunJobs();
        Assert.False(bench.Workspace.TerminalVisible);
        Assert.False(window.TerminalPane.IsVisible);
        window.Close();
    }

    private static RawInputModifiers Raw(KeyModifiers modifiers) =>
        (modifiers.HasFlag(KeyModifiers.Control) ? RawInputModifiers.Control : 0)
        | (modifiers.HasFlag(KeyModifiers.Alt) ? RawInputModifiers.Alt : 0)
        | (modifiers.HasFlag(KeyModifiers.Shift) ? RawInputModifiers.Shift : 0)
        | (modifiers.HasFlag(KeyModifiers.Meta) ? RawInputModifiers.Meta : 0);
}
