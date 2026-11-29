using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Trifora.Core;

/// <summary>What a tool of Trifora answers an agent.</summary>
public sealed record McpToolResult(string Text, bool IsError = false)
{
    public static McpToolResult Failure(string text) => new(text, IsError: true);
}

/// <summary>
/// The tools Trifora offers to agents through the Model Context Protocol:
/// they read the panels and show files to the user, never change files.
/// </summary>
/// <remarks>Ported from Bifora's <c>MCP.swift</c>: the same names and schemas.</remarks>
public static class McpTools
{
    public static readonly IReadOnlyList<string> Names =
        ["get_state", "get_selection", "show_path", "mark_files", "show_files", "view_file", "compare_files"];

    private static JsonObject PanelProperty() => new()
    {
        ["type"] = "string",
        ["enum"] = new JsonArray("active", "other", "left", "right"),
        ["description"] = "Which panel: the active one (the default), the other one, the left or the right one.",
    };

    private static JsonObject PathProperty() => new()
    {
        ["type"] = "string",
        ["description"] = "An absolute path on this computer; ~ stands for the home folder.",
    };

    private static JsonObject PathsProperty() => new()
    {
        ["type"] = "array",
        ["items"] = PathProperty(),
        ["description"] = "Absolute paths on this computer.",
    };

    private static JsonObject Tool(string name, string title, string description, JsonObject? properties = null,
        string[]? required = null, bool readOnly = false)
    {
        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties ?? [] };
        if (required is { Length: > 0 })
        {
            schema["required"] = new JsonArray([.. required.Select(r => (JsonNode)r)]);
        }
        return new JsonObject
        {
            ["name"] = name,
            ["title"] = title,
            ["description"] = description,
            ["inputSchema"] = schema,
            ["annotations"] = new JsonObject { ["readOnlyHint"] = readOnly, ["destructiveHint"] = false, ["openWorldHint"] = false },
        };
    }

    /// <summary>The definitions given in <c>tools/list</c>, made anew each time.</summary>
    public static JsonArray All() =>
    [
        Tool("get_state", "Panels of Trifora",
            "The two panels of Trifora, the user's file manager: the folder each one shows, which one is active, the file under the cursor and the files the user has marked.",
            readOnly: true),
        Tool("get_selection", "Files selected in Trifora",
            "The absolute paths of the files the user has marked in a panel of Trifora, one a line; when nothing is marked, the file under the cursor. Use it when the user speaks of the files selected or open in Trifora.",
            new JsonObject { ["panel"] = PanelProperty() }, readOnly: true),
        Tool("show_path", "Show a folder or file",
            "Shows a folder in a panel of Trifora, or the folder of a file with the cursor on the file, and brings Trifora to the front.",
            new JsonObject { ["path"] = PathProperty(), ["panel"] = PanelProperty() }, ["path"]),
        Tool("mark_files", "Mark files",
            "Marks files of one folder in a panel of Trifora, going to that folder first, so that the user sees them selected and can copy, compare or open them.",
            new JsonObject { ["paths"] = PathsProperty(), ["panel"] = PanelProperty() }, ["paths"]),
        Tool("show_files", "List files",
            "Shows a list of files, from any folders, in the active panel of Trifora, as a list of search results that the user can browse, view, compare and copy: for example the files an agent has changed.",
            new JsonObject { ["paths"] = PathsProperty() }, ["paths"]),
        Tool("view_file", "View a file",
            "Opens a text file in Trifora's viewer, with syntax colours and line numbers, at a line if given.",
            new JsonObject
            {
                ["path"] = PathProperty(),
                ["line"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["description"] = "The line to show, from 1." },
            },
            ["path"]),
        Tool("compare_files", "Compare two files",
            "Opens Trifora's comparison of two files side by side, their differences highlighted, so that the user can review a change.",
            new JsonObject { ["left"] = PathProperty(), ["right"] = PathProperty() }, ["left", "right"]),
    ];

    public const string Instructions =
        "Trifora is the user's file manager, with two panels, on this computer. Use get_selection when the user refers to the files "
        + "selected or open in Trifora, and get_state to know which folders they are looking at. To show the user something, use "
        + "show_path, mark_files, show_files, view_file or compare_files: they only change what Trifora shows, never the files.";

    /// <summary>A string argument, or null when it is missing or not a string.</summary>
    public static string? TextOf(JsonObject arguments, string name) =>
        arguments[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>An integer argument, also when sent as a number with decimals.</summary>
    public static int? NumberOf(JsonObject arguments, string name)
    {
        if (arguments[name] is not JsonValue value)
        {
            return null;
        }
        if (value.TryGetValue<int>(out var whole))
        {
            return whole;
        }
        return value.TryGetValue<double>(out var number) && double.IsFinite(number) ? (int)Math.Clamp(number, int.MinValue, int.MaxValue) : null;
    }

    /// <summary>A list of strings; null when it is missing, empty or holds anything else.</summary>
    public static IReadOnlyList<string>? TextsOf(JsonObject arguments, string name)
    {
        if (arguments[name] is not JsonArray array || array.Count == 0)
        {
            return null;
        }
        var list = new List<string>();
        foreach (var item in array)
        {
            if (item is not JsonValue value || !value.TryGetValue<string>(out var text))
            {
                return null;
            }
            list.Add(text);
        }
        return list;
    }
}

/// <summary>
/// The Model Context Protocol (JSON-RPC 2.0) as Trifora speaks it to an
/// agent: a message in, the reply out. The tools themselves run in the app.
/// </summary>
public sealed class McpServer(string version, Func<string, JsonObject, McpToolResult> callTool)
{
    public static readonly IReadOnlyList<string> ProtocolVersions = ["2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"];

    /// <summary>JSON as written to agents: slashes and accents as they are.</summary>
    public static readonly JsonSerializerOptions Writing = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The reply to one line sent by the client; null for a notification, which gets none.</summary>
    public string? Handle(string line)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(line);
        }
        catch (JsonException)
        {
            return Encode(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = null, ["error"] = Error(-32700, "Parse error") });
        }
        if (parsed is not JsonObject message || McpTools.TextOf(message, "method") is not { } method)
        {
            // A reply of the client to a request of ours: none are sent.
            if (parsed is JsonObject reply && (reply.ContainsKey("result") || reply.ContainsKey("error")))
            {
                return null;
            }
            return Encode(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = null, ["error"] = Error(-32600, "Invalid Request") });
        }
        if (message["id"] is not { } id)
        {
            return null;
        }
        var parameters = message["params"] as JsonObject ?? [];
        string Reply(JsonObject result) => Encode(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result });
        string Failure(int code, string text) => Encode(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["error"] = Error(code, text) });
        switch (method)
        {
            case "initialize":
                var asked = McpTools.TextOf(parameters, "protocolVersion") ?? "";
                return Reply(new JsonObject
                {
                    ["protocolVersion"] = ProtocolVersions.Contains(asked) ? asked : ProtocolVersions[0],
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = "trifora", ["title"] = "Trifora", ["version"] = version },
                    ["instructions"] = McpTools.Instructions,
                });
            case "ping":
                return Reply([]);
            case "tools/list":
                return Reply(new JsonObject { ["tools"] = McpTools.All() });
            case "tools/call":
                if (McpTools.TextOf(parameters, "name") is not { } name)
                {
                    return Failure(-32602, "Missing tool name");
                }
                if (!McpTools.Names.Contains(name))
                {
                    return Failure(-32602, "Unknown tool: " + name);
                }
                var arguments = parameters["arguments"] is JsonObject given ? (JsonObject)given.DeepClone() : [];
                var result = callTool(name, arguments);
                return Reply(new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = result.Text }),
                    ["isError"] = result.IsError,
                });
            default:
                return Failure(-32601, "Method not found: " + method);
        }
    }

    private static JsonObject Error(int code, string text) => new() { ["code"] = code, ["message"] = text };

    private static string Encode(JsonObject message) => message.ToJsonString(Writing);

    /// <summary>Answers the lines read until there are no more (the client closed standard input): the loop of <c>Trifora --mcp</c>.</summary>
    public void Serve(Func<string?> readLine, Action<string> write)
    {
        while (readLine() is { } line)
        {
            if (line.Trim().Length == 0)
            {
                continue;
            }
            if (Handle(line) is { } reply)
            {
                write(reply);
            }
        }
    }
}
