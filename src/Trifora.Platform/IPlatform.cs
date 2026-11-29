namespace Trifora.Platform;

public enum PlatformKind { MacOS, Windows, Linux }

/// <summary>
/// Everything Trifora does differently on each system. It starts small and
/// grows one capability at a time (trash, volumes, opening files…), each with
/// an implementation in the Windows, Linux and MacOS folders.
/// </summary>
public interface IPlatform
{
    PlatformKind Kind { get; }

    /// <summary>The shell the command line runs commands in.</summary>
    ShellInfo Shell { get; }
}

/// <summary>A shell and the arguments that make it run one command and exit.</summary>
public sealed record ShellInfo(string Executable, IReadOnlyList<string> CommandArguments);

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
