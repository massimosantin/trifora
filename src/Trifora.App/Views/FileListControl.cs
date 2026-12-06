using System.Globalization;
using SortKey = Trifora.Core.SortKey;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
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
public sealed partial class FileListControl : Control
{
    private readonly ScrollBar _scrollBar = new() { Orientation = Avalonia.Layout.Orientation.Vertical, AllowAutoHide = false };
    private FilePanel? _panel;
    private int _topRow;
    private Typeface _typeface = new(FontFamily.Default);
    private double _fontSize = 13;
    private double _rowHeight = 20;
    private double _dateWidth = 120;
    private double _sizeWidth = 80;
    private ColumnLayout _layout = ColumnLayout.Standard;

    private const double IconWidth = 20;
    private const double Padding = 6;

    public FileListControl()
    {
        Focusable = true;
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => SetDropRow(null));
        AddHandler(DragDrop.DropEvent, OnDrop);
        ClipToBounds = true;
        InitializeGit();
        VisualChildren.Add(_scrollBar);
        LogicalChildren.Add(_scrollBar);
        _scrollBar.Scroll += (_, e) =>
        {
            _topRow = (int)Math.Round(e.NewValue);
            InvalidateVisual();
            InvalidateArrange();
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
            // Set again by the panel at every change: measured only when it is another.
            if (ReferenceEquals(field, value))
            {
                return;
            }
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

    /// <summary>Rows dragged out of the list, with the press that began it.</summary>
    public event Action<IReadOnlyList<FileItem>, PointerPressedEventArgs>? DragStartRequested;

    /// <summary>Files dropped on the list: their paths, the folder they go to, whether to move them.</summary>
    public event Action<IReadOnlyList<string>, string, bool>? FilesDropped;

    private (PointerPressedEventArgs Args, int Row)? _dragPress;

    /// <summary>The row lit up by a drag: a folder row, -1 for the whole list, null for none.</summary>
    private int? _dropRow;

    private void SetDropRow(int? row)
    {
        if (_dropRow != row)
        {
            _dropRow = row;
            InvalidateVisual();
        }
    }

    /// <summary>Moving instead of copying: Command on macOS as in Bifora, Shift elsewhere as in Explorer.</summary>
    private static bool MovesOnDrop(KeyModifiers modifiers) =>
        modifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Shift);

    private (string Directory, int Row)? DropTargetAt(Point point)
    {
        if (_panel is null)
        {
            return null;
        }
        var row = RowAt(point);
        var item = row >= 0 ? _panel.Items[row] : null;
        var directory = Trifora.App.Model.Workspace.DropDirectory(_panel, item);
        if (directory is null)
        {
            return null;
        }
        return (directory, item is { IsNavigable: true, IsParentEntry: false } ? row : -1);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];
        if (files.Count == 0 || DropTargetAt(e.GetPosition(this)) is not { } target
            || Trifora.App.Model.Workspace.DroppableSources(files, target.Directory).Count == 0)
        {
            e.DragEffects = DragDropEffects.None;
            SetDropRow(null);
            return;
        }
        e.DragEffects = MovesOnDrop(e.KeyModifiers) ? DragDropEffects.Move : DragDropEffects.Copy;
        SetDropRow(target.Row);
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        SetDropRow(null);
        var files = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];
        if (files.Count > 0 && DropTargetAt(e.GetPosition(this)) is { } target)
        {
            FilesDropped?.Invoke(files, target.Directory, MovesOnDrop(e.KeyModifiers));
        }
    }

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

    /// <summary>The middle of a row in height, in the coordinates of the list.</summary>
    internal double RowMiddle(int row) => HeaderHeight + (row - _topRow + 0.5) * _rowHeight;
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
        // The field of a name follows its row, or goes with it.
        InvalidateArrange();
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
        _renaming?.Box.Measure(availableSize);
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = _scrollBar.DesiredSize.Width;
        _scrollBar.Arrange(new Rect(finalSize.Width - width, HeaderHeight, width, Math.Max(0, finalSize.Height - HeaderHeight)));
        UpdateScrollBar();
        ArrangeRenameField();
        return finalSize;
    }

    // Columns

    /// <summary>The columns of this side after the name, their order and widths.</summary>
    public ColumnLayout Layout
    {
        get => _layout;
        set
        {
            _layout = value;
            InvalidateVisual();
        }
    }

    public PermissionsStyle PermissionsStyle { get; set; }
    public OwnerStyle OwnerStyle { get; set; }

    /// <summary>The header asks for its menu: the column clicked (null left of all of them) and where.</summary>
    public event Action<SortKey?, Point>? HeaderMenuRequested;

    /// <summary>The user dragged or widened a column: the layout has changed.</summary>
    public event Action<ColumnLayout>? LayoutChanged;

    /// <summary>Where each column starts and how wide it is; the name takes what the others leave.</summary>
    private List<(SortKey Key, double X, double Width)> Columns()
    {
        var right = Bounds.Width - (_scrollBar.IsVisible ? _scrollBar.Bounds.Width : 0);
        var others = _layout.Columns.Select(c => (c.Key, Width: Math.Max(c.Width, MinimumWidth(c.Key)))).ToList();
        var nameWidth = Math.Max(80, right - others.Sum(c => c.Width) - GitColumnWidth);
        var result = new List<(SortKey, double, double)> { (SortKey.Name, 0, nameWidth) };
        var x = nameWidth + GitColumnWidth;
        foreach (var (key, width) in others)
        {
            result.Add((key, x, width));
            x += width;
        }
        return result;
    }

    /// <summary>Size and date need room for what they write in the formats chosen.</summary>
    private double MinimumWidth(SortKey key) => key switch
    {
        SortKey.Size or SortKey.Allocated => _sizeWidth,
        SortKey.Date or SortKey.Created or SortKey.Changed or SortKey.Accessed or SortKey.Added => _dateWidth,
        _ => key.MinimumWidth(),
    };

    /// <summary>What the cell of <paramref name="key"/> shows for a row, as Bifora's <c>text(of:for:)</c>.</summary>
    private string CellText(SortKey key, FileItem item)
    {
        if (item.IsParentEntry)
        {
            return key == SortKey.Name ? ".." : "";
        }
        string Date(DateTime? value) => value is { } date ? Formatter.Date(date.Kind == DateTimeKind.Utc ? date.ToLocalTime() : date) : "";
        switch (key)
        {
            case SortKey.Name:
                return item.BaseName;
            case SortKey.Extension:
                return item.Extension;
            case SortKey.Size:
                return item.IsDirectory
                    ? _panel?.SizeOf(item) is { } computed ? Formatter.ColumnSize(computed) : "<DIR>"
                    : Formatter.ColumnSize(item.Size);
            case SortKey.Date:
                return Date(item.Modified);
        }
        if (item.Details is not { } details)
        {
            return "";
        }
        return key switch
        {
            SortKey.Created => Date(details.Created),
            SortKey.Changed => Date(details.Changed),
            SortKey.Accessed => Date(details.Accessed),
            SortKey.Added => Date(details.Added),
            SortKey.Kind => details.Kind ?? "",
            SortKey.Permissions => details.Permissions(PermissionsStyle),
            SortKey.Owner => details.OwnerText(OwnerStyle),
            SortKey.Group => details.GroupText(OwnerStyle),
            SortKey.LinkTarget => details.LinkTarget ?? "",
            SortKey.Tags => string.Join(", ", details.Tags),
            SortKey.Allocated => item.IsDirectory ? "" : Formatter.ColumnSize(details.Allocated),
            SortKey.Flags => details.FlagNames,
            SortKey.Links => details.Links.ToString(CultureInfo.CurrentCulture),
            _ => "",
        };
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
        var columns = Columns();
        var listRight = Bounds.Width - (_scrollBar.IsVisible ? _scrollBar.Bounds.Width : 0);
        using (context.PushClip(new Rect(0, HeaderHeight, Bounds.Width, Math.Max(0, Bounds.Height - HeaderHeight))))
        {
            for (var row = _topRow; row < items.Count && row < _topRow + VisibleRows + 1; row++)
            {
                var y = HeaderHeight + (row - _topRow) * _rowHeight;
                var item = items[row];
                var rowRect = new Rect(1.5, y + 0.5, Math.Max(0, listRight - 3), _rowHeight - 1);
                DrawRecent(context, palette, item, rowRect);
                if (row == _panel.Cursor)
                {
                    DrawCursor(context, palette, rowRect, IsActivePanel);
                }
                DrawRow(context, palette, item, y, columns);
            }
        }
        if (_dropRow is { } dropRow)
        {
            // Where a drop would land: the folder row, or the whole list.
            var pen = new Pen(palette.Brush(ThemeRole.HeaderActive), 2);
            var rect = dropRow < 0
                ? new Rect(1, HeaderHeight + 1, Math.Max(0, listRight - 2), Math.Max(0, Bounds.Height - HeaderHeight - 2))
                : new Rect(1, HeaderHeight + (dropRow - _topRow) * _rowHeight, Math.Max(0, listRight - 2), _rowHeight);
            context.DrawRectangle(null, pen, rect, 3, 3);
        }
        if (_panel.Error is { } error && items.Count <= 1)
        {
            DrawText(context, error, new Point(Padding, HeaderHeight + _rowHeight * 1.5), palette.Brush(ThemeRole.Marked), Bounds.Width - Padding * 2, TextAlignment.Left);
        }
    }

    private void DrawHeader(DrawingContext context, Palette palette)
    {
        var line = new Pen(palette.Brush(ThemeRole.Dimmed), 0.5);
        context.DrawLine(line, new Point(0, HeaderHeight - 0.5), new Point(Bounds.Width, HeaderHeight - 0.5));
        var sort = _panel?.Tab.Sort ?? default;
        var text = palette.Brush(ThemeRole.Dimmed);
        var headerColumns = Columns();
        DrawGitHeader(context, palette, headerColumns[0].Width);
        foreach (var (key, x, width) in headerColumns)
        {
            var label = key.Title() + (sort.Key == key ? (sort.Descending ? " ▼" : " ▲") : "");
            DrawText(context, label, new Point(x + Padding, (HeaderHeight - _fontSize * 1.3) / 2), text, width - Padding * 2,
                key.IsRightAligned() ? TextAlignment.Right : TextAlignment.Left, small: true);
            if (x > 0)
            {
                context.DrawLine(line, new Point(x, 3), new Point(x, HeaderHeight - 3));
            }
        }
        if (_dragColumn is not null && _dragX is { } dragX)
        {
            // Where the column being dragged would go.
            context.DrawLine(new Pen(palette.Brush(ThemeRole.HeaderActive), 2), new Point(dragX, 0), new Point(dragX, HeaderHeight));
        }
    }

    private void DrawRow(DrawingContext context, Palette palette, FileItem item, double y, List<(SortKey Key, double X, double Width)> columns)
    {
        var panel = _panel!;
        var marked = panel.IsMarked(item);
        var dimmed = item.IsHidden || IsIgnored(item);
        IBrush brush;
        if (marked)
        {
            brush = palette.Brush(ThemeRole.Marked);
        }
        else if (item.IsSymlink && !item.IsDirectory && !item.InArchive && !RemoteLocation.IsAddress(item.Path) && !File.Exists(item.Path))
        {
            brush = palette.Brush(ThemeRole.BrokenLink);
        }
        else if (dimmed && !(palette.MarksSecrets && !item.IsDirectory && SecretNames.IsSecret(item.Name)))
        {
            // A hidden secret (.env) is in the colour of secrets all the same, as in Bifora.
            brush = palette.Brush(ThemeRole.Dimmed);
        }
        else if (item.IsDirectory)
        {
            brush = palette.Brush(ThemeRole.Folder);
        }
        else if (!item.IsParentEntry && palette.MarksSecrets && SecretNames.IsSecret(item.Name))
        {
            brush = palette.Brush(ThemeRole.Secret);
        }
        else
        {
            brush = palette.FileBrush(item.Name, false) ?? palette.Brush(ThemeRole.Text);
        }

        var textY = y + (_rowHeight - _fontSize * 1.3) / 2;
        foreach (var (key, x, width) in columns)
        {
            if (key == SortKey.Name)
            {
                var iconAt = new Point(x + Padding, y + (_rowHeight - 14) / 2);
                DrawIcon(context, item, iconAt, brush, dimmed ? 0.5 : 1);
                if (CloudShown(item) is { } cloud)
                {
                    DrawCloud(context, cloud, iconAt, dimmed ? 0.5 : 1);
                }
                var nameX = x + Padding + IconWidth;
                DrawText(context, CellText(key, item), new Point(nameX, textY), brush, x + width - nameX - Padding, TextAlignment.Left, middle: true);
                continue;
            }
            // A broken link's target in the colour of broken links.
            var cellBrush = key == SortKey.LinkTarget && item.Details?.LinkIsBroken == true && !marked ? palette.Brush(ThemeRole.BrokenLink) : brush;
            DrawText(context, CellText(key, item), new Point(x + Padding, textY), cellBrush, width - Padding * 2,
                key.IsRightAligned() ? TextAlignment.Right : TextAlignment.Left, middle: key is SortKey.LinkTarget or SortKey.Kind);
        }
        DrawGitBadge(context, palette, item, y, columns[0].Width);
    }

    private const double IconSize = 16;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FileIconCache.Shared.Changed += InvalidateVisual;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        FileIconCache.Shared.Changed -= InvalidateVisual;
        StopCloud();
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>
    /// The system's icon of the row, as the Finder, File Explorer or Files
    /// show it (Bifora shows the Finder's); Trifora's own drawing while it is
    /// being found, or when the system has none.
    /// </summary>
    private void DrawIcon(DrawingContext context, FileItem item, Point origin, IBrush brush, double opacity)
    {
        var name = item.Name.Contains('/', StringComparison.Ordinal) || item.Name.Contains('\\', StringComparison.Ordinal)
            ? System.IO.Path.GetFileName(item.Name.TrimEnd('/', '\\'))
            : item.Name;
        var onDisk = !item.IsParentEntry && !item.InArchive && !RemoteLocation.IsAddress(item.Path);
        var subject = new Trifora.Platform.IconSubject(item.IsParentEntry ? "" : item.Path, name, item.IsDirectory || item.IsParentEntry, onDisk);
        var pixels = (int)Math.Ceiling(IconSize * (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1));
        if (FileIconCache.Shared.Get(subject, pixels) is { } icon)
        {
            using var faded = context.PushOpacity(opacity);
            context.DrawImage(icon, new Rect(origin.X, origin.Y + 7 - IconSize / 2, IconSize, IconSize));
            return;
        }
        DrawOwnIcon(context, item, origin, brush, opacity);
    }

    /// <summary>A folder or a sheet of paper, drawn.</summary>
    private static void DrawOwnIcon(DrawingContext context, FileItem item, Point origin, IBrush brush, double opacity)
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

    /// <summary>The column under <paramref name="point"/>; null over the Git marks and past the last column.</summary>
    private SortKey? CellAt(Point point)
    {
        foreach (var (key, x, width) in Columns())
        {
            if (point.X >= x && point.X < x + width)
            {
                return key;
            }
        }
        return null;
    }

    /// <summary>
    /// The whole value of the cell under <paramref name="point"/> when its
    /// column is too narrow for it (it is drawn with an ellipsis); null when
    /// it fits. As in the list of the Finder, and in Bifora.
    /// </summary>
    internal string? CutCell(FileItem item, Point point)
    {
        foreach (var (key, x, width) in Columns())
        {
            if (point.X < x || point.X >= x + width)
            {
                continue;
            }
            var text = CellText(key, item);
            var room = key == SortKey.Name ? width - Padding * 2 - IconWidth : width - Padding * 2;
            return text.Length > 0 && Measure(text) > room ? text : null;
        }
        return null;
    }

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
        // A press in the field that renames in place is the field's.
        if (_renaming?.Box is { } box && e.Source is Visual source && (source == box || box.IsVisualAncestorOf(source)))
        {
            return;
        }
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
            var columns = Columns();
            var hit = columns.LastOrDefault(c => point.X >= c.X);
            if (properties.IsRightButtonPressed)
            {
                HeaderMenuRequested?.Invoke(hit.Width > 0 ? hit.Key : null, point);
            }
            else if (properties.IsLeftButtonPressed)
            {
                // On the left border of a column: widening it (the name gives up the room);
                // elsewhere: sorting, or dragging the column to another place.
                var edge = columns.Skip(1).FirstOrDefault(c => Math.Abs(point.X - c.X) <= 4);
                if (edge.Width > 0)
                {
                    _resizing = (edge.Key, point.X, edge.Width);
                }
                else
                {
                    _headerPress = (hit.Key, point);
                }
                e.Pointer.Capture(this);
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
            if (properties.IsLeftButtonPressed)
            {
                _dragPress = (e, row);
                // Held still long enough, the name opens in a field.
                StartLongPress(row, point, e);
            }
        }
        e.Handled = true;
    }

    private (SortKey Key, double StartX, double StartWidth)? _resizing;
    private (SortKey Key, Point Start)? _headerPress;
    private SortKey? _dragColumn;
    private double? _dragX;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        MovedWhilePressed(point);
        if (_dragPress is { } dragPress && _panel is { InArchive: false } panel)
        {
            var start = dragPress.Args.GetPosition(this);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                _dragPress = null;
            }
            else if (Math.Abs(point.X - start.X) + Math.Abs(point.Y - start.Y) > 6 && dragPress.Row < panel.Items.Count)
            {
                _dragPress = null;
                var item = panel.Items[dragPress.Row];
                if (!item.IsParentEntry)
                {
                    // Dragging a marked file takes all the marked ones along.
                    var items = panel.IsMarked(item) ? panel.Targets() : [item];
                    DragStartRequested?.Invoke(items, dragPress.Args);
                }
                return;
            }
        }
        if (_resizing is { } resizing)
        {
            var layout = _layout.Clone();
            layout.SetWidth(Math.Max(MinimumWidth(resizing.Key) / 2, resizing.StartWidth - (point.X - resizing.StartX)), resizing.Key);
            _layout = layout;
            InvalidateVisual();
            return;
        }
        if (_headerPress is { } press && press.Key != SortKey.Name && (Math.Abs(point.X - press.Start.X) > 8 || _dragColumn is not null))
        {
            _dragColumn = press.Key;
            var columns = Columns();
            // Nothing goes before the name.
            _dragX = columns.Skip(1).Select(c => c.X).Append(columns[^1].X + columns[^1].Width).MinBy(x => Math.Abs(x - point.X));
            InvalidateVisual();
            return;
        }
        // The resize cursor over the borders of the header.
        Cursor = point.Y < HeaderHeight && Columns().Skip(1).Any(c => Math.Abs(point.X - c.X) <= 4)
            ? new Cursor(StandardCursorType.SizeWestEast)
            : Cursor.Default;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        StopLongPress();
        _dragPress = null;
        e.Pointer.Capture(null);
        if (_resizing is not null)
        {
            _resizing = null;
            LayoutChanged?.Invoke(_layout);
            return;
        }
        if (_dragColumn is { } dragged && _dragX is { } dragX)
        {
            var columns = Columns().Skip(1).ToList();
            var from = columns.FindIndex(c => c.Key == dragged);
            var to = columns.FindIndex(c => Math.Abs(c.X - dragX) < 0.5);
            to = to < 0 ? columns.Count : to;
            _dragColumn = null;
            _dragX = null;
            _headerPress = null;
            if (from >= 0 && to != from && to != from + 1)
            {
                var layout = _layout.Clone();
                layout.Move(from, to);
                _layout = layout;
                LayoutChanged?.Invoke(layout);
            }
            InvalidateVisual();
            return;
        }
        if (_headerPress is { } press)
        {
            _headerPress = null;
            _panel?.SortBy(press.Key);
        }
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
        InvalidateArrange();
        e.Handled = true;
    }

    // Keyboard

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // The keys of the field that renames in place are its own.
        if (_panel is null || e.Handled || e.Source != this)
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
                    // The folder to measure is the one marked, not the one below.
                    var marked = panel.CursorItem;
                    panel.ToggleMark(row, 1);
                    if (marked is { IsDirectory: true, IsParentEntry: false })
                    {
                        panel.ComputeSize(marked);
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
                    // A folder opens; a file is entered as an archive if it is one.
                    CommandRequested?.Invoke(CommandId.EnterArchive);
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

    /// <summary>The row under the cursor, as Windows 11 marks a selection: a tint, and in the active panel a bar of its colour on the left.</summary>
    internal static void DrawCursor(DrawingContext context, Palette palette, Rect row, bool active)
    {
        if (!active)
        {
            context.DrawRectangle(palette.Brush(ThemeRole.CursorInactive), null, row, 4, 4);
            return;
        }
        var fill = palette.Color(ThemeRole.Cursor);
        context.DrawRectangle(new SolidColorBrush(fill), null, row, 4, 4);
        var bar = new Rect(row.X, row.Y + Math.Min(4, row.Height / 4), 3, Math.Max(0, row.Height - 2 * Math.Min(4, row.Height / 4)));
        context.DrawRectangle(new SolidColorBrush(Avalonia.Media.Color.FromArgb(255, fill.R, fill.G, fill.B)), null, bar, 1.5, 1.5);
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Source != this)
        {
            return;
        }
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
