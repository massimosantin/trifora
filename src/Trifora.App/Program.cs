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
    {
        var builder = AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
        // Windows 11's own font; Windows 10, without it, keeps Segoe UI.
        return WindowsFont() is { } font ? builder.With(new Avalonia.Media.FontManagerOptions { DefaultFamilyName = font }) : builder;
    }

    /// <summary>Segoe UI Variable where Windows has it.</summary>
    internal static string? WindowsFont() =>
        OperatingSystem.IsWindows() && File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "SegUIVar.ttf"))
            ? "Segoe UI Variable Text"
            : null;
}
