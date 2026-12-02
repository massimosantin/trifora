using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>Bifora's 4 V-11 to V-13: the marks on the icons of the files of the cloud.</summary>
public class CloudMarkTests
{
    private static (Bench Bench, PlacesPlatform Platform) Cloud()
    {
        var platform = new PlacesPlatform();
        platform.CloudStates["online.txt"] = CloudState.OnlineOnly;
        platform.CloudStates["unread"] = CloudState.OnlineOnly;
        platform.CloudStates["read"] = null;
        var bench = new Bench(b =>
        {
            platform.CloudFolders.Add(b.PathOf("left"));
            b.File("left/online.txt");
            b.File("left/here.txt");
            b.Dir("left/unread");
            b.Dir("left/read");
            b.File("right/plain.txt");
            b.File("make/inside.txt");
            ArchiveJob.Create(b.PathOf("left/pack.zip"), b.PathOf("make"), ["inside.txt"]).Run();
        }, platform);
        return (bench, platform);
    }

    private static FileItem Item(FilePanel panel, string name) => panel.Items.Single(i => i.Name == name);

    /// <summary>The tooltip over the icon of a row, and over its name.</summary>
    private static (string? Icon, string? Name) Tips(PaneView pane, FilePanel panel, string name)
    {
        var y = pane.List.RowMiddle(panel.Items.ToList().FindIndex(i => i.Name == name));
        return (pane.List.ToolTipAt(new Point(12, y)), pane.List.ToolTipAt(new Point(40, y)));
    }

    [AvaloniaFact]
    public async Task V11_the_icons_of_a_cloud_folder_say_where_the_files_are()
    {
        var (bench, _) = Cloud();
        using var __ = bench;
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        // Drawing the marks, all of them.
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

        Assert.Equal((Workspace.CloudDescription(CloudState.OnlineOnly, false), null), Tips(window.LeftPane, bench.Left, "online.txt"));
        Assert.Equal((Workspace.CloudDescription(CloudState.Local, false), null), Tips(window.LeftPane, bench.Left, "here.txt"));
        Assert.Equal((Workspace.CloudDescription(CloudState.OnlineOnly, true), null), Tips(window.LeftPane, bench.Left, "unread"));
        Assert.Equal((null, null), Tips(window.LeftPane, bench.Left, "read"));
        Assert.Equal((null, null), Tips(window.LeftPane, bench.Left, ".."));
        Assert.Equal((null, null), Tips(window.RightPane, bench.Right, "plain.txt"));
        Assert.Equal(3, new[]
        {
            Workspace.CloudDescription(CloudState.OnlineOnly, false), Workspace.CloudDescription(CloudState.OnlineOnly, true),
            Workspace.CloudDescription(CloudState.Local, false),
        }.Distinct().Count());

        // Not in an archive, even one of a cloud folder.
        bench.Left.SetCursor("pack.zip");
        await bench.Workspace.Execute(CommandId.EnterArchive);
        Assert.True(bench.Left.InArchive);
        Assert.Null(bench.Workspace.CloudStateOf(bench.Left, Item(bench.Left, "inside.txt")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task V12_the_mark_follows_a_download_by_itself_and_the_cursor_stays()
    {
        var interval = FileListControl.CloudInterval;
        FileListControl.CloudInterval = TimeSpan.FromMilliseconds(50);
        try
        {
            var (bench, platform) = Cloud();
            using var _ = bench;
            var window = new MainWindow(bench.Workspace);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            bench.Left.SetCursor("here.txt");
            var list = window.LeftPane.List;
            var item = Item(bench.Left, "online.txt");
            Assert.Equal(CloudState.OnlineOnly, list.CloudShown(item));

            platform.CloudStates["online.txt"] = CloudState.Local;
            await Wave3.Settle(() => list.CloudShown(Item(bench.Left, "online.txt")) == CloudState.Local);
            Assert.Equal(CloudState.Local, list.CloudShown(Item(bench.Left, "online.txt")));
            platform.CloudStates["online.txt"] = CloudState.OnlineOnly;
            await Wave3.Settle(() => list.CloudShown(Item(bench.Left, "online.txt")) == CloudState.OnlineOnly);
            Assert.Equal(CloudState.OnlineOnly, list.CloudShown(Item(bench.Left, "online.txt")));
            Assert.Equal("here.txt", bench.Left.CursorItem?.Name);
            window.Close();
        }
        finally
        {
            FileListControl.CloudInterval = interval;
        }
    }

    [AvaloniaFact]
    public void V13_the_settings_turn_the_marks_off_and_on_at_once()
    {
        var (bench, _) = Cloud();
        using var __ = bench;
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var list = window.LeftPane.List;
        Assert.NotNull(list.CloudShown(Item(bench.Left, "here.txt")));

        var section = new AppearanceSettings(bench.Workspace, () => { }, bench.Dialogs);
        var host = new Window { Content = section };
        host.Show();
        Dispatcher.UIThread.RunJobs();
        var box = section.GetVisualDescendants().OfType<CheckBox>().SingleOrDefault();
        if (OperatingSystem.IsLinux())
        {
            // Nothing to turn on or off there.
            Assert.Null(box);
            bench.Workspace.SetShowsCloudState(false);
        }
        else
        {
            Assert.True(box!.IsChecked);
            box.IsChecked = false;
        }
        Assert.False(bench.Workspace.Settings.ShowsCloudState);
        Assert.Null(list.CloudShown(Item(bench.Left, "here.txt")));
        bench.Workspace.SetShowsCloudState(true);
        Assert.NotNull(list.CloudShown(Item(bench.Left, "here.txt")));
        host.Close();
        window.Close();
    }
}
