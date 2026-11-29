using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.Search;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// Two files side by side, with what differs between them marked (File →
/// Compare Files, Shift+F3). Lines that only one file has face a gap in the
/// other, so the two sides scroll together line by line.
/// </summary>
/// <remarks>As Bifora's <c>CompareWindow.swift</c>.</remarks>
public sealed class CompareWindow : Window
{
    /// <summary>Larger files are compared byte by byte only.</summary>
    public const long TextLimit = 16L << 20;

    private static readonly List<CompareWindow> OpenWindows = [];

    private readonly Workspace _workspace;
    private readonly Dialogs _dialogs;
    private readonly CompareRequest _request;
    private readonly Side _leftSide;
    private readonly Side _rightSide;
    private readonly Button _previous = new() { Content = "▲", Padding = new Thickness(8, 2) };
    private readonly Button _next = new() { Content = "▼", Padding = new Thickness(8, 2) };
    private readonly CheckBox _whitespace = new() { Content = L("Ignora gli spazi") };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 };
    private readonly TextBlock _position = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
    private readonly TextBlock _note = new() { TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(20) };
    private readonly Grid _split = new() { ColumnDefinitions = new ColumnDefinitions("*,1,*") };
    private IReadOnlyList<Range> _blocks = [];
    private int _currentBlock = -1;
    private int _generation;
    private bool _syncing;
    private Side? _focused;

    public static CompareWindow Show(Workspace workspace, Window? owner, CompareRequest request)
    {
        if (OpenWindows.FirstOrDefault(w => w._request.Left == request.Left && w._request.Right == request.Right) is { } window)
        {
            window.Reload();
            window.Activate();
            return window;
        }
        window = new CompareWindow(workspace, request);
        OpenWindows.Add(window);
        if (owner is not null)
        {
            window.Show(owner);
        }
        else
        {
            window.Show();
        }
        return window;
    }

    internal static IReadOnlyList<CompareWindow> Windows => OpenWindows;

    private CompareWindow(Workspace workspace, CompareRequest request)
    {
        _workspace = workspace;
        _dialogs = new Dialogs(this);
        _request = request;
        Title = L("Confronto: %@ ↔ %@", Paths.LastComponent(request.LeftPath), Paths.LastComponent(request.RightPath));
        Width = workspace.Settings.CompareWidth;
        Height = workspace.Settings.CompareHeight;
        MinWidth = 600;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _leftSide = new Side(this, request.Left, request.LeftPath);
        _rightSide = new Side(this, request.Right, request.RightPath);
        ToolTip.SetTip(_previous, L("Differenza precedente (%@)", OperatingSystem.IsMacOS() ? "⌘↑" : "Ctrl+↑"));
        ToolTip.SetTip(_next, L("Differenza successiva (%@)", OperatingSystem.IsMacOS() ? "⌘↓" : "Ctrl+↓"));
        _previous.Click += (_, _) => Previous();
        _next.Click += (_, _) => Next();
        _whitespace.IsCheckedChanged += (_, _) => Reload();
        var reload = new Button { Content = L("Ricarica"), Padding = new Thickness(10, 2) };
        ToolTip.SetTip(reload, L("Legge di nuovo i due file (%@)", OperatingSystem.IsMacOS() ? "⌘R" : "Ctrl+R"));
        reload.Click += (_, _) => Reload();

        var bar = new DockPanel { Margin = new Thickness(10, 6), LastChildFill = true };
        var leftBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _previous, _next, _position } };
        var rightBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _whitespace, reload } };
        DockPanel.SetDock(leftBar, Dock.Left);
        DockPanel.SetDock(rightBar, Dock.Right);
        _status.Margin = new Thickness(12, 0);
        bar.Children.Add(leftBar);
        bar.Children.Add(rightBar);
        bar.Children.Add(_status);

        Grid.SetColumn(_rightSide.View, 2);
        var divider = new Border { Background = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)) };
        Grid.SetColumn(divider, 1);
        _split.Children.Add(_leftSide.View);
        _split.Children.Add(divider);
        _split.Children.Add(_rightSide.View);

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(new Grid { Children = { _split, _note } });
        Content = root;

        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        SourceStyle.Changed += OnStyleChanged;
        Reload();
    }

    // Comparing

    private sealed record Read(IReadOnlyList<string> Lines, SyntaxLanguage? Language, long Size, bool IsText, LineEnding LineEnding);

    private sealed record Outcome(Read Left, Read Right, LineDiff? Diff, long? FirstDifference);

    internal Task? Loading { get; private set; }

    private void Reload()
    {
        var generation = ++_generation;
        var ignoring = _whitespace.IsChecked == true;
        var request = _request;
        _status.Text = L("Confronto…");
        Loading = Task.Run(() =>
        {
            var left = ReadFile(request.Left, request.LeftPath);
            var right = ReadFile(request.Right, request.RightPath);
            long? first = null;
            try
            {
                first = FileBytes.FirstDifference(request.Left, request.Right, () => generation != _generation);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            var diff = left.IsText && right.IsText ? LineDiff.Compare(left.Lines, right.Lines, ignoring) : null;
            var outcome = new Outcome(left, right, diff, first);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation == _generation)
                {
                    Display(outcome);
                }
            });
        });
    }

    private static Read ReadFile(string path, string shownPath)
    {
        var language = SyntaxLanguage.ForFile(Paths.LastComponent(shownPath));
        long size;
        byte[] data;
        try
        {
            size = new FileInfo(path).Length;
            if (size > TextLimit)
            {
                return new Read([], language, size, false, LineEnding.None);
            }
            data = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Read([], language, 0, false, LineEnding.None);
        }
        var sample = data.AsSpan(0, Math.Min(data.Length, TextSniffer.SampleSize));
        if (TextSniffer.IsBinary(sample))
        {
            return new Read([], language, size, false, LineEnding.None);
        }
        var encoding = TextSniffer.EncodingOf(sample, isWholeFile: data.Length <= sample.Length);
        var text = TextSniffer.Decode(data, encoding);
        return new Read(TextLines.Split(text), language, size, true, TextSniffer.LineEndingOf(text));
    }

    private void Display(Outcome outcome)
    {
        if (outcome.Diff is not { } diff)
        {
            ShowBytes(outcome);
            return;
        }
        _split.IsVisible = true;
        _note.IsVisible = false;
        var changed = Tint(Colors.Gold, 0x30);
        var removed = Tint(Colors.Red, 0x24);
        var added = Tint(Colors.LimeGreen, 0x24);
        var gap = Tint(Colors.Gray, 0x14);
        var strong = Tint(Colors.Orange, 0x60);

        var left = new SideRows();
        var right = new SideRows();
        foreach (var row in diff.Rows)
        {
            var l = row.Left is { } li ? outcome.Left.Lines[li] : "";
            var r = row.Right is { } ri ? outcome.Right.Lines[ri] : "";
            if (row.Kind == DiffRow.Kinds.Changed)
            {
                var ranges = LineDiff.ChangedRanges(l, r);
                left.Mark(ranges.Left, l.Length);
                right.Mark(ranges.Right, r.Length);
            }
            left.Add(l, row.Left, row.Kind switch { DiffRow.Kinds.Same => null, DiffRow.Kinds.Changed => changed, DiffRow.Kinds.Removed => removed, _ => gap });
            right.Add(r, row.Right, row.Kind switch { DiffRow.Kinds.Same => null, DiffRow.Kinds.Changed => changed, DiffRow.Kinds.Added => added, _ => gap });
        }
        _leftSide.Show(left, outcome.Left.Language, strong);
        _rightSide.Show(right, outcome.Right.Language, strong);

        _blocks = diff.Blocks;
        _currentBlock = -1;
        UpdateStatus(outcome);
        _position.Text = "";
        if (_blocks.Count > 0)
        {
            Dispatcher.UIThread.Post(() => Go(0), DispatcherPriority.Background);
        }
        _previous.IsEnabled = _blocks.Count > 1;
        _next.IsEnabled = _blocks.Count > 1;
    }

    private static IBrush Tint(Color color, byte alpha) => new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)).ToImmutable();

    private void UpdateStatus(Outcome outcome)
    {
        if (outcome.Diff is not { } diff)
        {
            return;
        }
        if (diff.IsIdentical)
        {
            _status.Text = outcome.FirstDifference is null ? L("I file sono uguali.")
                : outcome.Left.LineEnding != outcome.Right.LineEnding
                    ? L("Il testo è uguale; cambia solo il modo di andare a capo (%@ e %@).", outcome.Left.LineEnding.Name(), outcome.Right.LineEnding.Name())
                : _whitespace.IsChecked == true ? L("Il testo è uguale, a parte gli spazi.")
                : L("Il testo è uguale; cambiano i byte (codifica, BOM o fine del file).");
            return;
        }
        var counts = diff.Counts;
        var formatter = new FileFormatter(_workspace.Settings.Formats);
        _status.Text = L("Righe cambiate: %@, aggiunte: %@, tolte: %@", formatter.Number(counts.Changed), formatter.Number(counts.Added), formatter.Number(counts.Removed))
            + "  ·  " + L("Blocchi di differenze: %@", formatter.Number(_blocks.Count));
    }

    /// <summary>For binary files and files too large to compare line by line: only whether they are the same, and where they start to differ.</summary>
    private void ShowBytes(Outcome outcome)
    {
        _split.IsVisible = false;
        _note.IsVisible = true;
        _previous.IsEnabled = false;
        _next.IsEnabled = false;
        _blocks = [];
        var formatter = new FileFormatter(_workspace.Settings.Formats);
        var large = outcome.Left.Size > TextLimit || outcome.Right.Size > TextLimit;
        var lines = new List<string> { large ? L("File troppo grandi per il confronto riga per riga: confrontati byte per byte.") : L("File binari: confrontati byte per byte.") };
        if (outcome.FirstDifference is { } offset)
        {
            lines.Add(L("I file sono diversi dal byte %@ (0x%@).", formatter.Number(offset), offset.ToString("X", CultureInfo.InvariantCulture)));
            if (outcome.Left.Size != outcome.Right.Size)
            {
                lines.Add(L("Dimensioni: %@ e %@.", formatter.Abbreviated(outcome.Left.Size), formatter.Abbreviated(outcome.Right.Size)));
            }
            _status.Text = L("I file sono diversi.");
        }
        else
        {
            lines.Add(L("I file sono uguali."));
            _status.Text = L("I file sono uguali.");
        }
        _note.Text = string.Join("\n", lines);
    }

    // Moving

    private void Scrolled(Side source)
    {
        if (_syncing)
        {
            return;
        }
        var target = ReferenceEquals(source, _leftSide) ? _rightSide : _leftSide;
        var offset = source.Editor.TextArea.TextView.ScrollOffset;
        if (target.Editor.TextArea.TextView.ScrollOffset == offset)
        {
            return;
        }
        _syncing = true;
        target.Editor.ScrollToVerticalOffset(offset.Y);
        target.Editor.ScrollToHorizontalOffset(offset.X);
        _syncing = false;
    }

    private void Next()
    {
        if (_blocks.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        Go(Math.Min(_blocks.Count - 1, _currentBlock + 1));
    }

    private void Previous()
    {
        if (_blocks.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        Go(Math.Max(0, _currentBlock - 1));
    }

    private void Go(int index)
    {
        if (index < 0 || index >= _blocks.Count)
        {
            return;
        }
        _currentBlock = index;
        var row = _blocks[index].Start.Value;
        var view = _leftSide.Editor.TextArea.TextView;
        var top = view.GetVisualTopByDocumentLine(row + 1);
        var y = Math.Max(0, top - view.Bounds.Height / 3);
        _leftSide.Editor.ScrollToVerticalOffset(y);
        _leftSide.Editor.ScrollToHorizontalOffset(0);
        _leftSide.PlaceCaret(row);
        _rightSide.PlaceCaret(row);
        var formatter = new FileFormatter(_workspace.Settings.Formats);
        _position.Text = L("Differenza %@ di %@", formatter.Number(index + 1), formatter.Number(_blocks.Count));
    }

    /// <summary>The block shown, from 0; -1 before any (tests).</summary>
    internal int CurrentBlock => _currentBlock;
    internal string StatusText => _status.Text ?? "";
    internal string NoteText => _note.IsVisible ? _note.Text ?? "" : "";
    internal string LeftText => _leftSide.Editor.Document.Text;
    internal string RightText => _rightSide.Editor.Document.Text;
    internal TextEditor RightEditor => _rightSide.Editor;
    internal void NextForTests() => Next();

    private void OnStyleChanged() => Reload();

    // Keys and menus

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            if (_leftSide.SearchOpen || _rightSide.SearchOpen)
            {
                return;
            }
            Close();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F4 && e.KeyModifiers == KeyModifiers.None)
        {
            OpenInEditor(_focused ?? _leftSide);
            e.Handled = true;
            return;
        }
        if (e.KeyModifiers != primary && e.KeyModifiers != (primary | KeyModifiers.Shift))
        {
            return;
        }
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Down when !shift:
                Next();
                break;
            case Key.Up when !shift:
                Previous();
                break;
            case Key.W when !shift:
                Close();
                break;
            case Key.R when !shift:
                Reload();
                break;
            case Key.F when !shift:
                (_focused ?? _leftSide).OpenSearch();
                break;
            case Key.G when OperatingSystem.IsMacOS():
                (_focused ?? _leftSide).FindAgain(shift);
                break;
            case Key.OemPlus or Key.Add:
                ChangeFontSize(Math.Min(AppSettings.LargestViewerFontSize, _workspace.Settings.ViewerFontSize + 1));
                break;
            case Key.OemMinus or Key.Subtract when !shift:
                ChangeFontSize(Math.Max(AppSettings.SmallestViewerFontSize, _workspace.Settings.ViewerFontSize - 1));
                break;
            case Key.D0 or Key.NumPad0 when !shift:
                ChangeFontSize(AppSettings.DefaultViewerFontSize);
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    private void ChangeFontSize(double size)
    {
        _workspace.Settings.ViewerFontSize = size;
        _workspace.SaveSettings();
        SourceStyle.NotifyChanged();
    }

    private void ShowContextMenu(Side side)
    {
        _focused = side;
        var items = new List<Control>();
        if (side.Editor.TextArea.Selection.Length > 0)
        {
            items.Add(PaneView.Item(L("Copia"), () => _ = Clipboard?.SetTextAsync(side.Editor.SelectedText)));
            items.Add(new Separator());
        }
        items.Add(PaneView.Item(L("Apri questo lato nell'editor"), () => OpenInEditor(side)));
        items.Add(new Separator());
        items.Add(PaneView.Item(L("Differenza successiva"), Next, _blocks.Count > 0));
        items.Add(PaneView.Item(L("Differenza precedente"), Previous, _blocks.Count > 0));
        items.Add(new Separator());
        items.Add(PaneView.Item(L("Scambia i lati"), SwapSides));
        new ContextMenu { ItemsSource = items }.Open(side.Editor);
    }

    /// <summary>F4: the file of a side in the editor, at the line of the caret; from a gap, the nearest line above.</summary>
    private void OpenInEditor(Side side) => _workspace.OpenInEditor([side.Path], side.FileLine());

    private void SwapSides()
    {
        var swapped = Show(_workspace, Owner as Window, new CompareRequest(_request.Right, _request.Left, _request.RightPath, _request.LeftPath));
        if (!ReferenceEquals(swapped, this))
        {
            swapped.Position = Position;
            swapped.Width = Width;
            swapped.Height = Height;
            Close();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _generation++;
        SourceStyle.Changed -= OnStyleChanged;
        OpenWindows.Remove(this);
        if (WindowState == WindowState.Normal)
        {
            _workspace.Settings.CompareWidth = Width;
            _workspace.Settings.CompareHeight = Height;
            _workspace.SaveSettings();
        }
        base.OnClosed(e);
    }

    /// <summary>The rows of one side as they are built: text, numbers, colours and marked words.</summary>
    private sealed class SideRows
    {
        private int _length;
        public List<string> Lines { get; } = [];
        public List<int?> Labels { get; } = [];
        public List<IBrush?> Colors { get; } = [];
        public List<(int Start, int Length)> Marks { get; } = [];

        public void Mark(Range range, int length)
        {
            var (offset, count) = range.GetOffsetAndLength(length);
            if (count > 0)
            {
                Marks.Add((_length + offset, count));
            }
        }

        public void Add(string line, int? index, IBrush? color)
        {
            Lines.Add(line);
            Labels.Add(index is { } i ? i + 1 : null);
            Colors.Add(color);
            _length += line.Length + 1;
        }
    }

    /// <summary>One side: its header, numbers and text.</summary>
    private sealed class Side
    {
        private readonly CompareWindow _owner;
        private readonly SyntaxColorizer _colorizer = new();
        private readonly RowBackgrounds _backgrounds = new();
        private readonly LabelMargin _margin = new();
        private readonly SearchPanel _search;
        private int _colourGeneration;

        public Side(CompareWindow owner, string path, string shownPath)
        {
            _owner = owner;
            Path = path;
            Editor = SourceStyle.MakeEditor(owner._workspace.Settings);
            Editor.WordWrap = false;
            Editor.ShowLineNumbers = false;
            Editor.TextArea.LeftMargins.Insert(0, _margin);
            Editor.TextArea.TextView.LineTransformers.Add(_colorizer);
            Editor.TextArea.TextView.BackgroundRenderers.Add(_backgrounds);
            Editor.TextArea.TextView.ScrollOffsetChanged += (_, _) => owner.Scrolled(this);
            Editor.TextArea.GotFocus += (_, _) => owner._focused = this;
            Editor.ContextRequested += (_, e) =>
            {
                owner.ShowContextMenu(this);
                e.Handled = true;
            };
            _search = SearchPanel.Install(Editor);
            var header = new TextBlock { Text = shownPath, Margin = new Thickness(8, 4), FontSize = 12, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.PrefixCharacterEllipsis };
            ToolTip.SetTip(header, shownPath);
            DockPanel.SetDock(header, Dock.Top);
            View = new DockPanel { Children = { header, Editor } };
        }

        public string Path { get; }
        public TextEditor Editor { get; }
        public DockPanel View { get; }
        public bool SearchOpen => !_search.IsClosed;

        public void Show(SideRows rows, SyntaxLanguage? language, IBrush strong)
        {
            SourceStyle.Apply(Editor, _owner._workspace.Settings);
            var text = string.Join("\n", rows.Lines);
            _colorizer.Clear();
            Editor.Document = new TextDocument(text);
            _margin.Labels = rows.Labels;
            _margin.Font = SourceStyle.Font;
            _margin.Size = Math.Max(9, _owner._workspace.Settings.ViewerFontSize - 1);
            _margin.Foreground = SourceStyle.Dimmed;
            _margin.InvalidateMeasure();
            _backgrounds.Colors = rows.Colors;
            _backgrounds.Marks = rows.Marks;
            _backgrounds.Strong = strong;
            Editor.ScrollToHome();
            Editor.TextArea.TextView.Redraw();
            Colour(text, language);
        }

        private void Colour(string text, SyntaxLanguage? language)
        {
            var generation = ++_colourGeneration;
            if (!_owner._workspace.Settings.ViewerColours || language is null || text.Length > ViewerWindow.ColourLimit)
            {
                return;
            }
            _ = Task.Run(() =>
            {
                var tokens = SyntaxHighlighter.Tokens(text, language);
                Dispatcher.UIThread.Post(() =>
                {
                    if (generation == _colourGeneration && Editor.Document.TextLength == text.Length)
                    {
                        _colorizer.SetTokens(tokens);
                        Editor.TextArea.TextView.Redraw();
                    }
                });
            });
        }

        /// <summary>The line of the file at the caret, from 1; in a gap, the nearest line above it; null when there is none.</summary>
        public int? FileLine()
        {
            var labels = _margin.Labels;
            for (var row = Math.Min(Editor.TextArea.Caret.Line - 1, labels.Count - 1); row >= 0; row--)
            {
                if (labels[row] is { } line)
                {
                    return line;
                }
            }
            return null;
        }

        public void PlaceCaret(int row)
        {
            if (row + 1 <= Editor.Document.LineCount)
            {
                Editor.TextArea.Caret.Offset = Editor.Document.GetLineByNumber(row + 1).Offset;
            }
        }

        public void OpenSearch()
        {
            _search.Open();
            _search.Reactivate();
        }

        public void FindAgain(bool backwards)
        {
            if (backwards)
            {
                _search.FindPrevious();
            }
            else
            {
                _search.FindNext();
            }
        }
    }

    /// <summary>The colour of a changed, added or removed row across the whole width, and the changed words.</summary>
    private sealed class RowBackgrounds : IBackgroundRenderer
    {
        public IReadOnlyList<IBrush?> Colors { get; set; } = [];
        public IReadOnlyList<(int Start, int Length)> Marks { get; set; } = [];
        public IBrush Strong { get; set; } = Brushes.Orange;

        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            if (!textView.VisualLinesValid)
            {
                return;
            }
            var width = textView.Bounds.Width;
            foreach (var line in textView.VisualLines)
            {
                var index = line.FirstDocumentLine.LineNumber - 1;
                if (index < Colors.Count && Colors[index] is { } brush)
                {
                    var y = line.VisualTop - textView.ScrollOffset.Y;
                    drawingContext.FillRectangle(brush, new Rect(0, y, width, line.Height));
                }
            }
            var visibleStart = textView.VisualLines[0].FirstDocumentLine.Offset;
            var visibleEnd = textView.VisualLines[^1].LastDocumentLine.EndOffset;
            foreach (var (start, length) in Marks)
            {
                if (start + length < visibleStart || start > visibleEnd)
                {
                    continue;
                }
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = start, Length = length }))
                {
                    drawingContext.FillRectangle(Strong, rect);
                }
            }
        }
    }

    /// <summary>The numbers of the real lines beside them; none beside a gap.</summary>
    private sealed class LabelMargin : AbstractMargin
    {
        public IReadOnlyList<int?> Labels { get; set; } = [];
        public FontFamily Font { get; set; } = FontFamily.Default;
        public double Size { get; set; } = 11;
        public IBrush Foreground { get; set; } = Brushes.Gray;

        private FormattedText Text(string text) =>
            new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Font), Size, Foreground);

        protected override Size MeasureOverride(Size availableSize)
        {
            var largest = Labels.Where(l => l.HasValue).Select(l => l!.Value).DefaultIfEmpty(1).Max();
            var digits = Math.Max(3, largest.ToString(CultureInfo.InvariantCulture).Length);
            return new Size(Text(new string('0', digits)).Width + 16, 0);
        }

        protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
        {
            if (oldTextView is not null)
            {
                oldTextView.VisualLinesChanged -= OnLinesChanged;
            }
            base.OnTextViewChanged(oldTextView, newTextView);
            if (newTextView is not null)
            {
                newTextView.VisualLinesChanged += OnLinesChanged;
            }
            InvalidateVisual();
        }

        private void OnLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

        public override void Render(DrawingContext context)
        {
            if (TextView is not { VisualLinesValid: true } view)
            {
                return;
            }
            foreach (var line in view.VisualLines)
            {
                var index = line.FirstDocumentLine.LineNumber - 1;
                if (index >= Labels.Count || Labels[index] is not { } label)
                {
                    continue;
                }
                var text = Text(label.ToString(CultureInfo.InvariantCulture));
                var y = line.GetTextLineVisualYPosition(line.TextLines[0], VisualYPosition.TextTop) - view.ScrollOffset.Y;
                context.DrawText(text, new Point(Bounds.Width - text.Width - 8, y));
            }
        }
    }
}
