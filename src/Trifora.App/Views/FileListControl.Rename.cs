using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Trifora.Core;

namespace Trifora.App.Views;

/// <summary>
/// Renaming in place: the mouse button held still on a row for
/// <see cref="RenameDelay"/> opens its name in a field over the row, the base
/// name selected. Return renames, as Shift+F6 does; Esc or a click elsewhere
/// cancels. A click or a drag before the delay works as before.
/// </summary>
/// <remarks>As <c>FileTableView.isLongPress</c> and <c>InPlaceEditor</c> in Bifora's <c>PanelViews.swift</c>.</remarks>
public sealed partial class FileListControl
{
    /// <summary>How long the button must stay down on a row, still, before its name can be edited.</summary>
    public static readonly TimeSpan RenameDelay = TimeSpan.FromSeconds(0.8);

    /// <summary>How far the mouse may tremble while it is held.</summary>
    private const double PressTremble = 4;

    private DispatcherTimer? _longPress;
    private (int Row, Point Start)? _pressed;
    private RenameField? _renaming;

    /// <summary>Whether the name of an item can be edited where it is (not <c>..</c>, nor in an archive).</summary>
    public Func<FileItem, bool>? CanRenameInPlace { get; set; }

    /// <summary>The name typed in the field for an item, confirmed with Return.</summary>
    public event Action<FileItem, string>? RenameRequested;

    /// <summary>The field that edits a name in place, if one is open.</summary>
    internal TextBox? RenameBox => _renaming?.Box;

    /// <summary>The button went down on a row with no modifier: the wait for a long press starts.</summary>
    private void StartLongPress(int row, Point point, PointerPressedEventArgs e)
    {
        StopLongPress();
        if (e.ClickCount != 1 || e.KeyModifiers != KeyModifiers.None || _panel is null
            || row >= _panel.Items.Count || CanRenameInPlace?.Invoke(_panel.Items[row]) != true)
        {
            return;
        }
        _pressed = (row, point);
        _longPress = new DispatcherTimer { Interval = RenameDelay };
        _longPress.Tick += (_, _) =>
        {
            var pressed = _pressed;
            StopLongPress();
            if (pressed is { } press && _panel is { } panel && press.Row < panel.Items.Count)
            {
                // Held: no drag follows, the name opens.
                _dragPress = null;
                BeginRename(panel.Items[press.Row]);
            }
        };
        _longPress.Start();
    }

    /// <summary>The mouse moved while held: past a tremble, it is a drag or a selection, not a long press.</summary>
    private void MovedWhilePressed(Point point)
    {
        if (_pressed is { } press && Math.Abs(point.X - press.Start.X) + Math.Abs(point.Y - press.Start.Y) > PressTremble)
        {
            StopLongPress();
        }
    }

    private void StopLongPress()
    {
        _longPress?.Stop();
        _longPress = null;
        _pressed = null;
    }

    /// <summary>Opens the field over the name of <paramref name="item"/>, the base name of a file selected.</summary>
    public void BeginRename(FileItem item)
    {
        if (_panel is null || CanRenameInPlace?.Invoke(item) != true)
        {
            return;
        }
        CancelRename();
        // In a result list the name shown carries the folder: the file's own name is the last part.
        var name = RemoteLocation.IsAddress(item.Path) ? item.Name : System.IO.Path.GetFileName(Paths.Standardize(item.Path));
        var box = new TextBox
        {
            Text = name,
            FontFamily = _typeface.FontFamily,
            FontSize = _fontSize,
            Padding = new Thickness(3, 0),
            MinHeight = 0,
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
            AcceptsReturn = false,
            TextWrapping = TextWrapping.NoWrap,
        };
        var field = new RenameField(item.Path, box);
        _renaming = field;
        box.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                FinishRename(field, confirmed: true);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                FinishRename(field, confirmed: false);
            }
        }, RoutingStrategies.Tunnel);
        // The focus went elsewhere: a click outside the field cancels.
        box.LostFocus += (_, _) => FinishRename(field, confirmed: false, refocus: false);
        VisualChildren.Add(box);
        LogicalChildren.Add(box);
        InvalidateArrange();
        box.Focus();
        var dot = name.LastIndexOf('.');
        if (!item.IsNavigable && dot > 0)
        {
            box.SelectionStart = 0;
            box.SelectionEnd = dot;
        }
        else
        {
            box.SelectAll();
        }
    }

    /// <summary>Closes the field without renaming, if one is open.</summary>
    public void CancelRename()
    {
        if (_renaming is { } field)
        {
            FinishRename(field, confirmed: false, refocus: false);
        }
    }

    private void FinishRename(RenameField field, bool confirmed, bool refocus = true)
    {
        if (field.Finished)
        {
            return;
        }
        field.Finished = true;
        var text = field.Box.Text ?? "";
        if (ReferenceEquals(_renaming, field))
        {
            _renaming = null;
        }
        if (refocus)
        {
            Focus();
        }
        // Not while the field is still handling the key or the focus that ended it.
        Dispatcher.UIThread.Post(() =>
        {
            VisualChildren.Remove(field.Box);
            LogicalChildren.Remove(field.Box);
        });
        if (confirmed && _panel?.Items.FirstOrDefault(i => i.Path == field.Path) is { } item)
        {
            RenameRequested?.Invoke(item, text);
        }
    }

    /// <summary>Where the field goes: over the name of its item's row; nothing once the row is gone or out of sight.</summary>
    private void ArrangeRenameField()
    {
        if (_renaming is not { } field)
        {
            return;
        }
        var row = _panel?.Items.ToList().FindIndex(i => i.Path == field.Path) ?? -1;
        if (row < 0)
        {
            // The row is gone: the field gives up.
            Dispatcher.UIThread.Post(() => FinishRename(field, confirmed: false));
            return;
        }
        var top = HeaderHeight + (row - _topRow) * _rowHeight;
        var visible = row >= _topRow && top + _rowHeight <= Bounds.Height;
        field.Box.IsVisible = visible;
        var name = Columns()[0];
        var x = name.X + Padding + IconWidth - 4;
        field.Box.Arrange(new Rect(x, top - 1, Math.Max(40, name.X + name.Width - x - 2), _rowHeight + 2));
    }

    /// <summary>The field over a row and the item it renames.</summary>
    private sealed class RenameField(string path, TextBox box)
    {
        public string Path { get; } = path;
        public TextBox Box { get; } = box;
        public bool Finished { get; set; }
    }
}
