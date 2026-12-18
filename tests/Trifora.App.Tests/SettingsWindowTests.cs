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

    /// <summary>G-10: the git features are off in a fresh installation; Settings → For Developers turns them on, and the menus are made again.</summary>
    [AvaloniaFact]
    public void Git_is_turned_on_for_developers()
    {
        Assert.False(new Trifora.App.Model.AppSettings().ShowsGit);
        using var bench = new Bench();
        bench.Workspace.Settings.ShowsGit = false;
        var rebuilt = 0;
        bench.Workspace.CommandKeysChanged += () => rebuilt++;
        var window = new SettingsWindow(bench.Workspace, () => { });
        window.Show();
        window.ShowPage("developers");
        Dispatcher.UIThread.RunJobs();
        var git = window.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Content as string == L("Attiva le funzioni git"));
        Assert.False(git.IsChecked);
        git.IsChecked = true;
        Assert.True(bench.Workspace.Settings.ShowsGit);
        Assert.Equal(1, rebuilt);
        // The files changed lately are on the same page.
        Assert.Contains(window.GetVisualDescendants().OfType<CheckBox>(), b => b.Content as string == L("Evidenzia i file modificati da poco"));
        window.Close();
    }

    /// <summary>K-01: Settings → Containers turns the pods on, and the menus are made again with them.</summary>
    [AvaloniaFact]
    public void Containers_turn_the_pods_on_and_name_the_production_contexts()
    {
        using var bench = new Bench();
        bench.Workspace.Remote.Kubectl = (null, new Dictionary<string, string>());
        var rebuilt = 0;
        bench.Workspace.CommandKeysChanged += () => rebuilt++;
        var window = new SettingsWindow(bench.Workspace, () => { });
        window.Show();
        window.ShowPage("containers");
        Dispatcher.UIThread.RunJobs();
        var boxes = window.GetVisualDescendants().OfType<CheckBox>().ToList();
        var docker = boxes.Single(b => b.Content as string == L("Contenitori Docker e Podman"));
        var pods = boxes.Single(b => b.Content as string == L("Pod di Kubernetes"));
        Assert.True(docker.IsChecked);
        Assert.False(pods.IsChecked);
        pods.IsChecked = true;
        Assert.True(bench.Workspace.Settings.ShowsKubernetes);
        Assert.Equal(1, rebuilt);
        var production = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Text == "*prod*");
        production.Text = "*prod*; live-*";
        window.Close();
        Assert.Equal("*prod*; live-*", bench.Workspace.Settings.ProductionContexts);
    }
}
