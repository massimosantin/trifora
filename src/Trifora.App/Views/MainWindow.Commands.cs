using Avalonia.Controls;
using Avalonia.Media;
using Trifora.App.Model;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>The menus made when they open (My Commands, Project Commands), and the windows of wave 3's commands.</summary>
public sealed partial class MainWindow
{
    private readonly List<(NativeMenu Menu, DynamicMenu Kind)> _dynamicNativeMenus = [];

    private NativeMenuItem NativeDynamic(DynamicSubmenuEntry entry)
    {
        var menu = new NativeMenu();
        // Filled now, so that the keys of the user's commands work before the menu is first opened.
        FillNative(menu, _workspace.MenuItems(entry.Menu));
        menu.NeedsUpdate += (_, _) => FillNative(menu, _workspace.MenuItems(entry.Menu));
        _dynamicNativeMenus.Add((menu, entry.Menu));
        if (_dynamicNativeMenus.Count == 1)
        {
            _workspace.UserCommandsChanged += () =>
            {
                foreach (var (native, kind) in _dynamicNativeMenus)
                {
                    FillNative(native, _workspace.MenuItems(kind));
                }
            };
        }
        return new NativeMenuItem(entry.Title) { Menu = menu };
    }

    private static void FillNative(NativeMenu menu, IReadOnlyList<MenuAction> actions)
    {
        menu.Items.Clear();
        foreach (var action in actions)
        {
            if (action.IsSeparator)
            {
                menu.Items.Add(new NativeMenuItemSeparator());
                continue;
            }
            var item = new NativeMenuItem(action.Title) { IsEnabled = action.Enabled, ToolTip = action.Tip, Gesture = action.Gesture };
            if (action.Items is { } children)
            {
                var submenu = new NativeMenu();
                FillNative(submenu, children);
                item.Menu = submenu;
            }
            else if (action.Run is { } run)
            {
                item.Click += (_, _) => _ = run();
            }
            menu.Items.Add(item);
        }
    }

    private MenuItem ManagedDynamic(DynamicSubmenuEntry entry)
    {
        var item = new MenuItem { Header = entry.Title, ItemsSource = ManagedActions(_workspace.MenuItems(entry.Menu)) };
        // Read again each time it opens: the project files are those around the active panel now.
        item.SubmenuOpened += (_, e) =>
        {
            if (e.Source == item)
            {
                item.ItemsSource = ManagedActions(_workspace.MenuItems(entry.Menu));
            }
        };
        return item;
    }

    internal static List<Control> ManagedActions(IReadOnlyList<MenuAction> actions)
    {
        var list = new List<Control>();
        foreach (var action in actions)
        {
            if (action.IsSeparator)
            {
                list.Add(new Separator());
                continue;
            }
            var item = new MenuItem
            {
                Header = action.IsHeader ? new TextBlock { Text = action.Title, FontWeight = FontWeight.SemiBold } : action.Title,
                IsEnabled = action.Enabled,
                InputGesture = action.Gesture,
            };
            if (action.Tip is { } tip)
            {
                ToolTip.SetTip(item, tip);
            }
            if (action.Items is { } children)
            {
                item.ItemsSource = ManagedActions(children);
            }
            else if (action.Run is { } run)
            {
                item.Click += (_, _) => _ = run();
            }
            list.Add(item);
        }
        return list;
    }

    /// <summary>My Commands in the right-click menu of a row, when there are some and the panel is not in an archive.</summary>
    private MenuItem? UserCommandsSubmenu()
    {
        var commands = _workspace.UserCommands;
        if (commands.Count == 0 || _workspace.Active.InArchive)
        {
            return null;
        }
        return new MenuItem
        {
            Header = L("Comandi personali"),
            ItemsSource = commands.Select((command, index) => PaneView.Item(command.Title, () => _ = _workspace.RunUserCommand(index))).ToList(),
        };
    }

    private void ShowGoToFile()
    {
        if (_workspace.GoToFileSession is { } session)
        {
            new GoToFileWindow(session).Show(this);
        }
    }
}
