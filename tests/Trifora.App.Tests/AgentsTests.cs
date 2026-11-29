using System.Diagnostics;
using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using Trifora.Platform;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>The system's platform, but the terminals it would open are only noted.</summary>
internal sealed class TerminalRecorder : IPlatform
{
    private readonly IPlatform _real = CurrentPlatform.Instance;

    public List<(string Folder, string? Command)> Opened { get; } = [];

    public PlatformKind Kind => _real.Kind;
    public ShellInfo Shell => _real.Shell;
    public string FileManagerName => _real.FileManagerName;
    public void MoveToTrash(string path) => _real.MoveToTrash(path);
    public void Open(string path) => _real.Open(path);
    public void Edit(string path) => _real.Edit(path);
    public void Reveal(string path) => _real.Reveal(path);
    public void OpenTerminal(string folder, string? command) => Opened.Add((folder, command));
    public IReadOnlyList<Place> Volumes() => _real.Volumes();
    public IReadOnlyList<Place> Favourites() => _real.Favourites();
    public void Beep() => _real.Beep();
}

/// <summary>Bifora's 12o (Agents, MCP) and 12r (the bifora command): the tools on the panels, the server, the command.</summary>
public class McpToolsTests
{
    private static Bench Make() => new(b =>
    {
        b.File("left/src/a.swift", "let a = 1\nlet b = 2\n");
        b.File("left/src/b.swift", "let a = 1\nlet b = 3\n");
        b.File("left/other/d.txt", "d");
    });

    private static McpToolResult Tool(Bench bench, string name, string arguments = "{}") =>
        bench.Workspace.RunAgentTool(name, (JsonObject)JsonNode.Parse(arguments)!);

    private static string Args(params (string Key, object Value)[] pairs)
    {
        var json = new JsonObject();
        foreach (var (key, value) in pairs)
        {
            json[key] = value switch
            {
                string text => text,
                int number => number,
                string[] list => new JsonArray([.. list.Select(p => (JsonNode)p)]),
                _ => throw new ArgumentException(key),
            };
        }
        return json.ToJsonString();
    }

    [AvaloniaFact]
    public void P03_selection_then_show_path_then_selection()
    {
        using var bench = Make();
        var forward = 0;
        bench.Workspace.ForwardRequested += () => forward++;
        Assert.Equal("Nothing is selected in the left panel of Trifora.", Tool(bench, "get_selection").Text);

        var shown = Tool(bench, "show_path", Args(("path", bench.PathOf("left/src/a.swift"))));
        Assert.False(shown.IsError);
        Assert.Equal(bench.PathOf("left/src"), bench.Left.Directory);
        Assert.Equal("a.swift", bench.Left.CursorItem?.Name);
        Assert.Equal(1, forward);
        Assert.Equal(bench.PathOf("left/src/a.swift"), Tool(bench, "get_selection", Args(("panel", "active"))).Text);
        Assert.True(Tool(bench, "get_selection", Args(("panel", "middle"))).IsError);
    }

    [AvaloniaFact]
    public void P04_mark_files_of_one_folder()
    {
        using var bench = Make();
        var marked = Tool(bench, "mark_files", Args(("paths", new[] { bench.PathOf("left/src/a.swift"), bench.PathOf("left/src/b.swift") }), ("panel", "right")));
        Assert.False(marked.IsError, marked.Text);
        Assert.Equal(bench.PathOf("left/src"), bench.Right.Directory);
        Assert.Equal(["a.swift", "b.swift"], bench.Right.Marked.Order(StringComparer.Ordinal));
        Assert.Equal(bench.PathOf("left/src/a.swift") + "\n" + bench.PathOf("left/src/b.swift"), Tool(bench, "get_selection", Args(("panel", "right"))).Text);
        Assert.Equal(Side.Left, bench.Workspace.ActiveSide);

        var apart = Tool(bench, "mark_files", Args(("paths", new[] { bench.PathOf("left/src/a.swift"), bench.PathOf("left/other/d.txt") })));
        Assert.True(apart.IsError);
        Assert.Contains("one folder", apart.Text, StringComparison.Ordinal);
        Assert.True(Tool(bench, "mark_files", Args(("paths", new[] { bench.PathOf("left/src/none.swift") }))).IsError);
    }

    [AvaloniaFact]
    public void P05_show_files_of_several_folders()
    {
        using var bench = Make();
        var listed = Tool(bench, "show_files", Args(("paths", new[]
        {
            bench.PathOf("left/src/a.swift"), bench.PathOf("left/src/b.swift"), bench.PathOf("left/other/d.txt"), bench.PathOf("left/gone.txt"),
        })));
        Assert.False(listed.IsError);
        Assert.Contains("Listed 3 file(s) under " + bench.PathOf("left"), listed.Text, StringComparison.Ordinal);
        Assert.Contains("1 path(s) did not exist", listed.Text, StringComparison.Ordinal);
        Assert.True(bench.Left.InResults);
        Assert.Equal(bench.PathOf("left"), bench.Left.Directory);
        Assert.Equal(3, bench.Left.Items.Count(i => !i.IsParentEntry));
        Assert.True(Tool(bench, "show_files", Args(("paths", new[] { bench.PathOf("left/gone.txt") }))).IsError);
    }

    [AvaloniaFact]
    public void P06_view_at_a_line_and_compare()
    {
        using var bench = Make();
        var views = new List<ViewRequest>();
        var comparisons = new List<CompareRequest>();
        bench.Workspace.ViewRequested += views.Add;
        bench.Workspace.CompareRequested += comparisons.Add;
        Assert.False(Tool(bench, "view_file", Args(("path", bench.PathOf("left/src/a.swift")), ("line", 2))).IsError);
        Assert.Equal(new ViewRequest(bench.PathOf("left/src/a.swift"), bench.PathOf("left/src/a.swift"), 2), Assert.Single(views));
        Assert.False(Tool(bench, "compare_files", Args(("left", bench.PathOf("left/src/a.swift")), ("right", bench.PathOf("left/src/b.swift")))).IsError);
        Assert.Equal(bench.PathOf("left/src/b.swift"), Assert.Single(comparisons).Right);
        Assert.True(Tool(bench, "view_file", Args(("path", bench.PathOf("left/src")))).IsError);
        Assert.True(Tool(bench, "compare_files", Args(("left", "a.swift"), ("right", "b.swift"))).IsError);
    }

    [AvaloniaFact]
    public void P07_relative_paths_are_refused_and_the_state_is_JSON()
    {
        using var bench = Make();
        var relative = Tool(bench, "show_path", Args(("path", "src/a.swift")));
        Assert.True(relative.IsError);
        Assert.Contains("absolute", relative.Text, StringComparison.Ordinal);

        Tool(bench, "show_path", Args(("path", bench.PathOf("left/src/a.swift"))));
        bench.Right.Navigate(bench.PathOf("left/src"));
        bench.Right.SetMarks(["b.swift"]);
        var state = (JsonObject)JsonNode.Parse(Tool(bench, "get_state").Text)!;
        Assert.Equal("left", (string?)state["active"]);
        Assert.Equal(bench.PathOf("left/src"), (string?)state["left"]!["location"]);
        Assert.Equal("folder", (string?)state["left"]!["kind"]);
        Assert.Equal(bench.PathOf("left/src/a.swift"), (string?)state["left"]!["cursor"]);
        Assert.Equal(2, (int)state["left"]!["items"]!);
        Assert.Equal([bench.PathOf("left/src/b.swift")], state["right"]!["marked"]!.AsArray().Select(m => (string)m!));
    }

    [AvaloniaFact]
    public async Task The_server_answers_through_its_socket_while_agents_are_allowed()
    {
        using var bench = Make();
        var path = SocketPath();
        try
        {
            using var service = new McpService(bench.Workspace, path);
            service.Update();
            Assert.False(service.IsListening);
            bench.Workspace.SetAcceptsAgents(true);
            Assert.True(service.IsListening);
            Assert.True(AppSettings.Load().AcceptsAgents);

            bench.Left.SetMarks(["src"]);
            var call = Task.Run(() => McpSocket.Call("get_selection", [], path));
            await Bench.WaitFor(() => call.IsCompleted);
            Assert.Equal(bench.PathOf("left/src"), (await call).Text);

            bench.Workspace.SetAcceptsAgents(false);
            Assert.False(service.IsListening);
            Assert.Throws<McpSocketException>(() => McpSocket.Call("get_state", [], path));
        }
        finally
        {
            bench.Workspace.Settings.AcceptsAgents = false;
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    internal static string SocketPath(string name = "socket") => OperatingSystem.IsWindows()
        ? Path.Combine(Path.GetTempPath(), "trifora-test-" + Guid.NewGuid().ToString("N")[..8], name)
        : $"/tmp/trifora-test-{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..6]}/{name}";

    [AvaloniaFact]
    public void P08_with_agents_not_allowed_the_relay_says_where_and_opens_nothing()
    {
        var path = SocketPath();
        var launched = 0;
        var bridge = new McpBridge(path, () => new AppSettings { AcceptsAgents = false }, () => false, () => launched++);
        var result = bridge.Call("get_state", []);
        Assert.True(result.IsError);
        Assert.Equal(McpBridge.Disabled, result.Text);
        Assert.Contains("Settings", result.Text, StringComparison.Ordinal);
        Assert.Equal(0, launched);
    }

    [AvaloniaFact]
    public void P09_with_Trifora_closed_the_relay_opens_it_and_asks_again()
    {
        var path = SocketPath();
        McpSocketListener? opened = null;
        try
        {
            var bridge = new McpBridge(path, () => new AppSettings { AcceptsAgents = true }, () => false, () =>
            {
                opened = new McpSocketListener(path, (name, _) => new McpToolResult("answered " + name));
                opened.Start();
            }, TimeSpan.FromSeconds(10));
            var server = new McpServer("1", bridge.Call);
            var reply = (JsonObject)JsonNode.Parse(server.Handle("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"get_state"}}""")!)!;
            Assert.Equal("answered get_state", (string?)reply["result"]!["content"]![0]!["text"]);
        }
        finally
        {
            opened?.Stop();
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [AvaloniaFact]
    public void P01_the_command_for_Claude_Code_and_the_JSON_entry()
    {
        var program = OperatingSystem.IsWindows() ? @"C:\Program Files\Trifora\Trifora.exe" : "/Applications/My Apps/Trifora.app/Contents/MacOS/Trifora";
        var quoted = OperatingSystem.IsWindows() ? "\"" + program + "\"" : "'" + program + "'";
        Assert.Equal("claude mcp add --scope user trifora -- " + quoted + " --mcp", McpService.ClaudeCommand(program));
        var entry = (JsonObject)JsonNode.Parse("{" + McpService.JsonEntry(program) + "}")!;
        Assert.Equal(program, (string?)entry["trifora"]!["command"]);
        Assert.Equal(["--mcp"], entry["trifora"]!["args"]!.AsArray().Select(a => (string)a!));
    }
}

/// <summary>Bifora's 12r: what the trifora command asks of the window, and the command itself.</summary>
public class LaunchRequestTests
{
    private static Bench Make() => new(b =>
    {
        b.File("left/a/file.txt", "f");
        b.File("left/b/righe.txt", "one\ntwo\nthree\n");
    });

    [AvaloniaFact]
    public void L01_to_L04_tabs_sides_the_same_tab_the_viewer_and_the_comparison()
    {
        using var bench = Make();
        var workspace = bench.Workspace;
        var views = new List<ViewRequest>();
        var comparisons = new List<CompareRequest>();
        workspace.ViewRequested += views.Add;
        workspace.CompareRequested += comparisons.Add;

        // L-01: a new tab on the left at the folder.
        Assert.False(workspace.OpenFromCommandLine(new LaunchRequest { Targets = [new(LaunchSide.Left, bench.PathOf("left/a"))] }).IsError);
        Assert.Equal(2, bench.Left.Tabs.Count);
        Assert.Equal(bench.PathOf("left/a"), bench.Left.Directory);

        // L-02: a file on the right: a new tab at its folder, the cursor on it, the right panel active.
        workspace.OpenFromCommandLine(new LaunchRequest { Targets = [new(LaunchSide.Right, bench.PathOf("left/a/file.txt"))] });
        Assert.Equal(2, bench.Right.Tabs.Count);
        Assert.Equal(bench.PathOf("left/a"), bench.Right.Directory);
        Assert.Equal("file.txt", bench.Right.CursorItem?.Name);
        Assert.Equal(Side.Right, workspace.ActiveSide);

        // L-03: the same tab moves, no new one.
        workspace.OpenFromCommandLine(new LaunchRequest { Targets = [new(LaunchSide.Left, bench.PathOf("left/b/righe.txt"))], SameTab = true });
        Assert.Equal(2, bench.Left.Tabs.Count);
        Assert.Equal(bench.PathOf("left/b"), bench.Left.Directory);
        Assert.Equal("righe.txt", bench.Left.CursorItem?.Name);
        Assert.Equal(Side.Left, workspace.ActiveSide);

        // L-04: the viewer at line 2; the comparison.
        workspace.OpenFromCommandLine(new LaunchRequest { View = bench.PathOf("left/b/righe.txt"), ViewLine = 2 });
        Assert.Equal(2, Assert.Single(views).Line);
        workspace.OpenFromCommandLine(new LaunchRequest { Compare = [bench.PathOf("left/a/file.txt"), bench.PathOf("left/b/righe.txt")] });
        Assert.Single(comparisons);

        Assert.True(workspace.OpenFromCommandLine(new LaunchRequest { Targets = [new(LaunchSide.Left, bench.PathOf("nope"))] }).IsError);
    }

    [AvaloniaFact]
    public async Task L02_the_command_reaches_the_running_window_through_its_channel()
    {
        using var bench = Make();
        var folder = Path.GetDirectoryName(McpToolsTests.SocketPath())!;
        try
        {
            using var control = new LaunchControl(bench.Workspace, folder);
            control.Start();
            Assert.True(control.IsListening);
            var output = new StringWriter();
            var error = new StringWriter();
            var started = new List<LaunchRequest>();
            var run = Task.Run(() => LaunchCommandLine.Run(["-r", "a/file.txt"], bench.PathOf("left"), output, error, folder, started.Add));
            await Bench.WaitFor(() => run.IsCompleted);
            Assert.Equal(0, await run);
            Assert.Empty(started);
            Assert.Equal(bench.PathOf("left/a"), bench.Right.Directory);
            Assert.Equal("file.txt", bench.Right.CursorItem?.Name);
            Assert.Equal(Side.Right, bench.Workspace.ActiveSide);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public void L01_with_no_Trifora_running_a_new_one_is_started_with_the_request()
    {
        using var bench = Make();
        var folder = Path.GetDirectoryName(McpToolsTests.SocketPath())!;
        var started = new List<LaunchRequest>();
        Assert.Equal(0, LaunchCommandLine.Run(["-l"], bench.PathOf("left/a"), new StringWriter(), new StringWriter(), folder, started.Add));
        Assert.Equal([new LaunchTarget(LaunchSide.Left, bench.PathOf("left/a"))], Assert.Single(started).Targets);
        Assert.Equal(Assert.Single(started), CommandLineEntry.FromCommandLine(["--from-cli", started[0].Encoded()]));
    }

    [AvaloniaFact]
    public void L05_missing_paths_wrong_options_help_and_version()
    {
        var cwd = Path.GetTempPath();
        var folder = Path.GetDirectoryName(McpToolsTests.SocketPath())!;
        int Run(out string output, out string error, params string[] arguments)
        {
            var o = new StringWriter();
            var e = new StringWriter();
            var code = LaunchCommandLine.Run(arguments, cwd, o, e, folder, _ => throw new InvalidOperationException("not started"));
            output = o.ToString();
            error = e.ToString();
            return code;
        }
        Assert.Equal(1, Run(out _, out var missing, "-l", Path.Combine(cwd, "nope-" + Guid.NewGuid().ToString("N"))));
        Assert.Contains(L("non esiste: %@", ""), missing, StringComparison.Ordinal);
        Assert.Equal(2, Run(out _, out var unknown, "-x"));
        Assert.Contains(L("Opzione sconosciuta: %@", "-x"), unknown, StringComparison.Ordinal);
        Assert.Equal(0, Run(out var help, out _, "--help"));
        Assert.Contains("--same-tab", help, StringComparison.Ordinal);
        Assert.Equal(0, Run(out var version, out _, "--version"));
        Assert.StartsWith("Trifora ", version, StringComparison.Ordinal);
    }
}

/// <summary>Bifora's 12e (Copy as Context) and 12k (Launch Agent Here).</summary>
public class CopyAsContextTests
{
    private static bool HasGit()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("git", "--version") { RedirectStandardOutput = true, UseShellExecute = false });
            process?.WaitForExit();
            return process?.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static void Git(string folder, params string[] arguments)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = folder, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
    }

    /// <summary>The setup of 12e: a repository with an ignored log, an ignored build folder and a binary file.</summary>
    private static Bench Project() => new(b =>
    {
        b.File("left/proj/.gitignore", "build/\n*.log\n");
        b.File("left/proj/src/greet.swift", "func greet() -> String {\n    \"hello\"\n}\n");
        b.File("left/proj/README.md", "# Proj\n");
        b.File("left/proj/src/run.log", "noise\n");
        b.File("left/proj/build/out.o", "out\n");
        File.WriteAllBytes(b.PathOf("left/proj/src/icon.bin"), [.. Enumerable.Range(0, 300).Select(i => (byte)(i * 7 % 256))]);
        Git(b.PathOf("left/proj"), "init", "-q");
    });

    [AvaloniaFact]
    public async Task X01_a_folder_brings_what_git_keeps_and_leaves_out_binaries()
    {
        if (!HasGit())
        {
            Assert.Skip("git is not installed.");
        }
        using var bench = Project();
        bench.Left.Navigate(bench.PathOf("left/proj"), "src");
        await bench.Workspace.Execute(CommandId.CopyAsContext);
        var text = bench.Workspace.ClipboardText!;
        Assert.StartsWith("## src/greet.swift\n\n```swift\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("run.log", text, StringComparison.Ordinal);
        Assert.Equal(["src/greet.swift"], bench.Workspace.LastContext!.Files);
        Assert.Equal([new SkippedFile("src/icon.bin", SkipReason.Binary)], bench.Workspace.LastContext.Skipped);
        Assert.Contains("src/icon.bin — " + L("binario"), bench.Workspace.LastNotice, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task X02_XML_with_a_document_each_and_X03_an_ignored_file_chosen_by_hand()
    {
        if (!HasGit())
        {
            Assert.Skip("git is not installed.");
        }
        using var bench = Project();
        bench.Workspace.Settings.ContextFormat = ContextFormat.Xml;
        bench.Left.Navigate(bench.PathOf("left/proj"));
        bench.Left.SetMarks(["README.md", "src"]);
        await bench.Workspace.Execute(CommandId.CopyAsContext);
        var text = bench.Workspace.ClipboardText!;
        Assert.StartsWith("<documents>\n<document>\n<source>README.md</source>\n<document_content>\n# Proj\n", text, StringComparison.Ordinal);
        Assert.Contains("<source>src/greet.swift</source>", text, StringComparison.Ordinal);

        bench.Left.Navigate(bench.PathOf("left/proj/src"), "run.log");
        bench.Left.SetMarks([]);
        await bench.Workspace.Execute(CommandId.CopyAsContext);
        Assert.Equal(["src/run.log"], bench.Workspace.LastContext!.Files);
    }

    [AvaloniaFact]
    public async Task Z_secrets_are_asked_about_before_they_go_to_a_language_model()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/notes.txt", "hello\n");
            b.File("left/id_rsa", "-----BEGIN OPENSSH PRIVATE KEY-----\n");
        });
        bench.Left.Navigate(bench.PathOf("left"));
        bench.Left.SetMarks(["id_rsa", "notes.txt"]);

        // Leave them out: only the notes go.
        bench.Dialogs.Choices.Enqueue(0);
        await bench.Workspace.Execute(CommandId.CopyAsContext);
        Assert.Equal(["notes.txt"], bench.Workspace.LastContext!.Files);

        // Cancel: nothing is copied.
        bench.Workspace.ClipboardText = null;
        bench.Left.SetMarks(["id_rsa", "notes.txt"]);
        bench.Dialogs.Choices.Enqueue(2);
        await bench.Workspace.Execute(CommandId.CopyAsContext);
        Assert.Null(bench.Workspace.ClipboardText);
        Assert.Equal(L("Copia come contesto annullata."), bench.Workspace.LastNotice);
    }

    [AvaloniaFact]
    public async Task X05_it_is_in_the_menus_and_dimmed_inside_an_archive()
    {
        using var bench = new Bench(b => b.File("left/doc.txt", "text"));
        var file = Commands.Menus().Single(m => m.Title == L("File")).Items.OfType<SubmenuEntry>().Single(s => s.Title == L("Copia negli appunti"));
        Assert.Equal([CommandId.CopyPath, CommandId.CopyAsContext], file.Items.OfType<CommandEntry>().Select(c => c.Id));
        Assert.True(bench.Workspace.CanExecute(CommandId.CopyAsContext));

        // Outside any repository, the text of the file under the cursor.
        bench.Left.SetCursor("doc.txt");
        await bench.Workspace.Execute(CommandId.CopyAsContext);
        Assert.Equal("## doc.txt\n\n```\ntext\n```\n", bench.Workspace.ClipboardText);

        ArchiveJob.Create(bench.PathOf("left/pack.zip"), bench.PathOf("left"), ["doc.txt"]).Run();
        bench.Left.Navigate(bench.PathOf("left/pack.zip"));
        Assert.True(bench.Left.InArchive);
        Assert.False(bench.Workspace.CanExecute(CommandId.CopyAsContext));
    }

    [AvaloniaFact]
    public void A02_the_agent_starts_in_the_folder_of_the_panel_or_at_the_top_of_the_repository()
    {
        using var bench = new Bench(b =>
        {
            b.Dir("left/repo/.git");
            b.Dir("left/repo/src");
        });
        var settings = new AppSettings { Left = new SavedSide([new SavedTab(bench.PathOf("left/repo/src"))]), Right = new SavedSide([new SavedTab(bench.PathOf("right"))]) };
        using var workspace = new Workspace(settings, bench.Dialogs, new TerminalRecorder(), action => Dispatcher.UIThread.Post(action));
        // The terminal of the settings, as Open Terminal Here: kitty on a made-up Linux.
        var launcher = new FakeLauncher();
        workspace.Launcher = launcher;
        workspace.Locator = Wave3.Linux("kitty");
        workspace.Start();

        string Script(int index)
        {
            var path = launcher.Started[index].Arguments[^1];
            var text = File.ReadAllText(path);
            File.Delete(path);
            return text;
        }

        workspace.LaunchAgent();
        Assert.Equal("/fake/bin/kitty", Assert.Single(launcher.Started).Program);
        var first = Script(0);
        Assert.Contains("cd -- " + ShellQuote.Posix(bench.PathOf("left/repo/src")), first, StringComparison.Ordinal);
        Assert.Contains("claude", first, StringComparison.Ordinal);

        settings.AgentFolder = AgentFolder.Repository;
        settings.AgentCommand = " codex --full-auto ";
        workspace.LaunchAgent();
        var second = Script(1);
        Assert.Contains("cd -- " + ShellQuote.Posix(bench.PathOf("left/repo")), second, StringComparison.Ordinal);
        Assert.DoesNotContain("repo/src", second, StringComparison.Ordinal);
        Assert.Contains("codex --full-auto", second, StringComparison.Ordinal);

        var commands = Commands.Menus().Single(m => m.Title == L("Comandi")).Items.OfType<CommandEntry>().Select(c => c.Id).ToList();
        Assert.Equal(commands.IndexOf(CommandId.OpenTerminalHere) + 1, commands.IndexOf(CommandId.LaunchAgent));
    }

    [AvaloniaFact]
    public async Task A01_the_list_of_agents_and_the_command_follow_each_other()
    {
        using var bench = new Bench();
        var window = new SettingsWindow(bench.Workspace, () => { });
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var choice = window.AgentChoice!;
        Assert.Equal(["Claude Code (claude)", "Codex (codex)", "Gemini CLI (gemini)", "Aider (aider)", "OpenCode (opencode)", L("Altro comando")],
            choice.Items.Cast<string>());
        Assert.Equal(0, choice.SelectedIndex);

        choice.SelectedIndex = 1;
        Assert.Equal("codex", bench.Workspace.Settings.AgentCommand);
        Assert.Equal("codex", window.AgentCommandBox!.Text);

        window.AgentCommandBox.Text = "claude --continue";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("claude --continue", bench.Workspace.Settings.AgentCommand);
        Assert.Equal(5, choice.SelectedIndex);

        // L-08: the note of the command, once the PATH is read.
        await Bench.WaitFor(() => window.CommandLineNote!.Text != L("Lettura del PATH…"), seconds: 15);
        Assert.False(string.IsNullOrEmpty(window.CommandLineNote!.Text));
        window.Close();
    }
}
