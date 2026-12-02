using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's 5 F-22 (a long press renames in place) and 13 BM-08 (a bookmark renamed from its menu).</summary>
public class RenameInPlaceTests
{
    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private static string Header(MenuItem item) => item.Header as string ?? "";

    /// <summary>The middle of the name of a row, in the window.</summary>
    private static Point NameOf(MainWindow window, FilePanel panel, string name)
    {
        var list = window.LeftPane.List;
        var row = panel.Items.ToList().FindIndex(i => i.Name == name);
        return list.TranslatePoint(new Point(60, list.RowMiddle(row)), window)!.Value;
    }

    /// <summary>The button held still on a row until the field opens.</summary>
    private static async Task LongPress(MainWindow window, Point point)
    {
        window.MouseDown(point, MouseButton.Left);
        await Wave3.Settle(() => window.LeftPane.List.RenameBox is not null);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Longer than the delay of a long press.</summary>
    private static async Task WaitPastTheDelay()
    {
        var until = DateTime.UtcNow + FileListControl.RenameDelay + TimeSpan.FromMilliseconds(400);
        await Wave3.Settle(() => DateTime.UtcNow > until);
    }

    [AvaloniaFact]
    public async Task F22_a_long_press_opens_the_name_and_Return_renames_it()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/nota.txt", "x");
            b.Dir("left/folder");
            b.File("left/other.txt", "y");
        });
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var list = window.LeftPane.List;

        await LongPress(window, NameOf(window, bench.Left, "nota.txt"));
        var box = list.RenameBox!;
        Assert.Equal("nota.txt", box.Text);
        // Only the base name is selected.
        Assert.Equal((0, 4), (box.SelectionStart, box.SelectionEnd));
        Assert.True(box.IsFocused);
        window.KeyTextInput("appunti");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await Wave3.Settle(() => File.Exists(bench.PathOf("left/appunti.txt")));
        await Wave3.Settle(() => bench.Left.CursorItem?.Name == "appunti.txt");
        Assert.False(File.Exists(bench.PathOf("left/nota.txt")));
        Assert.Null(list.RenameBox);
        Assert.True(list.IsFocused);

        // On a folder the whole name is selected; Esc leaves it as it was.
        await LongPress(window, NameOf(window, bench.Left, "folder"));
        box = list.RenameBox!;
        Assert.Equal((0, "folder".Length), (box.SelectionStart, box.SelectionEnd));
        window.KeyTextInput("renamed");
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await Wave3.Settle();
        Assert.Null(list.RenameBox);
        Assert.True(Directory.Exists(bench.PathOf("left/folder")));
        Assert.False(Directory.Exists(bench.PathOf("left/renamed")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task F22_a_click_elsewhere_cancels_and_a_quick_click_or_a_move_opens_nothing()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/nota.txt", "x");
            b.File("left/other.txt", "y");
        });
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var list = window.LeftPane.List;

        await LongPress(window, NameOf(window, bench.Left, "nota.txt"));
        window.KeyTextInput("changed");
        var other = NameOf(window, bench.Left, "other.txt");
        window.MouseDown(other, MouseButton.Left);
        window.MouseUp(other, MouseButton.Left);
        await Wave3.Settle();
        Assert.Null(list.RenameBox);
        Assert.True(File.Exists(bench.PathOf("left/nota.txt")));
        Assert.Equal("other.txt", bench.Left.CursorItem?.Name);

        // A quick click only moves the cursor.
        var nota = NameOf(window, bench.Left, "nota.txt");
        window.MouseDown(nota, MouseButton.Left);
        window.MouseUp(nota, MouseButton.Left);
        await WaitPastTheDelay();
        Assert.Null(list.RenameBox);
        Assert.Equal("nota.txt", bench.Left.CursorItem?.Name);

        // The mouse moved while held: no field.
        window.MouseDown(other, MouseButton.Left);
        window.MouseMove(new Point(other.X + 5, other.Y), RawInputModifiers.LeftMouseButton);
        await WaitPastTheDelay();
        window.MouseUp(new Point(other.X + 5, other.Y), MouseButton.Left);
        Assert.Null(list.RenameBox);
        window.Close();
    }

    [AvaloniaFact]
    public async Task F22_nothing_opens_on_the_parent_entry_nor_in_an_archive()
    {
        using var bench = new Bench(b =>
        {
            b.File("make/inside.txt", "x");
            b.Dir("left/sub");
            ArchiveJob.Create(b.PathOf("left/sub/pack.zip"), b.PathOf("make"), ["inside.txt"]).Run();
        });
        bench.Left.Navigate(bench.PathOf("left/sub"));
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var list = window.LeftPane.List;

        window.MouseDown(NameOf(window, bench.Left, ".."), MouseButton.Left);
        await WaitPastTheDelay();
        window.MouseUp(NameOf(window, bench.Left, ".."), MouseButton.Left);
        Assert.Null(list.RenameBox);

        bench.Left.SetCursor("pack.zip");
        await bench.Workspace.Execute(CommandId.EnterArchive);
        Assert.True(bench.Left.InArchive);
        var inside = bench.Left.Items.Single(i => i.Name == "inside.txt");
        Assert.False(bench.Workspace.CanRenameInPlace(inside));
        list.BeginRename(inside);
        Assert.Null(list.RenameBox);
        window.Close();
    }

    [AvaloniaFact]
    public async Task BM08_a_bookmark_is_renamed_from_its_menu_and_an_empty_name_gives_back_the_folder()
    {
        using var bench = new Bench(b =>
        {
            b.Dir("left/projects");
            b.Dir("left/music");
        });
        bench.Left.Navigate(bench.PathOf("left/music"));
        await bench.Workspace.Execute(CommandId.AddBookmark);
        bench.Left.Navigate(bench.PathOf("left/projects"));
        await bench.Workspace.Execute(CommandId.AddBookmark);
        var window = new MainWindow(bench.Workspace);
        window.Show();
        var pane = window.LeftPane;

        // The bookmark of the folder shown offers to be renamed, after Remove.
        var headers = pane.BookmarkItems().OfType<MenuItem>().Select(Header).ToList();
        var remove = headers.IndexOf(L("Rimuovi «%@» dai segnalibri", "projects"));
        Assert.Equal(L("Rinomina «%@»…", "projects"), headers[remove + 1]);
        bench.Dialogs.Texts.Enqueue("Work");
        Click(pane.BookmarkItems().OfType<MenuItem>().Single(i => Header(i) == L("Rinomina «%@»…", "projects")));
        await Wave3.Settle(() => bench.Workspace.Bookmarks.Items[1].Title == "Work");
        Assert.StartsWith(L("Rinomina segnalibro") + "|", bench.Dialogs.Asked[^1], StringComparison.Ordinal);
        Assert.EndsWith("|projects", bench.Dialogs.Asked[^1], StringComparison.Ordinal);
        Assert.Contains(bench.Workspace.Settings.Bookmarks!, b => b.ContainsValue("Work"));
        Assert.Contains("Work", pane.BookmarkItems().OfType<MenuItem>().Select(Header));

        // Left empty: the name of the folder again.
        bench.Dialogs.Texts.Enqueue("");
        Click(pane.BookmarkItems().OfType<MenuItem>().Single(i => Header(i) == L("Rinomina «%@»…", "Work")));
        await Wave3.Settle(() => bench.Workspace.Bookmarks.Items[1].Title == "projects");

        // Cancelled: nothing changes.
        Click(pane.BookmarkItems().OfType<MenuItem>().Single(i => Header(i) == L("Rinomina «%@»…", "projects")));
        await Wave3.Settle();
        Assert.Equal("projects", bench.Workspace.Bookmarks.Items[1].Title);

        // With Alt held each bookmark renames itself, even one of another folder.
        var renaming = pane.BookmarkItems(renaming: true).OfType<MenuItem>().Select(Header).ToList();
        Assert.Equal([L("Rinomina «%@»…", "music"), L("Rinomina «%@»…", "projects")], renaming.Take(2));
        bench.Dialogs.Texts.Enqueue("Songs");
        Click(pane.BookmarkItems(renaming: true).OfType<MenuItem>().First());
        await Wave3.Settle(() => bench.Workspace.Bookmarks.Items[0].Title == "Songs");
        window.Close();
    }
}
