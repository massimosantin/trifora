using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Trifora.App.Tests.TestApp))]

namespace Trifora.App.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    /// <summary>The tests must never touch the user's own settings, nor the passwords in the system's store.</summary>
    [ModuleInitializer]
    internal static void KeepSettingsAside()
    {
        Environment.SetEnvironmentVariable("TRIFORA_SETTINGS_DIR", Directory.CreateTempSubdirectory("TriforaSettings-").FullName);
        Environment.SetEnvironmentVariable("TRIFORA_SECRET_STORE", "memory");
    }
}
