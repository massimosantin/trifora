using Avalonia.Controls;
using Trifora.App.Model;

namespace Trifora.App.Views;

/// <summary>
/// The command line on a server or in a container: it says it runs sh there,
/// and is dimmed, saying why, where commands cannot run (a server that
/// offers only SFTP), until the active panel is elsewhere.
/// </summary>
/// <remarks>As <c>setAvailable</c> of Bifora's <c>CommandLineView</c>.</remarks>
internal static class RemoteCommandLine
{
    public static void Apply(TextBox box, Workspace workspace)
    {
        var unavailable = workspace.CommandLineUnavailable;
        box.PlaceholderText = workspace.CommandLinePlaceholder ?? "";
        var available = unavailable is null;
        if (box.IsEnabled != available)
        {
            box.IsEnabled = available;
        }
    }
}
