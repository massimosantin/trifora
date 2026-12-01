using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Starts nothing: remembers what it was asked to start.</summary>
internal sealed class FakeLauncher : IProgramLauncher
{
    public List<ProgramStart> Started { get; } = [];
    public List<string> EditedWithSystem { get; } = [];

    public void Start(ProgramStart start)
    {
        Started.Add(start);
    }

    public void EditWithSystem(string path) => EditedWithSystem.Add(path);
}

internal static class Wave3
{
    /// <summary>A workspace that starts nothing and keeps the user's commands in the folder of the test.</summary>
    public static FakeLauncher Prepare(Bench bench)
    {
        var launcher = new FakeLauncher();
        bench.Workspace.Launcher = launcher;
        bench.Workspace.UserCommandsFile = bench.PathOf("settings/commands.json");
        return launcher;
    }

    /// <summary>A Linux computer with these programs in /fake/bin, whatever the system the tests run on.</summary>
    public static ProgramLocator Linux(params string[] programs) =>
        new(HostSystem.Linux, "/fake/bin", _ => null, path => programs.Any(p => "/fake/bin/" + p == path), _ => false, _ => [], "/home/me");

    public static string Output(Workspace workspace) => workspace.OutputText();

    public static async Task Settle(Func<bool>? until = null)
    {
        for (var i = 0; i < 300; i++)
        {
            Dispatcher.UIThread.RunJobs();
            if (until?.Invoke() ?? i > 5)
            {
                return;
            }
            await Task.Delay(20);
        }
        throw new TimeoutException("The condition did not come true in time.");
    }
}

/// <summary>Bifora's 12p (project commands): J-01, J-02, J-03, J-05.</summary>
public class ProjectCommandsTests
{
    [AvaloniaFact]
    public void The_menu_lists_the_commands_of_the_folder_then_those_above()
    {
        using var bench = new Bench(b =>
        {
            b.Dir("left/bfproj/.git");
            b.File("left/bfproj/Makefile", "hello: ## Say hello\n\t@echo hello\nfail:\n\t@exit 3\n");
            b.File("left/bfproj/web/package.json", """{"scripts":{"greet":"echo greet","build":"echo build"}}""");
            b.File("left/bfproj/web/package-lock.json", "{}");
            b.Dir("left/bfproj/web/src");
        });
        Wave3.Prepare(bench);
        bench.Left.Navigate(bench.PathOf("left/bfproj/web/src"));
        var items = bench.Workspace.MenuItems(DynamicMenu.ProjectCommands);
        var headers = items.Where(i => i.IsHeader).Select(i => i.Title).ToList();
        Assert.Equal(["package.json · npm — web/", "Makefile — bfproj/"], headers);
        var runs = items.Where(i => i.Run is not null).ToList();
        Assert.Equal(["greet", "build", "hello", "fail"], runs.Select(r => r.Title));
        Assert.Equal("npm run greet\necho greet", runs[0].Tip);
        Assert.Equal("make hello\nSay hello", runs[2].Tip);
        // Each group can also be run in the terminal.
        var terminal = items.Where(i => i.Items is not null).ToList();
        Assert.Equal(2, terminal.Count);
        Assert.Equal(2, terminal[0].Items!.Count);

        bench.Left.Navigate(bench.PathOf("right"));
        Assert.Equal(L("Nessun file di progetto qui"), Assert.Single(bench.Workspace.MenuItems(DynamicMenu.ProjectCommands)).Title);
    }

    [AvaloniaFact]
    public async Task A_command_runs_in_the_folder_of_its_project_and_the_panel_stays()
    {
        using var bench = new Bench(b => b.Dir("left/project/src"));
        Wave3.Prepare(bench);
        var workspace = bench.Workspace;
        var finished = 0;
        workspace.CommandFinished += () => finished++;
        bench.Left.Navigate(bench.PathOf("left/project/src"));
        Assert.False(workspace.CanExecute(CommandId.RepeatProjectCommand));

        var hello = new ProjectCommand("hello", "echo hello-from-project", bench.PathOf("left/project"));
        workspace.RunProjectCommand(hello);
        await Bench.WaitFor(() => finished == 1);
        Assert.Contains("hello-from-project", Wave3.Output(workspace), StringComparison.Ordinal);
        Assert.Equal(bench.PathOf("left/project/src"), bench.Left.Directory);
        Assert.Contains("echo hello-from-project", workspace.History.Entries);

        // Ctrl+Cmd+R runs it again; a failing one shows its exit code.
        Assert.True(workspace.CanExecute(CommandId.RepeatProjectCommand));
        await workspace.Execute(CommandId.RepeatProjectCommand);
        await Bench.WaitFor(() => finished == 2);
        Assert.Equal(2, workspace.Output.Count(p => p.Kind == OutputKind.Text && p.Text.Contains("hello-from-project", StringComparison.Ordinal)));
        workspace.RunProjectCommand(new ProjectCommand("fail", "exit 3", bench.PathOf("left/project")));
        await Bench.WaitFor(() => finished == 3);
        Assert.Contains(L("Codice di uscita %d", 3), Wave3.Output(workspace), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void In_the_terminal_a_project_command_opens_in_the_folder_of_its_project()
    {
        using var bench = new Bench(b => b.Dir("left/project"));
        var launcher = Wave3.Prepare(bench);
        bench.Workspace.Locator = Wave3.Linux("konsole");
        bench.Workspace.RunProjectCommandInTerminal(new ProjectCommand("hello", "echo hi", bench.PathOf("left/project")));
        var start = Assert.Single(launcher.Started);
        Assert.Equal("/fake/bin/konsole", start.Program);
        Assert.Equal(["--workdir", bench.PathOf("left/project"), "-e"], start.Arguments.Take(3));
        var script = start.Arguments[3];
        Assert.Contains("echo hi", File.ReadAllText(script), StringComparison.Ordinal);
        File.Delete(script);
        Assert.Equal("echo hi", bench.Workspace.LastProjectCommand?.Command);
    }
}

/// <summary>Bifora's 12q (your own commands): U-01 – U-06.</summary>
public class UserCommandsTests
{
    private static Bench Setup(out FakeLauncher launcher)
    {
        var bench = new Bench(b =>
        {
            b.File("left/a.txt");
            b.File("left/b c.txt");
            b.Dir("left/other");
        });
        launcher = Wave3.Prepare(bench);
        bench.Right.Navigate(bench.PathOf("left/other"));
        bench.Workspace.SetUserCommands(
        [
            new UserCommand("Echo", "echo files: {files}; echo other: {other}"),
            new UserCommand("Touch", "cd {dir}; echo x > made-by-trifora.txt", UserCommandMode.Background),
            new UserCommand("Ask", "echo {ask:Word} {name}", AsksFirst: true),
            new UserCommand("Bad", "ls {fiels}"),
            new UserCommand("Fail", "exit 1", UserCommandMode.Background),
        ]);
        return bench;
    }

    /// <summary>Bifora bc73d27: the user's commands still running in the background end with Trifora, with what they started.</summary>
    [AvaloniaFact]
    public async Task Background_commands_end_when_Trifora_closes()
    {
        var bench = new Bench();
        // Outside the bench, which goes when it is disposed.
        var outside = Directory.CreateTempSubdirectory("TriforaLate-").FullName;
        var late = Path.Combine(outside, "late.txt");
        var line = OperatingSystem.IsWindows()
            ? $"Start-Sleep 3; 'late' | Out-File '{late}'"
            : $"sleep 3; echo late > '{late}'";
        bench.Workspace.SetUserCommands([new UserCommand("Late", line, UserCommandMode.Background)]);
        await bench.Workspace.RunUserCommand(0);
        await Bench.WaitFor(() => bench.Workspace.BackgroundCommandCount == 1);
        bench.Dispose();
        Assert.Equal(0, bench.Workspace.BackgroundCommandCount);
        await Task.Delay(TimeSpan.FromSeconds(5));
        Assert.False(File.Exists(late));
        Directory.Delete(outside, recursive: true);
    }

    [AvaloniaFact]
    public void The_menu_lists_them_with_their_keys_and_edits_them()
    {
        using var bench = Setup(out _);
        var items = bench.Workspace.MenuItems(DynamicMenu.UserCommands);
        Assert.Equal(["Echo", "Touch", "Ask", "Bad", "Fail", "", L("Modifica i comandi…")], items.Select(i => i.Title));
        Assert.Equal(Commands.Info(CommandId.UserCommand1).Gesture, items[0].Gesture);
        Assert.Equal(OperatingSystem.IsMacOS() ? KeyModifiers.Control | KeyModifiers.Alt : KeyModifiers.Alt | KeyModifiers.Shift, items[4].Gesture?.KeyModifiers);
        Assert.Equal(Key.D5, items[4].Gesture?.Key);
        Assert.Equal(OperatingSystem.IsMacOS() ? "⌃⌥5" : "Alt+" + L("Maiusc") + "+5", Commands.Describe(items[4].Gesture!));
        Assert.EndsWith("1…9", SettingsWindow.UserCommandKeysText(), StringComparison.Ordinal);
        Assert.True(bench.Workspace.CanExecute(CommandId.UserCommand5));
        Assert.False(bench.Workspace.CanExecute(CommandId.UserCommand6));
        var asked = new List<UiRequest>();
        bench.Workspace.Requested += asked.Add;
        _ = items[^1].Run!();
        Assert.Equal([UiRequest.EditUserCommands], asked);
        // The list is kept as Bifora's JSON.
        Assert.Contains("\"mode\": \"background\"", File.ReadAllText(bench.Workspace.UserCommandsFile), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_marked_files_and_the_other_panel_fill_the_command_in_the_output_pane()
    {
        using var bench = Setup(out _);
        var finished = 0;
        bench.Workspace.CommandFinished += () => finished++;
        bench.Left.SetMarks(["a.txt", "b c.txt"]);
        await bench.Workspace.Execute(CommandId.UserCommand1);
        await Bench.WaitFor(() => finished == 1);
        var output = Wave3.Output(bench.Workspace);
        var quote = (string text) => ShellQuote.For(bench.Workspace.Shell.Family, text);
        Assert.Contains($"echo files: {quote(bench.PathOf("left/a.txt"))} {quote(bench.PathOf("left/b c.txt"))}; echo other: {quote(bench.PathOf("left/other"))}", output, StringComparison.Ordinal);
        // PowerShell's echo writes each word on a line of its own.
        var words = string.Join(' ', output.Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("other: " + bench.PathOf("left/other"), words, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_command_in_the_background_shows_only_that_it_is_done()
    {
        using var bench = Setup(out _);
        var done = 0;
        bench.Workspace.BackgroundCommandFinished += () => done++;
        await bench.Workspace.Execute(CommandId.UserCommand2);
        Assert.Equal(L("«%@» in esecuzione…", "Touch"), bench.Workspace.LastNotice);
        await Bench.WaitFor(() => done == 1);
        Assert.Equal(L("«%@» eseguito", "Touch"), bench.Workspace.LastNotice);
        Assert.True(File.Exists(bench.PathOf("left/made-by-trifora.txt")));
        Assert.False(bench.Workspace.OutputVisible);
        await Bench.WaitFor(() => Bench.Names(bench.Left).Contains("made-by-trifora.txt"));
    }

    [AvaloniaFact]
    public async Task A_question_is_asked_and_the_command_confirmed_before_it_runs()
    {
        using var bench = Setup(out _);
        var finished = 0;
        bench.Workspace.CommandFinished += () => finished++;
        bench.Left.SetCursor("a.txt");
        // Cancelled at the question, then at the confirmation: nothing runs.
        await bench.Workspace.Execute(CommandId.UserCommand3);
        bench.Dialogs.Texts.Enqueue("hello");
        bench.Dialogs.Confirmations.Enqueue(false);
        await bench.Workspace.Execute(CommandId.UserCommand3);
        Assert.False(bench.Workspace.CommandRunning);
        Assert.Empty(bench.Workspace.Output);

        bench.Dialogs.Texts.Enqueue("hello");
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.UserCommand3);
        Assert.Contains("Ask|Word|", bench.Dialogs.Asked);
        Assert.Contains(L("Eseguire «%@»?", "Ask"), bench.Dialogs.Asked);
        await Bench.WaitFor(() => finished == 1);
        Assert.Contains("hello a.txt", Wave3.Output(bench.Workspace), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_wrong_placeholder_and_a_failure_are_told()
    {
        using var bench = Setup(out _);
        await bench.Workspace.Execute(CommandId.UserCommand4);
        Assert.Contains(L("Impossibile eseguire «%@»", "Bad"), bench.Dialogs.Told);

        var done = 0;
        bench.Workspace.BackgroundCommandFinished += () => done++;
        await bench.Workspace.Execute(CommandId.UserCommand5);
        await Bench.WaitFor(() => done == 1);
        var failed = L("«%@» non è riuscito (codice %d)", "Fail", 1);
        Assert.Equal(failed, bench.Workspace.LastNotice);
        await Bench.WaitFor(() => bench.Dialogs.Told.Contains(failed));
    }

    [AvaloniaFact]
    public void The_settings_page_shows_the_commands()
    {
        using var bench = Setup(out _);
        var window = new SettingsWindow(bench.Workspace, () => { });
        window.Show();
        window.ShowPage("commands");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("commands", bench.Workspace.Settings.SettingsPage);
        window.ShowPage("developers");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("developers", bench.Workspace.Settings.SettingsPage);
        window.Close();
    }
}

/// <summary>Bifora's 12f (editor): E-02 – E-04, E-06; and the terminal of the settings (P-10, P-13).</summary>
public class EditorAndTerminalTests
{
    [AvaloniaFact]
    public async Task F4_opens_the_marked_files_in_the_chosen_editor_or_the_system_one()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/a.txt");
            b.File("left/b.txt");
            b.File("left/c.txt");
            b.File("tools/writer");
        });
        var launcher = Wave3.Prepare(bench);
        bench.Left.SetCursor("a.txt");
        await bench.Workspace.Execute(CommandId.Edit);
        Assert.Equal([bench.PathOf("left/a.txt")], launcher.EditedWithSystem);

        // Another application: it gets the files, all together, without lines.
        bench.Workspace.Settings.Editor = bench.PathOf("tools/writer");
        bench.Workspace.Locator = ProgramLocator.ForThisComputer();
        bench.Left.SetMarks(["a.txt", "b.txt", "c.txt"]);
        await bench.Workspace.Execute(CommandId.Edit);
        var start = Assert.Single(launcher.Started);
        Assert.Equal(3, start.Arguments.Count(a => a.EndsWith(".txt", StringComparison.Ordinal)));
    }

    [AvaloniaFact]
    public async Task The_viewer_opens_the_editor_at_the_line_it_is_at()
    {
        using var bench = new Bench(b => b.File("left/code.swift", string.Join('\n', Enumerable.Range(1, 80).Select(i => $"let v{i} = {i}"))));
        var launcher = Wave3.Prepare(bench);
        bench.Workspace.Settings.Editor = "vscode";
        bench.Workspace.Locator = Wave3.Linux("code");
        var path = bench.PathOf("left/code.swift");
        var viewer = ViewerWindow.Show(bench.Workspace, null, new ViewRequest(path, path, 42));
        await Wave3.Settle(() => viewer.CurrentLine() == 42);
        viewer.KeyPress(Key.F4, RawInputModifiers.None, PhysicalKey.F4, null);
        Assert.Equal(new ProgramStart("/fake/bin/code", ["-g", path + ":42"]), Assert.Single(launcher.Started));
        viewer.Close();
    }

    [AvaloniaFact]
    public async Task Alt_F4_opens_a_folder_as_a_project()
    {
        using var bench = new Bench(b =>
        {
            b.Dir("left/repo/.git");
            b.Dir("left/repo/src");
            b.Dir("left/repo/docs");
        });
        var launcher = Wave3.Prepare(bench);
        await bench.Workspace.Execute(CommandId.OpenFolderInEditor);
        Assert.Contains(L("Nessun editor scelto"), bench.Dialogs.Told);

        bench.Workspace.Settings.Editor = "zed";
        bench.Workspace.Locator = Wave3.Linux("zed");
        bench.Left.Navigate(bench.PathOf("left/repo"));
        bench.Left.SetCursor("src");
        await bench.Workspace.Execute(CommandId.OpenFolderInEditor);
        bench.Left.Navigate(bench.PathOf("left/repo/docs"));
        await bench.Workspace.Execute(CommandId.OpenFolderInEditor);
        Assert.Equal([bench.PathOf("left/repo/src"), bench.PathOf("left/repo")], launcher.Started.Select(s => s.Arguments.Single()));
    }

    [AvaloniaFact]
    public async Task Open_terminal_here_uses_the_terminal_of_the_settings_or_the_systems_own()
    {
        using var bench = new Bench();
        var launcher = Wave3.Prepare(bench);
        bench.Workspace.Locator = Wave3.Linux("gnome-terminal", "kitty");
        await bench.Workspace.Execute(CommandId.OpenTerminalHere);
        bench.Workspace.Settings.Terminal = "kitty";
        await bench.Workspace.Execute(CommandId.OpenTerminalHere);
        // One that is not installed: the system's own is used.
        bench.Workspace.Settings.Terminal = "dev.example.missing";
        await bench.Workspace.Execute(CommandId.OpenTerminalHere);
        Assert.Equal(["/fake/bin/gnome-terminal", "/fake/bin/kitty", "/fake/bin/gnome-terminal"], launcher.Started.Select(s => s.Program));
        foreach (var script in launcher.Started.Select(s => s.Arguments[^1]))
        {
            Assert.Contains("cd -- " + ShellQuote.Posix(bench.PathOf("left")), File.ReadAllText(script), StringComparison.Ordinal);
            File.Delete(script);
        }

        bench.Workspace.Locator = Wave3.Linux();
        await bench.Workspace.Execute(CommandId.OpenTerminalHere);
        Assert.Contains(L("Nessun terminale trovato."), bench.Dialogs.Errors);
    }
}

/// <summary>Bifora's 12m (secrets): Z-03 for packing, Z-05.</summary>
public class SecretsWarningTests
{
    [AvaloniaFact]
    public async Task Packing_a_secret_asks_first()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/server.pem", "-----BEGIN PRIVATE KEY-----");
            b.File("left/main.swift", "print(1)");
        });
        Wave3.Prepare(bench);
        bench.Left.SetMarks(["server.pem", "main.swift"]);
        // Cancel stops there.
        await bench.Workspace.Execute(CommandId.Pack);
        Assert.Contains(bench.Dialogs.Asked, a => a.StartsWith("choose:" + L("«%@» potrebbe contenere segreti", "server.pem"), StringComparison.Ordinal)
            && a.Contains("server.pem — " + L("chiave o certificato"), StringComparison.Ordinal));
        Assert.DoesNotContain(bench.Dialogs.Asked, a => a.StartsWith(L("Comprimi") + "|", StringComparison.Ordinal));
        // Go On Anyway goes on.
        bench.Dialogs.Choices.Enqueue(1);
        await bench.Workspace.Execute(CommandId.Pack);
        Assert.Contains(bench.Dialogs.Asked, a => a.StartsWith(L("Comprimi") + "|", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Without_the_protection_there_is_no_question()
    {
        using var bench = new Bench(b => b.File("left/server.pem", "-----BEGIN PRIVATE KEY-----"));
        Wave3.Prepare(bench);
        bench.Workspace.Settings.ProtectsSecrets = false;
        bench.Left.SetCursor("server.pem");
        await bench.Workspace.Execute(CommandId.Pack);
        Assert.DoesNotContain(bench.Dialogs.Asked, a => a.StartsWith("choose:", StringComparison.Ordinal));
        Assert.Contains(bench.Dialogs.Asked, a => a.StartsWith(L("Comprimi") + "|", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Secret_files_can_be_left_out()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/.env", "TOKEN=1");
            b.File("left/config.swift", "let key = \"AKIAIOSFODNN7EXAMPLE\"");
            b.File("left/main.swift", "print(1)");
        });
        string[] files = [bench.PathOf("left/.env"), bench.PathOf("left/config.swift"), bench.PathOf("left/main.swift")];
        bench.Dialogs.Choices.Enqueue(0);
        var (choice, found) = await bench.Workspace.AskAboutSecrets(files, "copiarli come contesto", offersExclude: true);
        Assert.Equal(SecretsChoice.Exclude, choice);
        Assert.Equal([".env", "config.swift"], found.Select(f => Path.GetFileName(f.Path)).Order(StringComparer.Ordinal));
        Assert.Contains(bench.Dialogs.Asked, a => a.StartsWith("choose:" + L("%@ file potrebbero contenere segreti", "2"), StringComparison.Ordinal));
    }
}

/// <summary>Bifora's 12j (Go to File): J-01, J-02.</summary>
public class GoToFileTests
{
    [AvaloniaFact]
    public async Task A_few_letters_find_the_file_and_return_takes_the_panel_there()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/Sources/Bifora/PanelViewController.swift");
            b.File("left/Sources/Bifora/ChecksumWindow.swift");
            b.File("left/Sources/Bifora/PanelViews.swift");
            b.File("left/docs/manual.md");
        });
        Wave3.Prepare(bench);
        bench.Left.Navigate(bench.PathOf("left/docs"));
        bench.Left.Navigate(bench.PathOf("left"));
        var shown = new List<UiRequest>();
        bench.Workspace.Requested += shown.Add;
        await bench.Workspace.Execute(CommandId.GoToFile);
        Assert.Contains(UiRequest.GoToFile, shown);
        var session = bench.Workspace.GoToFileSession!;
        await session.Load();
        Assert.Equal(4, session.Files.Count);
        Assert.StartsWith(L("%@ file in %@", "4", ""), session.Status, StringComparison.Ordinal);

        await session.Filter("pvc");
        var first = session.Results[0];
        Assert.Equal(Path.Combine("Sources", "Bifora", "PanelViewController.swift"), first.Path);
        Assert.Equal(3, first.Positions.Count);

        await session.Filter("ckwin");
        session.Choose(GoToFileTarget.Panel);
        Assert.Equal(bench.PathOf("left/Sources/Bifora"), bench.Left.Directory);
        Assert.Equal("ChecksumWindow.swift", bench.Left.CursorItem?.Name);
    }

    [AvaloniaFact]
    public async Task The_window_lists_the_matches_and_keys_choose_where_the_file_goes()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/src/main.c");
            b.File("left/src/util.c");
        });
        var launcher = Wave3.Prepare(bench);
        bench.Workspace.Settings.Editor = "kate";
        bench.Workspace.Locator = Wave3.Linux("kate");
        await bench.Workspace.Execute(CommandId.GoToFile);
        var window = new GoToFileWindow(bench.Workspace.GoToFileSession!);
        window.Show();
        await Wave3.Settle(() => window.Rows.Count == 2);
        window.KeyTextInput("util");
        await Wave3.Settle(() => window.Rows.Count == 1);
        Assert.Equal(Path.Combine("src", "util.c"), window.Rows[0]);
        window.KeyPress(Key.Enter, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new ProgramStart("/fake/bin/kate", [bench.PathOf("left/src/util.c")]), Assert.Single(launcher.Started));
        Assert.False(window.IsVisible);
    }
}

/// <summary>Bifora's 12s H-02: no two commands share a key, the new ones included.</summary>
public class ShortcutTests
{
    [AvaloniaFact]
    public void No_two_commands_share_a_key()
    {
        // The keys of macOS and those of Windows and Linux, whatever the system the tests run on.
        foreach (var keys in new Func<CommandInfo, KeyGesture?>[] { c => c.Mac, c => c.Pc })
        {
            var taken = Commands.All.Values.Where(c => keys(c) is not null)
                .GroupBy(c => (keys(c)!.Key, keys(c)!.KeyModifiers))
                .Where(g => g.Count() > 1)
                .Select(g => string.Join(", ", g.Select(c => c.Id)))
                .ToList();
            Assert.True(taken.Count == 0, "Shared keys: " + string.Join(" | ", taken));
        }
        Assert.Equal(CommandId.GoToFile, OperatingSystem.IsMacOS()
            ? Commands.ForGesture(Key.P, KeyModifiers.Meta)
            : Commands.ForGesture(Key.P, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(CommandId.UserCommand3, OperatingSystem.IsMacOS()
            ? Commands.ForGesture(Key.D3, KeyModifiers.Control | KeyModifiers.Alt)
            : Commands.ForGesture(Key.D3, KeyModifiers.Alt | KeyModifiers.Shift));
    }
}
