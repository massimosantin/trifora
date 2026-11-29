using Avalonia;

namespace Trifora.App;

internal static class Program
{
    // Don't use Avalonia or anything that needs a SynchronizationContext
    // before AppMain is called.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    // Also used by the IDE previewer and by the headless tests.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
