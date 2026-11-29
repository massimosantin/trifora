using Avalonia;

namespace Trifora.App;

internal static class Program
{
    // Don't use Avalonia or anything that needs a SynchronizationContext
    // before AppMain is called.
    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack first: started by its installer or updater, Trifora does what is asked and ends here.
        // A downloaded update waits for Trifora to quit (Model.Updates), so --mcp and the command are never held up.
        Velopack.VelopackApp.Build().SetArgs(args).SetAutoApplyOnStartup(false).Run();
        // Started by an agent (--mcp) or as the trifora command: no window.
        if (Model.CommandLineEntry.Run(args) is { } code)
        {
            return code;
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the IDE previewer and by the headless tests.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
