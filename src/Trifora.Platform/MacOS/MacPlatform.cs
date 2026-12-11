using System.Runtime.Versioning;
using Trifora.Core;
using Trifora.Platform.Unix;
using static Trifora.Core.Texts;

namespace Trifora.Platform.MacOS;

[SupportedOSPlatform("macos")]
internal sealed partial class MacPlatform : IPlatform
{
    public void Beep() => NSBeep();

    [System.Runtime.InteropServices.LibraryImport("/System/Library/Frameworks/AppKit.framework/AppKit")]
    private static partial void NSBeep();

    public PlatformKind Kind => PlatformKind.MacOS;

    public ShellInfo Shell { get; } = UnixShell.FromEnvironment("/bin/zsh");

    public string FileManagerName => "Finder";

    public IFileIcons FileIcons { get; } = new MacFileIcons();

    public void MoveToTrash(string path) => MacTrash.MoveToTrash(path);

    public void Open(string path) => Launcher.Start("/usr/bin/open", path);

    public void Edit(string path) => Launcher.Start("/usr/bin/open", "-t", path);

    public void Reveal(string path) => Launcher.Start("/usr/bin/open", "-R", path);

    public void OpenTerminal(string folder, string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            Launcher.Start("/usr/bin/open", "-a", "Terminal", folder);
            return;
        }
        // A .command file runs in a new Terminal window, which stays open.
        var script = Path.Combine(Path.GetTempPath(), $"Trifora-{Guid.NewGuid():N}.command");
        File.WriteAllText(script,
            $"#!/bin/zsh -l\ncd {ShellQuote.Posix(folder)} || exit 1\nrm -f {ShellQuote.Posix(script)}\n{command}\nexec {ShellQuote.Posix(Shell.Executable)} -l\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Launcher.Start("/usr/bin/open", "-a", "Terminal", script);
    }

    public IReadOnlyList<Place> Volumes()
    {
        var places = new List<Place>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            var name = drive.Name;
            if (name == "/")
            {
                places.Insert(0, new Place(StartupDiskName(), "/", Launcher.FreeSpace(drive)));
            }
            else if (name.StartsWith("/Volumes/", StringComparison.Ordinal) && new DirectoryInfo(name).LinkTarget is null)
            {
                places.Add(new Place(Path.GetFileName(name.TrimEnd('/')), name.TrimEnd('/'), Launcher.FreeSpace(drive)));
            }
        }
        return places;
    }

    /// <summary>The name of the startup disk, from its entry in /Volumes ("Macintosh HD").</summary>
    private static string StartupDiskName()
    {
        try
        {
            foreach (var entry in new DirectoryInfo("/Volumes").EnumerateFileSystemInfos())
            {
                if (entry.LinkTarget == "/")
                {
                    return entry.Name;
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return L("Radice del disco");
    }

    public IReadOnlyList<Place> Favourites()
    {
        var home = Paths.Home;
        return
        [
            new Place(L("Inizio"), home),
            new Place(L("Scrivania"), Path.Combine(home, "Desktop")),
            new Place(L("Documenti"), Path.Combine(home, "Documents")),
            new Place(L("Download"), Path.Combine(home, "Downloads")),
            new Place(L("Applicazioni"), "/Applications"),
        ];
    }

    public IReadOnlyList<Place> CloudDrives() => Platform.CloudDrives.ForMac(Paths.Home);

    public bool IsCloudFolder(string folder) =>
        Platform.CloudDrives.IsCloudFolderOnMac(folder, Paths.Home) || MacCloud.IsUbiquitous(folder);

    /// <summary>What <c>smbutil view</c> lists, with no password (the Keychain and guest access only), as Bifora's <c>NetworkBrowser.readShares</c>.</summary>
    public async Task<IReadOnlyList<string>?> ServerShares(ServerAddress server, CancellationToken cancel)
    {
        try
        {
            var view = await Processes.Run("/usr/bin/smbutil", ["view", "-N", "//" + server.Host], TimeSpan.FromSeconds(10), cancel);
            return view.Succeeded ? NetworkTexts.SmbutilShares(view.Output) : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>The SMB servers Bonjour finds in a few seconds, as the Finder's Network; this Mac left out.</summary>
    public async Task<IReadOnlyList<NetworkServer>> FindServers(CancellationToken cancel)
    {
        try
        {
            var browse = await Processes.Run("/usr/bin/dns-sd", ["-B", "_smb._tcp", "local."], TimeSpan.FromSeconds(3), cancel);
            var name = await Processes.Run("/usr/sbin/scutil", ["--get", "ComputerName"], TimeSpan.FromSeconds(2), cancel);
            return NetworkTexts.DnsSdServers(browse.Output, name.Succeeded ? name.Output.Trim() : null);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return [];
        }
    }
}
