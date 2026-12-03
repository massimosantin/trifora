using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Platform;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's 13 BM-09 (Rename in Settings → Bookmarks) and BM-10 (the name of the bookmark on tabs).</summary>
public class BookmarkTitleTests
{
    private static async Task<Bench> TwoBookmarks()
    {
        var bench = new Bench(b =>
        {
            b.Dir("left/projects/inner");
            b.Dir("left/music");
        });
        foreach (var name in new[] { "music", "projects" })
        {
            bench.Left.Navigate(bench.PathOf("left/" + name));
            await bench.Workspace.Execute(CommandId.AddBookmark);
        }
        return bench;
    }

    private static (SettingsWindow Window, ListBox List, Button Rename, CheckBox TabTitles) OpenSettings(Bench bench)
    {
        var settings = new SettingsWindow(bench.Workspace, () => { });
        settings.Show();
        settings.ShowPage("bookmarks");
        Dispatcher.UIThread.RunJobs();
        var page = settings.PageControl("bookmarks")!;
        return (settings, page.GetVisualDescendants().OfType<ListBox>().Single(),
            page.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, L("Rinomina"))),
            page.GetVisualDescendants().OfType<CheckBox>().Single());
    }

    private static async Task<TextBox> Press(Button rename, ListBox list)
    {
        rename.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        TextBox? Field() => list.GetVisualDescendants().OfType<TextBox>().FirstOrDefault();
        await Wave3.Settle(() => Field() is { IsFocused: true });
        var field = Field()!;
        Assert.True(field.IsFocused);
        return field;
    }

    [AvaloniaFact]
    public async Task BM09_Rename_in_the_settings_edits_the_name_in_its_row()
    {
        using var bench = await TwoBookmarks();
        var (settings, list, rename, _) = OpenSettings(bench);
        list.SelectedIndex = 1;
        var field = await Press(rename, list);
        Assert.Equal("projects", field.SelectedText);
        settings.KeyTextInput("Work");
        settings.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await Wave3.Settle();
        Assert.Equal("Work", bench.Workspace.Bookmarks.Items[1].Title);
        Assert.Contains(bench.Workspace.Settings.Bookmarks!, b => b.ContainsValue("Work"));
        Assert.Empty(list.GetVisualDescendants().OfType<TextBox>());
        Assert.Equal(1, list.SelectedIndex);
        Assert.StartsWith("Work  —  ", list.Items[1] as string, StringComparison.Ordinal);

        // Esc leaves it as it was.
        await Press(rename, list);
        settings.KeyTextInput("Other");
        settings.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await Wave3.Settle();
        Assert.Equal("Work", bench.Workspace.Bookmarks.Items[1].Title);
        Assert.Empty(list.GetVisualDescendants().OfType<TextBox>());
        Assert.True(settings.IsVisible);

        // A click on another row keeps the name, and chooses that row.
        await Press(rename, list);
        settings.KeyTextInput("Jobs");
        var first = list.ContainerFromIndex(0)!;
        var point = first.TranslatePoint(new Point(20, first.Bounds.Height / 2), settings)!.Value;
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        settings.MouseDown(point, MouseButton.Left);
        settings.MouseUp(point, MouseButton.Left);
        await Wave3.Settle(() => bench.Workspace.Bookmarks.Items[1].Title == "Jobs");
        Assert.Equal("Jobs", bench.Workspace.Bookmarks.Items[1].Title);
        Assert.Equal("music", bench.Workspace.Bookmarks.Items[0].Title);
        Assert.Equal(0, list.SelectedIndex);

        // Nothing chosen, nothing to rename.
        list.SelectedIndex = -1;
        Assert.False(rename.IsEnabled);
        settings.Close();
    }

    [AvaloniaFact]
    public async Task BM10_a_tab_on_a_bookmarked_folder_has_the_name_of_the_bookmark()
    {
        using var bench = await TwoBookmarks();
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var pane = window.LeftPane;
        var projects = bench.PathOf("left/projects");
        Assert.Equal(("projects", projects), pane.TabLabels.Single());

        // It follows the rename at once; the tooltip keeps the path.
        bench.Dialogs.Texts.Enqueue("Work");
        await bench.Workspace.RenameBookmark(bench.Workspace.Bookmarks.Items[1]);
        Assert.Equal(("Work", projects), pane.TabLabels.Single());
        // Only on the folder itself.
        bench.Left.Navigate(Path.Combine(projects, "inner"));
        Assert.Equal("inner", pane.TabLabels.Single().Title);
        bench.Left.Navigate(projects);
        Assert.Equal("Work", pane.TabLabels.Single().Title);
        // Not on the results of a search from there.
        bench.Left.ShowResults(projects, [Path.Combine(projects, "inner")]);
        Assert.Equal(L("Risultati"), pane.TabLabels.Single().Title);
        bench.Left.Navigate(projects);
        Assert.Equal("Work", pane.TabLabels.Single().Title);

        // Turned off and on in the settings.
        var (settings, _, _, tabTitles) = OpenSettings(bench);
        Assert.True(tabTitles.IsChecked);
        tabTitles.IsChecked = false;
        Assert.Equal(("projects", projects), pane.TabLabels.Single());
        tabTitles.IsChecked = true;
        Assert.Equal("Work", pane.TabLabels.Single().Title);
        // The bookmark goes: the name of the folder again.
        bench.Workspace.Bookmarks.RemoveAt(1);
        bench.Workspace.NotifyChanged();
        Assert.Equal("projects", pane.TabLabels.Single().Title);
        settings.Close();
        window.Close();
    }

    /// <summary>Bifora's 7 D-04: the folder of a cloud drive has the name of the drive.</summary>
    [AvaloniaFact]
    public async Task D04_a_tab_on_the_folder_of_a_cloud_drive_has_the_name_of_the_drive()
    {
        var platform = new PlacesPlatform();
        using var bench = new Bench(b => b.Dir("CloudStorage/OneDrive-Personal/Foto"), platform);
        var drive = bench.PathOf("CloudStorage/OneDrive-Personal");
        platform.Cloud.Add(new Place("OneDrive", drive));
        var window = new MainWindow(bench.Workspace);
        window.Show();
        bench.Workspace.CloudDrives(fresh: true);
        var pane = window.LeftPane;
        bench.Left.Navigate(drive);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("OneDrive", drive), pane.TabLabels.Single());

        // Its bookmark, with the name of the folder, changes nothing; with a name of its own it wins.
        await bench.Workspace.Execute(CommandId.AddBookmark);
        Assert.Equal("OneDrive", pane.TabLabels.Single().Title);
        bench.Dialogs.Texts.Enqueue("Mine");
        await bench.Workspace.RenameBookmark(bench.Workspace.Bookmarks.Items[0]);
        Assert.Equal("Mine", pane.TabLabels.Single().Title);
        bench.Workspace.Settings.BookmarkTabTitles = false;
        bench.Workspace.NotifyChanged();
        Assert.Equal("OneDrive", pane.TabLabels.Single().Title);

        // The folders inside keep theirs.
        bench.Left.Navigate(Path.Combine(drive, "Foto"));
        Assert.Equal("Foto", pane.TabLabels.Single().Title);
        window.Close();
    }
}
