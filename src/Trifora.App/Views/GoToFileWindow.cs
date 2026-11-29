using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// Go → Go to File: a box over the window, as the quick open of an editor. A
/// few letters of the name find any file of the repository (or of the folder
/// shown, outside one); Return takes the panel there, ⌘Return (Ctrl+Enter)
/// opens the editor, ⌥Return (Alt+Enter) the viewer. Esc, or a click
/// elsewhere, closes it.
/// </summary>
/// <remarks>As Bifora's <c>QuickOpen.swift</c>; a small window of its own, since Avalonia has no panel floating over another window on all three systems.</remarks>
public sealed class GoToFileWindow : Window
{
    private readonly GoToFileSession _session;
    private readonly TextBox _field;
    private readonly ListBox _list = new() { Background = Brushes.Transparent };
    private readonly TextBlock _status = new() { FontSize = 11, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis };
    private bool _updating;
    private bool _closing;

    public GoToFileWindow(GoToFileSession session)
    {
        _session = session;
        Title = Commands.Info(CommandId.GoToFile).Title.TrimEnd('…');
        Width = 640;
        Height = 420;
        MinWidth = 400;
        MinHeight = 240;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _field = new TextBox { FontSize = 18, PlaceholderText = L("Vai al file: qualche lettera del nome"), Text = session.Query };
        var root = new DockPanel { Margin = new Thickness(14, 12, 14, 10) };
        DockPanel.SetDock(_field, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        _field.Margin = new Thickness(0, 0, 0, 8);
        _status.Margin = new Thickness(0, 6, 0, 0);
        root.Children.Add(_field);
        root.Children.Add(_status);
        root.Children.Add(_list);
        Content = root;

        _field.TextChanged += (_, _) => _ = _session.Filter(_field.Text ?? "");
        _list.SelectionChanged += (_, _) =>
        {
            if (!_updating && _list.SelectedIndex >= 0)
            {
                _session.Select(_list.SelectedIndex);
            }
        };
        _list.DoubleTapped += (_, _) => _session.Choose(GoToFileTarget.Panel, _list.SelectedIndex);
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        _session.Changed += Fill;
        _session.Finished += Finish;
        Opened += (_, _) =>
        {
            _field.Focus();
            _field.SelectAll();
            _ = _session.Load();
        };
        Deactivated += (_, _) => Finish();
        Closed += (_, _) =>
        {
            _session.Changed -= Fill;
            _session.Finished -= Finish;
            _session.Dispose();
        };
        Fill();
    }

    /// <summary>The rows shown, for the tests.</summary>
    internal IReadOnlyList<string> Rows => _session.Results.Select(r => r.Path).ToList();

    internal string Status => _status.Text ?? "";

    private void Finish()
    {
        if (!_closing)
        {
            _closing = true;
            Close();
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        switch (e.Key)
        {
            case Key.Down:
                _session.Move(1);
                break;
            case Key.Up:
                _session.Move(-1);
                break;
            case Key.PageDown:
                _session.Move(10);
                break;
            case Key.PageUp:
                _session.Move(-10);
                break;
            case Key.Enter:
                _session.Choose(e.KeyModifiers == primary ? GoToFileTarget.Editor
                    : e.KeyModifiers == KeyModifiers.Alt ? GoToFileTarget.Viewer : GoToFileTarget.Panel);
                break;
            case Key.Escape:
                Finish();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Fill()
    {
        _updating = true;
        _list.ItemsSource = _session.Results.Select(Row).ToList();
        _list.SelectedIndex = _session.Selected;
        if (_session.Selected >= 0)
        {
            _list.ScrollIntoView(_session.Selected);
        }
        _updating = false;
        _status.Text = _session.Status;
    }

    /// <summary>A result: the name over its folder, the letters typed in bold, in the accent colour.</summary>
    private Control Row(FuzzyResult result)
    {
        var path = result.Path;
        var nameStart = path.LastIndexOfAny(['/', '\\']) + 1;
        var matched = result.Positions.ToHashSet();
        var accent = Application.Current?.TryGetResource("SystemAccentColor", ActualThemeVariant, out var value) == true && value is Color c
            ? (IBrush)new SolidColorBrush(c)
            : Brushes.DodgerBlue;
        TextBlock Text(int start, int end, double size, double opacity)
        {
            var block = new TextBlock { FontSize = size, Opacity = opacity, TextTrimming = TextTrimming.PrefixCharacterEllipsis };
            var inlines = new InlineCollection();
            // Letters in a row of the same kind make one run.
            for (var i = start; i < end;)
            {
                var bold = matched.Contains(i);
                var next = i + 1;
                while (next < end && matched.Contains(next) == bold)
                {
                    next++;
                }
                var run = new Run(path[i..next]);
                if (bold)
                {
                    run.FontWeight = FontWeight.Heavy;
                    run.Foreground = accent;
                }
                inlines.Add(run);
                i = next;
            }
            block.Inlines = inlines;
            return block;
        }
        var lines = new StackPanel { Spacing = 0, Orientation = Orientation.Vertical };
        lines.Children.Add(Text(nameStart, path.Length, 13, 1));
        if (nameStart > 1)
        {
            lines.Children.Add(Text(0, nameStart - 1, 11, 0.65));
        }
        return lines;
    }
}
