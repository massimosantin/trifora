using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Trifora.App.Views;

/// <summary>One column of a <see cref="RowsView"/>: how many characters wide, dimmed (numbers), right-aligned.</summary>
public sealed record RowColumn(int Characters, bool Dimmed = false, bool Right = false, bool Visible = true);

/// <summary>
/// Rows of monospaced text drawn only where they are on screen: the lines of
/// a file too large to read whole, or the rows of the hexadecimal view. The
/// rows come from <see cref="Cells"/>, so a file of any size is shown at once.
/// </summary>
/// <remarks>Bifora uses a table view for this; here the rows are drawn by hand, as the panels are.</remarks>
public sealed class RowsView : Grid
{
    private readonly RowsCanvas _canvas;
    private readonly ScrollBar _vertical = new() { Orientation = Orientation.Vertical, AllowAutoHide = true };
    private readonly ScrollBar _horizontal = new() { Orientation = Orientation.Horizontal, AllowAutoHide = true };
    private bool _syncing;

    public RowsView()
    {
        ColumnDefinitions = new ColumnDefinitions("*,Auto");
        RowDefinitions = new RowDefinitions("*,Auto");
        _canvas = new RowsCanvas(this);
        Children.Add(_canvas);
        Grid.SetColumn(_vertical, 1);
        Children.Add(_vertical);
        Grid.SetRow(_horizontal, 1);
        Children.Add(_horizontal);
        _vertical.ValueChanged += (_, e) =>
        {
            if (!_syncing)
            {
                _canvas.TopRow = (int)Math.Round(e.NewValue);
            }
        };
        _horizontal.ValueChanged += (_, e) =>
        {
            if (!_syncing)
            {
                _canvas.LeftOffset = e.NewValue;
            }
        };
        Focusable = true;
    }

    /// <summary>The text of a row in each column.</summary>
    public Func<int, int, string> Cells { get; set; } = (_, _) => "";

    public IReadOnlyList<RowColumn> Columns
    {
        get => _canvas.Columns;
        set
        {
            _canvas.Columns = value;
            UpdateBars();
        }
    }

    public int RowCount
    {
        get => _canvas.RowCount;
        set
        {
            _canvas.RowCount = value;
            _canvas.ClampSelection();
            UpdateBars();
        }
    }

    public FontFamily FontFamily
    {
        get => _canvas.Font;
        set
        {
            _canvas.Font = value;
            _canvas.Measure();
            UpdateBars();
        }
    }

    public double FontSize
    {
        get => _canvas.Size;
        set
        {
            _canvas.Size = value;
            _canvas.Measure();
            UpdateBars();
        }
    }

    public IBrush Foreground { get; set; } = Brushes.Black;
    public IBrush DimmedForeground { get; set; } = Brushes.Gray;
    public IBrush RowsBackground { get; set; } = Brushes.White;
    public IBrush SelectionBackground { get; set; } = Brushes.LightBlue;

    /// <summary>The rows selected, first and last; -1 when none.</summary>
    public int SelectedRow => _canvas.Anchor < 0 ? -1 : Math.Min(_canvas.Anchor, _canvas.Active);
    public int LastSelectedRow => _canvas.Anchor < 0 ? -1 : Math.Max(_canvas.Anchor, _canvas.Active);
    public int FirstVisibleRow => _canvas.TopRow;
    public int VisibleRowCount => _canvas.VisibleRows;

    /// <summary>Cmd+C or Ctrl+C on the rows.</summary>
    public event Action? CopyRequested;

    /// <summary>The right click, after the row under it has become the selection.</summary>
    public event Action<Point>? RowsContextRequested;

    /// <summary>Selects one row and brings it into view, a few rows from the edge.</summary>
    public void Select(int row)
    {
        if (row < 0 || row >= RowCount)
        {
            return;
        }
        _canvas.Anchor = row;
        _canvas.Active = row;
        if (row < _canvas.TopRow + 2 || row >= _canvas.TopRow + _canvas.VisibleRows - 2)
        {
            _canvas.TopRow = row - _canvas.VisibleRows / 3;
        }
        Changed();
    }

    public void ScrollToEnd()
    {
        _canvas.TopRow = RowCount;
        Changed();
    }

    /// <summary>Draws the rows again: the file grew, the rows changed.</summary>
    public void Refresh()
    {
        UpdateBars();
        _canvas.InvalidateVisual();
    }

    internal void Changed()
    {
        _canvas.ClampTop();
        UpdateBars();
        _canvas.InvalidateVisual();
    }

    internal void RaiseCopy() => CopyRequested?.Invoke();

    internal void RaiseContext(Point point) => RowsContextRequested?.Invoke(point);

    private void UpdateBars()
    {
        _syncing = true;
        var visible = Math.Max(1, _canvas.VisibleRows);
        _vertical.Maximum = Math.Max(0, RowCount - visible);
        _vertical.ViewportSize = visible;
        _vertical.LargeChange = visible;
        _vertical.SmallChange = 1;
        _vertical.Value = _canvas.TopRow;
        _vertical.IsVisible = RowCount > visible;
        var width = _canvas.ContentWidth;
        var shown = Math.Max(1, _canvas.Bounds.Width);
        _horizontal.Maximum = Math.Max(0, width - shown);
        _horizontal.ViewportSize = shown;
        _horizontal.LargeChange = shown;
        _horizontal.SmallChange = _canvas.CharWidth * 4;
        _horizontal.Value = Math.Min(_canvas.LeftOffset, _horizontal.Maximum);
        _horizontal.IsVisible = width > shown + 1;
        _syncing = false;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Changed();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        _canvas.InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.Key == Key.C && e.KeyModifiers == primary)
        {
            RaiseCopy();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.A && e.KeyModifiers == primary && RowCount > 0)
        {
            _canvas.Anchor = 0;
            _canvas.Active = RowCount - 1;
            Changed();
            e.Handled = true;
            return;
        }
        var page = Math.Max(1, _canvas.VisibleRows - 1);
        var extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        int? target = e.Key switch
        {
            Key.Down => _canvas.Active + 1,
            Key.Up => _canvas.Active - 1,
            Key.PageDown => _canvas.Active + page,
            Key.PageUp => _canvas.Active - page,
            Key.Home => 0,
            Key.End => RowCount - 1,
            _ => null,
        };
        if (target is { } row && RowCount > 0)
        {
            // Without a selection the keys only scroll.
            if (_canvas.Anchor < 0 && !extend)
            {
                _canvas.TopRow = e.Key switch
                {
                    Key.Down => _canvas.TopRow + 1,
                    Key.Up => _canvas.TopRow - 1,
                    Key.PageDown => _canvas.TopRow + page,
                    Key.PageUp => _canvas.TopRow - page,
                    Key.Home => 0,
                    _ => RowCount,
                };
                Changed();
                e.Handled = true;
                return;
            }
            row = Math.Clamp(row, 0, RowCount - 1);
            if (!extend || _canvas.Anchor < 0)
            {
                _canvas.Anchor = row;
            }
            _canvas.Active = row;
            if (row < _canvas.TopRow)
            {
                _canvas.TopRow = row;
            }
            else if (row >= _canvas.TopRow + _canvas.VisibleRows)
            {
                _canvas.TopRow = row - _canvas.VisibleRows + 1;
            }
            Changed();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    /// <summary>The surface the rows are drawn on.</summary>
    private sealed class RowsCanvas : Control
    {
        private readonly RowsView _owner;
        private int _top;
        private double _wheel;

        public RowsCanvas(RowsView owner)
        {
            _owner = owner;
            ClipToBounds = true;
            Measure();
        }

        public IReadOnlyList<RowColumn> Columns { get; set; } = [];
        public int RowCount { get; set; }
        public FontFamily Font { get; set; } = FontFamily.Default;
        public double Size { get; set; } = 12;
        public double CharWidth { get; private set; } = 7;
        public double RowHeight { get; private set; } = 16;
        public double LeftOffset { get; set; }
        public int Anchor { get; set; } = -1;
        public int Active { get; set; }
        private const double Gap = 12;
        private const double Inset = 6;

        public int TopRow
        {
            get => _top;
            set
            {
                _top = value;
                ClampTop();
                InvalidateVisual();
            }
        }

        public int VisibleRows => Math.Max(1, (int)Math.Floor(Bounds.Height / RowHeight));

        public double ContentWidth => Inset * 2 + Columns.Where(c => c.Visible).Sum(c => c.Characters * CharWidth + Gap);

        public void ClampTop() => _top = Math.Max(0, Math.Min(_top, RowCount - VisibleRows));

        public void ClampSelection()
        {
            if (Anchor >= RowCount || Active >= RowCount)
            {
                Anchor = -1;
                Active = 0;
            }
        }

        public void Measure()
        {
            var sample = Text(new string('0', 10), Brushes.Black);
            CharWidth = sample.WidthIncludingTrailingWhitespace / 10;
            RowHeight = Math.Ceiling(sample.Height) + 2;
        }

        private FormattedText Text(string text, IBrush brush) =>
            new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Font), Size, brush);

        public override void Render(DrawingContext context)
        {
            context.FillRectangle(_owner.RowsBackground, new Rect(Bounds.Size));
            var first = SelectionStart;
            var last = SelectionEnd;
            var count = Math.Min(VisibleRows + 1, RowCount - _top);
            for (var index = 0; index < count; index++)
            {
                var row = _top + index;
                var y = index * RowHeight;
                if (row >= first && row <= last)
                {
                    context.FillRectangle(_owner.SelectionBackground, new Rect(0, y, Bounds.Width, RowHeight));
                }
                var x = Inset - LeftOffset;
                for (var column = 0; column < Columns.Count; column++)
                {
                    var info = Columns[column];
                    if (!info.Visible)
                    {
                        continue;
                    }
                    var width = info.Characters * CharWidth;
                    var text = _owner.Cells(row, column);
                    if (text.Length > 0)
                    {
                        var formatted = Text(text, info.Dimmed ? _owner.DimmedForeground : _owner.Foreground);
                        var left = info.Right ? x + width - formatted.WidthIncludingTrailingWhitespace : x;
                        context.DrawText(formatted, new Point(left, y + 1));
                    }
                    x += width + Gap;
                }
            }
        }

        private int SelectionStart => Anchor < 0 ? int.MaxValue : Math.Min(Anchor, Active);
        private int SelectionEnd => Anchor < 0 ? -1 : Math.Max(Anchor, Active);

        private int RowAt(Point point) => Math.Clamp(_top + (int)Math.Floor(point.Y / RowHeight), 0, Math.Max(0, RowCount - 1));

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            _owner.Focus();
            if (RowCount == 0)
            {
                return;
            }
            var point = e.GetPosition(this);
            var row = RowAt(point);
            var properties = e.GetCurrentPoint(this).Properties;
            if (properties.IsRightButtonPressed)
            {
                if (row < SelectionStart || row > SelectionEnd)
                {
                    Anchor = row;
                    Active = row;
                    InvalidateVisual();
                }
                _owner.RaiseContext(e.GetPosition(_owner));
                e.Handled = true;
                return;
            }
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && Anchor >= 0)
            {
                Active = row;
            }
            else
            {
                Anchor = row;
                Active = row;
            }
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (!ReferenceEquals(e.Pointer.Captured, this) || Anchor < 0)
            {
                return;
            }
            var point = e.GetPosition(this);
            if (point.Y < 0)
            {
                TopRow = _top - 1;
            }
            else if (point.Y > Bounds.Height)
            {
                TopRow = _top + 1;
            }
            Active = RowAt(point);
            _owner.Changed();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            e.Pointer.Capture(null);
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            if (Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                var delta = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y;
                LeftOffset = Math.Clamp(LeftOffset - delta * CharWidth * 6, 0, Math.Max(0, ContentWidth - Bounds.Width));
            }
            else
            {
                // A trackpad gives small steps: they add up to rows.
                _wheel += e.Delta.Y * 3;
                var steps = (int)_wheel;
                _wheel -= steps;
                TopRow = _top - steps;
            }
            _owner.Changed();
            e.Handled = true;
        }
    }
}
