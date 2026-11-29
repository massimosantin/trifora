namespace Trifora.Platform.Tests;

public class CurrentPlatformTests
{
    [Fact]
    public void Detects_the_running_system()
    {
        var expected =
            OperatingSystem.IsWindows() ? PlatformKind.Windows :
            OperatingSystem.IsMacOS() ? PlatformKind.MacOS :
            PlatformKind.Linux;

        Assert.Equal(expected, CurrentPlatform.Instance.Kind);
    }

    [Fact]
    public void Shell_exists()
    {
        var shell = CurrentPlatform.Instance.Shell;

        Assert.True(File.Exists(shell.Executable), $"Shell not found: {shell.Executable}");
        Assert.NotEmpty(shell.CommandArguments);
    }
}
