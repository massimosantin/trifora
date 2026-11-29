using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using Trifora.Core;

namespace Trifora.App.Model;

/// <summary>
/// The app's side of the MCP server: while the settings allow it, it listens
/// on the socket that <c>Trifora --mcp</c> calls, and runs the tools on the
/// workspace, on the UI thread.
/// </summary>
/// <remarks>As Bifora's <c>MCPService.swift</c>.</remarks>
public sealed class McpService : IDisposable
{
    private readonly Workspace _workspace;
    private readonly string _path;
    private McpSocketListener? _listener;

    public McpService(Workspace workspace, string? path = null)
    {
        _workspace = workspace;
        _path = path ?? McpSocket.DefaultPath;
        workspace.AgentSettingsChanged += Update;
    }

    public bool IsListening => _listener?.IsListening == true;

    /// <summary>The error of the last start, if it failed.</summary>
    public string? Error { get; private set; }

    /// <summary>Starts or stops listening as the setting says.</summary>
    public void Update()
    {
        if (!_workspace.Settings.AcceptsAgents)
        {
            Stop();
            return;
        }
        if (_listener is not null)
        {
            return;
        }
        var listener = new McpSocketListener(_path, Run);
        try
        {
            listener.Start();
            _listener = listener;
            Error = null;
        }
        catch (McpSocketException e)
        {
            Error = e.Message;
            Console.Error.WriteLine("Trifora: the MCP server could not start: " + e.Message);
        }
    }

    public void Stop()
    {
        _listener?.Stop();
        _listener = null;
    }

    // The tools work on the panels: on the UI thread.
    private McpToolResult Run(string name, JsonObject arguments) =>
        Dispatcher.UIThread.Invoke(() => _workspace.RunAgentTool(name, arguments));

    public void Dispose()
    {
        _workspace.AgentSettingsChanged -= Update;
        Stop();
    }

    /// <summary>The program an agent starts: this one, with <c>--mcp</c>.</summary>
    public static string ExecutablePath => Environment.ProcessPath ?? "Trifora";

    private static string Quoted(string text) => OperatingSystem.IsWindows()
        ? (text.Any(c => char.IsWhiteSpace(c) || c is '&' or '(' or ')' or '\'') ? "\"" + text + "\"" : text)
        : ShellQuote.Posix(text);

    /// <summary>The command that adds Trifora to Claude Code.</summary>
    public static string ClaudeCommand(string? executable = null) =>
        "claude mcp add --scope user trifora -- " + Quoted(executable ?? ExecutablePath) + " --mcp";

    /// <summary>The entry for the JSON settings of other agents (Claude Desktop, Cursor…).</summary>
    public static string JsonEntry(string? executable = null) =>
        "\"trifora\": {\n  \"command\": " + JsonValue.Create(executable ?? ExecutablePath).ToJsonString(McpServer.Writing)
        + ",\n  \"args\": [\"--mcp\"]\n}";
}

/// <summary>
/// <c>Trifora --mcp</c>: the MCP server an agent starts, speaking on standard
/// input and output, that hands each tool to the running app. When the app
/// is not open, it opens it and asks again.
/// </summary>
/// <remarks>As Bifora's <c>MCPBridge</c>.</remarks>
public sealed class McpBridge(string socketPath, Func<AppSettings> settings, Func<bool> isRunning, Action launch, TimeSpan? wait = null)
{
    public const string Disabled =
        "Trifora does not take requests from agents. The user can allow them in Trifora → Settings → Agents: "
        + "Agents can read the panels and show you files (MCP).";

    /// <summary>The call through the socket; when Trifora is not open, it is opened and asked again.</summary>
    public McpToolResult Call(string name, JsonObject arguments)
    {
        try
        {
            return McpSocket.Call(name, arguments, socketPath);
        }
        catch (McpSocketException)
        {
            // Not listening: closed, or agents not allowed.
        }
        // The setting is read from the app's own settings file.
        if (!settings().AcceptsAgents)
        {
            return McpToolResult.Failure(Disabled);
        }
        if (!isRunning())
        {
            launch();
        }
        var deadline = DateTime.UtcNow + (wait ?? TimeSpan.FromSeconds(15));
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
            try
            {
                return McpSocket.Call(name, arguments, socketPath);
            }
            catch (McpSocketException)
            {
                // Still starting.
            }
        }
        return McpToolResult.Failure("Trifora could not be reached. " + Disabled);
    }

    public static string Version => typeof(McpBridge).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    /// <summary>The loop of <c>Trifora --mcp</c> on standard input and output; ends when the agent closes them.</summary>
    public static int RunStandardStreams()
    {
        var bridge = new McpBridge(McpSocket.DefaultPath, () => AppSettings.Load(), LaunchControl.AnyRunning,
            () => LaunchControl.StartApp(null));
        var server = new McpServer(Version, bridge.Call);
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        using var input = new StreamReader(Console.OpenStandardInput(), utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true, NewLine = "\n" };
        server.Serve(input.ReadLine, output.WriteLine);
        return 0;
    }
}
