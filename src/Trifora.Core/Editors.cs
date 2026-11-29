using System.Text;

namespace Trifora.Core;

/// <summary>How an editor is told the line to open a file at.</summary>
public enum EditorLines
{
    /// <summary>Only the file: the editor is told nothing about lines.</summary>
    None,
    /// <summary><c>-g file:line</c>: Visual Studio Code and the editors made from it; on macOS a URL of their scheme.</summary>
    Goto,
    /// <summary><c>file:line</c>: Sublime Text, Zed.</summary>
    Colon,
    /// <summary><c>--line N file</c>: the JetBrains IDEs, Kate and KWrite.</summary>
    LineFlag,
    /// <summary><c>+N file</c>: gedit, gVim.</summary>
    PlusLine,
    /// <summary><c>-nN file</c>: Notepad++.</summary>
    DashN,
    /// <summary>TextMate's <c>txmt://open?url=…&amp;line=…</c> (macOS).</summary>
    TextMate,
    /// <summary>BBEdit's <c>x-bbedit://open?url=…&amp;line=…</c> (macOS).</summary>
    BBEdit,
    /// <summary>Xcode's <c>xed --line N file</c> (macOS).</summary>
    Xed,
}

/// <summary>
/// An editor Trifora knows how to open a file in, at a given line, and where
/// it is installed on each system.
/// </summary>
/// <remarks>
/// Bifora's <c>Editors.swift</c> knows the editors of macOS by their bundle;
/// Trifora adds where each one lives on Windows and Linux, and the editors of
/// those systems (Notepad++, Kate, gedit…). TextMate, BBEdit, Xcode, Nova,
/// CotEditor and TextEdit stay macOS's.
/// </remarks>
public sealed record EditorApp(string Id, string Name, EditorLines Lines)
{
    /// <summary>The application on macOS, as "Visual Studio Code.app".</summary>
    public string? MacBundle { get; init; }
    /// <summary>The program inside the bundle that takes a line (<c>Contents/MacOS/cli</c> for Zed), or the main executable of a JetBrains IDE.</summary>
    public string? MacTool { get; init; }
    /// <summary>The URL scheme of an editor made from Visual Studio Code, on macOS.</summary>
    public string? UrlScheme { get; init; }
    public IReadOnlyList<string> WindowsPaths { get; init; } = [];
    public IReadOnlyList<string> WindowsCommands { get; init; } = [];
    public IReadOnlyList<string> LinuxPaths { get; init; } = [];
    public IReadOnlyList<string> LinuxCommands { get; init; } = [];

    /// <summary>An application chosen by the user that Trifora does not know: it gets the files, without lines.</summary>
    public bool IsCustom { get; init; }

    public bool RunsOn(HostSystem system) => system switch
    {
        HostSystem.MacOS => MacBundle is not null,
        HostSystem.Windows => WindowsPaths.Count + WindowsCommands.Count > 0,
        _ => LinuxPaths.Count + LinuxCommands.Count > 0,
    };

    /// <summary>Where the editor is installed (the .app on macOS, the program elsewhere); null when it is not.</summary>
    public string? Locate(ProgramLocator locator)
    {
        switch (locator.System)
        {
            case HostSystem.MacOS:
                return MacBundle is null ? null : locator.MacApplication(MacBundle);
            case HostSystem.Windows:
                return WindowsPaths.Select(locator.Expand).FirstOrDefault(p => p is not null)
                    ?? WindowsCommands.Select(locator.OnPath).FirstOrDefault(p => p is not null);
            default:
                return LinuxCommands.Select(locator.OnPath).FirstOrDefault(p => p is not null)
                    ?? LinuxPaths.Select(locator.Expand).FirstOrDefault(p => p is not null);
        }
    }

    /// <summary>An application the user chose, named after its file.</summary>
    public static EditorApp Custom(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('/', '\\'));
        foreach (var extension in new[] { ".app", ".exe" })
        {
            if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^extension.Length];
            }
        }
        return new EditorApp(path, name, EditorLines.None) { IsCustom = true };
    }

    /// <summary>The known editor with this identifier, or the application at that path.</summary>
    public static EditorApp With(string id) =>
        Known.FirstOrDefault(e => e.Id == id) ?? Custom(id);

    /// <summary>The editors Trifora knows on a system, in the order they are offered.</summary>
    public static IReadOnlyList<EditorApp> For(HostSystem system) => Known.Where(e => e.RunsOn(system)).ToList();

    private const string Local = "%LOCALAPPDATA%\\Programs\\";
    private const string ProgramFiles = "%ProgramFiles%\\";
    private const string ProgramFilesX86 = "%ProgramFiles(x86)%\\";
    private const string Flatpak = "/var/lib/flatpak/exports/bin/";
    private const string UserFlatpak = "~/.local/share/flatpak/exports/bin/";
    private const string Toolbox = "~/.local/share/JetBrains/Toolbox/scripts/";

    private static EditorApp VSCodeLike(string id, string name, string scheme, string bundle, string windowsFolder, string windowsExe, string command, params string[] linuxPaths) =>
        new(id, name, EditorLines.Goto)
        {
            MacBundle = bundle,
            UrlScheme = scheme,
            WindowsPaths = [Local + windowsFolder + "\\" + windowsExe, ProgramFiles + windowsFolder + "\\" + windowsExe],
            LinuxCommands = [command],
            LinuxPaths = linuxPaths,
        };

    private static EditorApp JetBrains(string id, string name, string bundle, string tool, string windowsFolder, string linuxCommand, string? snap = null) =>
        new(id, name, EditorLines.LineFlag)
        {
            MacBundle = bundle,
            MacTool = "Contents/MacOS/" + tool,
            WindowsPaths = windowsFolder.Length == 0 ? [] :
            [
                ProgramFiles + "JetBrains\\" + windowsFolder + "\\bin\\" + tool + "64.exe",
                Local + windowsFolder + "\\bin\\" + tool + "64.exe",
            ],
            LinuxCommands = windowsFolder.Length == 0 ? [] : [linuxCommand],
            LinuxPaths = windowsFolder.Length == 0 ? [] :
                [Toolbox + linuxCommand, "/opt/" + windowsFolder.Replace(" ", "-", StringComparison.Ordinal).ToLowerInvariant() + "/bin/" + tool + ".sh", .. snap is null ? Array.Empty<string>() : ["/snap/bin/" + snap]],
        };

    public static IReadOnlyList<EditorApp> Known { get; } =
    [
        VSCodeLike("vscode", "Visual Studio Code", "vscode", "Visual Studio Code.app", "Microsoft VS Code", "Code.exe", "code",
            "/usr/share/code/code", "/snap/bin/code", Flatpak + "com.visualstudio.code", UserFlatpak + "com.visualstudio.code"),
        VSCodeLike("vscode-insiders", "Visual Studio Code - Insiders", "vscode-insiders", "Visual Studio Code - Insiders.app",
            "Microsoft VS Code Insiders", "Code - Insiders.exe", "code-insiders", "/usr/share/code-insiders/code-insiders", "/snap/bin/code-insiders"),
        VSCodeLike("vscodium", "VSCodium", "vscodium", "VSCodium.app", "VSCodium", "VSCodium.exe", "codium",
            "/usr/share/codium/codium", "/snap/bin/codium", Flatpak + "com.vscodium.codium", UserFlatpak + "com.vscodium.codium"),
        VSCodeLike("cursor", "Cursor", "cursor", "Cursor.app", "cursor", "Cursor.exe", "cursor", "/usr/share/cursor/cursor", "/opt/cursor/cursor"),
        VSCodeLike("windsurf", "Windsurf", "windsurf", "Windsurf.app", "Windsurf", "Windsurf.exe", "windsurf", "/usr/share/windsurf/windsurf"),
        new("zed", "Zed", EditorLines.Colon)
        {
            MacBundle = "Zed.app",
            MacTool = "Contents/MacOS/cli",
            WindowsPaths = [Local + "Zed\\Zed.exe", ProgramFiles + "Zed\\Zed.exe"],
            WindowsCommands = ["zed"],
            LinuxCommands = ["zed", "zeditor"],
            LinuxPaths = ["~/.local/bin/zed", Flatpak + "dev.zed.Zed", UserFlatpak + "dev.zed.Zed"],
        },
        new("sublime", "Sublime Text", EditorLines.Colon)
        {
            MacBundle = "Sublime Text.app",
            MacTool = "Contents/SharedSupport/bin/subl",
            WindowsPaths = [ProgramFiles + "Sublime Text\\subl.exe", ProgramFiles + "Sublime Text\\sublime_text.exe", ProgramFiles + "Sublime Text 3\\subl.exe"],
            WindowsCommands = ["subl"],
            LinuxCommands = ["subl"],
            LinuxPaths = ["/opt/sublime_text/sublime_text", "/snap/bin/subl", Flatpak + "com.sublimetext.three"],
        },
        new("notepad++", "Notepad++", EditorLines.DashN)
        {
            WindowsPaths = [ProgramFiles + "Notepad++\\notepad++.exe", ProgramFilesX86 + "Notepad++\\notepad++.exe"],
            WindowsCommands = ["notepad++"],
        },
        new("xcode", "Xcode", EditorLines.Xed) { MacBundle = "Xcode.app" },
        new("textmate", "TextMate", EditorLines.TextMate) { MacBundle = "TextMate.app" },
        new("bbedit", "BBEdit", EditorLines.BBEdit) { MacBundle = "BBEdit.app" },
        new("nova", "Nova", EditorLines.None) { MacBundle = "Nova.app" },
        new("coteditor", "CotEditor", EditorLines.None) { MacBundle = "CotEditor.app" },
        new("kate", "Kate", EditorLines.LineFlag)
        {
            WindowsPaths = [ProgramFiles + "Kate\\bin\\kate.exe"],
            LinuxCommands = ["kate"],
            LinuxPaths = [Flatpak + "org.kde.kate", UserFlatpak + "org.kde.kate"],
        },
        new("kwrite", "KWrite", EditorLines.LineFlag) { LinuxCommands = ["kwrite"], LinuxPaths = [Flatpak + "org.kde.kwrite"] },
        new("gedit", "gedit", EditorLines.PlusLine) { LinuxCommands = ["gedit"], LinuxPaths = [Flatpak + "org.gnome.gedit", UserFlatpak + "org.gnome.gedit"] },
        new("gnome-text-editor", "GNOME Text Editor", EditorLines.None)
        {
            LinuxCommands = ["gnome-text-editor"],
            LinuxPaths = [Flatpak + "org.gnome.TextEditor", UserFlatpak + "org.gnome.TextEditor"],
        },
        new("mousepad", "Mousepad", EditorLines.None) { LinuxCommands = ["mousepad"] },
        new("gvim", "gVim", EditorLines.PlusLine)
        {
            WindowsPaths = [ProgramFiles + "Vim\\vim*\\gvim.exe", ProgramFilesX86 + "Vim\\vim*\\gvim.exe"],
            WindowsCommands = ["gvim"],
            LinuxCommands = ["gvim"],
        },
        JetBrains("rider", "Rider", "Rider.app", "rider", "JetBrains Rider*", "rider", "rider"),
        JetBrains("intellij", "IntelliJ IDEA", "IntelliJ IDEA.app", "idea", "IntelliJ IDEA 2*", "idea", "intellij-idea-ultimate"),
        JetBrains("intellij-ce", "IntelliJ IDEA CE", "IntelliJ IDEA CE.app", "idea", "IntelliJ IDEA Community Edition*", "idea-ce", "intellij-idea-community"),
        JetBrains("pycharm", "PyCharm", "PyCharm.app", "pycharm", "PyCharm 2*", "pycharm", "pycharm-professional"),
        JetBrains("pycharm-ce", "PyCharm CE", "PyCharm CE.app", "pycharm", "PyCharm Community Edition*", "pycharm-ce", "pycharm-community"),
        JetBrains("webstorm", "WebStorm", "WebStorm.app", "webstorm", "WebStorm*", "webstorm", "webstorm"),
        JetBrains("goland", "GoLand", "GoLand.app", "goland", "GoLand*", "goland", "goland"),
        JetBrains("clion", "CLion", "CLion.app", "clion", "CLion*", "clion", "clion"),
        JetBrains("rubymine", "RubyMine", "RubyMine.app", "rubymine", "RubyMine*", "rubymine", "rubymine"),
        JetBrains("phpstorm", "PhpStorm", "PhpStorm.app", "phpstorm", "PhpStorm*", "phpstorm", "phpstorm"),
        new("android-studio", "Android Studio", EditorLines.LineFlag)
        {
            MacBundle = "Android Studio.app",
            MacTool = "Contents/MacOS/studio",
            WindowsPaths = [ProgramFiles + "Android\\Android Studio\\bin\\studio64.exe"],
            LinuxCommands = ["android-studio", "studio"],
            LinuxPaths = ["/opt/android-studio/bin/studio.sh", "/snap/bin/android-studio", Toolbox + "studio"],
        },
        new("textedit", "TextEdit", EditorLines.None) { MacBundle = "TextEdit.app" },
    ];

    /// <summary>
    /// How to open <paramref name="files"/> with this editor installed at
    /// <paramref name="location"/>: a single file at <paramref name="line"/>
    /// (from 1) when it is given and the editor takes one; otherwise the files
    /// are just opened, all together. <paramref name="exists"/> says whether a
    /// program inside an application of macOS is there.
    /// </summary>
    public ProgramStart Launch(HostSystem system, string location, IReadOnlyList<string> files, int? line, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        var atLine = files.Count == 1 && line is > 0 ? line : null;
        if (system == HostSystem.MacOS)
        {
            return MacLaunch(location, files, atLine, exists);
        }
        if (atLine is not { } n)
        {
            return new ProgramStart(location, files);
        }
        var file = files[0];
        return Lines switch
        {
            EditorLines.Goto => new ProgramStart(location, ["-g", $"{file}:{n}"]),
            EditorLines.Colon => new ProgramStart(location, [$"{file}:{n}"]),
            EditorLines.LineFlag => new ProgramStart(location, ["--line", n.ToString(System.Globalization.CultureInfo.InvariantCulture), file]),
            EditorLines.PlusLine => new ProgramStart(location, [$"+{n}", file]),
            EditorLines.DashN => new ProgramStart(location, [$"-n{n}", file]),
            _ => new ProgramStart(location, files),
        };
    }

    private ProgramStart MacLaunch(string application, IReadOnlyList<string> files, int? line, Func<string, bool> exists)
    {
        const string open = "/usr/bin/open";
        var openFiles = new ProgramStart(open, ["-a", application, .. files]);
        if (line is not { } n)
        {
            return openFiles;
        }
        var path = files[0];
        var number = n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        switch (Lines)
        {
            case EditorLines.Goto when UrlScheme is { } scheme:
                return new ProgramStart(open, ["-a", application, $"{scheme}://file{UrlPath(path)}:{number}"]);
            case EditorLines.TextMate or EditorLines.BBEdit:
                var host = Lines == EditorLines.TextMate ? "txmt" : "x-bbedit";
                return new ProgramStart(open, ["-a", application, $"{host}://open?url={QueryValue("file://" + UrlPath(path))}&line={number}"]);
            case EditorLines.Colon or EditorLines.LineFlag when MacTool is { } tool:
                var program = application.TrimEnd('/') + "/" + tool;
                if (!exists(program))
                {
                    return openFiles;
                }
                return Lines == EditorLines.Colon ? new ProgramStart(program, [$"{path}:{number}"]) : new ProgramStart(program, ["--line", number, path]);
            case EditorLines.Xed:
                return new ProgramStart("/usr/bin/xed", ["--line", number, path]);
            default:
                return openFiles;
        }
    }

    /// <summary>A path as the path of a URL: what is not allowed there percent-encoded, byte by byte of its UTF-8.</summary>
    internal static string UrlPath(string path)
    {
        const string allowed = "-._~!$&'()*+,;=:@/";
        var result = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(path))
        {
            if (b < 0x80 && (char.IsAsciiLetterOrDigit((char)b) || allowed.Contains((char)b, StringComparison.Ordinal)))
            {
                result.Append((char)b);
            }
            else
            {
                result.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        return result.ToString();
    }

    /// <summary>A value of the query of a URL: what would end it or change it percent-encoded.</summary>
    internal static string QueryValue(string value)
    {
        var result = new StringBuilder();
        foreach (var c in value)
        {
            result.Append(c switch
            {
                '%' => "%25",
                '&' => "%26",
                '=' => "%3D",
                '#' => "%23",
                '+' => "%2B",
                ' ' => "%20",
                _ => c.ToString(),
            });
        }
        return result.ToString();
    }
}
