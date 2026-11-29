using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Trifora.Core;

namespace Trifora.App.Views;

/// <summary>
/// Folders the system hands to Trifora on macOS: dropped on its icon in the
/// Dock, or given to <c>open -a Trifora</c>. Each opens in a new tab of the
/// active panel, as with the <c>trifora</c> command. On Windows and Linux a
/// folder given to the program (Open With, a <c>.desktop</c> file's
/// <c>%F</c>) arrives as an argument, and the <c>trifora</c> command takes it
/// to the Trifora running.
/// </summary>
/// <remarks>As <c>application(_:open:)</c> in Bifora's <c>AppDelegate.swift</c>.</remarks>
public static class SystemOpenings
{
    public static void Start(Application app, MainWindow window)
    {
        if (app.TryGetFeature<IActivatableLifetime>() is not { } lifetime)
        {
            return;
        }
        // What arrives before the window is up waits for it.
        var pending = new List<string>();
        var shown = false;
        window.Opened += (_, _) =>
        {
            shown = true;
            Open(window, pending);
            pending.Clear();
        };
        lifetime.Activated += (_, e) =>
        {
            if (e is not FileActivatedEventArgs files)
            {
                return;
            }
            var paths = files.Files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            if (shown)
            {
                Open(window, paths);
            }
            else
            {
                pending.AddRange(paths);
            }
        };
    }

    /// <summary>What the system handed, as the command would ask it: each item in a new tab of the active panel; null for nothing.</summary>
    public static LaunchRequest? Request(IEnumerable<string> paths)
    {
        var targets = paths.Where(p => p.Length > 0).Select(p => new LaunchTarget(LaunchSide.Active, Paths.Standardize(p))).ToList();
        return targets.Count == 0 ? null : new LaunchRequest { Targets = targets };
    }

    private static void Open(MainWindow window, IReadOnlyList<string> paths)
    {
        if (Request(paths) is { } request)
        {
            window.Workspace.OpenFromCommandLine(request);
            AgentsHost.BringForward(window);
        }
    }
}
