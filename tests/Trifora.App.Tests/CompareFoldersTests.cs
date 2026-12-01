using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Trifora.App.Model;
using Trifora.App.Views;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's Y-01 – Y-03, with its setup.</summary>
public class CompareFoldersTests
{
    private static Bench Make() => new(b =>
    {
        var old = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Local);
        b.File("left/same.txt", "same");
        b.File("right/same.txt", "same");
        File.SetLastWriteTime(b.PathOf("right/same.txt"), File.GetLastWriteTime(b.PathOf("left/same.txt")));
        b.File("left/newer.txt", "new");
        b.File("right/newer.txt", "old");
        File.SetLastWriteTime(b.PathOf("right/newer.txt"), old);
        b.File("left/only-left.txt", "l");
        b.File("right/only-right.txt", "r");
        b.File("left/docs/a.txt", "a");
        b.File("right/docs/a.txt", "a");
        b.File("left/docs/deep/b.txt", "b");
        b.File("left/newdir/x.txt", "x");
        b.File("right/olddir/o.txt", "o");
        b.File("left/size.txt", "abc");
        b.File("right/size.txt", "abcd");
        File.SetLastWriteTime(b.PathOf("left/size.txt"), old);
        File.SetLastWriteTime(b.PathOf("right/size.txt"), old);
    });

    [AvaloniaFact]
    public async Task Shift_F2_marks_what_differs_on_each_side()
    {
        using var bench = Make();
        await bench.Workspace.Execute(CommandId.CompareFolders);
        Assert.Equal(["newdir", "newer.txt", "only-left.txt", "size.txt"], bench.Left.Marked.Order(StringComparer.Ordinal));
        Assert.Equal(["olddir", "only-right.txt", "size.txt"], bench.Right.Marked.Order(StringComparer.Ordinal));
    }

    [AvaloniaFact]
    public async Task The_same_folder_on_both_sides_marks_nothing_and_says_so()
    {
        using var bench = Make();
        bench.Right.Navigate(bench.Left.Directory);
        await bench.Workspace.Execute(CommandId.CompareFolders);
        Assert.Empty(bench.Left.Marked);
        Assert.Single(bench.Dialogs.Told);
    }

    [AvaloniaFact]
    public async Task The_synchronize_window_proposes_an_action_for_each_row()
    {
        using var bench = Make();
        var main = new MainWindow(bench.Workspace);
        main.Show();
        var window = new SyncWindow(bench.Workspace);
        window.Show(main);
        await Bench.WaitFor(() => window.GetVisualDescendants().OfType<ListBox>().Single().ItemCount > 0);
        var rows = window.GetVisualDescendants().OfType<ListBox>().Single().Items.Cast<Grid>()
            .Select(g => string.Join("|", g.Children.OfType<TextBlock>().Select(t => t.Text?.Trim()))).ToList();
        Assert.Contains(rows, r => r.StartsWith("only-left.txt|", StringComparison.Ordinal) && r.Contains("|→|", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.StartsWith("only-right.txt|", StringComparison.Ordinal) && r.Contains("|←|", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.StartsWith("size.txt|", StringComparison.Ordinal) && r.Contains("|≠|", StringComparison.Ordinal));
        Assert.DoesNotContain(rows, r => r.StartsWith("same.txt|", StringComparison.Ordinal));
        window.Close();
        main.Close();
    }

    /// <summary>Y-06, Y-09 (Bifora 428d07b): Return shows the row in the panels and never synchronizes; Cmd+Return (Ctrl+Enter) does, after its question.</summary>
    [AvaloniaFact]
    public async Task Return_shows_the_row_and_Command_Return_synchronizes()
    {
        using var bench = Make();
        var main = new MainWindow(bench.Workspace);
        main.Show();
        var window = new SyncWindow(bench.Workspace);
        window.Show(main);
        var list = window.GetVisualDescendants().OfType<ListBox>().Single();
        await Bench.WaitFor(() => list.ItemCount > 0);
        list.SelectedItem = list.Items.Cast<Grid>().First(g => g.Children.OfType<TextBlock>().Any(t => t.Text?.Trim() == "only-left.txt"));
        // The keys as the list gets them, going up to the window.
        void Press(Avalonia.Input.KeyModifiers modifiers) =>
            list.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter, KeyModifiers = modifiers });
        Press(Avalonia.Input.KeyModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(bench.Dialogs.Asked);
        Assert.Equal("only-left.txt", bench.Left.CursorItem?.Name);
        // Cmd+Return asks first, in the window's own dialog; cancelled, nothing is copied.
        Press(OperatingSystem.IsMacOS() ? Avalonia.Input.KeyModifiers.Meta : Avalonia.Input.KeyModifiers.Control);
        await Bench.WaitFor(() => window.OwnedWindows.OfType<DialogWindow>().Any());
        var question = window.OwnedWindows.OfType<DialogWindow>().Single();
        Assert.Equal(L("Sincronizzare «%1$@» e «%2$@»?", "left", "right"), question.Title);
        question.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.False(File.Exists(bench.PathOf("right/only-left.txt")));
        window.Close();
        main.Close();
    }
}
