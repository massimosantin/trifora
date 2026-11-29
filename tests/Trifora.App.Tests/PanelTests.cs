using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Trifora.App.ViewModels;
using Trifora.App.Views;

namespace Trifora.App.Tests;

public class PanelTests
{
    [AvaloniaFact]
    public void Main_window_shows_two_panels()
    {
        var temp = Directory.CreateTempSubdirectory("TriforaAppTests-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(temp, "one.txt"), "1");
            var window = new MainWindow
            {
                DataContext = new MainWindowViewModel(new PanelViewModel(temp), new PanelViewModel(temp)),
            };
            window.Show();

            var panels = window.GetLogicalDescendants().OfType<PanelView>().ToList();
            Assert.Equal(2, panels.Count);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [AvaloniaFact]
    public void Entering_a_folder_and_going_back_restores_the_cursor()
    {
        var temp = Directory.CreateTempSubdirectory("TriforaAppTests-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(temp, "inner"));
            var panel = new PanelViewModel(temp);

            panel.Open(panel.Items.Single(i => i.Name == "inner"));
            Assert.Equal(Path.Combine(temp, "inner"), panel.Directory);

            panel.Open(panel.Items.Single(i => i.IsParentEntry));
            Assert.Equal("inner", panel.Current?.Name);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }
}
