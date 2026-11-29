using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Trifora.Core.Tests;

/// <summary>Bifora's MCPTests: the protocol, and the socket between <c>Trifora --mcp</c> and the app.</summary>
public class McpTests
{
    private static JsonObject Json(string? text)
    {
        Assert.NotNull(text);
        return Assert.IsType<JsonObject>(JsonNode.Parse(text));
    }

    [Fact]
    public void Speaks_the_protocol()
    {
        var calls = new List<(string Name, JsonObject Arguments)>();
        var server = new McpServer("1.2.3", (name, arguments) =>
        {
            calls.Add((name, arguments));
            return name == "view_file" ? McpToolResult.Failure("No such file") : new McpToolResult("/a\n/b");
        });

        // The handshake: the version asked when known, the tools offered.
        var hello = Json(server.Handle("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}"""));
        var result = hello["result"]!.AsObject();
        Assert.Equal(1, (int)hello["id"]!);
        Assert.Equal("2025-06-18", (string?)result["protocolVersion"]);
        Assert.Equal("1.2.3", (string?)result["serverInfo"]!["version"]);
        Assert.Equal("trifora", (string?)result["serverInfo"]!["name"]);
        Assert.NotNull(result["capabilities"]!["tools"]);
        var newer = Json(server.Handle("""{"jsonrpc":"2.0","id":"x","method":"initialize","params":{"protocolVersion":"2099-01-01"}}"""));
        Assert.Equal(McpServer.ProtocolVersions[0], (string?)newer["result"]!["protocolVersion"]);
        Assert.Equal("x", (string?)newer["id"]);

        // Notifications get no reply.
        Assert.Null(server.Handle("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));

        // P-02: seven tools, each with an object schema.
        var list = Json(server.Handle("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}"""));
        var tools = list["result"]!["tools"]!.AsArray();
        Assert.Equal(McpTools.Names, tools.Select(t => (string)t!["name"]!));
        Assert.Equal(7, tools.Count);
        Assert.All(tools, tool => Assert.Equal("object", (string?)tool!["inputSchema"]!["type"]));
        Assert.Equal(["left", "right"], tools[6]!["inputSchema"]!["required"]!.AsArray().Select(r => (string)r!));

        // A call goes to the app; its failure is a result, not an error.
        var call = Json(server.Handle("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_selection","arguments":{"panel":"left"}}}"""));
        Assert.Equal("/a\n/b", (string?)call["result"]!["content"]![0]!["text"]);
        Assert.False((bool)call["result"]!["isError"]!);
        Assert.Equal("get_selection", calls[^1].Name);
        Assert.Equal("left", McpTools.TextOf(calls[^1].Arguments, "panel"));
        var failed = Json(server.Handle("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"view_file","arguments":{"path":"/x"}}}"""));
        Assert.True((bool)failed["result"]!["isError"]!);

        // Errors of the protocol.
        var unknownTool = Json(server.Handle("""{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"delete_everything"}}"""));
        Assert.Equal(-32602, (int)unknownTool["error"]!["code"]!);
        Assert.Equal(2, calls.Count);
        var unknownMethod = Json(server.Handle("""{"jsonrpc":"2.0","id":6,"method":"resources/list"}"""));
        Assert.Equal(-32601, (int)unknownMethod["error"]!["code"]!);
        var garbage = Json(server.Handle("{nope"));
        Assert.Equal(-32700, (int)garbage["error"]!["code"]!);
        var ping = Json(server.Handle("""{"jsonrpc":"2.0","id":7,"method":"ping"}"""));
        Assert.NotNull(ping["result"]);
        // A reply of the client gets none.
        Assert.Null(server.Handle("""{"jsonrpc":"2.0","id":9,"result":{}}"""));

        // The loop answers line by line until the input ends.
        var input = new Queue<string>([ """{"jsonrpc":"2.0","id":8,"method":"ping"}""", "", """{"jsonrpc":"2.0","method":"notifications/cancelled"}""" ]);
        var output = new List<string>();
        server.Serve(() => input.Count == 0 ? null : input.Dequeue(), output.Add);
        Assert.Single(output);
    }

    [Fact]
    public void Reads_the_arguments()
    {
        var arguments = Assert.IsType<JsonObject>(JsonNode.Parse("""{"path":"/a","line":2.0,"n":"x","paths":["/a","/b"],"bad":["/a",3]}"""));
        Assert.Equal("/a", McpTools.TextOf(arguments, "path"));
        Assert.Equal(2, McpTools.NumberOf(arguments, "line"));
        Assert.Null(McpTools.NumberOf(arguments, "n"));
        Assert.Equal(["/a", "/b"], McpTools.TextsOf(arguments, "paths"));
        Assert.Null(McpTools.TextsOf(arguments, "bad"));
        Assert.Null(McpTools.TextOf(arguments, "missing"));
    }

    /// <summary>A socket path short enough for every system: Unix sockets allow about 100 bytes.</summary>
    internal static string TestSocketPath(string name = "socket") => OperatingSystem.IsWindows()
        ? Path.Combine(Path.GetTempPath(), "trifora-test-" + Guid.NewGuid().ToString("N")[..8], name)
        : $"/tmp/trifora-test-{Environment.ProcessId}-{Guid.NewGuid().ToString("N")[..6]}/{name}";

    [Fact]
    public void Calls_the_app_through_its_socket()
    {
        var path = TestSocketPath();
        var folder = Path.GetDirectoryName(path)!;
        try
        {
            Assert.Throws<McpSocketException>(() => McpSocket.Call("get_state", [], path));

            using var listener = new McpSocketListener(path, (name, arguments) =>
                name == "show_path" ? new McpToolResult("shown " + McpTools.TextOf(arguments, "path")) : McpToolResult.Failure("no"));
            listener.Start();
            Assert.True(listener.IsListening);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }

            Assert.Equal(new McpToolResult("shown /tmp/a b"), McpSocket.Call("show_path", new JsonObject { ["path"] = "/tmp/a b" }, path));
            Assert.True(McpSocket.Call("other", [], path).IsError);
            // Several at once.
            var answers = new string[8];
            Parallel.For(0, 8, index =>
                answers[index] = McpSocket.Call("show_path", new JsonObject { ["path"] = index.ToString(System.Globalization.CultureInfo.InvariantCulture) }, path).Text);
            Assert.Equal(Enumerable.Range(0, 8).Select(i => "shown " + i), answers);

            listener.Stop();
            Assert.False(File.Exists(path));
            Assert.Throws<McpSocketException>(() => McpSocket.Call("show_path", [], path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Refuses_a_folder_of_someone_else()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("On Windows the folder is in the user's own profile.");
        }
        // /tmp itself belongs to root (on macOS it is a link): a socket straight in it is refused.
        var error = Assert.Throws<McpSocketException>(() => McpSocket.PrepareFolder("/tmp/socket"));
        Assert.Contains("/tmp", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Tightens_a_folder_others_could_open()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix modes only.");
            return;
        }
        var path = TestSocketPath();
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        try
        {
            File.SetUnixFileMode(folder, (UnixFileMode)Convert.ToInt32("755", 8));
            McpSocket.PrepareFolder(path);
            Assert.Equal((UnixFileMode)Convert.ToInt32("700", 8), File.GetUnixFileMode(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

/// <summary>Bifora's AgentTests.</summary>
public class AgentTests
{
    [Fact]
    public void Knows_the_agents()
    {
        Assert.Equal("Claude Code", AgentPreset.For(" claude ")?.Name);
        Assert.Null(AgentPreset.For("claude --continue"));
        Assert.Contains(AgentPreset.Known, p => p.Command == AgentPreset.DefaultCommand);
        Assert.Equal(["Claude Code", "Codex", "Gemini CLI", "Aider", "OpenCode"], AgentPreset.Known.Select(p => p.Name));
    }

    [Fact]
    public void Chooses_the_folder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "work", "app", "src");
        var root = Path.Combine(Path.GetTempPath(), "work", "app");
        Assert.Equal(folder, AgentFolder.Panel.Resolve(folder, root));
        Assert.Equal(root, AgentFolder.Repository.Resolve(folder, root));
        Assert.Equal(folder, AgentFolder.Repository.Resolve(folder, null));
    }

    [Fact]
    public void Finds_the_top_of_a_repository()
    {
        using var box = new Sandbox();
        box.Dir("repo/.git");
        box.Dir("repo/src/deep");
        box.File("worktree/.git", "gitdir: elsewhere");
        Assert.Equal(box.PathOf("repo"), ContextGit.Root(box.PathOf("repo/src/deep")));
        Assert.Equal(box.PathOf("worktree"), ContextGit.Root(box.PathOf("worktree")));
        Assert.Null(ContextGit.Root(box.PathOf("missing")));
    }
}

/// <summary>Bifora's ContextExportTests.</summary>
public class ContextExportTests
{
    [Fact]
    public void Writes_Markdown_and_XML()
    {
        using var box = new Sandbox();
        box.File("src/a.swift", "let a = 1\n");
        box.File("README.md", "Uses ```code``` and ````more````");
        var files = ContextExport.Collect([box.PathOf("src/a.swift"), box.PathOf("README.md")], box.Root, null);
        Assert.Equal(["README.md", "src/a.swift"], files.Select(f => f.Path));

        var markdown = ContextExport.Make(files, ContextFormat.Markdown);
        Assert.Equal("## README.md\n\n`````markdown\nUses ```code``` and ````more````\n`````\n\n## src/a.swift\n\n```swift\nlet a = 1\n```\n", markdown.Text);
        Assert.Equal(["README.md", "src/a.swift"], markdown.Files);
        Assert.Equal((markdown.Text.EnumerateRunes().Count() + 3) / 4, markdown.EstimatedTokens);

        var xml = ContextExport.Make(files.Skip(1).ToList(), ContextFormat.Xml);
        Assert.Equal("<documents>\n<document>\n<source>src/a.swift</source>\n<document_content>\nlet a = 1\n</document_content>\n</document>\n</documents>\n", xml.Text);
        Assert.Empty(ContextExport.Make([], ContextFormat.Xml).Text);
    }

    [Fact]
    public void Leaves_out_what_does_not_belong()
    {
        using var box = new Sandbox();
        box.File("app/main.c", "int main(void) { return 0; }\n");
        box.File("app/.env", "SECRET=1\n");
        box.File("app/node_modules/lib/index.js", "module.exports = 1\n");
        box.File("app/big.txt", new string('x', 2000));
        File.WriteAllBytes(box.PathOf("app/blob.bin"), [0, 1, 2, 3]);
        box.File("app/z.txt", new string('y', 500));

        // Outside git: hidden files and the folders of dependencies are left out.
        var files = ContextExport.Collect([box.PathOf("app")], box.PathOf("app"), null);
        Assert.Equal(["big.txt", "blob.bin", "main.c", "z.txt"], files.Select(f => f.Path));
        var result = ContextExport.Make(files, ContextFormat.Markdown, fileLimit: 1000, totalLimit: 400);
        Assert.Equal(["main.c"], result.Files);
        Assert.Equal(
        [
            new SkippedFile("big.txt", SkipReason.TooLarge),
            new SkippedFile("blob.bin", SkipReason.Binary),
            new SkippedFile("z.txt", SkipReason.OverLimit),
        ], result.Skipped);
        // A hidden file chosen by hand is kept: it was asked for.
        Assert.Equal([".env"], ContextExport.Collect([box.PathOf("app/.env")], box.PathOf("app"), null).Select(f => f.Path));
        // Paths outside the base are written whole; the same file once.
        var twice = ContextExport.Collect([box.PathOf("app/main.c"), box.PathOf("app/main.c")], box.PathOf("other"), null);
        Assert.Single(twice);
        Assert.EndsWith(Path.Combine("app", "main.c"), twice[0].Path, StringComparison.Ordinal);
    }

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

    internal static void Git(string folder, params string[] arguments)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = folder, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in (string[])["-c", "user.name=T", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false", "-c", "core.hooksPath=/dev/null", .. arguments])
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public void Follows_git_in_a_repository()
    {
        if (!HasGit())
        {
            Assert.Skip("git is not installed.");
        }
        using var box = new Sandbox();
        box.File(".gitignore", "*.log\nsecret/\n");
        box.File("src/a.swift", "a");
        box.File("src/debug.log", "noise");
        box.File("src/new.swift", "untracked");
        box.File("secret/key.txt", "k");
        Git(box.Root, "init", "-q");
        Git(box.Root, "add", ".gitignore", "src/a.swift");
        Git(box.Root, "commit", "-q", "-m", "one");

        var all = ContextExport.Collect([box.Root], box.Root, box.Root);
        Assert.Equal([".gitignore", "src/a.swift", "src/new.swift"], all.Select(f => f.Path));
        var folder = ContextExport.Collect([box.PathOf("src")], box.Root, box.Root);
        Assert.Equal(["src/a.swift", "src/new.swift"], folder.Select(f => f.Path));
        // An ignored file chosen by hand is kept.
        Assert.Equal(["src/debug.log"], ContextExport.Collect([box.PathOf("src/debug.log")], box.Root, box.Root).Select(f => f.Path));
    }

    [Fact]
    public void Picks_fence_and_language()
    {
        Assert.Equal("```", ContextExport.Fence("plain"));
        Assert.Equal("`````", ContextExport.Fence("a ```` b"));
        Assert.Equal("tsx", ContextExport.Language("x/View.tsx"));
        Assert.Equal("makefile", ContextExport.Language("Makefile"));
        Assert.Equal("", ContextExport.Language("notes.txt"));
        Assert.Equal("go", ContextExport.Language("main.go"));
        Assert.Equal("csharp", ContextExport.Language("src/App.cs"));
    }
}

/// <summary>Bifora's LaunchArgumentsTests; the errors are compared in Italian, the language of the keys.</summary>
[Collection(nameof(SharedLanguage))]
public class LaunchArgumentsTests
{
    private static readonly string Project = P("Users/me/project");

    /// <summary>An absolute path on this system: /Users/me on macOS and Linux, C:\Users\me on Windows.</summary>
    private static string P(string relative) =>
        Path.Combine(Path.GetPathRoot(Path.GetTempPath())!, relative.Replace('/', Path.DirectorySeparatorChar));

    private static LaunchCommand Parse(params string[] arguments) => LaunchArguments.Parse(arguments, Project);

    private static LaunchCommand.Request Request(LaunchRequest request) => new(request);

    [Fact]
    public void Tells_the_command_from_the_app()
    {
        Assert.True(LaunchArguments.IsCommandLine("/usr/local/bin/trifora", []));
        Assert.True(LaunchArguments.IsCommandLine("trifora", ["-l"]));
        Assert.True(LaunchArguments.IsCommandLine("/Applications/Trifora.app/Contents/MacOS/Trifora", ["-r", "."]));
        Assert.True(LaunchArguments.IsCommandLine("/A/Trifora", ["~/Documents"]));
        Assert.True(LaunchArguments.IsCommandLine("/A/Trifora", ["--left=/tmp"]));
        Assert.True(LaunchArguments.IsCommandLine("/A/Trifora", ["-x"]));
        Assert.True(LaunchArguments.IsCommandLine("/A/Trifora", ["--nope"]));
        Assert.True(LaunchArguments.IsCommandLine(@"C:\Program Files\Trifora\Trifora.exe", ["--cli"]));
        Assert.Equal(["-l", "x"], LaunchArguments.CommandArguments(["--cli", "-l", "x"]));
        // The app as the system, the IDE or the MCP client start it.
        Assert.False(LaunchArguments.IsCommandLine("/A/Trifora.app/Contents/MacOS/Trifora", []));
        Assert.False(LaunchArguments.IsCommandLine(null, []));
        Assert.False(LaunchArguments.IsCommandLine("/A/Trifora", ["--from-cli", "{}"]));
        Assert.False(LaunchArguments.IsCommandLine("/A/Trifora", ["--mcp"]));
        Assert.False(LaunchArguments.IsCommandLine("/A/Trifora", ["-psn_0_12345"]));
        Assert.False(LaunchArguments.IsCommandLine("/A/Trifora", ["-NSDocumentRevisionsDebugMode", "YES"]));
    }

    [Fact]
    public void Reads_sides_and_paths()
    {
        Assert.Equal(Request(new() { Targets = [new(LaunchSide.Left, Project)] }), Parse("-l"));
        Assert.Equal(Request(new() { Targets = [new(LaunchSide.Left, Project), new(LaunchSide.Right, P("Users/me"))] }), Parse("-l", "-r", ".."));
        Assert.Equal(Request(new() { Targets = [new(LaunchSide.Right, P("Users/me/project/src/app"))], SameTab = true }), Parse("--right", "src/app", "-s"));
        Assert.Equal(Request(new() { Targets = [new(LaunchSide.Left, P("tmp")), new(LaunchSide.Active, P("Users/me/project/notes.txt"))] }),
            Parse("--left=" + P("tmp"), "notes.txt"));
        Assert.Equal(Request(new() { Targets = [new(LaunchSide.Right, "sftp://me@host/var/www")] }), Parse("-r", "sftp://me@host/var/www"));
        Assert.Equal(Request(new() { Targets = [new(LaunchSide.Active, P("Users/me/project/-odd name"))] }), Parse("--", "-odd name"));
        Assert.Equal(Request(new()), Parse());
        var home = Assert.IsType<LaunchCommand.Request>(Parse("-l", "~/x"));
        Assert.Equal(Path.Combine(Paths.Home, "x"), home.Value.Targets[0].Path);
    }

    [Fact]
    public void Reads_view_compare_and_the_rest()
    {
        Assert.Equal(Request(new() { View = P("Users/me/project/Sources/main.swift"), ViewLine = 42 }), Parse("--view", "Sources/main.swift:42"));
        if (!OperatingSystem.IsWindows())
        {
            // On Windows a colon cannot be in a name: "a:b" is on the drive A:.
            Assert.Equal(Request(new() { View = P("Users/me/project/a:b") }), Parse("--view", "a:b"));
        }
        Assert.Equal(Request(new() { Compare = [P("Users/me/project/a.txt"), P("tmp/b.txt")] }), Parse("--compare", "a.txt", P("tmp/b.txt")));
        Assert.Equal(new LaunchCommand.Failure("--compare vuole due file"), Parse("--compare", "a.txt"));
        Assert.Equal(new LaunchCommand.Failure("--view vuole un file"), Parse("--view"));
        Assert.Equal(new LaunchCommand.Failure("Opzione sconosciuta: -x"), Parse("-x"));
        Assert.IsType<LaunchCommand.Help>(Parse("-l", "-h"));
        Assert.IsType<LaunchCommand.Version>(Parse("--version"));
        var request = new LaunchRequest
        {
            Targets = [new(LaunchSide.Left, P("a")), new(LaunchSide.Right, "sftp://h/x")],
            View = P("b"), ViewLine = 3, Compare = [P("c"), P("d")], SameTab = true,
        };
        Assert.Equal(request, LaunchRequest.Decode(request.Encoded()));
        Assert.Equal([P("a"), P("b"), P("c"), P("d")], request.LocalPaths);
        Assert.True(new LaunchRequest().IsEmpty);
        Assert.False(request.IsEmpty);
        Assert.Null(LaunchRequest.Decode("{nope"));
        Assert.Contains("--compare", LaunchArguments.Usage, StringComparison.Ordinal);
    }
}

/// <summary>Bifora's CommandLineToolTests, with the shim of Windows.</summary>
public class CommandLineToolTests
{
    [Fact]
    public void Chooses_where_the_link_goes()
    {
        var path = "/usr/bin:/bin:/usr/local/bin:/opt/homebrew/bin:/Users/me/.local/bin:/Users/me/tools/bin:/Users/me/ro";
        HashSet<string> writable = ["/usr/local/bin", "/opt/homebrew/bin", "/Users/me/.local/bin", "/Users/me/tools/bin"];
        Assert.Equal(["/Users/me/.local/bin", "/opt/homebrew/bin", "/usr/local/bin", "/Users/me/tools/bin"],
            CommandLineTool.Candidates(path, "/Users/me", writable.Contains, windows: false));
        Assert.Empty(CommandLineTool.Candidates("/usr/bin:/bin", "/Users/me", _ => true, windows: false));

        var windowsPath = @"C:\Windows\system32;C:\Users\me\AppData\Local\Microsoft\WindowsApps;C:\Users\me\tools\;C:\Program Files\Git\cmd";
        Assert.Equal([@"C:\Users\me\AppData\Local\Microsoft\WindowsApps", @"C:\Users\me\tools"],
            CommandLineTool.Candidates(windowsPath, @"C:\Users\me", _ => true, windows: true, localAppData: @"C:\Users\me\AppData\Local"));
        Assert.True(CommandLineTool.InPath(@"c:\users\me\tools", windowsPath, windows: true));
        Assert.False(CommandLineTool.InPath("/Users/me/bin", path, windows: false));
    }

    [Fact]
    public void Installs_and_finds_the_link()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows gets the shim: links need Developer Mode.");
        }
        using var box = new Sandbox();
        var first = box.Dir("first");
        var second = box.Dir("second");
        var app = box.File("A.app/Contents/MacOS/Trifora", "#!");
        var path = first + ":" + second;
        Assert.Null(CommandLineTool.Installed(path, windows: false));

        var link = CommandLineTool.Install(app, second, windows: false);
        Assert.Equal(second + "/trifora", link);
        Assert.Equal((link, app), CommandLineTool.Installed(path, windows: false));

        // Installed again from another copy: the link is replaced.
        var other = box.File("B.app/Contents/MacOS/Trifora", "#!");
        CommandLineTool.Install(other, second, windows: false);
        Assert.Equal(other, CommandLineTool.Installed(path, windows: false)?.Target);

        // A real file under the name is not touched.
        box.File("first/trifora", "mine");
        var error = Assert.Throws<CommandLineToolException>(() => CommandLineTool.Install(app, first, windows: false));
        Assert.Equal(first + "/trifora", error.Path);
        Assert.Null(CommandLineTool.Installed(path, windows: false)?.Target);
        Assert.Equal("mine", box.Read("first/trifora"));
    }

    [Fact]
    public void Writes_and_reads_the_shim_of_Windows()
    {
        using var box = new Sandbox();
        var folder = box.Dir("bin");
        var program = @"C:\Program Files\Trifora\Trifora.exe";
        var shim = CommandLineTool.Install(program, folder, windows: true);
        Assert.EndsWith("trifora.cmd", shim, StringComparison.Ordinal);
        var text = File.ReadAllText(shim);
        Assert.Contains("\"" + program + "\" --cli %*", text, StringComparison.Ordinal);
        Assert.Equal(program, CommandLineTool.ShimTarget(text));
        Assert.Equal(program, CommandLineTool.Installed(folder, windows: true)?.Target);

        // Another copy replaces it; a file of someone else's is left alone.
        CommandLineTool.Install(@"D:\Trifora.exe", folder, windows: true);
        Assert.Equal(@"D:\Trifora.exe", CommandLineTool.Installed(folder, windows: true)?.Target);
        var mine = box.Dir("mine");
        box.File("mine/trifora.cmd", "@echo mine");
        Assert.Throws<CommandLineToolException>(() => CommandLineTool.Install(program, mine, windows: true));
        Assert.Null(CommandLineTool.Installed(mine, windows: true)?.Target);
        Assert.Equal("@echo mine", box.Read("mine/trifora.cmd"));
    }
}
