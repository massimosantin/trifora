using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's TESTING.md, 12l4. Themes and fonts, TH-10 – TH-13: the looks of the locations dropdown, the star and the tabs.</summary>
public class HeaderStyleTests
{
    private static MainWindow Open(Bench bench, HeaderStyle style, string theme = Theme.SystemId)
    {
        bench.Workspace.Settings.HeaderStyle = style;
        bench.Workspace.Settings.ThemeId = theme;
        var window = new MainWindow(bench.Workspace);
        window.Show();
        window.ApplyAppearance();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static Button Star(PaneView pane) => pane.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "☆" or "★");

    private static Button Locations(PaneView pane) => pane.GetVisualDescendants().OfType<Button>().Single(b => b.Content is string text && text == pane.LocationsTitle);

    private static ToggleButton Tab(PaneView pane, int index) => pane.GetVisualDescendants().OfType<ToggleButton>().Where(b => b.Content is StackPanel).ElementAt(index);

    private static Color? Fill(ContentControl control) =>
        (control.GetVisualDescendants().OfType<ContentPresenter>().First().Background as ISolidColorBrush)?.Color;

    private static bool InPathBar(PaneView pane) => Star(pane).GetVisualAncestors().OfType<Border>().Any(b => b.Cursor is not null);

    [AvaloniaFact]
    public void TH10_the_dropdown_and_the_star_take_their_colours_from_the_theme()
    {
        Assert.Equal(HeaderStyle.Soft, new AppSettings().HeaderStyle);
        using var bench = new Bench();
        var window = Open(bench, HeaderStyle.Soft, "classic");
        var pane = window.LeftPane;
        Assert.Equal(Color.Parse("#00AAAA"), Fill(Locations(pane)));
        Assert.Equal(Color.Parse("#AAAA00"), Fill(Star(pane)));
        Assert.Equal(0.25, Star(pane).Background!.Opacity);

        bench.Workspace.Settings.HeaderStyle = HeaderStyle.Full;
        window.ApplyAppearance();
        Assert.Equal(1, Star(pane).Background!.Opacity);
        // Black on yellow, white on indigo.
        Assert.Equal(Colors.White, Palette.Contrasting(Color.Parse("#5856D6")));
        Assert.Equal(0, Palette.Contrasting(Color.Parse("#FFCC00")).R);
        window.Close();
    }

    [AvaloniaFact]
    public void TH11_the_look_is_chosen_in_the_settings_and_plain_gives_back_the_buttons_of_the_system()
    {
        using var bench = new Bench();
        var window = Open(bench, HeaderStyle.Plain);
        var pane = window.LeftPane;
        var (plainStar, plainTab) = (Fill(Star(pane)), Fill(Tab(pane, 0)));

        var section = new AppearanceSettings(bench.Workspace, window.ApplyAppearance, bench.Dialogs);
        var host = new Window { Content = section, Width = 720, Height = 640 };
        host.Show();
        Dispatcher.UIThread.RunJobs();
        var choice = section.GetVisualDescendants().OfType<ComboBox>().Single(c => c.ItemCount == Enum.GetValues<HeaderStyle>().Length);
        Assert.Equal(L("Normale"), choice.SelectedItem);
        foreach (var style in Enum.GetValues<HeaderStyle>().Append(HeaderStyle.Plain))
        {
            choice.SelectedIndex = (int)style;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(style, bench.Workspace.Settings.HeaderStyle);
            Assert.Equal(style == HeaderStyle.PathStar, InPathBar(pane));
        }
        Assert.Equal(plainStar, Fill(Star(pane)));
        Assert.Equal(plainTab, Fill(Tab(pane, 0)));
        host.Close();
        window.Close();
    }

    [AvaloniaFact]
    public void TH12_the_selected_tab_has_the_colour_of_the_path_bar_active_or_not()
    {
        using var bench = new Bench();
        bench.Left.NewTab();
        var window = Open(bench, HeaderStyle.Attached, "classic");
        var pane = window.LeftPane;
        Assert.Equal(1, bench.Left.SelectedIndex);
        Assert.Equal(Color.Parse("#00AAAA"), Fill(Tab(pane, 1)));

        bench.Workspace.SetActive(Side.Right);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Color.Parse("#000060"), Fill(Tab(pane, 1)));

        bench.Left.SelectTab(0);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Color.Parse("#000060"), Fill(Tab(pane, 0)));
        Assert.NotEqual(Color.Parse("#000060"), Fill(Tab(pane, 1)));
        window.Close();
    }

    [AvaloniaFact]
    public void TH13_the_star_goes_to_the_end_of_the_path_bar_and_does_not_make_it_taller()
    {
        using var bench = new Bench();
        var window = Open(bench, HeaderStyle.Plain);
        var pane = window.LeftPane;
        var height = pane.List.Bounds.Height;
        bench.Workspace.Settings.HeaderStyle = HeaderStyle.PathStar;
        window.ApplyAppearance();
        Dispatcher.UIThread.RunJobs();
        Assert.True(InPathBar(pane));
        Assert.Equal(height, pane.List.Bounds.Height);
        // It is still the star: full for a bookmark.
        _ = bench.Workspace.Execute(CommandId.AddBookmark);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("★", Star(pane).Content);
        window.Close();
    }
}
