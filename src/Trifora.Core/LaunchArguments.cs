using System.Text.Json;
using System.Text.Json.Nodes;
using static Trifora.Core.Texts;

namespace Trifora.Core;

public enum LaunchSide { Left, Right, Active }

/// <summary>A folder (or a file: its folder, with the cursor on it) for a side; absolute, or an <c>sftp://</c> or <c>docker://</c> address.</summary>
public sealed record LaunchTarget(LaunchSide Side, string Path);

/// <summary>
/// What <c>trifora</c> on the command line asks of Trifora: folders to show in
/// new tabs (or the current ones), a file to view, two files to compare.
/// </summary>
/// <remarks>Ported from Bifora's <c>LaunchArguments.swift</c>.</remarks>
public sealed record LaunchRequest
{
    public IReadOnlyList<LaunchTarget> Targets { get; init; } = [];

    /// <summary>The tab shown changes folder instead of a new tab opening.</summary>
    public bool SameTab { get; init; }

    public string? View { get; init; }
    public int? ViewLine { get; init; }
    public IReadOnlyList<string>? Compare { get; init; }

    /// <summary>Nothing asked but to bring Trifora forward.</summary>
    public bool IsEmpty => Targets.Count == 0 && View is null && Compare is null;

    /// <summary>The local paths it names, to check that they exist.</summary>
    public IReadOnlyList<string> LocalPaths =>
        [.. Targets.Select(t => t.Path).Concat(View is null ? [] : [View]).Concat(Compare ?? []).Where(p => !RemoteAddress.IsAddress(p))];

    public bool Equals(LaunchRequest? other) =>
        other is not null && Targets.SequenceEqual(other.Targets) && SameTab == other.SameTab && View == other.View
        && ViewLine == other.ViewLine && (Compare ?? []).SequenceEqual(other.Compare ?? []) && (Compare is null) == (other.Compare is null);

    public override int GetHashCode() => HashCode.Combine(Targets.Count, SameTab, View, ViewLine, Compare?.Count);

    public string Encoded()
    {
        var targets = new JsonArray();
        foreach (var target in Targets)
        {
            targets.Add((JsonNode)new JsonObject { ["side"] = target.Side.ToString().ToLowerInvariant(), ["path"] = target.Path });
        }
        var json = new JsonObject { ["targets"] = targets, ["sameTab"] = SameTab };
        if (View is not null)
        {
            json["view"] = View;
        }
        if (ViewLine is { } line)
        {
            json["viewLine"] = line;
        }
        if (Compare is not null)
        {
            json["compare"] = new JsonArray([.. Compare.Select(p => (JsonNode)p)]);
        }
        return json.ToJsonString(McpServer.Writing);
    }

    public static LaunchRequest? Decode(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject json)
            {
                return null;
            }
            var targets = new List<LaunchTarget>();
            if (json["targets"] is JsonArray list)
            {
                foreach (var item in list.OfType<JsonObject>())
                {
                    if (McpTools.TextOf(item, "path") is not { } path
                        || !Enum.TryParse<LaunchSide>(McpTools.TextOf(item, "side"), ignoreCase: true, out var side))
                    {
                        return null;
                    }
                    targets.Add(new LaunchTarget(side, path));
                }
            }
            return new LaunchRequest
            {
                Targets = targets,
                SameTab = json["sameTab"] is JsonValue same && same.TryGetValue<bool>(out var isSame) && isSame,
                View = McpTools.TextOf(json, "view"),
                ViewLine = McpTools.NumberOf(json, "viewLine"),
                Compare = McpTools.TextsOf(json, "compare"),
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>What the arguments of <c>trifora</c> mean.</summary>
public abstract record LaunchCommand
{
    public sealed record Request(LaunchRequest Value) : LaunchCommand;
    public sealed record Help : LaunchCommand;
    public sealed record Version : LaunchCommand;
    public sealed record Failure(string Message) : LaunchCommand;
}

/// <summary>Addresses of remote places, which the command passes on as they are.</summary>
public static class RemoteAddress
{
    public static bool IsAddress(string text) =>
        text.StartsWith("sftp://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("docker://", StringComparison.OrdinalIgnoreCase);
}

/// <summary>The arguments <c>trifora</c> takes on the command line.</summary>
public static class LaunchArguments
{
    /// <summary>The name of the command; the program itself is called Trifora.</summary>
    public const string CommandName = "trifora";

    /// <summary>The first argument the Windows shim, <c>trifora.cmd</c>, passes: what follows are the command's arguments.</summary>
    public const string CommandMarker = "--cli";

    private static readonly HashSet<string> Options = new(StringComparer.Ordinal)
    {
        "-l", "--left", "-r", "--right", "-s", "--same-tab", "--view", "--compare", "-h", "--help", "-v", "--version", "--",
    };

    /// <summary>
    /// Whether the program was started as the <c>trifora</c> command (by that
    /// name, through the shim, or with one of its options or a path first)
    /// rather than as the app. <paramref name="program"/> is the path the
    /// program was started by, <paramref name="arguments"/> the rest.
    /// </summary>
    public static bool IsCommandLine(string? program, IReadOnlyList<string> arguments)
    {
        if (program is not null && Path.GetFileName(program) == CommandName)
        {
            return true;
        }
        if (arguments.Count == 0)
        {
            return false;
        }
        var first = arguments[0];
        if (first == CommandMarker)
        {
            return true;
        }
        if (first is "--from-cli" or "--mcp")
        {
            return false;
        }
        if (Options.Contains(first) || first.StartsWith("--", StringComparison.Ordinal))
        {
            return true;
        }
        // A short option, even one that does not exist: the command says so.
        if (first.Length == 2 && first[0] == '-')
        {
            return true;
        }
        // A path, not the -Key value pairs some systems pass.
        return !first.StartsWith('-');
    }

    /// <summary>The arguments of the command, without the shim's marker.</summary>
    public static IReadOnlyList<string> CommandArguments(IReadOnlyList<string> arguments) =>
        arguments.Count > 0 && arguments[0] == CommandMarker ? [.. arguments.Skip(1)] : arguments;

    /// <summary>The meaning of the arguments (the program name left out), relative paths taken from <paramref name="workingDirectory"/>.</summary>
    public static LaunchCommand Parse(IReadOnlyList<string> arguments, string workingDirectory)
    {
        var targets = new List<LaunchTarget>();
        var sameTab = false;
        string? view = null;
        int? viewLine = null;
        List<string>? compare = null;
        var index = 0;
        var onlyPaths = false;
        string Resolve(string path) =>
            RemoteAddress.IsAddress(path) ? path : Paths.Standardize(Path.GetFullPath(Paths.ExpandTilde(path), workingDirectory));
        // The value after an option, when the next argument is one.
        string? Value()
        {
            if (index + 1 >= arguments.Count)
            {
                return null;
            }
            var next = arguments[index + 1];
            if (!onlyPaths && next.StartsWith('-') && next != "-")
            {
                return null;
            }
            index++;
            return next;
        }
        while (index < arguments.Count)
        {
            var argument = arguments[index];
            if (onlyPaths || !argument.StartsWith('-') || argument == "-")
            {
                targets.Add(new LaunchTarget(LaunchSide.Active, Resolve(argument)));
                index++;
                continue;
            }
            switch (argument)
            {
                case "--":
                    onlyPaths = true;
                    break;
                case "-h" or "--help":
                    return new LaunchCommand.Help();
                case "-v" or "--version":
                    return new LaunchCommand.Version();
                case "-l" or "--left" or "-r" or "--right":
                    var side = argument.Contains('l', StringComparison.Ordinal) ? LaunchSide.Left : LaunchSide.Right;
                    targets.Add(new LaunchTarget(side, Resolve(Value() ?? ".")));
                    break;
                case "-s" or "--same-tab":
                    sameTab = true;
                    break;
                case "--view":
                    if (Value() is not { } file)
                    {
                        return new LaunchCommand.Failure(L("--view vuole un file"));
                    }
                    // file:30 is the line 30 of the file.
                    var colon = file.LastIndexOf(':');
                    if (colon > 0 && int.TryParse(file[(colon + 1)..], System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var line) && line > 0)
                    {
                        view = Resolve(file[..colon]);
                        viewLine = line;
                    }
                    else
                    {
                        view = Resolve(file);
                    }
                    break;
                case "--compare":
                    if (Value() is not { } first || Value() is not { } second)
                    {
                        return new LaunchCommand.Failure(L("--compare vuole due file"));
                    }
                    compare = [Resolve(first), Resolve(second)];
                    break;
                default:
                    if (argument.StartsWith("--left=", StringComparison.Ordinal) || argument.StartsWith("--right=", StringComparison.Ordinal))
                    {
                        var to = argument.StartsWith("--left=", StringComparison.Ordinal) ? LaunchSide.Left : LaunchSide.Right;
                        var path = argument[(argument.IndexOf('=', StringComparison.Ordinal) + 1)..];
                        targets.Add(new LaunchTarget(to, Resolve(path.Length == 0 ? "." : path)));
                    }
                    else
                    {
                        return new LaunchCommand.Failure(L("Opzione sconosciuta: %@", argument));
                    }
                    break;
            }
            index++;
        }
        return new LaunchCommand.Request(new LaunchRequest { Targets = targets, SameTab = sameTab, View = view, ViewLine = viewLine, Compare = compare });
    }

    /// <summary>What <c>trifora --help</c> prints.</summary>
    public static string Usage
    {
        get
        {
            (string Option, string Meaning)[] options =
            [
                (L("percorso"), L("apre il percorso in una nuova scheda del pannello attivo")),
                ("-l, --left [" + L("percorso") + "]", L("apre il percorso, o la cartella corrente, a sinistra")),
                ("-r, --right [" + L("percorso") + "]", L("apre il percorso, o la cartella corrente, a destra")),
                ("-s, --same-tab", L("cambia la scheda mostrata invece di aprirne una nuova")),
                ("--view " + L("file") + "[:" + L("riga") + "]", L("apre il file nel visualizzatore, alla riga")),
                ("--compare " + L("file") + " " + L("file"), L("confronta due file")),
                ("-v, --version", L("la versione")),
                ("-h, --help", L("questo aiuto")),
            ];
            var width = options.Max(o => o.Option.Length);
            var lines = new List<string> { L("Uso: trifora [opzioni] [percorso…]"), "" };
            lines.AddRange(options.Select(o => "  " + o.Option.PadRight(width + 2) + o.Meaning));
            lines.Add("");
            lines.Add(L("Un file si apre nella sua cartella, con il cursore sopra; valgono anche gli indirizzi sftp:// e docker://."));
            lines.Add(L("Il comando usa il Trifora attivo per ultimo, e lo apre se non è in esecuzione."));
            return string.Join('\n', lines);
        }
    }
}
