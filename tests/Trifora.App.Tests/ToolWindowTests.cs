using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Trifora.App.Model;
using Trifora.App.Views;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Each tool window opens from its command, shows what its session holds, and closes.</summary>
public class ToolWindowTests
{
    private static MainWindow Open(Bench bench)
    {
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Owned<T>(MainWindow main) where T : Window
    {
        Dispatcher.UIThread.RunJobs();
        return main.OwnedWindows.OfType<T>().Single();
    }

    private static List<string> Texts(Control control) =>
        control.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();

    [AvaloniaFact]
    public async Task Multi_rename_opens_with_its_files_and_a_placeholder_goes_where_the_caret_is()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/a.txt");
            b.File("left/b.txt");
        });
        var main = Open(bench);
        await main.Run(CommandId.MultiRename);
        var window = Owned<MultiRenameWindow>(main);
        Assert.Contains("a.txt", Texts(window));
        var name = window.GetVisualDescendants().OfType<TextBox>().First();
        Assert.Equal("[N]", name.Text);
        name.Focus();
        name.CaretIndex = 0;
        var placeholders = window.GetVisualDescendants().OfType<Button>().Single(b => (b.Content as string)?.StartsWith(L("Segnaposto"), StringComparison.Ordinal) == true);
        var counter = ((MenuFlyout)placeholders.Flyout!).ItemsSource!.Cast<MenuItem>().Single(i => (string?)i.Header == L("[C] il contatore"));
        counter.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("[C][N]", name.Text);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("[C][N]", window.Session.Options.NameMask);
        Assert.Contains("1a.txt", Texts(window));
        window.Close();
        main.Close();
    }

    [AvaloniaFact]
    public async Task Checksums_window_fills_its_rows()
    {
        using var bench = new Bench(b => b.File("left/abc.txt", "abc"));
        var main = Open(bench);
        bench.Left.SetCursor("abc.txt");
        await main.Run(CommandId.Checksums);
        var window = Owned<ChecksumWindow>(main);
        await Bench.WaitFor(() => Texts(window).Contains("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));
        Assert.Equal(L("Checksum di %@", "abc.txt"), window.Title);
        window.Close();
        main.Close();
    }

    [AvaloniaFact]
    public async Task What_takes_space_and_build_folders_windows_show_their_rows()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/web/package.json", "{}");
            b.File("left/web/node_modules/x.js", "x");
        });
        var main = Open(bench);
        await main.Run(CommandId.DiskUsage);
        var usage = Owned<DiskUsageWindow>(main);
        await Bench.WaitFor(() => usage.Session.Ready.IsCompleted);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("web" + Path.DirectorySeparatorChar, Texts(usage));
        usage.Close();

        await main.Run(CommandId.CleanUpBuildFolders);
        var cleanup = Owned<CleanupWindow>(main);
        await Bench.WaitFor(() => cleanup.Session.Ready.IsCompleted);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Node.js", Texts(cleanup));
        cleanup.Close();
        main.Close();
    }

    [AvaloniaFact]
    public async Task Change_attributes_window_opens_and_applies()
    {
        using var bench = new Bench(b => b.File("left/a.txt"));
        var main = Open(bench);
        bench.Left.SetCursor("a.txt");
        await main.Run(CommandId.ChangeAttributes);
        var window = Owned<AttributesWindow>(main);
        Assert.Contains(L("Attributi di «%@»", "a.txt"), Texts(window));
        var apply = window.GetVisualDescendants().OfType<Button>().Single(b => (b.Content as string) == L("Applica"));
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(window, main.OwnedWindows);
        main.Close();
    }

    [AvaloniaFact]
    public async Task Make_executable_shows_a_notice_over_the_window()
    {
        using var bench = new Bench(b => b.File("left/run.sh", "echo"));
        var main = Open(bench);
        bench.Left.SetCursor("run.sh");
        await main.Run(CommandId.ToggleExecutable);
        Dispatcher.UIThread.RunJobs();
        if (OperatingSystem.IsWindows())
        {
            Assert.Null(bench.Workspace.LastNotice);
        }
        else
        {
            Assert.Equal(L("Resi eseguibili: %@", "1"), bench.Workspace.LastNotice);
        }
        main.Close();
    }

    [AvaloniaFact]
    public void The_tools_are_in_the_menus_with_their_keys()
    {
        var menus = Commands.Menus();
        IEnumerable<CommandId> Ids(IEnumerable<MenuEntry> entries) => entries.SelectMany(e => e switch
        {
            CommandEntry c => [c.Id],
            SubmenuEntry s => Ids(s.Items),
            _ => [],
        });
        Assert.Contains(CommandId.MultiRename, Ids(menus[0].Items));
        var tools = Ids(menus.Single(m => m.Title == L("Strumenti")).Items).ToList();
        foreach (var id in new[] { CommandId.DiskUsage, CommandId.CleanUpBuildFolders, CommandId.ChangeAttributes, CommandId.Checksums, CommandId.MakeSymbolicLink, CommandId.ToggleExecutable })
        {
            Assert.Contains(id, tools);
        }
        Assert.Equal(CommandId.MultiRename, Commands.ForGesture(Avalonia.Input.Key.M, Avalonia.Input.KeyModifiers.Control));
        Assert.Equal(CommandId.MakeSymbolicLink, Commands.ForGesture(Avalonia.Input.Key.F5, Avalonia.Input.KeyModifiers.Control | Avalonia.Input.KeyModifiers.Shift));
        Assert.Equal(CommandId.ChangeAttributes, OperatingSystem.IsMacOS()
            ? Commands.ForGesture(Avalonia.Input.Key.I, Avalonia.Input.KeyModifiers.Meta)
            : Commands.ForGesture(Avalonia.Input.Key.Enter, Avalonia.Input.KeyModifiers.Alt));
    }
}
