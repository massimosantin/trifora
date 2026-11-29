using Avalonia.Controls;
using Avalonia.Input;
using Trifora.App.ViewModels;

namespace Trifora.App.Views;

public partial class PanelView : UserControl
{
    public PanelView()
    {
        InitializeComponent();
        Files.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                OpenCurrent();
                e.Handled = true;
            }
        };
        Files.DoubleTapped += (_, _) => OpenCurrent();
    }

    private void OpenCurrent()
    {
        if (DataContext is PanelViewModel panel)
        {
            panel.Open(panel.Current);
        }
    }
}
