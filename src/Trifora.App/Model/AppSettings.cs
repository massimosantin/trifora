using System.Text.Json;
using System.Text.Json.Serialization;
using Trifora.Core;

namespace Trifora.App.Model;

/// <summary>One tab as kept between launches.</summary>
public sealed record SavedTab(string Path, SortKey SortKey = SortKey.Name, bool Descending = false);

/// <summary>The tabs of one side.</summary>
public sealed record SavedSide(IReadOnlyList<SavedTab> Tabs, int Selected = 0);

/// <summary>
/// Everything Trifora remembers between launches, in one JSON file in the
/// settings folder of the system: window and divider, tabs, formats, language,
/// theme and fonts, bookmarks, recent folders, command history.
/// </summary>
public sealed class AppSettings
{
    // Window
    public double? WindowX { get; set; }
    public double? WindowY { get; set; }
    public double WindowWidth { get; set; } = 1100;
    public double WindowHeight { get; set; } = 700;
    public bool WindowMaximized { get; set; }
    public double DividerRatio { get; set; } = 0.5;
    public bool ToolbarVisible { get; set; } = true;
    /// <summary>The items of the toolbar in order, by Bifora's identifiers ("goBack", "-" for a space); null for the defaults.</summary>
    public List<string>? ToolbarButtons { get; set; }
    public double OutputHeight { get; set; } = 180;

    // Panels
    public SavedSide? Left { get; set; }
    public SavedSide? Right { get; set; }
    public bool RightIsActive { get; set; }
    public bool ShowHidden { get; set; }

    /// <summary>The columns of each side after the name, as Bifora saves them ("size:80").</summary>
    public List<string>? LeftColumns { get; set; }
    public List<string>? RightColumns { get; set; }
    public PermissionsStyle PermissionsStyle { get; set; } = PermissionsStyle.Symbolic;
    public OwnerStyle OwnerStyle { get; set; } = OwnerStyle.Name;
    public bool TypeIntoCommandLine { get; set; } = true;

    // Formats and language
    public DateStyle DateStyle { get; set; } = DateStyle.DayMonthYear;
    public string CustomDatePattern { get; set; } = "dd/MM/yyyy HH:mm";
    public NumberStyle NumberStyle { get; set; } = NumberStyle.System;
    public SizeStyle SizeStyle { get; set; } = SizeStyle.Abbreviated;
    public string Language { get; set; } = Localization.System;

    // Appearance
    public string ThemeId { get; set; } = Theme.SystemId;
    public List<Theme> UserThemes { get; set; } = [];
    /// <summary>"system", "light" or "dark".</summary>
    public string Appearance { get; set; } = "system";
    /// <summary>How the locations dropdown and the bookmarks star are told from the tabs.</summary>
    public HeaderStyle HeaderStyle { get; set; } = HeaderStyle.Soft;
    public string? PanelFont { get; set; }
    public double PanelFontSize { get; set; } = 13;
    public string? CommandFont { get; set; }
    public double CommandFontSize { get; set; } = 13;
    /// <summary>The family of the viewer and of the comparison; null for the system's fixed-width one.</summary>
    public string? ViewerFont { get; set; }
    public string AppearancePage { get; set; } = "theme";

    // Viewer and comparison
    public bool ViewerColours { get; set; } = true;
    public bool ViewerLineNumbers { get; set; } = true;
    public bool ViewerWraps { get; set; }
    public double ViewerFontSize { get; set; } = DefaultViewerFontSize;
    public double ViewerWidth { get; set; } = 920;
    public double ViewerHeight { get; set; } = 700;
    public double CompareWidth { get; set; } = 1100;
    public double CompareHeight { get; set; } = 720;

    public const double DefaultViewerFontSize = 12;
    public const double SmallestViewerFontSize = 8;
    public const double LargestViewerFontSize = 32;

    // Lists
    public List<Dictionary<string, string>> Bookmarks { get; set; } = [];
    /// <summary>Whether a tab on a bookmarked folder shows the name of the bookmark instead of the folder's. On unless turned off.</summary>
    public bool BookmarkTabTitles { get; set; } = true;
    public List<string> RecentFolders { get; set; } = [];
    public List<string> CommandHistory { get; set; } = [];

    /// <summary>The SFTP servers connected to lately, the last one first, as their addresses (no passwords).</summary>
    public List<string> SftpServers { get; set; } = [];

    /// <summary>The address typed last in Connect to Server, before it kept a list: read only when there is no list.</summary>
    public string? LastServerAddress { get; set; }

    /// <summary>The last ten addresses typed in Connect to Server (SMB, WebDAV and the others the system mounts), the latest first; null until one is.</summary>
    public List<string>? ServerAddresses { get; set; }

    /// <summary>The hosts of <c>~/.ssh/config</c> taken off the lists of servers; the file is not touched.</summary>
    public List<string> HiddenSshHosts { get; set; } = [];

    // Containers (Settings → Containers)
    /// <summary>Docker and Podman containers in the menus, where docker or podman is installed. On unless turned off.</summary>
    public bool ShowsDocker { get; set; } = true;
    /// <summary>The pods of Kubernetes in the menus, and Commands → Kubernetes. Off unless turned on.</summary>
    public bool ShowsKubernetes { get; set; }
    /// <summary>The contexts where writing into a pod asks first, as patterns: <c>*prod*;live-*</c>.</summary>
    public string ProductionContexts { get; set; } = "*prod*";

    // Shell (Windows: "powershell" or "cmd")
    public string WindowsShell { get; set; } = "powershell";
    /// <summary>Where the command line runs: the terminal under the panels (the default, as in Bifora) or the output.</summary>
    public CommandLineMode CommandLineMode { get; set; } = CommandLineMode.Terminal;
    public string SettingsPage { get; set; } = "";

    // Tools
    public bool CleanupIncludesDerivedData { get; set; }

    // Agents: Launch Agent Here, the MCP server, Copy as Context
    public string AgentCommand { get; set; } = AgentPreset.DefaultCommand;
    public AgentFolder AgentFolder { get; set; } = AgentFolder.Panel;
    /// <summary>Whether agents may read the panels and show files through <c>Trifora --mcp</c>. Off unless turned on.</summary>
    public bool AcceptsAgents { get; set; }
    public ContextFormat ContextFormat { get; set; } = ContextFormat.Markdown;

    /// <summary>The command of Launch Agent Here: <c>claude</c> when none is set.</summary>
    [JsonIgnore]
    public string AgentCommandOrDefault => AgentCommand.Trim().Length == 0 ? AgentPreset.DefaultCommand : AgentCommand.Trim();

    // Editor, terminal and secrets (the user's own commands are kept in commands.json, as Bifora's JSON)
    /// <summary>The editor of F4: a known one by its identifier ("vscode"), or the path of another application; null for the system's.</summary>
    public string? Editor { get; set; }
    /// <summary>The terminal of Open Terminal Here and Run in Terminal: a known one ("iterm2"), or the path of another application; null for the system's.</summary>
    public string? Terminal { get; set; }
    /// <summary>Secret files in their colour, and a question before they leave (an archive, a server, git).</summary>
    public bool ProtectsSecrets { get; set; } = true;

    // Cloud
    /// <summary>Whether the icons of the files of a cloud folder tell if they are only in the cloud or on this computer. On unless turned off.</summary>
    public bool ShowsCloudState { get; set; } = true;

    // Git and recent changes
    /// <summary>Whether the git features are there: the Git menu, its toolbar buttons, branch and file states in the panels. Off unless turned on.</summary>
    /// <remarks>Saved under the name it had when it was only the state in the panels.</remarks>
    [JsonPropertyName("ShowsGitStatus")]
    public bool ShowsGit { get; set; }
    /// <summary>The repositories whose configuration runs commands and that the user trusted: root → the settings accepted, one a line. Other settings ask again.</summary>
    public Dictionary<string, string> TrustedGitRepositories { get; set; } = [];
    public bool HighlightsRecentChanges { get; set; }
    public double RecentChangesPeriodMinutes { get; set; } = 15;
    public DateTime? RecentChangesMark { get; set; }
    public string? LastComparedReference { get; set; }

    // Updates (Settings → Updates)
    /// <summary>Whether Trifora looks for a new version when it starts.</summary>
    public bool ChecksForUpdates { get; set; } = true;
    /// <summary>Whether a new version found by itself is downloaded and installed when Trifora quits; only with <see cref="ChecksForUpdates"/>.</summary>
    public bool InstallsUpdatesAutomatically { get; set; }
    public DateTime? LastUpdateCheck { get; set; }

    public FormatSettings Formats => new(DateStyle, CustomDatePattern, NumberStyle, SizeStyle);

    /// <summary>The folder that keeps Trifora's settings on this system.</summary>
    public static string Folder
    {
        get
        {
            if (Environment.GetEnvironmentVariable("TRIFORA_SETTINGS_DIR") is { Length: > 0 } custom)
            {
                return custom;
            }
            if (OperatingSystem.IsMacOS())
            {
                return Path.Combine(Paths.Home, "Library", "Application Support", "Trifora");
            }
            if (OperatingSystem.IsWindows())
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Trifora");
            }
            var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            return Path.Combine(string.IsNullOrEmpty(config) ? Path.Combine(Paths.Home, ".config") : config, "trifora");
        }
    }

    public static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Load(string? file = null)
    {
        file ??= FilePath;
        try
        {
            if (File.Exists(file))
            {
                return JsonSerializer.Deserialize(File.ReadAllText(file), SettingsJson.Default.AppSettings) ?? new AppSettings();
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Damaged or unreadable: start from the defaults, keep the file for inspection.
        }
        return new AppSettings();
    }

    /// <summary>Writes the settings atomically: a new file, then a rename.</summary>
    public void Save(string? file = null)
    {
        file ??= FilePath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temporary = file + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, SettingsJson.Default.AppSettings));
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not being able to save settings must never stop the app.
        }
    }
}

/// <summary>The looks of the bar with the locations dropdown, the bookmarks star and the tabs, as Bifora's.</summary>
public enum HeaderStyle
{
    /// <summary>The buttons of the system, next to the tabs.</summary>
    Plain,
    /// <summary>On a light wash of their colours, or on the colours themselves.</summary>
    Soft, Full,
    /// <summary>On a background of their own.</summary>
    Zone,
    /// <summary>Plain, with the tabs joined to the path bar below.</summary>
    Attached,
    /// <summary>The star in the path bar, a line between the dropdown and the tabs.</summary>
    PathStar,
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
