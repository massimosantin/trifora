using System.Runtime.Versioning;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.Platform.Windows;

[SupportedOSPlatform("windows")]
internal sealed partial class WindowsPlatform : IPlatform
{
    public void Beep() => MessageBeep(0xFFFFFFFF);

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint type);

    public PlatformKind Kind => PlatformKind.Windows;

    public ShellInfo Shell { get; } = FindShell();

    public string FileManagerName => L("Esplora file");

    public IFileIcons FileIcons { get; } = new WindowsFileIcons();

    /// <summary>
    /// PowerShell 7 (pwsh) when installed, wherever it is, otherwise the
    /// Windows PowerShell that ships with every Windows 10 and 11.
    /// </summary>
    internal static ShellInfo FindShell()
    {
        string[] arguments = ["-NoLogo", "-NoProfile", "-Command"];
        if (WindowsShells.PowerShell7(ProgramLocator.ForThisComputer()) is { } pwsh)
        {
            return new ShellInfo(pwsh, arguments, ShellFamily.PowerShell);
        }
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return new ShellInfo(Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe"), arguments, ShellFamily.PowerShell);
    }

    /// <summary>The classic prompt, chosen in the settings instead of PowerShell.</summary>
    internal static ShellInfo Cmd() =>
        new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"), ["/d", "/s", "/c"], ShellFamily.Cmd);

    public void MoveToTrash(string path) => WindowsTrash.MoveToTrash(path);

    public void Open(string path) => Launcher.ShellExecute(path);

    public void Edit(string path)
    {
        try
        {
            Launcher.ShellExecute(path, "edit");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No "edit" verb for this type: Notepad, which every Windows has.
            Launcher.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe"), path);
        }
    }

    public void Reveal(string path) => Launcher.Start("explorer.exe", "/select," + path);

    public void OpenTerminal(string folder, string? command)
    {
        var shell = Shell.Executable;
        string[] run = string.IsNullOrWhiteSpace(command) ? [shell, "-NoLogo"] : [shell, "-NoLogo", "-NoExit", "-Command", command];
        if (Launcher.Find("wt") is { } terminal)
        {
            Launcher.Start(terminal, ["-d", folder, .. run]);
            return;
        }
        var info = new System.Diagnostics.ProcessStartInfo(shell) { UseShellExecute = true, WorkingDirectory = folder };
        foreach (var argument in run.Skip(1))
        {
            info.ArgumentList.Add(argument);
        }
        using var process = System.Diagnostics.Process.Start(info);
    }

    public IReadOnlyList<Place> Volumes()
    {
        var places = new List<Place>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            var letter = drive.Name.TrimEnd('\\');
            string label;
            try
            {
                label = drive.IsReady && !string.IsNullOrEmpty(drive.VolumeLabel) ? drive.VolumeLabel : L("Disco");
            }
            catch (IOException)
            {
                label = L("Disco");
            }
            places.Add(new Place($"{label} ({letter})", drive.Name, Launcher.FreeSpace(drive)));
        }
        return places;
    }

    public IReadOnlyList<Place> Favourites()
    {
        var home = Paths.Home;
        // Not verified: a folder that is not there would have an empty path.
        return
        [
            new Place(L("Inizio"), home),
            new Place(L("Scrivania"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify)),
            new Place(L("Documenti"), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify)),
            new Place(L("Download"), Path.Combine(home, "Downloads")),
        ];
    }

    public IReadOnlyList<Place> CloudDrives()
    {
        var drives = new List<(string, string)>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is DriveType.Fixed or DriveType.Network && drive.IsReady)
                {
                    drives.Add((drive.Name, drive.VolumeLabel));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A drive that does not answer is no cloud drive.
            }
        }
        return Platform.CloudDrives.ForWindows(new Platform.CloudDrives.WindowsSources(
            Environment.GetEnvironmentVariable, Paths.Home,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), drives));
    }

    public bool IsCloudFolder(string folder) => Platform.CloudDrives.IsInside(folder, WindowsCloud.SyncRoots());

    /// <summary>The shares Windows reconnects as network drives; the panels add those visited lately.</summary>
    public Task<IReadOnlyList<NetworkServer>> FindServers(CancellationToken cancel) =>
        Task.Run(WindowsNetwork.RememberedShares, cancel);
}
