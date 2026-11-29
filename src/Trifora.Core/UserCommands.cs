using System.Text.Json;
using System.Text.Json.Serialization;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>Where a command of the user's own runs.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<UserCommandMode>))]
public enum UserCommandMode
{
    /// <summary>In the output pane, like the command line.</summary>
    [JsonStringEnumMemberName("console")] Console,
    /// <summary>In a window of the terminal chosen in the settings.</summary>
    [JsonStringEnumMemberName("terminal")] Terminal,
    /// <summary>Out of sight: only a failure is shown.</summary>
    [JsonStringEnumMemberName("background")] Background,
}

/// <summary>
/// A command of the user's own, run on the files of the panels: its line
/// holds placeholders such as <c>{files}</c> and <c>{other}</c>, filled in when it runs.
/// </summary>
/// <param name="AsksFirst">Shows the command, filled in, and asks before running it.</param>
/// <remarks>Ported from Bifora's <c>UserCommands.swift</c>; the list is kept as the same JSON.</remarks>
public sealed record UserCommand(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("command")] string Command,
    [property: JsonPropertyName("mode")] UserCommandMode Mode = UserCommandMode.Console,
    [property: JsonPropertyName("asksFirst")] bool AsksFirst = false)
{
    /// <summary>What the menu shows: the name, or the command when it has none.</summary>
    [JsonIgnore]
    public string Title => Name.Length == 0 ? Command : Name;

    /// <summary>A list kept as JSON, as Bifora keeps it in its preferences; nothing for text that is not one.</summary>
    public static IReadOnlyList<UserCommand> Decode(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize(json, UserCommandJson.Default.ListUserCommand) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string Encode(IEnumerable<UserCommand> commands) =>
        JsonSerializer.Serialize(commands.ToList(), UserCommandJson.Default.ListUserCommand);

    /// <summary>The list in a file; nothing when the file is missing or damaged.</summary>
    public static IReadOnlyList<UserCommand> Load(string file)
    {
        try
        {
            return File.Exists(file) ? Decode(File.ReadAllText(file)) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Writes the list atomically: a new file, then a rename.</summary>
    public static void Save(IEnumerable<UserCommand> commands, string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temporary = file + ".tmp";
            File.WriteAllText(temporary, Encode(commands));
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not being able to save must never stop the app.
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(List<UserCommand>))]
internal sealed partial class UserCommandJson : JsonSerializerContext;

/// <summary>What the placeholders stand for, read from the panels when a command runs.</summary>
/// <param name="Files">The marked files of the active panel, else the one under the cursor.</param>
/// <param name="File">The file under the cursor of the active panel.</param>
/// <param name="Directory">The folder of the active panel.</param>
/// <param name="OtherDirectory">The folder of the other panel, when it is a folder on this computer.</param>
/// <param name="OtherFile">The file under the cursor of the other panel.</param>
/// <param name="Repository">The top of the git repository of the active panel.</param>
public sealed record UserCommandContext(
    IReadOnlyList<string> Files, string? File, string Directory, string? OtherDirectory = null, string? OtherFile = null, string? Repository = null);

/// <summary>Why a command cannot be filled in.</summary>
public sealed class UserCommandException : Exception
{
    public enum Reason
    {
        /// <summary>A placeholder that does not exist, as <c>{fiels}</c>.</summary>
        UnknownPlaceholder,
        /// <summary>A placeholder with nothing to stand for, as <c>{otherFile}</c> with no file under the other cursor.</summary>
        NothingFor,
        /// <summary>A question of <c>{ask:…}</c> was cancelled.</summary>
        Cancelled,
    }

    public UserCommandException(Reason kind, string placeholder = "") : base(Describe(kind, placeholder))
    {
        Kind = kind;
        Placeholder = placeholder;
    }

    public UserCommandException()
    {
    }

    public UserCommandException(string message) : base(message)
    {
    }

    public UserCommandException(string message, Exception innerException) : base(message, innerException)
    {
    }

    public Reason Kind { get; }
    public string Placeholder { get; } = "";

    private static string Describe(Reason kind, string name) => kind switch
    {
        Reason.UnknownPlaceholder => L("Segnaposto sconosciuto: {%@}", name),
        Reason.NothingFor => L("Niente da mettere al posto di {%@}", name),
        _ => L("Annullato"),
    };
}

/// <summary>
/// Fills in the placeholders of a command. Each value is quoted for the
/// shell, so it must not be put in quotes in the command; <c>{{</c> and
/// <c>}}</c> stand for the braces themselves.
/// </summary>
public static class UserCommandTemplate
{
    public static IReadOnlyList<string> Placeholders { get; } = ["file", "files", "name", "base", "ext", "dir", "other", "otherFile", "repo"];

    /// <summary>
    /// The command with every placeholder filled; <paramref name="ask"/> answers
    /// the questions of <c>{ask:Question}</c> (null cancels), each asked once.
    /// </summary>
    public static string Expand(string template, UserCommandContext context, Func<string, string>? quote = null, Func<string, string?>? ask = null) =>
        ExpandAsync(template, context, quote, question => Task.FromResult(ask?.Invoke(question))).GetAwaiter().GetResult();

    /// <summary>As <see cref="Expand"/>, with questions that take their time (a dialog).</summary>
    public static async Task<string> ExpandAsync(
        string template, UserCommandContext context, Func<string, string>? quote, Func<string, Task<string?>> ask)
    {
        quote ??= ShellQuote.Posix;
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        var result = new System.Text.StringBuilder();
        foreach (var (text, isPlaceholder) in Pieces(template))
        {
            if (!isPlaceholder)
            {
                result.Append(text);
                continue;
            }
            if (text.StartsWith("ask:", StringComparison.Ordinal))
            {
                var question = text[4..].Trim();
                if (!answers.TryGetValue(question, out var answer))
                {
                    answer = await ask(question.Length == 0 ? L("Valore:") : question).ConfigureAwait(true)
                        ?? throw new UserCommandException(UserCommandException.Reason.Cancelled);
                    answers[question] = answer;
                }
                result.Append(quote(answer));
                continue;
            }
            result.Append(Value(text, context, quote));
        }
        return result.ToString();
    }

    private static string Value(string name, UserCommandContext context, Func<string, string> quote)
    {
        string Required(string? value) => string.IsNullOrEmpty(value) ? throw new UserCommandException(UserCommandException.Reason.NothingFor, name) : value;
        var file = context.File ?? (context.Files.Count > 0 ? context.Files[0] : null);
        string FileName() => Path.GetFileName(Required(file));
        switch (name)
        {
            case "file":
                return quote(Required(file));
            case "files":
                return context.Files.Count == 0
                    ? throw new UserCommandException(UserCommandException.Reason.NothingFor, name)
                    : string.Join(' ', context.Files.Select(quote));
            case "name":
                return quote(FileName());
            case "base":
                var fileName = FileName();
                return quote(fileName.StartsWith('.') ? fileName : Path.GetFileNameWithoutExtension(fileName));
            case "ext":
                var named = FileName();
                return quote(named.StartsWith('.') ? "" : Path.GetExtension(named).TrimStart('.'));
            case "dir":
                return quote(context.Directory);
            case "other":
                return quote(Required(context.OtherDirectory));
            case "otherFile":
                return quote(Required(context.OtherFile));
            case "repo":
                return quote(Required(context.Repository));
            default:
                throw new UserCommandException(UserCommandException.Reason.UnknownPlaceholder, name);
        }
    }

    /// <summary>The placeholders of a command that do not exist.</summary>
    public static IReadOnlyList<string> UnknownPlaceholders(string template) =>
        Pieces(template).Where(p => p.IsPlaceholder && !p.Text.StartsWith("ask:", StringComparison.Ordinal) && !Placeholders.Contains(p.Text))
            .Select(p => p.Text).ToList();

    /// <summary>The text of a command cut into what stays as written and the names between braces.</summary>
    private static IEnumerable<(string Text, bool IsPlaceholder)> Pieces(string template)
    {
        var literal = new System.Text.StringBuilder();
        var index = 0;
        while (index < template.Length)
        {
            var c = template[index];
            var next = index + 1 < template.Length ? template[index + 1] : '\0';
            if (c == '{' && next == '{')
            {
                literal.Append('{');
                index += 2;
            }
            else if (c == '}' && next == '}')
            {
                literal.Append('}');
                index += 2;
            }
            else if (c == '{' && template.IndexOf('}', index + 1) is var close and > 0)
            {
                if (literal.Length > 0)
                {
                    yield return (literal.ToString(), false);
                    literal.Clear();
                }
                yield return (template[(index + 1)..close], true);
                index = close + 1;
            }
            else
            {
                literal.Append(c);
                index++;
            }
        }
        if (literal.Length > 0)
        {
            yield return (literal.ToString(), false);
        }
    }
}
