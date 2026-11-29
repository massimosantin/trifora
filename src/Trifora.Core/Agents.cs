namespace Trifora.Core;

/// <summary>A coding agent that runs in a terminal, started in the folder of a panel by Commands → Launch Agent Here.</summary>
/// <remarks>Ported from Bifora's <c>Agents.swift</c>.</remarks>
public sealed record AgentPreset(string Name, string Command)
{
    public static readonly IReadOnlyList<AgentPreset> Known =
    [
        new("Claude Code", "claude"),
        new("Codex", "codex"),
        new("Gemini CLI", "gemini"),
        new("Aider", "aider"),
        new("OpenCode", "opencode"),
    ];

    public const string DefaultCommand = "claude";

    /// <summary>The preset of a command, if it is one of them exactly.</summary>
    public static AgentPreset? For(string command)
    {
        var trimmed = command.Trim();
        return Known.FirstOrDefault(p => p.Command == trimmed);
    }
}

/// <summary>Where the agent starts.</summary>
public enum AgentFolder
{
    /// <summary>The folder the panel shows.</summary>
    Panel,

    /// <summary>The top of the repository the panel is in; the folder shown outside one.</summary>
    Repository,
}

public static class AgentFolders
{
    /// <summary>The folder for a panel showing <paramref name="folder"/>, inside the repository at <paramref name="repositoryRoot"/> if any.</summary>
    public static string Resolve(this AgentFolder choice, string folder, string? repositoryRoot) =>
        choice == AgentFolder.Repository ? repositoryRoot ?? folder : folder;
}
