using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Trifora.App.Tests.TestApp))]

namespace Trifora.App.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
