using System.Globalization;
using SortKey = Trifora.Core.SortKey;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// The list of files of a panel, drawn row by row: only the rows in view are
/// drawn, so a folder of tens of thousands of files scrolls as fast as a small
/// one. Columns: name, extension, size and date of modification, as Bifora's
/// default; a click on a header sorts by it.
/// </summary>
public sealed class FileListControl : Control
{
    private readonly ScrollBar _scrollBar = new() { Orientation = Avalonia.Layout.Orientation.Vertical, AllowAutoHide = false };
    private FilePanel? _panel;
    private int _topRow;
    private Typeface _typeface = new(FontFamily.Default);
    private double _fontSize = 13;
    private double _rowHeight = 20;
    private double _dateWidth = 120;
    private double _sizeWidth = 80;

    private const double ExtensionWidth = 64;
    private const double IconWidth = 20;
    private const double Padding = 6;

    public FileListControl()
    {
        Focusable = true;
        ClipToBounds = true;
        VisualChildren.Add(_scrollBar);
        LogicalChildren.Add(_scrollBar);
        _scrollBar.Scroll += (_, e) =>
        {
            _topRow = (int)Math.Round(e.NewValue);
            InvalidateVisual();
        };
        _scrollBar.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && (int)Math.Round(_scrollBar.Value) != _topRow)
            {
                _topRow = (int)Math.Round(_scrollBar.Value);
                InvalidateVisual();
            }
        };
    }

    /// <summary>The panel shown.</summary>
    public FilePanel? Panel
    {
        get => _panel;
        set
        {
            if (_panel is not null)
            {
                _panel.Changed -= OnPanelChanged;
            }
            _panel = value;
            if (_panel is not null)
            {
                _panel.Changed += OnPanelChanged;
                _topRow = _panel.Tab.TopRow;
            }
            OnPanelChanged();
        }
    }

    /// <summary>Whether this is the active panel: its cursor is drawn in full.</summary>
    public bool IsActivePanel
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    }

    public Palette Palette
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    } = new(global::Trifora.Core.Theme.System, false, Colors.DodgerBlue);

    public FileFormatter Formatter
    {
        get;
        set
        {
            field = value;
            MeasureColumns();
            InvalidateVisual();
        }
    } = new();

    public void SetFont(string? family, double size)
    {
        _typeface = new Typeface(string.IsNullOrWhiteSpace(family) ? FontFamily.Default : new FontFamily(family));
        _fontSize = Math.Clamp(size, 8, 40);
        _rowHeight = Math.Ceiling(_fontSize * 1.55);
        MeasureColumns();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Enter on a row, or a double click.</summary>
    public event Action<FileItem>? OpenRequested;

    /// <summary>A key the list does not use itself: the window looks it up among the shortcuts.</summary>
    public event Action<KeyEventArgs>? UnhandledKey;

    /// <summary>Text typed while the list has the keyboard: it goes to the command line.</summary>
    public event Action<string>? TextTyped;

    /// <summary>The user clicked in the list: it should become the active panel.</summary>
    public event Action? Activated;

    /// <summary>A command the list's own keys stand for: the keypad's +, - and *.</summary>
    public event Action<CommandId>? CommandRequested;

    private bool _swallowText;

    /// <summary>The list wants the other panel to become active (Tab).</summary>
    public event Action? SwitchRequested;

    /// <summary>A right click: on a row (made the cursor first), or below the rows (null).</summary>
    public event Action<FileItem?, Point>? RowContextRequested;

    /// <summary>Asks whether Backspace, Space and Escape belong to the command line, which has text.</summary>
    public Func<Key, bool>? CommandLineWantsKey { get; set; }

    public double RowHeight => _rowHeight;
    private double HeaderHeight => _rowHeight + 2;
    private int VisibleRows => Math.Max(1, (int)((Bounds.Height - HeaderHeight) / _rowHeight));

    public int RowsPerPage => Math.Max(1, VisibleRows - 1);

    private void OnPanelChanged()
    {
        if (_panel is not null)
        {
            ScrollToCursor();
            _panel.Tab.TopRow = _topRow;
        }
        UpdateScrollBar();
        InvalidateVisual();
    }

    private void ScrollToCursor()
    {
        if (_panel is null)
        {
            return;
        }
        var visible = VisibleRows;
        var cursor = _panel.Cursor;
        if (cursor < _topRow)
        {
            _topRow = cursor;
        }
        else if (cursor >= _topRow + visible)
        {
            _topRow = cursor - visible + 1;
        }
        _topRow = Math.Clamp(_topRow, 0, Math.Max(0, _panel.Items.Count - visible));
    }

    private void UpdateScrollBar()
    {
        var count = _panel?.Items.Count ?? 0;
        var visible = VisibleRows;
        _scrollBar.Minimum = 0;
        _scrollBar.Maximum = Math.Max(0, count - visible);
        _scrollBar.ViewportSize = visible;
        _scrollBar.LargeChange = visible;
        _scrollBar.SmallChange = 1;
        _scrollBar.Value = _topRow;
        _scrollBar.IsVisible = count > visible;
    }

    private void MeasureColumns()
    {
        var sample = Formatter.Date(new DateTime(2026, 12, 28, 23, 58, 0, DateTimeKind.Local));
        _dateWidth = Math.Ceiling(Measure(sample + "0") + Padding * 2);
        // The widest sizes the column can show: in units, in bytes, and the folder mark.
        var widest = new[] { "<DIR>", Formatter.ColumnSize(999_499_999), Formatter.ColumnSize(999_499_999_999), Formatter.ColumnSize(999), Formatter.ColumnSize(99_999_999_999) }
            .Max(text => Measure(text));
        _sizeWidth = Math.Ceiling(widest + Padding * 2 + 4);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _scrollBar.Measure(availableSize);
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = _scrollBar.DesiredSize.Width;
        _scrollBar.Arrange(new Rect(finalSize.Width - width, HeaderHeight, width, Math.Max(0, finalSize.Height - HeaderHeight)));
        UpdateScrollBar();
        return finalSize;
    }

    // Columns

    private (double Name, double Extension, double Size, double Date) ColumnStarts()
    {
        var right = Bounds.Width - (_scrollBar.IsVisible ? _scrollBar.Bounds.Width : 0);
        var date = right - _dateWidth;
        var size = date - _sizeWidth;
        var extension = size - ExtensionWidth;
        return (0, Math.Max(extension, 60), Math.Max(size, 60 + ExtensionWidth), Math.Max(date, 60 + ExtensionWidth + _sizeWidth));
    }

    // Drawing

    public override void Render(DrawingContext context)
    {
        var palette = Palette;
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(palette.Brush(ThemeRole.PanelBackground), bounds);
        DrawHeader(context, palette);
        if (_panel is null)
        {
            return;
        }
        var items = _panel.Items;
        var starts = ColumnStarts();
        var listRight = Bounds.Width - (_scrollBar.IsVisible ? _scrollBar.Bounds.Width : 0);
        using (context.PushClip(new Rect(0, HeaderHeight, Bounds.Width, Math.Max(0, Bounds.Height - HeaderHeight))))
        {
            for (var row = _topRow; row < items.Count && row < _topRow + VisibleRows + 1; row++)
            {
                var y = HeaderHeight + (row - _topRow) * _rowHeight;
                var item = items[row];
                var rowRect = new Rect(1.5, y + 0.5, Math.Max(0, listRight - 3), _rowHeight - 1);
                if (row == _panel.Cursor)
                {
                    if (IsActivePanel)
                    {
                        var fill = palette.Color(ThemeRole.Cursor);
                        context.DrawRectangle(new SolidColorBrush(fill), new Pen(new SolidColorBrush(Avalonia.Media.Color.FromArgb(255, fill.R, fill.G, fill.B)), 1), rowRect, 3, 3);
                    }
                    else
                    {
                        context.DrawRectangle(palette.Brush(ThemeRole.CursorInactive), null, rowRect, 3, 3);
                    }
                }
                DrawRow(context, palette, item, y, starts, listRight);
            }
        }
        if (_panel.Error is { } error && items.Count <= 1)
        {
            DrawText(context, error, new Point(Padding, HeaderHeight + _rowHeight * 1.5), palette.Brush(ThemeRole.Marked), Bounds.Width - Padding * 2, TextAlignment.Left);
        }
    }

    private void DrawHeader(DrawingContext context, Palette palette)
    {
        var starts = ColumnStarts();
        var listRight = Bounds.Width;
        var line = new Pen(palette.Brush(ThemeRole.Dimmed), 0.5);
        context.DrawLine(line, new Point(0, HeaderHeight - 0.5), new Point(listRight, HeaderHeight - 0.5));
        var sort = _panel?.Tab.Sort ?? default;
        var text = palette.Brush(ThemeRole.Dimmed);
        void Column(string title, double x, double width, SortKey key, TextAlignment alignment)
        {
            var label = title + (sort.Key == key ? (sort.Descending ? " ▼" : " ▲") : "");
            DrawText(context, label, new Point(x + Padding, (HeaderHeight - _fontSize * 1.3) / 2), text, width - Padding * 2, alignment, small: true);
            if (x > 0)
            {
                context.DrawLine(line, new Point(x, 3), new Point(x, HeaderHeight - 3));
            }
        }
        Column(L("Nome"), starts.Name, starts.Extension - starts.Name, SortKey.Name, TextAlignment.Left);
        Column(L("Est."), starts.Extension, starts.Size - starts.Extension, SortKey.Extension, TextAlignment.Left);
        Column(L("Dimensione"), starts.Size, starts.Date - starts.Size, SortKey.Size, TextAlignment.Right);
        Column(L("Modificato"), starts.Date, _dateWidth, SortKey.Date, TextAlignment.Left);
    }

    private void DrawRow(DrawingContext context, Palette palette, FileItem item, double y, (double Name, double Extension, double Size, double Date) starts, double right)
    {
        var panel = _panel!;
        var marked = panel.IsMarked(item);
        var dimmed = item.IsHidden;
        IBrush brush;
        if (marked)
        {
            brush = palette.Brush(ThemeRole.Marked);
        }
        else if (item.IsSymlink && !item.IsDirectory && !File.Exists(item.Path))
        {
            brush = palette.Brush(ThemeRole.BrokenLink);
        }
        else if (dimmed)
        {
            brush = palette.Brush(ThemeRole.Dimmed);
        }
        else if (item.IsDirectory)
        {
            brush = palette.Brush(ThemeRole.Folder);
        }
        else if (!item.IsParentEntry && SecretNames.IsSecret(item.Name))
        {
            brush = palette.Brush(ThemeRole.Secret);
        }
        else
        {
            brush = palette.FileBrush(item.Name, false) ?? palette.Brush(ThemeRole.Text);
        }

        var textY = y + (_rowHeight - _fontSize * 1.3) / 2;
        DrawIcon(context, item, new Point(starts.Name + Padding, y + (_rowHeight - 14) / 2), brush, dimmed ? 0.5 : 1);
        var nameX = starts.Name + Padding + IconWidth;
        DrawText(context, item.IsParentEntry ? ".." : item.BaseName, new Point(nameX, textY), brush, starts.Extension - nameX - Padding, TextAlignment.Left, middle: true);
        if (item.IsParentEntry)
        {
            return;
        }
        DrawText(context, item.Extension, new Point(starts.Extension + Padding, textY), brush, starts.Size - starts.Extension - Padding * 2, TextAlignment.Left);
        var size = item.IsDirectory
            ? panel.SizeOf(item) is { } computed ? Formatter.ColumnSize(computed) : "<DIR>"
            : Formatter.ColumnSize(item.Size);
        DrawText(context, size, new Point(starts.Size + Padding, textY), brush, starts.Date - starts.Size - Padding * 2, TextAlignment.Right);
        if (item.Modified is { } modified)
        {
            DrawText(context, Formatter.Date(modified), new Point(starts.Date + Padding, textY), brush, right - starts.Date - Padding * 2, TextAlignment.Left);
        }
    }

    /// <summary>A folder or a sheet of paper, drawn: the systems' icons are not reachable alike on the three.</summary>
    private static void DrawIcon(DrawingContext context, FileItem item, Point origin, IBrush brush, double opacity)
    {
        using var _ = context.PushOpacity(opacity * 0.85);
        var pen = new Pen(brush, 1.2);
        if (item.IsDirectory || item.IsParentEntry)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(origin.X + 1, origin.Y + 3), true);
                g.LineTo(new Point(origin.X + 6, origin.Y + 3));
                g.LineTo(new Point(origin.X + 7.5, origin.Y + 4.5));
                g.LineTo(new Point(origin.X + 15, origin.Y + 4.5));
                g.LineTo(new Point(origin.X + 15, origin.Y + 13));
                g.LineTo(new Point(origin.X + 1, origin.Y + 13));
                g.EndFigure(true);
            }
            context.DrawGeometry(null, pen, geometry);
        }
        else
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(origin.X + 3, origin.Y + 1), true);
                g.LineTo(new Point(origin.X + 10, origin.Y + 1));
                g.LineTo(new Point(origin.X + 13, origin.Y + 4));
                g.LineTo(new Point(origin.X + 13, origin.Y + 14));
                g.LineTo(new Point(origin.X + 3, origin.Y + 14));
                g.EndFigure(true);
            }
            context.DrawGeometry(null, pen, geometry);
        }
    }

    private double Measure(string text) =>
        new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _typeface, _fontSize, Brushes.Black).WidthIncludingTrailingWhitespace;

    private void DrawText(DrawingContext context, string text, Point origin, IBrush brush, double width, TextAlignment alignment, bool middle = false, bool small = false)
    {
        if (width <= 4 || text.Length == 0)
        {
            return;
        }
        var size = small ? _fontSize * 0.85 : _fontSize;
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _typeface, size, brush);
        if (formatted.WidthIncludingTrailingWhitespace > width)
        {
            formatted = middle ? MiddleTruncated(text, width, brush, size) : new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _typeface, size, brush)
            {
                MaxTextWidth = width,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
        }
        var x = alignment == TextAlignment.Right ? origin.X + width - formatted.WidthIncludingTrailingWhitespace : origin.X;
        context.DrawText(formatted, new Point(x, origin.Y));
    }

    /// <summary>"long na…me": the start and the end of a name say more than its middle.</summary>
    private FormattedText MiddleTruncated(string text, double width, IBrush brush, double size)
    {
        FormattedText Make(string s) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _typeface, size, brush);
        int low = 0, high = text.Length;
        var best = Make("…");
        while (low <= high)
        {
            var keep = (low + high) / 2;
            var head = (keep + 1) / 2;
            var tail = keep / 2;
            var candidate = Make(text[..head] + "…" + text[^tail..]);
            if (candidate.WidthIncludingTrailingWhitespace <= width)
            {
                best = candidate;
                low = keep + 1;
            }
            else
            {
                high = keep - 1;
            }
        }
        return best;
    }

    // Mouse

    private int RowAt(Point point)
    {
        if (point.Y < HeaderHeight || _panel is null)
        {
            return -1;
        }
        var row = _topRow + (int)((point.Y - HeaderHeight) / _rowHeight);
        return row < _panel.Items.Count ? row : -1;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        // A click is what makes a panel the active one; the keyboard follows.
        Activated?.Invoke();
        Focus();
        if (_panel is null)
        {
            return;
        }
        var point = e.GetPosition(this);
        var properties = e.GetCurrentPoint(this).Properties;
        if (point.Y < HeaderHeight)
        {
            if (properties.IsLeftButtonPressed)
            {
                var starts = ColumnStarts();
                var key = point.X < starts.Extension ? SortKey.Name
                    : point.X < starts.Size ? SortKey.Extension
                    : point.X < starts.Date ? SortKey.Size
                    : SortKey.Date;
                _panel.SortBy(key);
            }
            e.Handled = true;
            return;
        }
        var row = RowAt(point);
        if (properties.IsRightButtonPressed)
        {
            if (row >= 0)
            {
                _panel.SetCursor(row);
            }
            RowContextRequested?.Invoke(row >= 0 && !_panel.Items[row].IsParentEntry ? _panel.Items[row] : null, point);
            e.Handled = true;
            return;
        }
        if (row < 0)
        {
            return;
        }
        var toggle = OperatingSystem.IsMacOS() ? e.KeyModifiers.HasFlag(KeyModifiers.Meta) : e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (toggle)
        {
            _panel.SetCursor(row);
            _panel.ToggleMark(row, 0);
        }
        else if (e.ClickCount == 2)
        {
            _panel.SetCursor(row);
            OpenRequested?.Invoke(_panel.Items[row]);
        }
        else
        {
            _panel.SetCursor(row);
        }
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_panel is null)
        {
            return;
        }
        _topRow = Math.Clamp(_topRow - (int)Math.Round(e.Delta.Y * 3), 0, Math.Max(0, _panel.Items.Count - VisibleRows));
        _panel.Tab.TopRow = _topRow;
        UpdateScrollBar();
        InvalidateVisual();
        e.Handled = true;
    }

    // Keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_panel is null || e.Handled)
        {
            return;
        }
        e.Handled = HandleKey(e.Key, e.KeyModifiers);
        if (!e.Handled)
        {
            UnhandledKey?.Invoke(e);
        }
    }

    /// <summary>The keys of the list itself, as in Bifora's <c>handleKeyDown</c>.</summary>
    public bool HandleKey(Key key, KeyModifiers modifiers)
    {
        var panel = _panel;
        if (panel is null)
        {
            return false;
        }
        var row = panel.Cursor;
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (modifiers == KeyModifiers.None)
        {
            switch (key)
            {
                case Key.Enter:
                    if (CommandLineWantsKey?.Invoke(key) == true)
                    {
                        return false;
                    }
                    if (panel.CursorItem is { } item)
                    {
                        OpenRequested?.Invoke(item);
                    }
                    return true;
                case Key.Back:
                    if (CommandLineWantsKey?.Invoke(key) == true)
                    {
                        return false;
                    }
                    panel.GoUp();
                    return true;
                case Key.Tab:
                    SwitchRequested?.Invoke();
                    return true;
                case Key.Space:
                    if (CommandLineWantsKey?.Invoke(key) == true)
                    {
                        return false;
                    }
                    panel.ToggleMark(row, 0);
                    if (panel.CursorItem is { IsDirectory: true, IsParentEntry: false } folder)
                    {
                        panel.ComputeSize(folder);
                    }
                    return true;
                case Key.Insert:
                    panel.ToggleMark(row, 1);
                    return true;
                case Key.Add or Key.Subtract or Key.Multiply:
                    // The keypad marks; the character it also types is not for the command line.
                    _swallowText = true;
                    CommandRequested?.Invoke(key == Key.Add ? CommandId.MarkGroup : key == Key.Subtract ? CommandId.UnmarkGroup : CommandId.InvertMarks);
                    return true;
                case Key.Up:
                    panel.SetCursor(row - 1);
                    return true;
                case Key.Down:
                    panel.SetCursor(row + 1);
                    return true;
                case Key.Home:
                    panel.SetCursor(0);
                    return true;
                case Key.End:
                    panel.SetCursor(panel.Items.Count - 1);
                    return true;
                case Key.PageUp:
                    panel.SetCursor(row - RowsPerPage);
                    return true;
                case Key.PageDown:
                    panel.SetCursor(row + RowsPerPage);
                    return true;
                default:
                    return false;
            }
        }
        if (modifiers == KeyModifiers.Shift)
        {
            switch (key)
            {
                case Key.Down:
                    panel.ToggleMark(row, 1);
                    return true;
                case Key.Up:
                    panel.ToggleMark(row, -1);
                    return true;
                case Key.Tab:
                    SwitchRequested?.Invoke();
                    return true;
                default:
                    return false;
            }
        }
        if (modifiers == KeyModifiers.Control)
        {
            switch (key)
            {
                case Key.PageUp:
                    panel.GoUp();
                    return true;
                case Key.PageDown:
                    if (panel.CursorItem is { IsNavigable: true } item)
                    {
                        OpenRequested?.Invoke(item);
                    }
                    return true;
                default:
                    return false;
            }
        }
        if (modifiers == command && key == Key.Up && OperatingSystem.IsMacOS())
        {
            panel.GoUp();
            return true;
        }
        return false;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (_swallowText)
        {
            _swallowText = false;
            e.Handled = true;
            return;
        }
        if (!string.IsNullOrEmpty(e.Text) && e.Text.All(c => !char.IsControl(c)))
        {
            // Space with an empty command line marks the file instead (handled as a key).
            if (e.Text == " " && CommandLineWantsKey?.Invoke(Key.Space) != true)
            {
                e.Handled = true;
                return;
            }
            TextTyped?.Invoke(e.Text);
            e.Handled = true;
        }
    }

    /// <summary>The first row whose name starts with <paramref name="prefix"/>, from the cursor on: typing jumps there.</summary>
    public void JumpTo(string prefix)
    {
        if (_panel is null)
        {
            return;
        }
        var items = _panel.Items;
        for (var offset = 1; offset <= items.Count; offset++)
        {
            var index = (_panel.Cursor + offset) % items.Count;
            if (items[index].Name.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
            {
                _panel.SetCursor(index);
                return;
            }
        }
    }
}
