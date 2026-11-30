namespace Trifora.Core.Tests;

/// <summary>A computer of one system, described by the files it has: what the locator looks at.</summary>
internal sealed class FakeComputer(HostSystem system, string path, params string[] files)
{
    private readonly HashSet<string> _files = new(files, StringComparer.Ordinal);

    public Dictionary<string, string> Environment { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LOCALAPPDATA"] = @"C:\Users\me\AppData\Local",
        ["ProgramFiles"] = @"C:\Program Files",
        ["ProgramFiles(x86)"] = @"C:\Program Files (x86)",
    };

    public ProgramLocator Locator => new(
        system, path, name => Environment.GetValueOrDefault(name), _files.Contains,
        folder => _files.Any(f => f.StartsWith(folder.TrimEnd('/', '\\') + Separator, StringComparison.Ordinal)),
        Subdirectories, system == HostSystem.Windows ? @"C:\Users\me" : system == HostSystem.MacOS ? "/Users/me" : "/home/me");

    private char Separator => system == HostSystem.Windows ? '\\' : '/';

    private IEnumerable<string> Subdirectories(string folder)
    {
        var prefix = folder.TrimEnd('/', '\\') + Separator;
        return _files.Where(f => f.StartsWith(prefix, StringComparison.Ordinal))
            .Select(f => f[prefix.Length..])
            .Where(rest => rest.Contains(Separator, StringComparison.Ordinal))
            .Select(rest => prefix + rest[..rest.IndexOf(Separator, StringComparison.Ordinal)])
            .Distinct(StringComparer.Ordinal);
    }
}

/// <summary>Bifora's EditorTests (ViewerTests.swift), with where the editors are on Windows and Linux.</summary>
public class EditorsTests
{
    private const string File = "/work/My App/main.swift";
    private const string App = "/Applications/Editor.app";

    private static ProgramStart Mac(string id, int? line, Func<string, bool>? exists = null) =>
        EditorApp.With(id).Launch(HostSystem.MacOS, App, [File], line, exists ?? (_ => false));

    [Fact]
    public void Opens_at_a_line_on_macOS_as_Bifora()
    {
        Assert.Equal("Visual Studio Code", EditorApp.With("vscode").Name);
        Assert.Equal(new ProgramStart("/usr/bin/open", ["-a", App, "vscode://file/work/My%20App/main.swift:12"]), Mac("vscode", 12));
        Assert.Equal(new ProgramStart("/usr/bin/open", ["-a", App, File]), Mac("vscode", null));
        Assert.Equal(new ProgramStart("/usr/bin/open", ["-a", App, "txmt://open?url=file:///work/My%2520App/main.swift&line=3"]), Mac("textmate", 3));
        Assert.Equal(new ProgramStart("/usr/bin/xed", ["--line", "7", File]), Mac("xcode", 7));
        Assert.Equal(new ProgramStart(App + "/Contents/MacOS/rider", ["--line", "9", File]), Mac("rider", 9, _ => true));
        Assert.Equal(new ProgramStart(App + "/Contents/MacOS/cli", [File + ":4"]), Mac("zed", 4, _ => true));
        // Without its program inside the application, Zed just gets the file.
        Assert.Equal(new ProgramStart("/usr/bin/open", ["-a", App, File]), Mac("zed", 4));
    }

    [Fact]
    public void Unknown_editors_get_the_files()
    {
        var other = EditorApp.With("/Applications/Writer.app");
        Assert.Equal("Writer", other.Name);
        Assert.True(other.IsCustom);
        Assert.Equal(EditorLines.None, other.Lines);
        Assert.Equal(new ProgramStart("/usr/bin/open", ["-a", "/Applications/Writer.app", File]), other.Launch(HostSystem.MacOS, other.Id, [File], 5));
        Assert.Equal(new ProgramStart(@"C:\Tools\ed.exe", [@"C:\a.txt"]), EditorApp.Custom(@"C:\Tools\ed.exe").Launch(HostSystem.Windows, @"C:\Tools\ed.exe", [@"C:\a.txt"], 5));
    }

    [Fact]
    public void Opens_at_a_line_on_Windows_and_Linux()
    {
        string[] one = [@"C:\w\a.cs"];
        Assert.Equal(new ProgramStart("code.exe", ["-g", @"C:\w\a.cs:12"]), EditorApp.With("vscode").Launch(HostSystem.Windows, "code.exe", one, 12));
        Assert.Equal(new ProgramStart("subl.exe", [@"C:\w\a.cs:12"]), EditorApp.With("sublime").Launch(HostSystem.Windows, "subl.exe", one, 12));
        Assert.Equal(new ProgramStart("npp.exe", ["-n12", @"C:\w\a.cs"]), EditorApp.With("notepad++").Launch(HostSystem.Windows, "npp.exe", one, 12));
        Assert.Equal(new ProgramStart("rider64.exe", ["--line", "12", @"C:\w\a.cs"]), EditorApp.With("rider").Launch(HostSystem.Windows, "rider64.exe", one, 12));
        Assert.Equal(new ProgramStart("/usr/bin/gedit", ["+3", "/w/a.c"]), EditorApp.With("gedit").Launch(HostSystem.Linux, "/usr/bin/gedit", ["/w/a.c"], 3));
        Assert.Equal(new ProgramStart("/usr/bin/kate", ["--line", "3", "/w/a.c"]), EditorApp.With("kate").Launch(HostSystem.Linux, "/usr/bin/kate", ["/w/a.c"], 3));
        Assert.Equal(new ProgramStart("/usr/bin/zed", ["/w/a.c:3"]), EditorApp.With("zed").Launch(HostSystem.Linux, "/usr/bin/zed", ["/w/a.c"], 3));
        // Editors that take no line get the file; several files are opened together, without a line.
        Assert.Equal(new ProgramStart("/usr/bin/mousepad", ["/w/a.c"]), EditorApp.With("mousepad").Launch(HostSystem.Linux, "/usr/bin/mousepad", ["/w/a.c"], 3));
        Assert.Equal(new ProgramStart("/usr/bin/code", ["/w/a.c", "/w/b.c"]), EditorApp.With("vscode").Launch(HostSystem.Linux, "/usr/bin/code", ["/w/a.c", "/w/b.c"], 3));
    }

    [Fact]
    public void Lists_the_editors_of_each_system()
    {
        var mac = EditorApp.For(HostSystem.MacOS).Select(e => e.Id).ToList();
        var windows = EditorApp.For(HostSystem.Windows).Select(e => e.Id).ToList();
        var linux = EditorApp.For(HostSystem.Linux).Select(e => e.Id).ToList();
        Assert.Contains("textmate", mac);
        Assert.DoesNotContain("textmate", windows);
        Assert.DoesNotContain("xcode", linux);
        Assert.Contains("notepad++", windows);
        Assert.DoesNotContain("notepad++", linux);
        Assert.Contains("gedit", linux);
        Assert.Contains("kate", windows);
        foreach (var id in new[] { "vscode", "sublime", "zed", "rider", "cursor" })
        {
            Assert.Contains(id, mac);
            Assert.Contains(id, windows);
            Assert.Contains(id, linux);
        }
    }

    [Fact]
    public void Finds_where_editors_are_installed()
    {
        var mac = new FakeComputer(HostSystem.MacOS, "/usr/bin", "/Applications/Visual Studio Code.app/Contents/Info.plist", "/Users/me/Applications/Rider.app/Contents/Info.plist");
        Assert.Equal("/Applications/Visual Studio Code.app", EditorApp.With("vscode").Locate(mac.Locator));
        Assert.Equal("/Users/me/Applications/Rider.app", EditorApp.With("rider").Locate(mac.Locator));
        Assert.Null(EditorApp.With("zed").Locate(mac.Locator));

        var windows = new FakeComputer(HostSystem.Windows, @"C:\Windows;C:\Tools",
            @"C:\Users\me\AppData\Local\Programs\Microsoft VS Code\Code.exe",
            @"C:\Program Files\JetBrains\JetBrains Rider 2024.3\bin\rider64.exe",
            @"C:\Program Files\JetBrains\JetBrains Rider 2025.1\bin\rider64.exe",
            @"C:\Program Files (x86)\Notepad++\notepad++.exe",
            @"C:\Tools\subl.exe");
        Assert.Equal(@"C:\Users\me\AppData\Local\Programs\Microsoft VS Code\Code.exe", EditorApp.With("vscode").Locate(windows.Locator));
        Assert.Equal(@"C:\Program Files\JetBrains\JetBrains Rider 2025.1\bin\rider64.exe", EditorApp.With("rider").Locate(windows.Locator));
        Assert.Equal(@"C:\Program Files (x86)\Notepad++\notepad++.exe", EditorApp.With("notepad++").Locate(windows.Locator));
        Assert.Equal(@"C:\Tools\subl.exe", EditorApp.With("sublime").Locate(windows.Locator));
        Assert.Null(EditorApp.With("cursor").Locate(windows.Locator));

        var linux = new FakeComputer(HostSystem.Linux, "/usr/local/bin:/usr/bin", "/usr/bin/kate", "/var/lib/flatpak/exports/bin/com.visualstudio.code",
            "/home/me/.local/share/JetBrains/Toolbox/scripts/rider");
        Assert.Equal("/usr/bin/kate", EditorApp.With("kate").Locate(linux.Locator));
        Assert.Equal("/var/lib/flatpak/exports/bin/com.visualstudio.code", EditorApp.With("vscode").Locate(linux.Locator));
        Assert.Equal("/home/me/.local/share/JetBrains/Toolbox/scripts/rider", EditorApp.With("rider").Locate(linux.Locator));
        Assert.Null(EditorApp.With("gedit").Locate(linux.Locator));
    }
}

/// <summary>The terminals of each system: Bifora's on macOS, and how each one is given the folder and the command.</summary>
public class TerminalAppsTests
{
    [Fact]
    public void Starts_the_terminals_of_macOS_as_Bifora()
    {
        Assert.Equal(new ProgramStart("/usr/bin/open", ["-a", "/Applications/Utilities/Terminal.app", "/tmp/s.command"]),
            TerminalApp.With("terminal", HostSystem.MacOS).Launch("/Applications/Utilities/Terminal.app", "/w", "/tmp/s.command", null));
        Assert.Equal(new ProgramStart("/usr/bin/open", ["-n", "-a", "/Applications/Ghostty.app", "--args", "-e", "/tmp/s.command"]),
            TerminalApp.With("ghostty", HostSystem.MacOS).Launch("/Applications/Ghostty.app", "/w", "/tmp/s.command", null));
        Assert.Equal(new ProgramStart("/usr/bin/open", ["-n", "-a", "/Applications/WezTerm.app", "--args", "start", "--", "/tmp/s.command"]),
            TerminalApp.With("wezterm", HostSystem.MacOS).Launch("/Applications/WezTerm.app", "/w", "/tmp/s.command", null));
        // Any other application gets the script to open.
        Assert.Equal(new ProgramStart("/usr/bin/open", ["-a", "/Applications/Other.app", "/tmp/s.command"]),
            TerminalApp.With("/Applications/Other.app", HostSystem.MacOS).Launch("/Applications/Other.app", "/w", "/tmp/s.command", null));
    }

    [Fact]
    public void Starts_the_terminals_of_Linux_on_the_script()
    {
        Assert.Equal(new ProgramStart("/usr/bin/gnome-terminal", ["--working-directory=/w", "--", "/tmp/s.sh"], "/w"),
            TerminalApp.With("gnome-terminal", HostSystem.Linux).Launch("/usr/bin/gnome-terminal", "/w", "/tmp/s.sh", null));
        Assert.Equal(new ProgramStart("/usr/bin/konsole", ["--workdir", "/w", "-e", "/tmp/s.sh"], "/w"),
            TerminalApp.With("konsole", HostSystem.Linux).Launch("/usr/bin/konsole", "/w", "/tmp/s.sh", null));
        Assert.Equal(new ProgramStart("/opt/term", ["-e", "/tmp/s.sh"], "/w"),
            TerminalApp.With("/opt/term", HostSystem.Linux).Launch("/opt/term", "/w", "/tmp/s.sh", null));
    }

    [Fact]
    public void Starts_the_terminals_of_Windows_on_the_shell()
    {
        var pwsh = new ShellInfo(@"C:\Program Files\PowerShell\7\pwsh.exe", [], ShellFamily.PowerShell);
        var run = TerminalApp.WindowsRun(pwsh, "dir; echo hi");
        Assert.Equal([pwsh.Executable, "-NoLogo", "-NoExit", "-Command", "dir; echo hi"], run);
        Assert.Equal([pwsh.Executable, "-NoLogo"], TerminalApp.WindowsRun(pwsh, null));
        var cmd = new ShellInfo(@"C:\Windows\System32\cmd.exe", [], ShellFamily.Cmd);
        Assert.Equal([cmd.Executable, "/k", "dir"], TerminalApp.WindowsRun(cmd, "dir"));
        // Windows Terminal would start another tab at a ';'.
        Assert.Equal(new ProgramStart("wt.exe", ["-d", @"C:\w", pwsh.Executable, "-NoLogo", "-NoExit", "-Command", @"dir\; echo hi"], @"C:\w"),
            TerminalApp.With("windows-terminal", HostSystem.Windows).Launch("wt.exe", @"C:\w", null, run));
        Assert.Equal(new ProgramStart(pwsh.Executable, ["-NoLogo", "-NoExit", "-Command", "dir; echo hi"], @"C:\w", NewConsole: true),
            TerminalApp.With("console", HostSystem.Windows).Launch("console", @"C:\w", null, run));
    }

    [Fact]
    public void Chooses_a_terminal_until_one_is_chosen()
    {
        var mac = new FakeComputer(HostSystem.MacOS, "/usr/bin", "/System/Applications/Utilities/Terminal.app/Contents/Info.plist");
        Assert.Equal("terminal", TerminalApp.Default(mac.Locator, null)?.Id);
        var windows = new FakeComputer(HostSystem.Windows, @"C:\Windows");
        Assert.Equal("console", TerminalApp.Default(windows.Locator, null)?.Id);
        var withTerminal = new FakeComputer(HostSystem.Windows, @"C:\Windows", @"C:\Users\me\AppData\Local\Microsoft\WindowsApps\wt.exe");
        Assert.Equal("windows-terminal", TerminalApp.Default(withTerminal.Locator, null)?.Id);
        var linux = new FakeComputer(HostSystem.Linux, "/usr/bin", "/usr/bin/gnome-terminal", "/usr/bin/konsole");
        Assert.Equal("gnome-terminal", TerminalApp.Default(linux.Locator, "GNOME")?.Id);
        Assert.Equal("konsole", TerminalApp.Default(linux.Locator, "KDE")?.Id);
        Assert.Null(TerminalApp.Default(new FakeComputer(HostSystem.Linux, "/usr/bin").Locator, null));
    }

    [Fact]
    public void Writes_a_script_that_goes_to_the_folder_and_stays_open()
    {
        var script = TerminalScript.Make("echo it's", "/w/my dir", "/bin/zsh");
        Assert.Equal("#!/bin/sh\nrm -f -- \"$0\"\ncd -- '/w/my dir' || exit 1\nexec /bin/zsh -l -i -c 'echo it'\\''s\nexec /bin/zsh -l'\n", script);
        Assert.EndsWith("exec /bin/zsh -l\n", TerminalScript.Make(null, "/w", "/bin/zsh"), StringComparison.Ordinal);
    }

    [Fact]
    public void Finds_PowerShell_7_wherever_it_was_installed()
    {
        const string installed = @"C:\Program Files\PowerShell\7\pwsh.exe";
        const string preview = @"C:\Program Files\PowerShell\7-preview\pwsh.exe";
        const string alias = @"C:\Users\me\AppData\Local\Microsoft\WindowsApps\pwsh.exe";
        const string scoop = @"C:\Users\me\scoop\shims\pwsh.exe";
        string? Find(string path, params string[] files) => WindowsShells.PowerShell7(new FakeComputer(HostSystem.Windows, path, files).Locator);

        Assert.Equal(installed, Find(@"C:\Windows", installed, preview, alias));
        Assert.Equal(preview, Find(@"C:\Windows", preview));
        // The Microsoft Store and winget: an app alias, on the PATH or not.
        Assert.Equal(alias, Find(@"C:\Windows;C:\Users\me\AppData\Local\Microsoft\WindowsApps", alias));
        Assert.Equal(alias, Find(@"C:\Windows", alias));
        Assert.Equal(scoop, Find(@"C:\Windows;C:\Users\me\scoop\shims", scoop, alias));
        Assert.Null(Find(@"C:\Windows", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe"));
    }
}
