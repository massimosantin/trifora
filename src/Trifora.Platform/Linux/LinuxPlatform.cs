using System.Runtime.Versioning;
using Trifora.Core;
using Trifora.Platform.Unix;
using static Trifora.Core.Texts;

namespace Trifora.Platform.Linux;

[SupportedOSPlatform("linux")]
internal sealed class LinuxPlatform : IPlatform
{
    public PlatformKind Kind => PlatformKind.Linux;

    public ShellInfo Shell { get; } = UnixShell.FromEnvironment("/bin/sh");

    public string FileManagerName => L("Gestore dei file");

    public IFileIcons FileIcons { get; } = FreedesktopIcons.ForThisDesktop();

    /// <summary>The desktops give no common call for the alert sound: the canberra player when there is one.</summary>
    public void Beep()
    {
        if (Launcher.Find("canberra-gtk-play") is { } player)
        {
            try
            {
                Launcher.Start(player, "-i", "bell");
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }
    }

    public void MoveToTrash(string path) => FreedesktopTrash.MoveToTrash(path);

    public void Open(string path) => Launcher.Start("xdg-open", path);

    public void Edit(string path)
    {
        // A graphical editor if the desktop has one for text, else whatever opens the file.
        var editor = Environment.GetEnvironmentVariable("VISUAL");
        if (!string.IsNullOrWhiteSpace(editor) && Launcher.Find(editor) is { } found && IsGraphical(found))
        {
            Launcher.Start(found, path);
            return;
        }
        foreach (var candidate in new[] { "gnome-text-editor", "gedit", "kate", "kwrite", "mousepad", "xed", "pluma" })
        {
            if (Launcher.Find(candidate) is { } program)
            {
                Launcher.Start(program, path);
                return;
            }
        }
        Launcher.Start("xdg-open", path);
    }

    private static bool IsGraphical(string program) =>
        Path.GetFileName(program) is not ("vi" or "vim" or "nano" or "emacs" or "nvim" or "ed");

    public void Reveal(string path)
    {
        // The desktops' common interface for "show this file"; else the folder.
        if (Launcher.Find("dbus-send") is { } dbus)
        {
            var uri = new Uri(path).AbsoluteUri;
            try
            {
                Launcher.Start(dbus, "--session", "--dest=org.freedesktop.FileManager1", "--type=method_call",
                    "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1.ShowItems",
                    $"array:string:{uri}", "string:");
                return;
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }
        Launcher.Start("xdg-open", Path.GetDirectoryName(path) ?? path);
    }

    public void OpenTerminal(string folder, string? command)
    {
        var shell = Shell.Executable;
        string[] run = string.IsNullOrWhiteSpace(command) ? [shell] : [shell, "-c", $"{command}; exec {ShellQuote.Posix(shell)}"];
        if (Launcher.Find("gnome-terminal") is { } gnome)
        {
            Launcher.Start(gnome, ["--working-directory=" + folder, "--", .. run]);
        }
        else if (Launcher.Find("konsole") is { } konsole)
        {
            Launcher.Start(konsole, ["--workdir", folder, "-e", .. run]);
        }
        else if (Launcher.Find("xfce4-terminal") is { } xfce)
        {
            Launcher.Start(xfce, "--working-directory=" + folder, "-x", string.Join(' ', run.Select(ShellQuote.Posix)));
        }
        else if (Launcher.Find("x-terminal-emulator") is { } generic)
        {
            Launcher.Start(generic, ["-e", "sh", "-c", $"cd {ShellQuote.Posix(folder)} && exec {string.Join(' ', run.Select(ShellQuote.Posix))}"]);
        }
        else
        {
            throw new FileNotFoundException(L("Nessun terminale trovato."));
        }
    }

    public IReadOnlyList<Place> Volumes()
    {
        var places = new List<Place>();
        var user = Environment.UserName;
        foreach (var drive in DriveInfo.GetDrives())
        {
            var name = drive.Name;
            if (name == "/")
            {
                places.Insert(0, new Place(L("Radice del disco"), "/", Launcher.FreeSpace(drive)));
            }
            else if (name.StartsWith($"/media/{user}/", StringComparison.Ordinal)
                || name.StartsWith($"/run/media/{user}/", StringComparison.Ordinal)
                || (name.StartsWith("/media/", StringComparison.Ordinal) && name.Count(c => c == '/') == 2)
                || name.StartsWith("/mnt/", StringComparison.Ordinal))
            {
                places.Add(new Place(Path.GetFileName(name.TrimEnd('/')), name.TrimEnd('/'), Launcher.FreeSpace(drive)));
            }
        }
        return places;
    }

    public IReadOnlyList<Place> Favourites()
    {
        var home = Paths.Home;
        var dirs = UserDirs.Read(home);
        return
        [
            new Place(L("Inizio"), home),
            new Place(L("Scrivania"), dirs.GetValueOrDefault("DESKTOP", Path.Combine(home, "Desktop"))),
            new Place(L("Documenti"), dirs.GetValueOrDefault("DOCUMENTS", Path.Combine(home, "Documents"))),
            new Place(L("Download"), dirs.GetValueOrDefault("DOWNLOAD", Path.Combine(home, "Downloads"))),
        ];
    }

    public IReadOnlyList<Place> CloudDrives()
    {
        string? mounts = null;
        try
        {
            mounts = File.ReadAllText("/proc/mounts");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // No rclone remotes, then.
        }
        return Platform.CloudDrives.ForLinux(Paths.Home, Gvfs.Folder(), mounts);
    }

    public IReadOnlyList<Place> MountedShares() => Gvfs.Shares(Gvfs.Folder());

    /// <summary>The shares gvfs lists for the server, which it mounts first as a guest: with nothing on its input gio asks for no password.</summary>
    public async Task<IReadOnlyList<string>?> ServerShares(ServerAddress server, CancellationToken cancel)
    {
        if (Launcher.Find("gio") is not { } gio)
        {
            return null;
        }
        var url = new ServerAddress("smb", server.Host, "", Port: server.Port).Url + "/";
        try
        {
            var mount = await Processes.Run("env", ["LC_ALL=C", gio, "mount", url], TimeSpan.FromSeconds(10), cancel);
            if (!mount.Succeeded && !mount.Error.Contains("already mounted", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            var list = await Processes.Run(gio, ["list", url], TimeSpan.FromSeconds(10), cancel);
            return list.Succeeded ? NetworkTexts.GioShares(list.Output) : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>The SMB servers of the file manager's Network (gvfs's <c>network:///</c>), when gio is there.</summary>
    public async Task<IReadOnlyList<NetworkServer>> FindServers(CancellationToken cancel)
    {
        if (Launcher.Find("gio") is not { } gio)
        {
            return [];
        }
        try
        {
            var list = await Processes.Run(gio, ["list", "-l", "-a", "standard::display-name,standard::target-uri", "network:///"], TimeSpan.FromSeconds(5), cancel);
            return NetworkTexts.GioServers(list.Output);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return [];
        }
    }
}

/// <summary>The folders of <c>~/.config/user-dirs.dirs</c> (desktop, documents, downloads, in the user's language).</summary>
internal static class UserDirs
{
    public static Dictionary<string, string> Read(string home)
    {
        var result = new Dictionary<string, string>();
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var file = Path.Combine(string.IsNullOrEmpty(config) ? Path.Combine(home, ".config") : config, "user-dirs.dirs");
        if (!File.Exists(file))
        {
            return result;
        }
        foreach (var line in File.ReadLines(file))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("XDG_", StringComparison.Ordinal) || !trimmed.Contains('=', StringComparison.Ordinal))
            {
                continue;
            }
            var key = trimmed[4..trimmed.IndexOf('=', StringComparison.Ordinal)].Replace("_DIR", "", StringComparison.Ordinal);
            var value = trimmed[(trimmed.IndexOf('=', StringComparison.Ordinal) + 1)..].Trim('"').Replace("$HOME", home, StringComparison.Ordinal);
            result[key] = value;
        }
        return result;
    }
}
