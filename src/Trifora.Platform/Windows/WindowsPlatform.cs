using System.Runtime.Versioning;

namespace Trifora.Platform.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsPlatform : IPlatform
{
    public PlatformKind Kind => PlatformKind.Windows;

    public ShellInfo Shell { get; } = FindShell();

    /// <summary>
    /// PowerShell 7 (pwsh) when installed, otherwise the Windows PowerShell
    /// that ships with every Windows 10 and 11.
    /// </summary>
    private static ShellInfo FindShell()
    {
        string[] arguments = ["-NoLogo", "-NoProfile", "-Command"];
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pwsh = Path.Combine(programFiles, "PowerShell", "7", "pwsh.exe");
        if (File.Exists(pwsh))
        {
            return new ShellInfo(pwsh, arguments);
        }
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return new ShellInfo(Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe"), arguments);
    }
}
