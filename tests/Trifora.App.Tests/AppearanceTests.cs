using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's TESTING.md, 12l4. Themes and fonts (TH-01 – TH-09; TH-10 – TH-13 are in HeaderStyleTests), on Settings → Appearance and its four pages.</summary>
public class AppearanceTests
{
    private sealed class Host : IDisposable
    {
        public Host(Bench bench, Action? apply = null)
        {
            Bench = bench;
            Section = new AppearanceSettings(bench.Workspace, () =>
            {
                Applied++;
                apply?.Invoke();
            }, bench.Dialogs);
            Window = new Window { Content = new ScrollViewer { Content = Section }, Width = 720, Height = 640 };
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        public Bench Bench { get; }
        public AppearanceSettings Section { get; }
        public Window Window { get; }
        public int Applied { get; private set; }
        public AppSettings Settings => Bench.Workspace.Settings;

        public void Dispose() => Window.Close();
    }

    [AvaloniaFact]
    public void TH09_four_pages_each_with_its_preview_and_the_last_one_chosen_comes_back()
    {
        using var bench = new Bench();
        using (var host = new Host(bench))
        {
            Assert.Equal("theme", host.Section.Page);
            foreach (var id in AppearanceSettings.PageIds)
            {
                host.Section.ShowPage(id);
                Dispatcher.UIThread.RunJobs();
                var page = host.Section.PageControl(id)!;
                Assert.True(page.IsVisible);
                Assert.Single(page.GetVisualDescendants().OfType<ThemePreview>());
                // None taller than about 600 points.
                page.Measure(new Size(700, double.PositiveInfinity));
                Assert.True(page.DesiredSize.Height < 620, $"{id}: {page.DesiredSize.Height}");
            }
            host.Section.ShowPage("names");
        }
        Assert.Equal("names", bench.Workspace.Settings.AppearancePage);

        // Settings → Appearance opens at that page again.
        var window = new SettingsWindow(bench.Workspace, () => { });
        window.ShowPage("appearance");
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("names", window.Appearance!.Page);
        Assert.True(window.Appearance.PageControl("names")!.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void TH01_TH02_TH03_the_ready_made_themes_and_their_light_and_dark_versions()
    {
        using var bench = new Bench();
        using var host = new Host(bench);
        Assert.Equal(Theme.SystemId, host.Section.Current.Id);
        host.Section.SelectTheme("classic");
        Assert.Equal("classic", host.Settings.ThemeId);
        Assert.Equal(Color.Parse("#000080"), host.Section.Palette.Color(ThemeRole.PanelBackground));
        Assert.Equal(Color.Parse("#55FFFF"), host.Section.Palette.Color(ThemeRole.Text));
        Assert.Equal(Color.Parse("#FF55FF"), ((ISolidColorBrush)host.Section.Palette.FileBrush("photos.zip", false)!).Color);
        Assert.True(host.Applied > 0);

        host.Section.SelectTheme("solarized");
        host.Section.SetMode("light");
        Assert.Equal(Color.Parse("#FDF6E3"), host.Section.Palette.Color(ThemeRole.PanelBackground));
        host.Section.SetMode("dark");
        Assert.True(host.Section.Palette.IsDark);
        Assert.Equal(Color.Parse("#002B36"), host.Section.Palette.Color(ThemeRole.PanelBackground));
        Assert.Equal("dark", host.Settings.Appearance);
    }

    [AvaloniaFact]
    public void TH07_a_change_to_a_ready_made_theme_makes_a_copy_and_a_new_rule_reads_well_on_it()
    {
        using var bench = new Bench();
        using var host = new Host(bench);
        host.Section.SelectTheme("classic");
        host.Section.ShowPage("names");
        host.Section.AddRule();
        var theme = host.Section.Current;
        Assert.False(theme.IsBuiltIn);
        Assert.Equal(L("%@ (personalizzato)", Theme.Classic.Name), theme.Name);
        Assert.Equal(theme.Id, host.Settings.ThemeId);
        Assert.Equal(4, theme.Files.Count);
        // On the dark blue background: orange, in both appearances.
        Assert.Equal(new ThemeColor("#FFAA55", "#FFAA55"), theme.Files[^1].Color);
        Assert.Equal(3, Theme.Classic.Files.Count);
        // Light System theme: blue.
        Assert.Equal(new ThemeColor("#0066CC", "#FFAA55"), ThemeLibrary.NewRuleColor(Theme.System));

        // .md names take the rule's colour; the rule's patterns change, and none removes it.
        Assert.NotNull(host.Section.Palette.FileBrush("notes.md", false));
        host.Section.SetRulePatterns(3, "*.txt");
        Assert.Null(host.Section.Palette.FileBrush("notes.md", false));
        Assert.NotNull(host.Section.Palette.FileBrush("notes.txt", false));
        host.Section.SetRuleColor(3, dark: false, Colors.Lime);
        Assert.Equal("#00FF00", host.Section.Current.Files[3].Color.Light);
        host.Section.SetRulePatterns(3, " ");
        Assert.Equal(3, host.Section.Current.Files.Count);
        host.Section.RemoveRule(0);
        Assert.Equal(2, host.Section.Current.Files.Count);
        // Still the one copy.
        Assert.Single(host.Settings.UserThemes);
    }

    [AvaloniaFact]
    public async Task TH04_duplicate_change_a_colour_with_its_well_reset_rename_and_delete()
    {
        using var bench = new Bench();
        using var host = new Host(bench);
        host.Section.Duplicate();
        var copy = host.Section.Current;
        Assert.Equal(L("%@ (copia)", L("Sistema")), copy.Name);
        Assert.Equal(copy.Id, host.Settings.ThemeId);

        // A well of the Colours page: the colour changes the panels and the preview at once.
        host.Section.ShowPage("colours");
        Dispatcher.UIThread.RunJobs();
        var (light, dark) = host.Section.Wells(ThemeRole.Folder)!.Value;
        var applied = host.Applied;
        light.Color = Colors.Red;
        Assert.Equal("#FF0000", host.Section.Current.Color(ThemeRole.Folder)?.Light);
        Assert.Null(host.Section.Current.Color(ThemeRole.Folder)?.Dark);
        Assert.True(host.Applied > applied);
        dark.Color = Color.FromArgb(0x80, 0, 0, 0xFF);
        Assert.Equal("#0000FF80", host.Section.Current.Color(ThemeRole.Folder)?.Dark);

        // The value beside the well can be typed; what is not a colour is refused.
        var value = light.GetVisualParent()!.GetVisualChildren().OfType<TextBox>().First();
        Assert.Equal("#FF0000", value.Text);
        value.Text = "#123456";
        value.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Equal("#123456", host.Section.Current.Color(ThemeRole.Folder)?.Light);
        Assert.Equal(Color.Parse("#123456"), light.Color);
        value.Text = "not a colour";
        value.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.Equal("#123456", value.Text);
        Assert.Equal(1, bench.Dialogs.Beeps);

        // ↺: back to the system's colour.
        host.Section.ResetColor(ThemeRole.Folder);
        Assert.Null(host.Section.Current.Color(ThemeRole.Folder));
        Assert.False(host.Section.Current.IsBuiltIn);

        bench.Dialogs.Texts.Enqueue("Mine");
        await host.Section.Rename();
        Assert.Equal("Mine", host.Section.Current.Name);

        bench.Dialogs.Confirmations.Enqueue(true);
        await host.Section.Delete();
        Assert.Equal(Theme.SystemId, host.Settings.ThemeId);
        Assert.Empty(host.Settings.UserThemes);
        // A ready-made theme cannot be renamed or deleted.
        await host.Section.Delete();
        Assert.Equal(Theme.SystemId, host.Settings.ThemeId);
    }

    [AvaloniaFact]
    public async Task TH05_export_then_import_with_a_free_name_and_a_file_that_is_not_a_theme_is_refused()
    {
        using var bench = new Bench();
        using var host = new Host(bench);
        host.Section.SelectTheme("solarized");
        host.Section.SetColor(ThemeRole.Text, dark: false, Colors.Black);
        var exported = host.Section.Current;
        var file = bench.PathOf("theme.json");
        await host.Section.Export(file);
        Assert.True(await host.Section.Import(file));
        var imported = host.Section.Current;
        Assert.NotEqual(exported.Id, imported.Id);
        Assert.Equal(exported.Name + " 2", imported.Name);
        Assert.Equal("#000000", imported.Color(ThemeRole.Text)?.Light);

        var other = bench.File("other.json", "{\"hello\": 1}");
        Assert.False(await host.Section.Import(other));
        Assert.Contains(L("Non è un tema"), bench.Dialogs.Told);
        Assert.Equal(imported.Id, host.Settings.ThemeId);
    }

    [AvaloniaFact]
    public void TH06_TH08_fonts_and_sizes_of_the_panels_the_command_line_and_the_viewer_change_at_once()
    {
        using var bench = new Bench(b => b.File("left/notes.txt", "one\n"));
        var main = new MainWindow(bench.Workspace);
        main.Show();
        using var host = new Host(bench, main.ApplyAppearance);
        host.Section.ShowPage("fonts");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3, host.Section.PageControl("fonts")!.GetVisualDescendants().OfType<ComboBox>().Count(c => c.ItemCount > 0 && (c.Items[0] as string)?.EndsWith(" pt", StringComparison.Ordinal) == true));

        var rowHeight = main.LeftPane.List.RowHeight;
        host.Section.SetFont(AppearanceSettings.FontKind.Panels, null, 16);
        Assert.Equal(16, host.Settings.PanelFontSize);
        Assert.True(main.LeftPane.List.RowHeight > rowHeight);

        host.Section.SetFont(AppearanceSettings.FontKind.CommandLine, "Menlo", 14);
        Assert.Equal("Menlo", host.Settings.CommandFont);
        Assert.Equal(14, main.CommandLinePane.Box.FontSize);

        var viewer = ViewerWindow.Show(bench.Workspace, main, new ViewRequest(bench.PathOf("left/notes.txt"), "notes.txt"));
        Dispatcher.UIThread.RunJobs();
        host.Section.SetFont(AppearanceSettings.FontKind.Viewer, "Courier New", 15);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Courier New", SourceStyle.Family);
        Assert.Equal(15, host.Settings.ViewerFontSize);
        Assert.Equal("Courier New", SourceStyle.Font.Name);
        // The size the viewer's own keys change is the same one.
        Assert.Equal(15, viewer.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().First().FontSize);
        viewer.Close();
        host.Section.SetFont(AppearanceSettings.FontKind.Viewer, null, 12);
        Assert.Null(SourceStyle.Family);
        main.Close();
    }

    [AvaloniaFact]
    public void The_panels_follow_an_accent_the_system_tells_once_the_window_is_open()
    {
        using var bench = new Bench();
        var main = new MainWindow(bench.Workspace);
        main.Show();
        Dispatcher.UIThread.RunJobs();
        var before = main.LeftPane.Palette.Accent;
        var orange = Color.Parse("#ED5B00");
        Assert.NotEqual(orange, before);
        try
        {
            Application.Current!.Resources["SystemAccentColor"] = orange;
            Assert.Equal(orange, main.LeftPane.Palette.Accent);
            Assert.Equal(orange, main.RightPane.Palette.Accent);
        }
        finally
        {
            Application.Current!.Resources.Remove("SystemAccentColor");
        }
        Assert.Equal(before, main.LeftPane.Palette.Accent);
        main.Close();
    }
}
