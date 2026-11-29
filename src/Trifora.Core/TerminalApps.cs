namespace Trifora.Core;

/// <summary>
/// A terminal application that opens a window in a folder and runs a command
/// there, chosen in the settings.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>TerminalApp</c> (<c>ShellCommand.swift</c>), with
/// the terminals of Windows and Linux. On macOS and Linux the terminal is
/// given a script of <see cref="TerminalScript"/>; on Windows the shell's own
/// arguments (<see cref="WindowsRun"/>). In <see cref="Arguments"/>,
/// <c>{dir}</c> stands for the folder, <c>{script}</c> for the script and
/// <c>{run}</c> for the shell and its arguments.
/// </remarks>
public sealed record TerminalApp(string Id, string Name, HostSystem System)
{
    public const string DirectoryPlaceholder = "{dir}";
    public const string ScriptPlaceholder = "{script}";
    public const string RunPlaceholder = "{run}";

    /// <summary>The application on macOS, as "iTerm.app".</summary>
    public string? MacBundle { get; init; }
    /// <summary>The program on the PATH (Windows, Linux).</summary>
    public IReadOnlyList<string> Commands { get; init; } = [];
    /// <summary>Where installers put it.</summary>
    public IReadOnlyList<string> Locations { get; init; } = [];
    /// <summary>
    /// The arguments that start it; on macOS, those given to a new instance,
    /// or none to open the script as a document, the way the Finder opens a
    /// <c>.command</c> file in Terminal.
    /// </summary>
    public IReadOnlyList<string>? Arguments { get; init; }
    /// <summary>The console window of Windows: the shell is started in a window of its own.</summary>
    public bool NewConsole { get; init; }
    /// <summary>An application the user chose that Trifora does not know.</summary>
    public bool IsCustom { get; init; }

    private static readonly string[] Script = [ScriptPlaceholder];

    public static IReadOnlyList<TerminalApp> Known { get; } =
    [
        // macOS, Bifora's
        new("terminal", "Terminal", HostSystem.MacOS) { MacBundle = "Terminal.app" },
        new("iterm2", "iTerm2", HostSystem.MacOS) { MacBundle = "iTerm.app" },
        new("ghostty", "Ghostty", HostSystem.MacOS) { MacBundle = "Ghostty.app", Arguments = ["-e", ScriptPlaceholder] },
        new("kitty", "kitty", HostSystem.MacOS) { MacBundle = "kitty.app", Arguments = Script },
        new("wezterm", "WezTerm", HostSystem.MacOS) { MacBundle = "WezTerm.app", Arguments = ["start", "--", ScriptPlaceholder] },
        new("alacritty", "Alacritty", HostSystem.MacOS) { MacBundle = "Alacritty.app", Arguments = ["-e", ScriptPlaceholder] },
        // Windows
        new("windows-terminal", "Windows Terminal", HostSystem.Windows)
        {
            Commands = ["wt"],
            Locations = ["%LOCALAPPDATA%\\Microsoft\\WindowsApps\\wt.exe"],
            Arguments = ["-d", DirectoryPlaceholder, RunPlaceholder],
        },
        new("console", "Console", HostSystem.Windows) { NewConsole = true },
        new("wezterm", "WezTerm", HostSystem.Windows)
        {
            Commands = ["wezterm-gui"],
            Locations = ["%ProgramFiles%\\WezTerm\\wezterm-gui.exe"],
            Arguments = ["start", "--cwd", DirectoryPlaceholder, "--", RunPlaceholder],
        },
        new("alacritty", "Alacritty", HostSystem.Windows)
        {
            Commands = ["alacritty"],
            Locations = ["%ProgramFiles%\\Alacritty\\alacritty.exe"],
            Arguments = ["--working-directory", DirectoryPlaceholder, "-e", RunPlaceholder],
        },
        // Linux
        new("gnome-terminal", "GNOME Terminal", HostSystem.Linux) { Commands = ["gnome-terminal"], Arguments = ["--working-directory=" + DirectoryPlaceholder, "--", ScriptPlaceholder] },
        new("konsole", "Konsole", HostSystem.Linux) { Commands = ["konsole"], Arguments = ["--workdir", DirectoryPlaceholder, "-e", ScriptPlaceholder] },
        new("xfce4-terminal", "Xfce Terminal", HostSystem.Linux) { Commands = ["xfce4-terminal"], Arguments = ["--working-directory=" + DirectoryPlaceholder, "-x", ScriptPlaceholder] },
        new("ptyxis", "Ptyxis", HostSystem.Linux) { Commands = ["ptyxis"], Arguments = ["--new-window", "-d", DirectoryPlaceholder, "-x", ScriptPlaceholder] },
        new("kgx", "GNOME Console", HostSystem.Linux) { Commands = ["kgx"], Arguments = ["--working-directory=" + DirectoryPlaceholder, "-e", ScriptPlaceholder] },
        new("tilix", "Tilix", HostSystem.Linux) { Commands = ["tilix"], Arguments = ["-w", DirectoryPlaceholder, "-e", ScriptPlaceholder] },
        new("kitty", "kitty", HostSystem.Linux) { Commands = ["kitty"], Arguments = ["--directory", DirectoryPlaceholder, ScriptPlaceholder] },
        new("alacritty", "Alacritty", HostSystem.Linux) { Commands = ["alacritty"], Arguments = ["--working-directory", DirectoryPlaceholder, "-e", ScriptPlaceholder] },
        new("wezterm", "WezTerm", HostSystem.Linux) { Commands = ["wezterm"], Arguments = ["start", "--cwd", DirectoryPlaceholder, "--", ScriptPlaceholder] },
        new("foot", "foot", HostSystem.Linux) { Commands = ["foot"], Arguments = ["--working-directory=" + DirectoryPlaceholder, ScriptPlaceholder] },
        new("x-terminal-emulator", "x-terminal-emulator", HostSystem.Linux) { Commands = ["x-terminal-emulator"], Arguments = ["-e", ScriptPlaceholder] },
        new("xterm", "xterm", HostSystem.Linux) { Commands = ["xterm"], Arguments = ["-e", ScriptPlaceholder] },
    ];

    /// <summary>The terminals Trifora knows on a system, in the order they are offered.</summary>
    public static IReadOnlyList<TerminalApp> For(HostSystem system) => Known.Where(t => t.System == system).ToList();

    /// <summary>The known terminal of a system with this identifier, or the application at that path.</summary>
    public static TerminalApp With(string id, HostSystem system) =>
        Known.FirstOrDefault(t => t.System == system && t.Id == id) ?? Custom(id, system);

    /// <summary>An application the user chose, named after its file.</summary>
    public static TerminalApp Custom(string path, HostSystem system)
    {
        var editor = EditorApp.Custom(path);
        return new TerminalApp(path, editor.Name, system) { IsCustom = true, Arguments = system == HostSystem.MacOS ? null : [] };
    }

    /// <summary>Where it is installed: the .app on macOS, the program elsewhere; the console of Windows always is.</summary>
    public string? Locate(ProgramLocator locator)
    {
        if (NewConsole)
        {
            return "console";
        }
        if (IsCustom)
        {
            return locator.System == HostSystem.MacOS || locator.FileExists(Id) ? Id : null;
        }
        if (locator.System == HostSystem.MacOS)
        {
            return MacBundle is null ? null : locator.MacApplication(MacBundle);
        }
        return Locations.Select(locator.Expand).FirstOrDefault(p => p is not null)
            ?? Commands.Select(locator.OnPath).FirstOrDefault(p => p is not null);
    }

    /// <summary>
    /// The terminal used until another one is chosen: Terminal on macOS;
    /// Windows Terminal when installed, otherwise the console; on Linux the
    /// desktop's own, otherwise the first one installed.
    /// </summary>
    public static TerminalApp? Default(ProgramLocator locator, string? desktop)
    {
        var candidates = For(locator.System).ToList();
        if (locator.System == HostSystem.Linux && desktop is not null)
        {
            var preferred = desktop.Contains("KDE", StringComparison.OrdinalIgnoreCase) ? "konsole"
                : desktop.Contains("XFCE", StringComparison.OrdinalIgnoreCase) ? "xfce4-terminal" : null;
            if (candidates.FindIndex(t => t.Id == preferred) is var index and > 0)
            {
                var first = candidates[index];
                candidates.RemoveAt(index);
                candidates.Insert(0, first);
            }
        }
        return candidates.FirstOrDefault(t => t.Locate(locator) is not null);
    }

    /// <summary>
    /// How to start the terminal installed at <paramref name="location"/> in
    /// <paramref name="directory"/>: on macOS and Linux running
    /// <paramref name="script"/>, on Windows running <paramref name="run"/>
    /// (the shell and its arguments, from <see cref="WindowsRun"/>).
    /// </summary>
    public ProgramStart Launch(string location, string directory, string? script, IReadOnlyList<string>? run)
    {
        if (System == HostSystem.MacOS)
        {
            var path = script ?? directory;
            return Arguments is null
                ? new ProgramStart("/usr/bin/open", ["-a", location, path])
                : new ProgramStart("/usr/bin/open", ["-n", "-a", location, "--args", .. Fill(Arguments, directory, path, run)]);
        }
        if (NewConsole && run is { Count: > 0 })
        {
            return new ProgramStart(run[0], run.Skip(1).ToList(), directory, NewConsole: true);
        }
        if (IsCustom)
        {
            return System == HostSystem.Windows
                ? new ProgramStart(location, run ?? [], directory)
                : new ProgramStart(location, script is null ? [] : ["-e", script], directory);
        }
        var runs = run;
        if (Id == "windows-terminal" && run is not null)
        {
            // Windows Terminal reads ';' as the start of another tab.
            runs = run.Select(a => a.Replace(";", "\\;", StringComparison.Ordinal)).ToList();
        }
        return new ProgramStart(location, Fill(Arguments ?? [], directory, script, runs), directory);
    }

    private static List<string> Fill(IReadOnlyList<string> template, string directory, string? script, IReadOnlyList<string>? run)
    {
        var result = new List<string>();
        foreach (var argument in template)
        {
            if (argument == RunPlaceholder)
            {
                result.AddRange(run ?? []);
            }
            else if (argument == ScriptPlaceholder)
            {
                if (script is not null)
                {
                    result.Add(script);
                }
            }
            else
            {
                result.Add(argument.Replace(DirectoryPlaceholder, directory, StringComparison.Ordinal));
            }
        }
        return result;
    }

    /// <summary>The shell of Windows, with what makes it run <paramref name="command"/> and stay open; just the shell without one.</summary>
    public static IReadOnlyList<string> WindowsRun(ShellInfo shell, string? command)
    {
        var none = string.IsNullOrWhiteSpace(command);
        return shell.Family switch
        {
            ShellFamily.Cmd => none ? [shell.Executable] : [shell.Executable, "/k", command!],
            _ => none ? [shell.Executable, "-NoLogo"] : [shell.Executable, "-NoLogo", "-NoExit", "-Command", command!],
        };
    }
}

/// <summary>The script a terminal of macOS or Linux is given: it goes to the folder, runs the command, and leaves the shell open there.</summary>
public static class TerminalScript
{
    /// <summary>
    /// Runs <paramref name="command"/> in <paramref name="directory"/> with the
    /// user's interactive configuration, then leaves a login shell open there
    /// so the output stays on screen. The script removes itself as soon as it starts.
    /// </summary>
    public static string Make(string? command, string directory, string shell)
    {
        var quotedShell = ShellQuote.Posix(shell);
        var run = string.IsNullOrWhiteSpace(command)
            ? $"exec {quotedShell} -l"
            : $"exec {quotedShell} -l -i -c {ShellQuote.Posix(command + "\nexec " + quotedShell + " -l")}";
        return $"#!/bin/sh\nrm -f -- \"$0\"\ncd -- {ShellQuote.Posix(directory)} || exit 1\n{run}\n";
    }

    /// <summary>The name of a new script in the temporary folder: <c>.command</c>, which Terminal opens, on macOS.</summary>
    public static string NewPath(HostSystem system) =>
        Path.Combine(Path.GetTempPath(), $"Trifora-{Guid.NewGuid():N}" + (system == HostSystem.MacOS ? ".command" : ".sh"));
}
