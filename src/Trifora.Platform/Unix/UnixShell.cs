using Trifora.Core;

namespace Trifora.Platform.Unix;

/// <summary>Shared by macOS and Linux: the user's login shell from $SHELL.</summary>
internal static class UnixShell
{
    public static ShellInfo FromEnvironment(string fallback)
    {
        var shell = Environment.GetEnvironmentVariable("SHELL");
        return new ShellInfo(string.IsNullOrWhiteSpace(shell) ? fallback : shell, ["-c"], ShellFamily.Posix);
    }
}
