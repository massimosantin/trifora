using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Layout;
using Avalonia.Media;
using Trifora.App.Model;

namespace Trifora.App.Views;

/// <summary>Pieces the tool windows share: colours of the status lines, headers, cells, buttons, the notices.</summary>
internal static class ToolViews
{
    /// <summary>The colour of a status line or a cell: red for a problem, green for good news.</summary>
    public static IBrush? Brush(StatusTone tone) => tone switch
    {
        StatusTone.Bad => Brushes.Firebrick,
        StatusTone.Good => Brushes.ForestGreen,
        _ => null,
    };

    /// <summary>Gives a text the colour of a tone; the usual one is the inherited colour, not none.</summary>
    public static void Paint(TextBlock block, StatusTone tone, IBrush? normal = null)
    {
        if ((Brush(tone) ?? normal) is { } brush)
        {
            block.Foreground = brush;
        }
        else
        {
            block.ClearValue(TextBlock.ForegroundProperty);
        }
    }

    /// <summary>The colour of secondary text: dates, sizes being measured, names unchanged.</summary>
    public static IBrush Dimmed => Brushes.Gray;

    /// <summary>A row of column titles over a list.</summary>
    public static Grid Header(string columns, params string[] titles)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns), Margin = new Thickness(16, 0, 16, 2) };
        for (var i = 0; i < titles.Length; i++)
        {
            var block = new TextBlock { Text = titles[i], FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetColumn(block, i);
            grid.Children.Add(block);
        }
        return grid;
    }

    /// <summary>A cell of a row of a list.</summary>
    public static TextBlock Cell(Grid row, int column, string text, bool right = false, bool monospaced = false)
    {
        var block = new TextBlock
        {
            Text = text,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(4, 0),
            TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (monospaced)
        {
            block.FontFamily = new FontFamily(MainWindow.DefaultMonospace());
        }
        Grid.SetColumn(block, column);
        row.Children.Add(block);
        return block;
    }

    public static Button Button(string text, Action action, string? tip = null)
    {
        var button = new Button { Content = text };
        button.Click += (_, _) => action();
        if (tip is not null)
        {
            ToolTip.SetTip(button, tip);
        }
        return button;
    }

    /// <summary>A label at the side of a field.</summary>
    public static TextBlock Label(string text) =>
        new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };

    /// <summary>A window's layout: what goes on top, the list, a line of status and buttons below.</summary>
    public static DockPanel Layout(Control top, Control list, Control bottom)
    {
        var root = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(new Border { Child = list, Margin = new Thickness(12, 0, 12, 8) });
        return root;
    }

    /// <summary>The status on the left, the buttons on the right.</summary>
    public static Grid BottomLine(TextBlock status, params Control[] buttons)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(12, 0) };
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        status.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(status);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var button in buttons)
        {
            row.Children.Add(button);
        }
        Grid.SetColumn(row, 1);
        grid.Children.Add(row);
        return grid;
    }

    private static readonly ConditionalWeakTable<TopLevel, WindowNotificationManager> Managers = new();

    /// <summary>A short message at the bottom of the window, gone after a few seconds.</summary>
    public static void ShowNotice(Window window, string text)
    {
        var manager = Managers.GetValue(window, w => new WindowNotificationManager(w) { Position = NotificationPosition.BottomCenter, MaxItems = 2 });
        manager.Show(new Notification(null, text, NotificationType.Information, TimeSpan.FromSeconds(3)));
    }
}
