using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Views;

/// <summary>
/// How the locations dropdown and the bookmarks star are told from the tabs:
/// the looks of Settings → Appearance → Header.
/// </summary>
/// <remarks>As <c>applyTheme</c> and <c>colorPathBarParts</c> of Bifora's <c>PaneController.swift</c>.</remarks>
public sealed partial class PaneView
{
    /// <summary>What the dropdown and the star stand on, up to its line.</summary>
    private readonly Border _zone = new();
    private readonly DockPanel _zoneContent = new() { LastChildFill = false };
    private readonly Border _headerLine = new() { Width = 1, Margin = new Thickness(8, 5), IsVisible = false };
    private (HeaderStyle, Palette, bool Active, bool Production, string Tabs)? _shownStyle;

    /// <summary>The start of the bar of the tabs.</summary>
    private void AddHeaderControls(DockPanel bar)
    {
        DockPanel.SetDock(_locations, Dock.Left);
        DockPanel.SetDock(_star, Dock.Left);
        _zoneContent.Children.Add(_locations);
        _zoneContent.Children.Add(_star);
        _zone.Child = _zoneContent;
        _zone.UseResource(Border.BorderBrushProperty, MainWindow.Divider);
        _headerLine.UseResource(Border.BackgroundProperty, MainWindow.Divider);
        DockPanel.SetDock(_zone, Dock.Left);
        DockPanel.SetDock(_headerLine, Dock.Left);
        bar.Children.Add(_zone);
        bar.Children.Add(_headerLine);
    }

    /// <summary>After the path bar has its colours and the tabs are there.</summary>
    private void RefreshHeaderStyle(bool active, bool production)
    {
        var style = _workspace.Settings.HeaderStyle;
        var shown = (style, Palette, active, production, _tabsSignature);
        if (_shownStyle == shown)
        {
            return;
        }
        _shownStyle = shown;

        MoveStar(toPath: style == HeaderStyle.PathStar);
        Colour(_locations, ThemeRole.Locations, style);
        Colour(_star, ThemeRole.Bookmarks, style);
        if (style == HeaderStyle.PathStar)
        {
            _star.Background = _star.BorderBrush = Brushes.Transparent;
            _star.Foreground = _path.Foreground;
        }

        var zone = style == HeaderStyle.Zone;
        _zone.Background = zone ? new SolidColorBrush(Colors.Black, Palette.IsDark ? 0.35 : 0.08) : null;
        _zone.BorderThickness = new Thickness(0, 0, zone ? 1 : 0, 0);
        // The zone goes over the margins of the bar, up to its edges.
        _zone.Padding = zone ? new Thickness(2, 2, 6, 0) : default;
        _zone.Margin = style switch
        {
            HeaderStyle.Zone => new Thickness(-2, -2, 8, 0),
            HeaderStyle.Plain or HeaderStyle.PathStar => default,
            _ => new Thickness(0, 0, 8, 0),
        };
        _headerLine.IsVisible = style == HeaderStyle.PathStar;

        foreach (var (tab, index) in _tabs.Children.OfType<ToggleButton>().Select((tab, index) => (tab, index)))
        {
            Attach(tab, style == HeaderStyle.Attached, selected: index == _panel.SelectedIndex);
        }
    }

    /// <summary>The star next to the dropdown, or at the end of the path bar, which must not grow for it.</summary>
    private void MoveStar(bool toPath)
    {
        var path = (DockPanel)_header.Child!;
        var target = toPath ? path : _zoneContent;
        if (_star.Parent != target)
        {
            (toPath ? _zoneContent : path).Children.Remove(_star);
            DockPanel.SetDock(_star, toPath ? Dock.Right : Dock.Left);
            target.Children.Insert(toPath ? 0 : 1, _star);
        }
        _star.Padding = toPath ? new Thickness(4, 0) : new Thickness(6, 2);
        _star.Margin = toPath ? new Thickness(8, -3, -4, -3)
            : _workspace.Settings.HeaderStyle is HeaderStyle.Soft or HeaderStyle.Full ? new Thickness(4, 0, 0, 0) : default;
    }

    private void Colour(Button button, ThemeRole role, HeaderStyle style)
    {
        if (style is not (HeaderStyle.Soft or HeaderStyle.Full))
        {
            button.ClearValue(Button.BackgroundProperty);
            button.ClearValue(Button.BorderBrushProperty);
            button.ClearValue(Button.ForegroundProperty);
            return;
        }
        var full = style == HeaderStyle.Full;
        var color = Palette.Color(role);
        button.Background = new SolidColorBrush(color, full ? 1 : 0.25);
        button.BorderBrush = new SolidColorBrush(color, 0.5);
        button.Foreground = new SolidColorBrush(full ? Palette.Contrasting(color) : Palette.TextOn(role));
    }

    private static readonly string[] CheckedStates = ["Checked", "CheckedPointerOver", "CheckedPressed"];

    /// <summary>A tab joined to the path bar, the selected one in its colours, or a tab that stands alone.</summary>
    private void Attach(ToggleButton tab, bool attached, bool selected)
    {
        var close = ((StackPanel)tab.Content!).Children.OfType<Button>().Single();
        if (!attached)
        {
            foreach (var state in CheckedStates)
            {
                tab.Resources.Remove("ToggleButtonBackground" + state);
                tab.Resources.Remove("ToggleButtonForeground" + state);
            }
            tab.ClearValue(Button.BackgroundProperty);
            tab.ClearValue(Button.BorderThicknessProperty);
            tab.ClearValue(Button.CornerRadiusProperty);
            tab.ClearValue(Button.MarginProperty);
            close.ClearValue(Button.ForegroundProperty);
            return;
        }
        // The theme of the controls colours a checked button by these names, over its own properties.
        foreach (var state in CheckedStates)
        {
            tab.Resources["ToggleButtonBackground" + state] = _header.Background;
            tab.Resources["ToggleButtonForeground" + state] = _path.Foreground;
        }
        tab.Background = new SolidColorBrush(Palette.IsDark ? Colors.White : Colors.Black, 0.05);
        tab.BorderThickness = default;
        tab.CornerRadius = new CornerRadius(5, 5, 0, 0);
        tab.Margin = new Thickness(0, selected ? 0 : 3, 0, 0);
        if (selected)
        {
            close.Foreground = _path.Foreground;
        }
        else
        {
            close.ClearValue(Button.ForegroundProperty);
        }
    }
}
