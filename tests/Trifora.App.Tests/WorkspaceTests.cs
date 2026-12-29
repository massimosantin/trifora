using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>The behaviour of Bifora's test plan, sections 2–8, 12u, 12v and 13, on the workspace without a window.</summary>
public class NavigationTests
{
    [AvaloniaFact]
    public async Task Enter_opens_a_folder_and_backspace_returns_with_the_cursor_on_it()
    {
        using var bench = new Bench(b => b.Dir("left/Docs"));
        var panel = bench.Left;
        panel.SetCursor("Docs");
        await bench.Workspace.Open(panel.CursorItem!);
        Assert.Equal(bench.PathOf("left/Docs"), panel.Directory);
        panel.GoUp();
        Assert.Equal(bench.PathOf("left"), panel.Directory);
        Assert.Equal("Docs", panel.CursorItem?.Name);
    }

    [AvaloniaFact]
    public async Task Parent_entry_goes_up()
    {
        using var bench = new Bench(b => b.Dir("left/Docs"));
        bench.Left.Navigate(bench.PathOf("left/Docs"));
        Assert.Equal("..", bench.Left.Items[0].Name);
        await bench.Workspace.Open(bench.Left.Items[0]);
        Assert.Equal(bench.PathOf("left"), bench.Left.Directory);
    }

    [AvaloniaFact]
    public void Back_and_forward_walk_the_history_of_the_tab()
    {
        using var bench = new Bench(b => b.Dir("left/a/b"));
        var panel = bench.Left;
        Assert.False(panel.CanGoBack);
        panel.Navigate(bench.PathOf("left/a"));
        panel.Navigate(bench.PathOf("left/a/b"));
        panel.GoBack();
        panel.GoBack();
        Assert.Equal(bench.PathOf("left"), panel.Directory);
        Assert.False(panel.CanGoBack);
        panel.GoForward();
        Assert.Equal(bench.PathOf("left/a"), panel.Directory);
        Assert.True(panel.CanGoForward);
    }

    [AvaloniaFact]
    public async Task Tab_switches_the_active_panel_and_swap_and_target_equals_source()
    {
        using var bench = new Bench();
        var workspace = bench.Workspace;
        Assert.Equal(Side.Left, workspace.ActiveSide);
        await workspace.Execute(CommandId.SwitchPanel);
        Assert.Equal(Side.Right, workspace.ActiveSide);
        await workspace.Execute(CommandId.SwapPanels);
        Assert.Equal(bench.PathOf("right"), bench.Left.Directory);
        Assert.Equal(bench.PathOf("left"), bench.Right.Directory);
        await workspace.Execute(CommandId.TargetEqualsSource);
        Assert.Equal(bench.Right.Directory, bench.Left.Directory);
    }

    [AvaloniaFact]
    public async Task Go_to_folder_opens_a_file_folder_with_the_cursor_on_it_and_refuses_a_wrong_path()
    {
        using var bench = new Bench(b => b.File("right/report.txt"));
        bench.Dialogs.Texts.Enqueue(bench.PathOf("right/report.txt"));
        await bench.Workspace.Execute(CommandId.GoToFolder);
        Assert.Equal(bench.PathOf("right"), bench.Left.Directory);
        Assert.Equal("report.txt", bench.Left.CursorItem?.Name);

        bench.Dialogs.Texts.Enqueue(bench.PathOf("nowhere"));
        await bench.Workspace.Execute(CommandId.GoToFolder);
        Assert.Single(bench.Dialogs.Errors);
        Assert.Equal(bench.PathOf("right"), bench.Left.Directory);
    }

    [AvaloniaFact]
    public async Task The_list_follows_changes_made_outside()
    {
        using var bench = new Bench();
        await Task.Delay(100);
        bench.File("left/from-outside.txt");
        // The watcher starts in the background, which can take a few seconds on macOS.
        await Bench.WaitFor(() => Bench.Names(bench.Left).Contains("from-outside.txt"), seconds: 40);
    }

    [AvaloniaFact]
    public async Task A_folder_deleted_outside_falls_back_to_its_parent()
    {
        using var bench = new Bench(b => b.Dir("left/doomed/deeper"));
        bench.Left.Navigate(bench.PathOf("left/doomed/deeper"));
        Directory.Delete(bench.PathOf("left/doomed"), recursive: true);
        bench.Left.Refresh();
        await Bench.WaitFor(() => bench.Left.Directory == bench.PathOf("left"));
    }
}

public class MarkingTests
{
    private static Bench Make() => new(b =>
    {
        b.File("left/a.txt");
        b.File("left/b.txt");
        b.File("left/c.md");
        b.Dir("left/folder");
    });

    [AvaloniaFact]
    public void Space_and_insert_mark()
    {
        using var bench = Make();
        var panel = bench.Left;
        panel.SetCursor("a.txt");
        panel.ToggleMark(panel.Cursor, 0);
        Assert.Contains("a.txt", panel.Marked);
        Assert.Equal("a.txt", panel.CursorItem?.Name);
        panel.ToggleMark(panel.Cursor, 1);
        Assert.Empty(panel.Marked);
        Assert.Equal("b.txt", panel.CursorItem?.Name);
    }

    [AvaloniaFact]
    public async Task Select_all_group_invert_and_clear_on_folder_change()
    {
        using var bench = Make();
        var workspace = bench.Workspace;
        await workspace.Execute(CommandId.MarkAll);
        Assert.Equal(4, bench.Left.Marked.Count);
        await workspace.Execute(CommandId.UnmarkAll);
        Assert.Empty(bench.Left.Marked);

        bench.Dialogs.Texts.Enqueue("*.txt");
        await workspace.Execute(CommandId.MarkGroup);
        Assert.Equal(["a.txt", "b.txt"], bench.Left.Marked.Order());
        bench.Dialogs.Texts.Enqueue("b*");
        await workspace.Execute(CommandId.UnmarkGroup);
        Assert.Equal(["a.txt"], bench.Left.Marked);
        await workspace.Execute(CommandId.InvertMarks);
        Assert.Equal(["b.txt", "c.md", "folder"], bench.Left.Marked.Order());

        bench.Left.Navigate(bench.PathOf("left/folder"));
        bench.Left.GoUp();
        Assert.Empty(bench.Left.Marked);
    }

    [AvaloniaFact]
    public async Task Space_on_a_folder_computes_its_size()
    {
        using var bench = new Bench(b => b.File("left/folder/inside.bin", new string('x', 1500)));
        var panel = bench.Left;
        var folder = panel.Items.Single(i => i.Name == "folder");
        Assert.Null(panel.SizeOf(folder));
        panel.ComputeSize(folder);
        await Bench.WaitFor(() => panel.SizeOf(folder) == 1500);
    }
}

public class SortingTests
{
    [AvaloniaFact]
    public async Task Headers_sort_ascending_then_descending_with_folders_first()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/b.txt", "12345");
            b.File("left/a.txt", "1");
            b.Dir("left/zfolder");
        });
        var panel = bench.Left;
        Assert.Equal(["..", "zfolder", "a.txt", "b.txt"], Bench.Names(panel));
        await bench.Workspace.Execute(CommandId.SortBySize);
        Assert.Equal(["..", "zfolder", "a.txt", "b.txt"], Bench.Names(panel));
        await bench.Workspace.Execute(CommandId.SortBySize);
        Assert.Equal(["..", "zfolder", "b.txt", "a.txt"], Bench.Names(panel));
        Assert.True(bench.Workspace.IsChecked(CommandId.SortBySize));
    }

    [AvaloniaFact]
    public async Task Hidden_files_appear_and_go()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/.secret.txt");
            b.File("left/visible.txt");
        });
        Assert.DoesNotContain(".secret.txt", Bench.Names(bench.Left));
        await bench.Workspace.Execute(CommandId.ToggleHidden);
        Assert.Contains(".secret.txt", Bench.Names(bench.Left));
        Assert.True(bench.Left.Items.Single(i => i.Name == ".secret.txt").IsHidden);
        await bench.Workspace.Execute(CommandId.ToggleHidden);
        Assert.DoesNotContain(".secret.txt", Bench.Names(bench.Left));
    }
}

public class FileOperationTests
{
    [AvaloniaFact]
    public async Task F5_copies_to_the_other_panel_and_clears_the_marks()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/one.txt", "1");
            b.File("left/two.txt", "2");
            b.File("left/folder/inside.txt", "3");
        });
        var panel = bench.Left;
        panel.MarkAll(true);
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory + Path.DirectorySeparatorChar);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Contains("3 elementi", bench.Dialogs.Asked[0], StringComparison.Ordinal);
        Assert.Equal("3", File.ReadAllText(bench.PathOf("right/folder/inside.txt")));
        Assert.Contains("two.txt", Bench.Names(bench.Right));
        Assert.Empty(panel.Marked);
    }

    [AvaloniaFact]
    public async Task A_conflict_is_asked_and_answered()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/same.txt", "new");
            b.File("right/same.txt", "old");
        });
        bench.Left.SetCursor("same.txt");
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory);
        bench.Dialogs.Conflicts.Enqueue(FileOperation.ConflictChoice.Overwrite);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Contains("conflict:same.txt", bench.Dialogs.Asked);
        Assert.Equal("new", File.ReadAllText(bench.PathOf("right/same.txt")));
    }

    [AvaloniaFact]
    public async Task F6_moves_and_shift_F6_renames_keeping_the_cursor()
    {
        using var bench = new Bench(b => b.File("left/report.txt"));
        bench.Left.SetCursor("report.txt");
        bench.Dialogs.Texts.Enqueue("Report.txt");
        await bench.Workspace.Execute(CommandId.Rename);
        Assert.Equal("Report.txt", bench.Left.CursorItem?.Name);

        bench.Dialogs.Texts.Enqueue(bench.Right.Directory);
        await bench.Workspace.Execute(CommandId.Move);
        Assert.Contains("Report.txt", Bench.Names(bench.Right));
        Assert.DoesNotContain("Report.txt", Bench.Names(bench.Left));
    }

    [AvaloniaFact]
    public async Task F7_makes_nested_folders_with_the_cursor_on_the_first()
    {
        using var bench = new Bench();
        bench.Dialogs.Texts.Enqueue("a/b/c");
        await bench.Workspace.Execute(CommandId.NewFolder);
        Assert.True(Directory.Exists(bench.PathOf("left/a/b/c")));
        Assert.Equal("a", bench.Left.CursorItem?.Name);
    }

    [AvaloniaFact]
    public async Task F07a_a_name_taken_is_refused_by_F7_and_a_folder_is_not_merged_by_shift_F6()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/one/a.txt", "a");
            b.File("left/two/b.txt", "b");
            b.File("left/file.txt", "kept");
        });
        foreach (var taken in new[] { "one", "file.txt" })
        {
            bench.Dialogs.Errors.Clear();
            bench.Dialogs.Texts.Enqueue(taken);
            await bench.Workspace.Execute(CommandId.NewFolder);
            Assert.Equal([L("«%@» esiste già", taken)], bench.Dialogs.Errors);
        }
        Assert.Equal("kept", File.ReadAllText(bench.PathOf("left/file.txt")));

        bench.Dialogs.Errors.Clear();
        bench.Left.SetCursor("one");
        bench.Dialogs.Texts.Enqueue("two");
        await bench.Workspace.Execute(CommandId.Rename);
        Assert.Equal([L("«%@» esiste già", "two")], bench.Dialogs.Errors);
        Assert.True(File.Exists(bench.PathOf("left/one/a.txt")));
        Assert.False(File.Exists(bench.PathOf("left/two/a.txt")));

        // Only the capitals change: the same folder, renamed.
        bench.Dialogs.Errors.Clear();
        bench.Left.SetCursor("one");
        bench.Dialogs.Texts.Enqueue("ONE");
        await bench.Workspace.Execute(CommandId.Rename);
        Assert.Empty(bench.Dialogs.Errors);
        Assert.Equal("ONE", bench.Left.CursorItem?.Name);
        Assert.True(File.Exists(bench.PathOf("left/ONE/a.txt")));
    }

    [AvaloniaFact]
    public async Task Shift_F8_deletes_after_the_question_and_not_without()
    {
        using var bench = new Bench(b => b.File("left/gone.txt"));
        bench.Left.SetCursor("gone.txt");
        bench.Dialogs.Confirmations.Enqueue(false);
        await bench.Workspace.Execute(CommandId.Delete);
        Assert.True(File.Exists(bench.PathOf("left/gone.txt")));
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Delete);
        Assert.False(File.Exists(bench.PathOf("left/gone.txt")));
    }

    [AvaloniaFact]
    public async Task Copying_onto_itself_is_refused()
    {
        using var bench = new Bench(b => b.Dir("left/folder"));
        bench.Left.SetCursor("folder");
        bench.Dialogs.Texts.Enqueue(bench.PathOf("left/folder/inside/"));
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Single(bench.Dialogs.Errors);
        Assert.False(Directory.Exists(bench.PathOf("left/folder/inside")));
    }

    [AvaloniaFact]
    public async Task Nothing_to_act_on_beeps()
    {
        using var bench = new Bench();
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Equal(1, bench.Dialogs.Beeps);
    }
}

public class TabTests
{
    [AvaloniaFact]
    public async Task New_close_reopen_and_the_last_tab_stays()
    {
        using var bench = new Bench(b => b.Dir("left/sub"));
        var panel = bench.Left;
        var workspace = bench.Workspace;
        Assert.False(workspace.CanExecute(CommandId.CloseTab));
        await workspace.Execute(CommandId.NewTab);
        Assert.Equal(2, panel.Tabs.Count);
        panel.Navigate(bench.PathOf("left/sub"));
        await workspace.Execute(CommandId.PreviousTab);
        Assert.Equal(bench.PathOf("left"), panel.Directory);
        await workspace.Execute(CommandId.NextTab);
        Assert.Equal(bench.PathOf("left/sub"), panel.Directory);
        await workspace.Execute(CommandId.CloseTab);
        Assert.Single(panel.Tabs);
        await workspace.Execute(CommandId.ReopenClosedTab);
        Assert.Equal(bench.PathOf("left/sub"), panel.Directory);
        panel.CloseOtherTabs(panel.SelectedIndex);
        Assert.Single(panel.Tabs);
    }

    [AvaloniaFact]
    public void Tabs_are_reordered_and_the_shown_one_stays_shown()
    {
        using var bench = new Bench(b =>
        {
            b.Dir("left/one");
            b.Dir("left/two");
        });
        var panel = bench.Left;
        panel.NewTab(bench.PathOf("left/one"));
        panel.NewTab(bench.PathOf("left/two"));
        Assert.Equal(["left", "one", "two"], panel.Tabs.Select(t => t.Title));
        panel.MoveTab(2, 0);
        Assert.Equal(["two", "left", "one"], panel.Tabs.Select(t => t.Title));
        Assert.Equal("two", panel.Tab.Title);
        panel.MoveTab(0, 3);
        Assert.Equal(["left", "one", "two"], panel.Tabs.Select(t => t.Title));
        Assert.Equal(2, panel.SelectedIndex);
    }

    [AvaloniaFact]
    public async Task Open_in_new_tab_opens_the_folder_under_the_cursor()
    {
        using var bench = new Bench(b => b.Dir("left/Docs"));
        bench.Left.SetCursor("Docs");
        await bench.Workspace.Execute(CommandId.OpenInNewTab);
        Assert.Equal(2, bench.Left.Tabs.Count);
        Assert.Equal(bench.PathOf("left/Docs"), bench.Left.Directory);
    }

    [AvaloniaFact]
    public async Task Tabs_and_sort_orders_survive_a_relaunch()
    {
        using var bench = new Bench(b => b.Dir("left/sub"));
        await bench.Workspace.Execute(CommandId.NewTab);
        bench.Left.Navigate(bench.PathOf("left/sub"));
        await bench.Workspace.Execute(CommandId.SortByDate);
        await bench.Workspace.Execute(CommandId.SwitchPanel);
        var file = Path.Combine(bench.Root, "settings.json");
        bench.Workspace.SaveSettings();
        bench.Workspace.Settings.Save(file);

        var restored = AppSettings.Load(file);
        Assert.True(restored.RightIsActive);
        Assert.Equal(2, restored.Left!.Tabs.Count);
        Assert.Equal(1, restored.Left.Selected);
        Assert.Equal(bench.PathOf("left/sub"), restored.Left.Tabs[1].Path);
        Assert.Equal(SortKey.Date, restored.Left.Tabs[1].SortKey);
    }
}

public class CommandLineTests
{
    [AvaloniaFact]
    public async Task Cd_moves_the_panel_and_failures_show_their_exit_code()
    {
        using var bench = new Bench(b => b.Dir("left/Docs"));
        var workspace = bench.Workspace;
        var finished = 0;
        workspace.CommandFinished += () => finished++;
        workspace.CommandText = "cd Docs";
        workspace.RunCommandLine();
        await Bench.WaitFor(() => finished == 1);
        Assert.Equal(bench.PathOf("left/Docs"), Paths.Standardize(bench.Left.Directory));
        Assert.True(workspace.OutputVisible);

        workspace.CommandText = OperatingSystem.IsWindows() ? "exit 4" : "false";
        workspace.RunCommandLine();
        await Bench.WaitFor(() => finished == 2);
        Assert.Contains(workspace.Output, p => p.Kind == OutputKind.Failure);
        Assert.Contains("cd Docs", workspace.History.Entries);
    }

    [AvaloniaFact]
    public async Task Inserting_names_quotes_them()
    {
        using var bench = new Bench(b => b.File("left/my file.txt"));
        bench.Left.SetCursor("my file.txt");
        await bench.Workspace.Execute(CommandId.InsertName);
        Assert.Equal(ShellQuote.For(bench.Workspace.Shell.Family, "my file.txt") + " ", bench.Workspace.CommandText);
        await bench.Workspace.Execute(CommandId.InsertDirectory);
        Assert.EndsWith(ShellQuote.For(bench.Workspace.Shell.Family, bench.Left.Directory) + " ", bench.Workspace.CommandText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_running_command_can_be_stopped()
    {
        using var bench = new Bench();
        var workspace = bench.Workspace;
        var finished = false;
        workspace.CommandFinished += () => finished = true;
        workspace.CommandText = OperatingSystem.IsWindows() ? "Start-Sleep 30; 'after'" : "sleep 30; echo after";
        workspace.RunCommandLine();
        Assert.True(workspace.CommandRunning);
        await Task.Delay(500);
        await workspace.Execute(CommandId.StopCommand);
        await Bench.WaitFor(() => finished);
        // The command line itself is in the output; what matters is that "after" was never printed.
        Assert.DoesNotContain(workspace.Output, p => p.Kind == OutputKind.Text && p.Text.Contains("after", StringComparison.Ordinal));
        Assert.Contains(workspace.Output, p => p.Kind == OutputKind.Failure);
    }
}

public class FilterBookmarkAndRecentTests
{
    [AvaloniaFact]
    public async Task Quick_filter_hides_rows_and_gives_them_back()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/Forecast.swift");
            b.File("left/Station.swift");
            b.File("left/app.ts");
            b.File("left/notes.txt");
        });
        var panel = bench.Left;
        panel.SetCursor("notes.txt");
        panel.ToggleMark(panel.Cursor, 0);
        await bench.Workspace.Execute(CommandId.QuickFilter);
        panel.SetFilter("swift");
        Assert.Equal(["..", "Forecast.swift", "Station.swift"], Bench.Names(panel));
        Assert.DoesNotContain(panel.Targets(), t => t.Name == "notes.txt");
        panel.SetFilter("*.ts;*.txt");
        Assert.Equal(["..", "app.ts", "notes.txt"], Bench.Names(panel));
        await bench.Workspace.Execute(CommandId.QuickFilter);
        Assert.Equal(5, panel.Items.Count);
        Assert.Contains("notes.txt", panel.Marked);
    }

    [AvaloniaFact]
    public async Task Bookmarks_are_added_once()
    {
        using var bench = new Bench();
        await bench.Workspace.Execute(CommandId.AddBookmark);
        await bench.Workspace.Execute(CommandId.AddBookmark);
        Assert.Single(bench.Workspace.Bookmarks.Items);
        Assert.Equal(1, bench.Dialogs.Beeps);
        Assert.Equal(bench.Left.Directory, bench.Workspace.Bookmarks.Items[0].Path);
    }

    [AvaloniaFact]
    public void Recent_folders_list_the_latest_first()
    {
        using var bench = new Bench(b => b.Dir("left/sub"));
        bench.Left.Navigate(bench.PathOf("left/sub"));
        bench.Left.GoUp();
        Assert.Equal(bench.PathOf("left"), bench.Workspace.Recent.Entries[0]);
        Assert.Equal(bench.PathOf("left/sub"), bench.Workspace.Recent.Entries[1]);
    }
}
