using Avalonia;
using Avalonia.Controls;
using Trifora.App.Model;

namespace Trifora.App.Views;

/// <summary>
/// The application's menu on macOS, as Bifora's: About Trifora, Check for
/// Updates…, Settings…; macOS's Services, Hide and Quit follow, added by
/// Avalonia. On Windows and Linux these commands are in the File and Help menus.
/// </summary>
public static class AppMenu
{
    /// <summary>The commands of the application's menu, a null between groups.</summary>
    public static IReadOnlyList<CommandId?> Commands { get; } = [CommandId.About, CommandId.CheckForUpdates, null, CommandId.Settings];

    public static void Install(Application application, MainWindow window)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var menu = new NativeMenu();
        var items = new List<(CommandId Id, NativeMenuItem Item)>();
        foreach (var id in Commands)
        {
            if (id is not { } command)
            {
                menu.Items.Add(new NativeMenuItemSeparator());
                continue;
            }
            var info = Model.Commands.Info(command);
            var item = new NativeMenuItem(info.Title) { Gesture = info.Gesture };
            item.Click += (_, _) => _ = window.Run(command);
            items.Add((command, item));
            menu.Items.Add(item);
        }
        // Check for Updates… is dimmed in a copy that does not update itself (U-01) and during a check.
        menu.NeedsUpdate += (_, _) =>
        {
            foreach (var (id, item) in items)
            {
                item.IsEnabled = window.Workspace.CanExecute(id);
            }
        };
        NativeMenu.SetMenu(application, menu);
    }
}
