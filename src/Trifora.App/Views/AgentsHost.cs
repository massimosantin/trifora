using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Trifora.App.Model;

namespace Trifora.App.Views;

/// <summary>
/// What runs beside the window for agents and for the <c>trifora</c> command:
/// the MCP server, the channel of the command, and the request the command
/// gave this Trifora when it opened it.
/// </summary>
/// <remarks>As the agent bits of Bifora's <c>AppDelegate.swift</c>.</remarks>
public static class AgentsHost
{
    public static void Start(IClassicDesktopStyleApplicationLifetime desktop, MainWindow window)
    {
        var workspace = window.Workspace;
        var mcp = new McpService(workspace);
        mcp.Update();
        var control = new LaunchControl(workspace);
        control.Start();
        window.Activated += (_, _) => control.NoteActive();
        desktop.Exit += (_, _) =>
        {
            mcp.Dispose();
            control.Dispose();
        };
        // Opened by the trifora command: what it asked, once the panels are up.
        if (CommandLineEntry.FromCommandLine(desktop.Args) is { } request)
        {
            window.Opened += (_, _) => Dispatcher.UIThread.Post(() => workspace.OpenFromCommandLine(request));
        }
    }

    /// <summary>The window in front, where the user sees what an agent or the command showed.</summary>
    public static void BringForward(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }
        window.Show();
        window.Activate();
        if (OperatingSystem.IsWindows())
        {
            // Windows keeps the focus where the user is unless the window is put on top for a moment.
            window.Topmost = true;
            window.Topmost = false;
        }
    }
}
