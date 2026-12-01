using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's V-10: a value cut short by its column shows whole under the mouse; one that fits shows nothing.</summary>
public class CutValueTests
{
    private static readonly string LongName = string.Concat(Enumerable.Repeat("a-rather-long-name-", 8)) + "end.txt";

    [AvaloniaFact]
    public void V10_a_cut_name_in_the_panel_shows_whole_and_one_that_fits_shows_nothing()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/short.txt");
            b.File("left/" + LongName);
        });
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var list = window.LeftPane.List;
        double Row(string name) => list.RowMiddle(bench.Left.Items.ToList().FindIndex(i => i.Name == name));

        // The extension has a column of its own.
        Assert.Equal(Path.GetFileNameWithoutExtension(LongName), list.ToolTipAt(new Point(40, Row(LongName))));
        Assert.Null(list.ToolTipAt(new Point(40, Row("short.txt"))));
        window.Close();
    }

    [AvaloniaFact]
    public void V10_a_broken_link_says_so_over_its_target()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symbolic links need rights on Windows.");
        using var bench = new Bench(b => b.File("left/a.txt"));
        var target = Path.Combine(bench.Root, "gone", "nowhere.txt");
        File.CreateSymbolicLink(bench.PathOf("left/dangling"), target);
        var layout = bench.Workspace.Columns(Side.Left);
        layout.Toggle(SortKey.LinkTarget);
        bench.Workspace.SetColumns(Side.Left, layout);
        bench.Left.Refresh();
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var list = window.LeftPane.List;
        var y = list.RowMiddle(bench.Left.Items.ToList().FindIndex(i => i.Name == "dangling"));

        var tips = Enumerable.Range(0, (int)list.Bounds.Width).Select(x => list.ToolTipAt(new Point(x, y))).ToList();
        Assert.Contains(L("Link interrotto: %@", target), tips);
        window.Close();
    }

    [AvaloniaFact]
    public void V10_a_cut_text_of_a_list_shows_whole_under_the_mouse_and_keeps_a_tooltip_of_its_own()
    {
        var cut = new TextBlock { Text = LongName, TextTrimming = TextTrimming.CharacterEllipsis };
        var own = new TextBlock { Text = LongName, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(own, "/the/path");
        var fits = new TextBlock { Text = "short", TextTrimming = TextTrimming.CharacterEllipsis };
        var panel = new StackPanel { Children = { cut, own, fits } };
        var window = new Window { Width = 200, Height = 120, Content = panel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        // Hit testing goes by what has been drawn.
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);

        // The mouse resting on the text: the handler installed by the app.
        window.MouseMove(cut.TranslatePoint(new Point(20, 5), window)!.Value, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(CutText.IsCut(cut));
        Assert.True(cut.IsPointerOver);
        Assert.Equal(LongName, ToolTip.GetTip(cut));

        window.MouseMove(own.TranslatePoint(new Point(20, 5), window)!.Value, RawInputModifiers.None);
        window.MouseMove(fits.TranslatePoint(new Point(5, 5), window)!.Value, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("/the/path", ToolTip.GetTip(own));
        Assert.False(CutText.IsCut(fits));
        Assert.Null(ToolTip.GetTip(fits));

        // Once it fits, the whole text goes away.
        cut.Text = "now short";
        Dispatcher.UIThread.RunJobs();
        CutText.Update(cut);
        Assert.Null(ToolTip.GetTip(cut));
        window.Close();
    }
}
