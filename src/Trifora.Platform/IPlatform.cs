using System.Diagnostics;
using Trifora.Core;

namespace Trifora.Platform;

public enum PlatformKind { MacOS, Windows, Linux }

/// <summary>
/// Everything Trifora does differently on each system, with an
/// implementation in the Windows, Linux and MacOS folders.
/// </summary>
public interface IPlatform
{
    PlatformKind Kind { get; }

    /// <summary>The shell the command line runs commands in.</summary>
    ShellInfo Shell { get; }

    /// <summary>Moves an item to the trash of the system; throws when the volume has none.</summary>
    void MoveToTrash(string path);

    /// <summary>Opens a file with its default application, or a folder in the system's file manager.</summary>
    void Open(string path);

    /// <summary>Opens a file in the default text editor (F4).</summary>
    void Edit(string path);

    /// <summary>Shows the item selected in the system's file manager.</summary>
    void Reveal(string path);

    /// <summary>Opens a terminal window in a folder, running a command there if one is given.</summary>
    void OpenTerminal(string folder, string? command);

    /// <summary>The disks: drives on Windows, mounted volumes on macOS and Linux.</summary>
    IReadOnlyList<Place> Volumes();

    /// <summary>The usual folders: home, desktop, documents, downloads…</summary>
    IReadOnlyList<Place> Favourites();

    /// <summary>The system's alert sound: a command that cannot be done now.</summary>
    void Beep();

    /// <summary>The name the system's file manager goes by: Finder, Explorer, Files…</summary>
    string FileManagerName { get; }

    /// <summary>The icons of files and folders, as the system's file manager shows them.</summary>
    IFileIcons FileIcons => NoFileIcons.Instance;

    /// <summary>The folders kept in sync by cloud services: iCloud Drive, OneDrive, Dropbox, Google Drive…</summary>
    IReadOnlyList<Place> CloudDrives() => [];

    /// <summary>Whether the files of a folder are kept by a cloud service that tells where their content is.</summary>
    bool IsCloudFolder(string folder) => false;

    /// <summary>Where the content of a file is; null when there is nothing to say. Never downloads it.</summary>
    CloudState? CloudStateOf(string path, bool inCloudFolder) => CloudFiles.State(path, inCloudFolder);

    /// <summary>Shares of servers mounted where the volumes do not show them: gvfs's on Linux.</summary>
    IReadOnlyList<Place> MountedShares() => [];

    /// <summary>The file servers this computer sees on the network or remembers; takes a few seconds.</summary>
    Task<IReadOnlyList<NetworkServer>> FindServers(CancellationToken cancel) => Task.FromResult<IReadOnlyList<NetworkServer>>([]);

    /// <summary>The disk shares of an SMB server, asked without a password; null when it wants a login first. Takes a few seconds.</summary>
    Task<IReadOnlyList<string>?> ServerShares(ServerAddress server, CancellationToken cancel) => Task.FromResult<IReadOnlyList<string>?>(null);

    /// <summary>Connects to a share, the system asking for the password; the folder to show, or null when there is none (cancelled).</summary>
    Task<string?> ConnectToServer(ServerAddress address, CancellationToken cancel) => new ServerConnector().Connect(Kind, address, cancel);
}

/// <summary>A place to go: a disk or a favourite folder.</summary>
public sealed record Place(string Title, string Path, long? FreeBytes = null);

public static class CurrentPlatform
{
    /// <summary>The implementation for the system Trifora is running on.</summary>
    public static IPlatform Instance { get; } = Detect();

    private static IPlatform Detect()
    {
        if (OperatingSystem.IsWindows())
        {
            return new Windows.WindowsPlatform();
        }
        if (OperatingSystem.IsMacOS())
        {
            return new MacOS.MacPlatform();
        }
        if (OperatingSystem.IsLinux())
        {
            return new Linux.LinuxPlatform();
        }
        throw new PlatformNotSupportedException("Trifora runs on macOS, Windows and Linux.");
    }
}

/// <summary>Starting other programs without waiting for them.</summary>
internal static class Launcher
{
    public static void Start(string program, params string[] arguments)
    {
        var info = new ProcessStartInfo(program) { UseShellExecute = false };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info);
    }

    /// <summary>Through the system's shell: what a double click would do.</summary>
    public static void ShellExecute(string path, string? verb = null)
    {
        var info = new ProcessStartInfo(path) { UseShellExecute = true };
        if (verb is not null)
        {
            info.Verb = verb;
        }
        using var process = Process.Start(info);
    }

    /// <summary>Whether a program is on the PATH; returns its full path.</summary>
    public static string? Find(string program)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var folder in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = System.IO.Path.Combine(folder, program);
            if (File.Exists(candidate))
            {
                return candidate;
            }
            if (OperatingSystem.IsWindows() && File.Exists(candidate + ".exe"))
            {
                return candidate + ".exe";
            }
        }
        return null;
    }

    public static long? FreeSpace(DriveInfo drive)
    {
        try
        {
            return drive.IsReady ? drive.AvailableFreeSpace : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
