using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;

namespace Trifora.App.Views;

/// <summary>
/// How the areas of the window are told apart: the file lists on their own
/// background, everything around them (panel headers, status lines, command
/// line, function keys) on a grey a shade off it, the toolbar on a deeper
/// grey, and a thin line where two areas meet. The colours are App.axaml's,
/// one set for the light theme and one for the dark.
/// </summary>
public sealed partial class MainWindow
{
    internal const string ChromeBackground = "TriforaChromeBackground";
    internal const string ToolbarBackground = "TriforaToolbarBackground";
    internal const string Divider = "TriforaDivider";

    private void SetAreasApart(DockPanel root, GridSplitter splitter)
    {
        this.UseResource(BackgroundProperty, ChromeBackground);
        var toolbar = Edge(root, _toolbar, new Thickness(0, 0, 0, 1));
        toolbar.UseResource(Border.BackgroundProperty, ToolbarBackground);
        Edge(root, _commandLine, new Thickness(0, 1, 0, 0));
        Edge(root, _keys, new Thickness(0, 1, 0, 0));
        _commandLine.Margin = new Thickness(0, 3);
        _keys.Margin = new Thickness(2, 3);

        // A line down the middle of the gap between the panels, under the splitter that moves it.
        var divider = new Rectangle { Width = 1, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        divider.UseResource(Shape.FillProperty, Divider);
        Grid.SetColumn(divider, Grid.GetColumn(splitter));
        _panes.Children.Insert(0, divider);
    }

    /// <summary>Puts <paramref name="area"/> in a border with a line on <paramref name="edges"/>, shown when it is.</summary>
    private static Border Edge(DockPanel root, Control area, Thickness edges)
    {
        var index = root.Children.IndexOf(area);
        root.Children.RemoveAt(index);
        var border = new Border { Child = area, BorderThickness = edges };
        border.UseResource(Border.BorderBrushProperty, Divider);
        border.Bind(IsVisibleProperty, area.GetObservable(IsVisibleProperty));
        DockPanel.SetDock(border, DockPanel.GetDock(area));
        root.Children.Insert(index, border);
        return border;
    }
}

internal static class ResourceUse
{
    /// <summary>Gives <paramref name="property"/> the resource <paramref name="key"/>, following the theme as it changes.</summary>
    public static void UseResource(this Control control, AvaloniaProperty property, string key) =>
        control.Bind(property, control.GetResourceObservable(key));
}
