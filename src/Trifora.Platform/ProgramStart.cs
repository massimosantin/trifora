using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Trifora.Platform;

/// <summary>
/// How the program was started, and how it starts another copy of itself:
/// what the <c>trifora</c> command and <c>Trifora --mcp</c> need.
/// </summary>
public static partial class ProgramStart
{
    /// <summary>
    /// The path the program was started by, the name of a link included
    /// (<c>~/.local/bin/trifora</c>): .NET gives the program's own path only.
    /// </summary>
    public static string? Name()
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                var bytes = File.ReadAllBytes("/proc/self/cmdline");
                var end = Array.IndexOf(bytes, (byte)0);
                return Encoding.UTF8.GetString(bytes, 0, end < 0 ? bytes.Length : end);
            }
            if (OperatingSystem.IsMacOS())
            {
                return MacArgv0();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or EntryPointNotFoundException or DllNotFoundException)
        {
            // Then the program's own path.
        }
        return Environment.ProcessPath;
    }

    [SupportedOSPlatform("macos")]
    private static string? MacArgv0()
    {
        // char ***_NSGetArgv(void): the arguments as the system gave them.
        var argv = Marshal.ReadIntPtr(NSGetArgv());
        return argv == 0 ? null : Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(argv));
    }

    [LibraryImport("/usr/lib/libSystem.dylib", EntryPoint = "_NSGetArgv")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial nint NSGetArgv();

    /// <summary>
    /// On Windows, where Trifora is a program with windows and no console,
    /// writes to the console of the terminal it was started from, if any.
    /// </summary>
    public static void AttachParentConsole()
    {
        if (OperatingSystem.IsWindows())
        {
            AttachConsole(-1);
        }
    }

    /// <summary>On Windows, lets the process <paramref name="processId"/> bring its window to the front.</summary>
    public static void AllowForeground(int processId)
    {
        if (OperatingSystem.IsWindows())
        {
            AllowSetForegroundWindow(processId);
        }
    }

    [SupportedOSPlatform("windows")]
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);

    [SupportedOSPlatform("windows")]
    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);

    /// <summary>
    /// Starts a program not tied to the terminal or to the process that starts
    /// it: on macOS an app bundle through LaunchServices (<c>open -n</c>), as
    /// Bifora does; elsewhere on macOS and on Linux in a session of its own
    /// (<c>setsid</c>, or <c>nohup</c>); on Windows, where a program with
    /// windows has no console, as it is.
    /// </summary>
    public static void StartDetached(string program, IReadOnlyList<string> arguments)
    {
        ProcessStartInfo info;
        if (OperatingSystem.IsWindows())
        {
            info = new ProcessStartInfo(program) { UseShellExecute = false };
            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }
        }
        else if (OperatingSystem.IsMacOS() && program.IndexOf(".app/Contents/MacOS/", StringComparison.Ordinal) is var at and > 0)
        {
            info = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
            foreach (var argument in (string[])["-n", program[..(at + 4)], "--args", .. arguments])
            {
                info.ArgumentList.Add(argument);
            }
        }
        else
        {
            const string script = "if command -v setsid >/dev/null 2>&1; then setsid \"$@\" </dev/null >/dev/null 2>&1 & "
                + "else nohup \"$@\" </dev/null >/dev/null 2>&1 & fi";
            info = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
            foreach (var argument in (string[])["-c", script, "sh", program, .. arguments])
            {
                info.ArgumentList.Add(argument);
            }
        }
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start " + program);
        if (!OperatingSystem.IsWindows())
        {
            // open and sh end at once, leaving the program running.
            process.WaitForExit(10_000);
        }
    }
}
