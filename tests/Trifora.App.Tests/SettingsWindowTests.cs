using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Trifora.App.Views;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

public class SettingsWindowTests
{
    [AvaloniaFact]
    public void Every_section_is_listed_down_the_side_with_its_icon_and_opens_with_its_title()
    {
        using var bench = new Bench();
        var window = new SettingsWindow(bench.Workspace, () => { });
        window.Show();
        Dispatcher.UIThread.RunJobs();

        // All the sections are there at once, however narrow the window: tabs used to fall off its edge.
        var list = window.GetVisualDescendants().OfType<ListBox>().First();
        var titles = list.Items.Cast<StackPanel>().Select(row => row.Children.OfType<TextBlock>().Single().Text!).ToList();
        Assert.Equal(11, titles.Count);
        Assert.Equal(titles.Order(StringComparer.CurrentCulture), titles);
        Assert.All(list.Items.Cast<StackPanel>(), row => Assert.IsType<Viewbox>(row.Children[0]));

        // The first section opens until another is chosen; the one chosen is remembered.
        Assert.Equal(titles[0], window.GetVisualDescendants().OfType<TextBlock>().First(t => t.FontSize == 20).Text);
        window.ShowPage("terminal");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("terminal", window.CurrentPage);
        Assert.Equal(L("Terminale"), list.Items.Cast<StackPanel>().ElementAt(list.SelectedIndex).Children.OfType<TextBlock>().Single().Text);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.FontSize == 20 && t.Text == L("Terminale"));
        Assert.Equal("terminal", bench.Workspace.Settings.SettingsPage);
        window.Close();

        var again = new SettingsWindow(bench.Workspace, () => { });
        Assert.Equal("terminal", again.CurrentPage);
        again.Close();
    }
}
