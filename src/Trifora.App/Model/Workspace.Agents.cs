using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// What is there for agents and for chats with a language model: the tools
/// of the MCP server, the requests of the <c>trifora</c> command, Copy as
/// Context and Launch Agent Here.
/// </summary>
/// <remarks>
/// As Bifora's <c>MainWindowController+Agents.swift</c> (the tools, which read
/// the panels and show files, never change them) and, in
/// <c>MainWindowController.swift</c>, openFromCommandLine, copyAsContext and launchAgent.
/// Everything here runs on the UI thread.
/// </remarks>
public sealed partial class Workspace
{
    /// <summary>Trifora should come to the front, where the user sees what was shown.</summary>
    public event Action? ForwardRequested;

    /// <summary>Raised when agents are allowed or no longer: the MCP server starts or stops.</summary>
    public event Action? AgentSettingsChanged;

    /// <summary>Allows agents or not, and writes the settings at once: <c>Trifora --mcp</c> reads them.</summary>
    public void SetAcceptsAgents(bool accepts)
    {
        Settings.AcceptsAgents = accepts;
        SaveSettings();
        AgentSettingsChanged?.Invoke();
    }

    /// <summary>The last text Copy as Context made, for the tests.</summary>
    public ContextText? LastContext { get; private set; }

    private bool CanExecuteAgent(CommandId id) => id switch
    {
        // Copy as Context reads real files: not inside an archive.
        CommandId.CopyAsContext => !Active.InArchive,
        _ => true,
    };

    private async Task ExecuteAgent(CommandId id)
    {
        switch (id)
        {
            case CommandId.CopyAsContext:
                await CopyAsContext();
                break;
            case CommandId.LaunchAgent:
                LaunchAgent();
                break;
        }
    }

    /// <summary>The folder the active panel is in: for an archive, the folder of the archive.</summary>
    private static string WorkingDirectory(FilePanel panel) =>
        panel.Archive is { } location ? Paths.Parent(location.Archive) ?? panel.Directory : panel.Directory;

    // Launch Agent Here

    /// <summary>
    /// Commands → Launch Agent Here: the coding agent chosen in the settings
    /// (<c>claude</c> unless changed) in a terminal, in the folder of the active
    /// panel or at the top of its repository.
    /// </summary>
    public void LaunchAgent()
    {
        var folder = WorkingDirectory(Active);
        var directory = Settings.AgentFolder.Resolve(folder, Settings.AgentFolder == AgentFolder.Repository ? ContextGit.Root(folder) : null);
        try
        {
            // In the terminal of the settings, as Open Terminal Here.
            OpenInTerminal(Settings.AgentCommandOrDefault, directory);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _ = _dialogs.ShowError(e.Message);
        }
    }

    // Copy as Context

    /// <summary>
    /// File → Copy as Context: the marked files, or the one under the cursor,
    /// folders with the files inside, as one text to paste into a chat with a
    /// language model. A notice says what went in.
    /// </summary>
    public async Task CopyAsContext()
    {
        var panel = Active;
        var targets = panel.Targets().Select(t => t.Path).ToList();
        if (panel.InArchive || targets.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        var gitRoot = ContextGit.Root(WorkingDirectory(panel));
        var basePath = gitRoot ?? panel.Directory;
        var format = Settings.ContextFormat;
        ShowNotice(L("Preparazione del contesto…"));
        var files = await Task.Run(() => ContextExport.Collect(targets, basePath, gitRoot).ToList());
        // Secrets are not handed to a language model without a word.
        var (choice, found) = await AskAboutSecrets(files.Select(f => f.FullPath), L("copiarli come contesto"), offersExclude: true);
        switch (choice)
        {
            case SecretsChoice.Cancel:
                ShowNotice(L("Copia come contesto annullata."));
                return;
            case SecretsChoice.Exclude:
                var left = found.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
                files.RemoveAll(f => left.Contains(f.FullPath));
                break;
        }
        var result = await Task.Run(() => ContextExport.Make(files, format));
        LastContext = result;
        string Number(int value) => Formatter.Number(value);
        var skipped = result.Skipped.Select(file => file.Path + " — " + file.Reason switch
        {
            SkipReason.Binary => L("binario"),
            SkipReason.TooLarge => L("più di %@", Formatter.Abbreviated(ContextExport.FileLimit)),
            SkipReason.OverLimit => L("oltre il limite di %@", Formatter.Abbreviated(ContextExport.TotalLimit)),
            _ => L("illeggibile"),
        }).ToList();
        var details = skipped.Count == 0 ? "" : "\n" + string.Join('\n', skipped.Take(5)) + (skipped.Count > 5 ? "\n…" : "");
        if (result.Files.Count == 0)
        {
            _dialogs.Beep();
            ShowNotice(L("Nessun file di testo da copiare.") + details);
            return;
        }
        ClipboardText = result.Text;
        var text = L("File copiati come contesto: %@, circa %@ token", Number(result.Files.Count), Number(result.EstimatedTokens));
        if (skipped.Count > 0)
        {
            text += "  ·  " + L("Esclusi: %@", Number(skipped.Count));
        }
        ShowNotice(text + details);
    }

    // The trifora command

    /// <summary>
    /// What <c>trifora</c> on the command line asks: each folder in a new tab of
    /// its side (or in the tab shown), a file in its folder with the cursor on
    /// it; the side of the last one becomes active. Then the viewer or the
    /// comparison, if asked.
    /// </summary>
    public McpToolResult OpenFromCommandLine(LaunchRequest request)
    {
        var shown = new List<string>();
        foreach (var target in request.Targets)
        {
            var side = target.Side switch { LaunchSide.Left => Side.Left, LaunchSide.Right => Side.Right, _ => ActiveSide };
            var pane = Panel(side);
            if (RemoteAddress.IsAddress(target.Path))
            {
                // A server or a container: the panel connects as from the command line.
                if (RemoteLocation.Parse(target.Path) is null)
                {
                    return McpToolResult.Failure("Not an address Trifora can open: " + target.Path);
                }
                if (request.SameTab)
                {
                    pane.Navigate(target.Path);
                }
                else
                {
                    pane.NewTab(target.Path);
                }
                SetActive(side);
                shown.Add(target.Path);
                continue;
            }
            string folder;
            string? name = null;
            if (Directory.Exists(target.Path))
            {
                folder = target.Path;
            }
            else if (File.Exists(target.Path) && Paths.Parent(target.Path) is { } parent)
            {
                folder = parent;
                name = Paths.LastComponent(target.Path);
            }
            else
            {
                return McpToolResult.Failure("Nothing at " + target.Path);
            }
            if (name?.StartsWith('.') == true || Paths.LastComponent(folder).StartsWith('.'))
            {
                ShowHiddenFiles();
            }
            if (request.SameTab)
            {
                pane.Navigate(folder, name);
            }
            else
            {
                pane.NewTab(folder);
                if (name is not null)
                {
                    pane.Navigate(folder, name, recordHistory: false);
                }
            }
            SetActive(side);
            shown.Add(target.Path);
        }
        if (request.View is { } view)
        {
            View(view, request.ViewLine);
        }
        if (request.Compare is [var left, var right])
        {
            CompareRequested?.Invoke(new CompareRequest(left, right, left, right));
        }
        ForwardRequested?.Invoke();
        Changed?.Invoke();
        if (request.View is null && request.Compare is null)
        {
            Requested?.Invoke(UiRequest.FocusPanel);
        }
        return new McpToolResult(string.Join('\n', shown));
    }

    private void ShowHiddenFiles()
    {
        if (!Settings.ShowHidden)
        {
            _ = Execute(CommandId.ToggleHidden);
        }
    }

    // The tools of the MCP server

    /// <summary>Runs a tool asked by an agent; on the UI thread.</summary>
    public McpToolResult RunAgentTool(string name, JsonObject arguments) => name switch
    {
        "get_state" => AgentState(),
        "get_selection" => AgentSelection(arguments),
        "show_path" => AgentShowPath(arguments),
        "mark_files" => AgentMarkFiles(arguments),
        "show_files" => AgentShowFiles(arguments),
        "view_file" => AgentViewFile(arguments),
        "compare_files" => AgentCompareFiles(arguments),
        _ => McpToolResult.Failure("Unknown tool: " + name),
    };

    private const string PanelError = "panel must be active, other, left or right.";

    private (FilePanel Panel, string Side)? AgentPanel(JsonObject arguments)
    {
        var isLeft = ActiveSide == Side.Left;
        return (McpTools.TextOf(arguments, "panel") ?? "active") switch
        {
            "active" => (Active, isLeft ? "left" : "right"),
            "other" => (Other, isLeft ? "right" : "left"),
            "left" => (Left, "left"),
            "right" => (Right, "right"),
            _ => null,
        };
    }

    /// <summary>An absolute path, <c>~</c> allowed; null for anything else.</summary>
    private static string? AgentPath(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }
        var expanded = Paths.ExpandTilde(trimmed);
        return Path.IsPathFullyQualified(expanded) ? Paths.Standardize(expanded) : null;
    }

    private static List<string>? AgentPaths(JsonObject arguments, string name)
    {
        if (McpTools.TextsOf(arguments, name) is not { } list)
        {
            return null;
        }
        var paths = list.Select(AgentPath).ToList();
        return paths.All(p => p is not null) ? paths.Select(p => p!).ToList() : null;
    }

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static JsonObject AgentDescription(FilePanel panel)
    {
        var kind = panel.InResults ? "list of files" : panel.InArchive ? "archive" : "folder";
        var description = new JsonObject();
        if (panel.CursorItem is { IsParentEntry: false } cursor)
        {
            description["cursor"] = cursor.Path;
        }
        description["items"] = panel.Items.Count(i => !i.IsParentEntry);
        description["kind"] = kind;
        description["location"] = panel.Directory;
        var marked = panel.Items.Where(i => !i.IsParentEntry && panel.IsMarked(i)).ToList();
        description["marked"] = new JsonArray([.. marked.Take(1000).Select(i => (JsonNode)i.Path)]);
        if (marked.Count > 1000)
        {
            description["markedCount"] = marked.Count;
        }
        return description;
    }

    private McpToolResult AgentState()
    {
        var state = new JsonObject
        {
            ["active"] = ActiveSide == Side.Left ? "left" : "right",
            ["left"] = AgentDescription(Left),
            ["right"] = AgentDescription(Right),
        };
        return new McpToolResult(state.ToJsonString(Pretty));
    }

    private McpToolResult AgentSelection(JsonObject arguments)
    {
        if (AgentPanel(arguments) is not var (panel, side))
        {
            return McpToolResult.Failure(PanelError);
        }
        var marked = panel.Items.Where(i => !i.IsParentEntry && panel.IsMarked(i)).ToList();
        var chosen = marked.Count > 0 ? marked : panel.CursorItem is { IsParentEntry: false } cursor ? [cursor] : [];
        return chosen.Count == 0
            ? new McpToolResult($"Nothing is selected in the {side} panel of Trifora.")
            : new McpToolResult(string.Join('\n', chosen.Select(i => i.Path)));
    }

    private McpToolResult AgentShowPath(JsonObject arguments)
    {
        if (AgentPanel(arguments) is not var (panel, side))
        {
            return McpToolResult.Failure(PanelError);
        }
        if (McpTools.TextOf(arguments, "path") is { } address && RemoteAddress.IsAddress(address.Trim()))
        {
            // A server or a container: the panel connects as from the command line; errors are said in the panel.
            if (RemoteLocation.Parse(address.Trim()) is null)
            {
                return McpToolResult.Failure("Not an address Trifora can open: " + address.Trim());
            }
            panel.Navigate(address.Trim());
            Changed?.Invoke();
            ForwardRequested?.Invoke();
            return new McpToolResult($"Showing {address.Trim()} in the {side} panel of Trifora.");
        }
        if (AgentPath(McpTools.TextOf(arguments, "path")) is not { } path)
        {
            return McpToolResult.Failure("path must be an absolute path.");
        }
        var isFolder = Directory.Exists(path);
        if (!isFolder && !File.Exists(path))
        {
            return McpToolResult.Failure("Nothing at " + path + ".");
        }
        if (Paths.LastComponent(path).StartsWith('.'))
        {
            ShowHiddenFiles();
        }
        var shown = isFolder ? panel.Navigate(path) : Paths.Parent(path) is { } folder && panel.Navigate(folder, Paths.LastComponent(path));
        if (!shown)
        {
            return McpToolResult.Failure("Trifora could not open " + path + ".");
        }
        Changed?.Invoke();
        ForwardRequested?.Invoke();
        return new McpToolResult($"Shown {path} in the {side} panel of Trifora.");
    }

    private McpToolResult AgentMarkFiles(JsonObject arguments)
    {
        if (AgentPanel(arguments) is not var (panel, side))
        {
            return McpToolResult.Failure(PanelError);
        }
        if (AgentPaths(arguments, "paths") is not { } paths)
        {
            return McpToolResult.Failure("paths must be a list of absolute paths.");
        }
        var folder = Paths.Parent(paths[0]);
        if (folder is null || !paths.All(p => Paths.Parent(p) is { } parent && Paths.Same(parent, folder)))
        {
            return McpToolResult.Failure("The files must all be in one folder: show_files lists files of several folders.");
        }
        var missing = paths.Where(p => FileNode.Of(p) is null).ToList();
        if (missing.Count > 0)
        {
            return McpToolResult.Failure("Not found: " + string.Join(", ", missing));
        }
        var names = paths.Select(Paths.LastComponent).Distinct().ToList();
        if (names.Any(n => n.StartsWith('.')))
        {
            ShowHiddenFiles();
        }
        if (panel.InResults || panel.InArchive || !Paths.Same(panel.Directory, folder))
        {
            if (!panel.Navigate(folder, names[0]))
            {
                return McpToolResult.Failure("Trifora could not open " + folder + ".");
            }
        }
        else
        {
            panel.SetCursor(names[0]);
        }
        panel.SetMarks(names);
        Changed?.Invoke();
        ForwardRequested?.Invoke();
        return new McpToolResult($"Marked {names.Count} file(s) in {folder}, in the {side} panel of Trifora.");
    }

    private McpToolResult AgentShowFiles(JsonObject arguments)
    {
        if (AgentPaths(arguments, "paths") is not { } paths)
        {
            return McpToolResult.Failure("paths must be a list of absolute paths.");
        }
        var seen = new HashSet<string>(Paths.Comparer);
        var existing = paths.Take(10_000).Where(p => seen.Add(p) && FileNode.Of(p) is not null).ToList();
        if (existing.Count == 0)
        {
            return McpToolResult.Failure("None of the paths exists.");
        }
        // The folder all of them are in: ".." goes back to it.
        var root = Paths.Parent(existing[0]) ?? existing[0];
        foreach (var path in existing.Skip(1))
        {
            while (!Paths.IsInside(path, root) && Paths.Parent(root) is { } up)
            {
                root = up;
            }
        }
        Active.ShowResults(root, existing);
        Changed?.Invoke();
        ForwardRequested?.Invoke();
        Requested?.Invoke(UiRequest.FocusPanel);
        var missing = paths.Count - existing.Count;
        return new McpToolResult($"Listed {existing.Count} file(s) under {root} in the active panel of Trifora."
            + (missing > 0 ? $" {missing} path(s) did not exist or were repeated." : ""));
    }

    private McpToolResult AgentViewFile(JsonObject arguments)
    {
        if (AgentPath(McpTools.TextOf(arguments, "path")) is not { } path)
        {
            return McpToolResult.Failure("path must be an absolute path.");
        }
        if (!File.Exists(path))
        {
            return McpToolResult.Failure("No file at " + path + ".");
        }
        var line = McpTools.NumberOf(arguments, "line") is { } given ? Math.Max(1, given) : (int?)null;
        View(path, line);
        ForwardRequested?.Invoke();
        return new McpToolResult("Opened " + path + " in Trifora's viewer"
            + (line is { } at ? " at line " + at.ToString(CultureInfo.InvariantCulture) + "." : "."));
    }

    private McpToolResult AgentCompareFiles(JsonObject arguments)
    {
        if (AgentPath(McpTools.TextOf(arguments, "left")) is not { } left || AgentPath(McpTools.TextOf(arguments, "right")) is not { } right)
        {
            return McpToolResult.Failure("left and right must be absolute paths.");
        }
        foreach (var path in new[] { left, right })
        {
            if (!File.Exists(path))
            {
                return McpToolResult.Failure("No file at " + path + ".");
            }
        }
        CompareRequested?.Invoke(new CompareRequest(left, right, left, right));
        ForwardRequested?.Invoke();
        return new McpToolResult($"Comparing {left} with {right} in Trifora.");
    }
}
