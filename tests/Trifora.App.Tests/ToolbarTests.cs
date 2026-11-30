using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's TESTING.md, 9. Toolbar: B-01, B-02, and B-03 (Customize Toolbar) with Trifora's own window.</summary>
public class ToolbarTests
{
    private static MainWindow Open(Bench bench)
    {
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static CustomizeToolbarWindow Customize(MainWindow main)
    {
        main.ShowCustomizeToolbar();
        Dispatcher.UIThread.RunJobs();
        return main.OwnedWindows.OfType<CustomizeToolbarWindow>().Single();
    }

    [AvaloniaFact]
    public void Every_button_runs_a_command_of_the_menus_and_the_defaults_are_Bifora_s()
    {
        Assert.Equal(ToolbarItems.All.Count, ToolbarItems.All.Select(b => b.Id).Distinct().Count());
        Assert.All(ToolbarItems.All, b => Assert.True(Commands.All.ContainsKey(b.Command), b.Id));
        Assert.All(ToolbarItems.All, b => Assert.True(Icons.Exists(b.Icon), b.Id + ": " + b.Icon));
        Assert.All(ToolbarItems.Defaults.Where(id => !ToolbarItems.IsSpace(id)), id => Assert.NotNull(ToolbarItems.Button(id)));
        // The buttons of waves 2 and 3 are there to add.
        foreach (var command in new[]
        {
            CommandId.GitStatus, CommandId.GitCommit, CommandId.GitHistory, CommandId.CopyAsContext, CommandId.LaunchAgent,
            CommandId.FindFiles, CommandId.SearchInFiles, CommandId.CompareFolders, CommandId.SynchronizeFolders,
            CommandId.OpenTerminalHere, CommandId.GoToFile, CommandId.CompareFiles, CommandId.Pack, CommandId.Unpack,
        })
        {
            Assert.Contains(ToolbarItems.All, b => b.Command == command);
        }

        using var bench = new Bench();
        var main = Open(bench);
        Assert.Equal(ToolbarItems.Defaults, main.Toolbar.Arrangement);
        Assert.True(main.Toolbar.Buttons.ContainsKey(CommandId.GitStatus));
        main.Close();
    }

    [AvaloniaFact]
    public void B01_B02_buttons_say_what_they_do_and_are_dimmed_when_their_command_cannot_run()
    {
        using var bench = new Bench();
        var main = Open(bench);
        var back = main.Toolbar.Buttons[CommandId.Back].Single();
        var tip = ToolTip.GetTip(back) as string;
        Assert.StartsWith(Commands.Info(CommandId.Back).Title, tip, StringComparison.Ordinal);
        Assert.Contains(Commands.Describe(Commands.Info(CommandId.Back).Gesture!), tip, StringComparison.Ordinal);

        // A fresh tab: no history. Outside a repository: no git.
        Assert.False(back.IsEnabled);
        Assert.False(main.Toolbar.Buttons[CommandId.Forward].Single().IsEnabled);
        Assert.False(main.Toolbar.Buttons[CommandId.GitCommit].Single().IsEnabled);
        Assert.True(main.Toolbar.Buttons[CommandId.Parent].Single().IsEnabled);

        bench.Left.Navigate(bench.Root);
        Dispatcher.UIThread.RunJobs();
        Assert.True(back.IsEnabled);

        // Pressed while on: the hidden files.
        var hidden = (ToggleButton)main.Toolbar.Buttons[CommandId.ToggleHidden].Single();
        Assert.False(hidden.IsChecked);
        hidden.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.True(bench.Workspace.Settings.ShowHidden);
        Assert.True(hidden.IsChecked);

        var root = Paths.Parent(bench.Root) is { } parent ? Path.GetPathRoot(parent)! : bench.Root;
        bench.Left.Navigate(root);
        Dispatcher.UIThread.RunJobs();
        Assert.False(main.Toolbar.Buttons[CommandId.Parent].Single().IsEnabled);
        main.Close();
    }

    [AvaloniaFact]
    public void A_right_click_on_the_toolbar_offers_to_customize_it()
    {
        using var bench = new Bench();
        var main = Open(bench);
        var menu = main.Toolbar.ContextMenu!;
        menu.Open(main.Toolbar);
        Dispatcher.UIThread.RunJobs();
        var items = ((IEnumerable<Control>)menu.ItemsSource!).OfType<MenuItem>().ToList();
        Assert.Contains(L("Personalizza barra strumenti…"), items.Select(i => i.Header as string));
        items.First().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Single(main.OwnedWindows.OfType<CustomizeToolbarWindow>());
        // View → Customize Toolbar… brings the same window forward.
        _ = main.Run(CommandId.CustomizeToolbar);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(main.OwnedWindows.OfType<CustomizeToolbarWindow>());
        main.Close();
    }

    [AvaloniaFact]
    public void B03_the_window_lists_every_button_adds_removes_reorders_and_the_arrangement_is_remembered()
    {
        using var bench = new Bench();
        var main = Open(bench);
        var window = Customize(main);

        // Every button there is, on one side or the other; the spaces always on the left.
        var buttons = window.Shown.Concat(window.Available).Where(id => !ToolbarItems.IsSpace(id)).ToList();
        Assert.Equal(ToolbarItems.All.Select(b => b.Id).Order(), buttons.Order());
        Assert.Contains(ToolbarItems.Space, window.Available);
        Assert.Contains(ToolbarItems.FlexibleSpace, window.Available);

        window.Add("copyAsContext", 0);
        Assert.Equal("copyAsContext", window.Shown[0]);
        Assert.DoesNotContain("copyAsContext", window.Available);
        Assert.True(main.Toolbar.Buttons.ContainsKey(CommandId.CopyAsContext));

        window.RemoveAt(window.Shown.ToList().IndexOf("gitPush"));
        Assert.DoesNotContain("gitPush", window.Shown);
        Assert.Contains("gitPush", window.Available);
        Assert.False(main.Toolbar.Buttons.ContainsKey(CommandId.GitPush));

        window.Move(0, 3);
        Assert.Equal("copyAsContext", window.Shown[3]);
        window.ShownList.SelectedIndex = 3;
        window.MoveSelected(-1);
        Assert.Equal("copyAsContext", window.Shown[2]);
        var arranged = window.Shown.ToList();
        window.Close();
        Dispatcher.UIThread.RunJobs();
        main.Close();

        // Relaunch: a new window from the settings written.
        var file = Path.Combine(bench.Root, "settings.json");
        bench.Workspace.Settings.Save(file);
        var settings = AppSettings.Load(file);
        Assert.Equal(arranged, settings.ToolbarButtons);
        using var again = new Bench();
        again.Workspace.Settings.ToolbarButtons = settings.ToolbarButtons;
        var reopened = Open(again);
        Assert.Equal(arranged, reopened.Toolbar.Arrangement);

        // Restore Defaults: Bifora's set, kept as none chosen.
        var customize = Customize(reopened);
        customize.Add(ToolbarItems.FlexibleSpace, 1);
        customize.Add(ToolbarItems.FlexibleSpace, 1);
        Assert.Equal(2, customize.Shown.Count(id => id == ToolbarItems.FlexibleSpace) - arranged.Count(id => id == ToolbarItems.FlexibleSpace));
        var restore = customize.GetLogicalDescendants().OfType<Button>().First(b => (b.Content as string) == L("Ripristina predefinite"));
        restore.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(ToolbarItems.Defaults, reopened.Toolbar.Arrangement);
        Assert.Null(again.Workspace.Settings.ToolbarButtons);
        reopened.Close();
    }

    [AvaloniaFact]
    public void B03_buttons_are_dragged_onto_the_toolbar_and_along_it()
    {
        using var bench = new Bench();
        var main = Open(bench);
        var window = Customize(main);
        window.Width = 640;
        window.Height = 600;
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        Point Center(Control control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        Point Upper(Control control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, 2), window)!.Value;
        void Drag(Point from, Point to)
        {
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(new Point(from.X + 10, from.Y + 10), RawInputModifiers.LeftMouseButton);
            window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            window.MouseUp(to, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        // The first one available onto the first row of the toolbar: it goes before it.
        var first = window.Available[0];
        var source = (Control)window.AvailableList.ContainerFromIndex(0)!;
        var target = (Control)window.ShownList.ContainerFromIndex(0)!;
        Drag(Center(source), Upper(target));
        Assert.Equal(first, window.Shown[0]);
        Assert.True(main.Toolbar.Buttons.ContainsKey(ToolbarItems.Button(first)!.Command));

        // Along the toolbar: the first row below the third.
        var moved = window.Shown[0];
        Drag(Center((Control)window.ShownList.ContainerFromIndex(0)!), Upper((Control)window.ShownList.ContainerFromIndex(3)!));
        Assert.Equal(moved, window.Shown[2]);

        // Back onto the list of those available: off the toolbar.
        Drag(Center((Control)window.ShownList.ContainerFromIndex(2)!), Center(window.AvailableList));
        Assert.DoesNotContain(moved, window.Shown);
        Assert.Contains(moved, window.Available);
        main.Close();
    }

    [AvaloniaFact]
    public void Saved_arrangements_drop_what_is_unknown_and_buttons_twice()
    {
        Assert.Equal(["goBack", "-", "refresh", "-"], ToolbarItems.Arrangement(["goBack", "-", "nothing-like-this", "refresh", "goBack", "-"]));
        Assert.Equal(ToolbarItems.Defaults, ToolbarItems.Arrangement(null));
        Assert.Empty(ToolbarItems.Arrangement([]));
        Assert.Equal(["b", "a", "c"], ToolbarItems.Move(["a", "b", "c"], 0, 1));
        Assert.Equal(["a", "c", "b"], ToolbarItems.Insert(["a", "b", "c"], "b", 3));
        Assert.Equal(["a", "-", "b", "-"], ToolbarItems.Insert(["a", "b", "-"], "-", 1));
    }
}
