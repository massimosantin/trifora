using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Search;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// Trifora's own viewer (F3), in the manner of Total Commander's Lister:
/// text with colours and line numbers, any file in hexadecimal, JSON and
/// property lists laid out, Markdown as it reads, pictures, and a file that
/// grows followed as it grows.
/// </summary>
/// <remarks>
/// As Bifora's <c>ViewerWindow.swift</c>. Texts up to <see cref="TextLimit"/>
/// are read whole into a text view. Larger ones are shown a line at a time
/// from an index of where their lines start, and the hexadecimal view reads
/// only the rows on screen, so a file of any size opens at once.
/// </remarks>
public sealed class ViewerWindow : Window
{
    private enum Mode { Text, Hex, Formatted }
    private enum Rows { Lines, Hex }
    private enum FormatKind { Json, PropertyList, Markdown, Picture }

    /// <summary>Texts up to this size are read whole.</summary>
    public const long TextLimit = 16L << 20;
    /// <summary>Texts up to this many characters are coloured.</summary>
    public const int ColourLimit = 4_000_000;
    /// <summary>Longer lines are cut in the list of a large file.</summary>
    private const int LongestRowLine = 4_000;

    private static readonly List<ViewerWindow> OpenViewers = [];
    private static readonly string[] PictureExtensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico"];

    private readonly Workspace _workspace;
    private readonly Dialogs _dialogs;
    private readonly string _path;
    private readonly string _displayPath;
    private readonly SyntaxLanguage? _language;

    private Mode _mode = Mode.Text;
    private TextEncoding? _chosenEncoding;
    private TextEncoding _detectedEncoding = TextEncoding.Utf8;
    private TextEncoding Encoding => _chosenEncoding ?? _detectedEncoding;
    private bool _isBinary;
    private long _fileSize;
    private long _fileIdentity;
    private FormatKind? _formatKind;
    private FileReader _reader;
    private bool _firstLoad = true;
    private string? _message;
    private int _generation;

    // The text view.
    private bool _showsText = true;
    private bool _showsOther;
    private SyntaxLanguage? _shownLanguage;
    private long _loadedBytes;
    private byte[] _pendingBytes = [];
    private bool _truncated;
    private LineEnding _lineEnding = LineEnding.None;
    private int _highlightGeneration;

    // The rows.
    private Rows _rows = Rows.Lines;
    private LineIndex _lineIndex = new();
    private CancellationTokenSource? _indexing;
    private CancellationTokenSource? _searching;
    private string _lastSearch = "";
    private int? _pendingLine;

    private DispatcherTimer? _followTimer;

    /// <summary>Runs when the window closes: stops what writes the file (kubectl logs).</summary>
    private Action? _onClose;

    private readonly ToggleButton[] _modeButtons;
    private readonly ComboBox _encodings = new() { MinWidth = 150 };
    private readonly CheckBox _colours = new() { Content = L("Colori") };
    private readonly CheckBox _numbers = new() { Content = L("Numeri di riga") };
    private readonly CheckBox _wrap = new() { Content = L("A capo") };
    private readonly CheckBox _follow = new() { Content = L("Segui") };
    private readonly TextBlock _status = new() { Margin = new Thickness(10, 3, 10, 4), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 };
    private readonly TextEditor _editor;
    private readonly SyntaxColorizer _colorizer = new();
    private readonly SearchPanel _search;
    private readonly RowsView _rowsView = new();
    private readonly ScrollViewer _other = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
    private bool _updating;

    /// <summary>The viewer of <paramref name="request"/>'s file, or a new one.</summary>
    public static ViewerWindow Show(Workspace workspace, Window? owner, ViewRequest request)
    {
        if (OpenViewers.FirstOrDefault(v => v._path == request.Path) is { } viewer)
        {
            viewer.Reload();
            viewer.Activate();
            if (request.OnClose is { } more)
            {
                var before = viewer._onClose;
                viewer._onClose = () =>
                {
                    before?.Invoke();
                    more();
                };
            }
        }
        else
        {
            viewer = new ViewerWindow(workspace, request.Path, request.DisplayPath) { _onClose = request.OnClose };
            if (request.Follow)
            {
                viewer._follow.IsChecked = true;
                viewer.SetFollowing(true);
            }
            OpenViewers.Add(viewer);
            if (owner is not null)
            {
                viewer.Show(owner);
            }
            else
            {
                viewer.Show();
            }
        }
        if (request.Formatted)
        {
            viewer.SetMode(Mode.Formatted);
        }
        if (request.Line is { } line)
        {
            viewer.Reveal(line);
        }
        return viewer;
    }

    /// <summary>The viewers open, last opened last (tests).</summary>
    internal static IReadOnlyList<ViewerWindow> Viewers => OpenViewers;

    private ViewerWindow(Workspace workspace, string path, string displayPath)
    {
        _workspace = workspace;
        _dialogs = new Dialogs(this);
        _path = path;
        _displayPath = displayPath;
        _reader = new FileReader(path);
        _language = SyntaxLanguage.ForFile(Paths.LastComponent(displayPath));
        Title = Paths.LastComponent(displayPath) + " — " + (Paths.Parent(displayPath) ?? "");
        Width = workspace.Settings.ViewerWidth;
        Height = workspace.Settings.ViewerHeight;
        MinWidth = 520;
        MinHeight = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _editor = SourceStyle.MakeEditor(workspace.Settings);
        _editor.TextArea.TextView.LineTransformers.Add(_colorizer);
        _search = SearchPanel.Install(_editor);
        _editor.ContextRequested += (_, e) =>
        {
            ShowContextMenu(_editor);
            e.Handled = true;
        };
        _rowsView.CopyRequested += () => _ = CopyText(SelectedRowsText());
        _rowsView.RowsContextRequested += _ => ShowContextMenu(_rowsView);

        _modeButtons =
        [
            ModeButton(L("Testo"), L("Testo (%@)", Shortcut("1")), Mode.Text),
            ModeButton(L("Esadecimale"), L("Esadecimale (%@)", Shortcut("2")), Mode.Hex),
            ModeButton(L("Formattato"), L("JSON e property list impaginati, Markdown come si legge (%@)", Shortcut("3")), Mode.Formatted),
        ];
        ToolTip.SetTip(_encodings, L("Codifica dei caratteri"));
        _encodings.SelectionChanged += (_, _) =>
        {
            if (!_updating)
            {
                var index = _encodings.SelectedIndex;
                _chosenEncoding = index <= 0 ? null : Enum.GetValues<TextEncoding>()[index - 1];
                Display();
            }
        };
        ToolTip.SetTip(_follow, L("Segue il file mentre cresce, come tail -f"));
        _colours.IsCheckedChanged += (_, _) => SetPreference(s => s.ViewerColours = _colours.IsChecked == true);
        _numbers.IsCheckedChanged += (_, _) => SetPreference(s => s.ViewerLineNumbers = _numbers.IsChecked == true);
        _wrap.IsCheckedChanged += (_, _) => SetPreference(s => s.ViewerWraps = _wrap.IsChecked == true);
        _follow.IsCheckedChanged += (_, _) =>
        {
            if (!_updating)
            {
                SetFollowing(_follow.IsChecked == true);
            }
        };

        var modes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
        foreach (var button in _modeButtons)
        {
            modes.Children.Add(button);
        }
        var bar = new DockPanel { Margin = new Thickness(10, 6), LastChildFill = false };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { modes, _encodings } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _colours, _numbers, _wrap, _follow } };
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(left);
        bar.Children.Add(right);

        var content = new Grid { Children = { _editor, _rowsView, _other } };
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        var top = new Border { BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Brushes.Gray, Opacity = 0.3, Height = 1 };
        DockPanel.SetDock(top, Dock.Top);
        var bottom = new Border { BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)), Child = _status };
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(content);
        Content = root;

        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        SourceStyle.Changed += OnStyleChanged;
        ApplyPreferences();
        Reload();
    }

    private static KeyModifiers Primary => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    private static string Shortcut(string key) => OperatingSystem.IsMacOS() ? "⌘" + key : "Ctrl+" + key;

    private ToggleButton ModeButton(string title, string tip, Mode mode)
    {
        var button = new ToggleButton { Content = title, Padding = new Thickness(10, 3), FontSize = 12 };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => SetMode(mode);
        return button;
    }

    // Loading

    /// <summary>Reads the file again from the start, keeping the mode.</summary>
    public void Reload()
    {
        _indexing?.Cancel();
        _searching?.Cancel();
        _reader = new FileReader(_path);
        var node = FileNode.Followed(_path);
        _fileSize = node?.Size ?? 0;
        _fileIdentity = node?.Inode ?? 0;
        var sample = _reader.Bytes(0, TextSniffer.SampleSize);
        _isBinary = TextSniffer.IsBinary(sample);
        _detectedEncoding = TextSniffer.EncodingOf(sample, isWholeFile: _fileSize <= sample.Length);
        var name = Paths.LastComponent(_displayPath).ToLowerInvariant();
        if (PictureExtensions.Any(name.EndsWith))
        {
            _formatKind = FormatKind.Picture;
        }
        else if (PrettyFormat.IsBinaryPropertyList(sample) || name.EndsWith(".plist", StringComparison.Ordinal))
        {
            _formatKind = FormatKind.PropertyList;
        }
        else if (!_isBinary && _language == SyntaxLanguage.Markdown)
        {
            _formatKind = FormatKind.Markdown;
        }
        else if (!_isBinary && (_language == SyntaxLanguage.Json || sample.FirstOrDefault(b => b is not (9 or 10 or 13 or 32)) is 0x7B or 0x5B))
        {
            _formatKind = FormatKind.Json;
        }
        else
        {
            _formatKind = null;
        }
        if (_fileSize > TextLimit && _formatKind == FormatKind.Json)
        {
            _formatKind = null;
        }
        if (_firstLoad)
        {
            _firstLoad = false;
            if (PrettyFormat.IsBinaryPropertyList(sample) || _formatKind == FormatKind.Picture)
            {
                _mode = Mode.Formatted;
            }
            else if (_isBinary)
            {
                _mode = Mode.Hex;
            }
        }
        if (_mode == Mode.Formatted && _formatKind is null)
        {
            _mode = Mode.Text;
        }
        _message = null;
        Display();
    }

    private void Display()
    {
        _generation++;
        switch (_mode)
        {
            case Mode.Hex:
                ShowRows(Rows.Hex);
                break;
            case Mode.Text when _fileSize > TextLimit && Encoding.HasSingleByteNewline():
                ShowRows(Rows.Lines);
                break;
            case Mode.Text:
                ShowTextView();
                LoadText();
                break;
            case Mode.Formatted:
                ShowTextView();
                LoadFormatted();
                break;
        }
        UpdateControls();
        UpdateStatus();
    }

    private void ShowTextView()
    {
        _showsText = true;
        _showsOther = false;
        _editor.IsVisible = true;
        _rowsView.IsVisible = false;
        _other.IsVisible = false;
        _other.Content = null;
        _editor.ShowLineNumbers = _workspace.Settings.ViewerLineNumbers;
        Dispatcher.UIThread.Post(() => _editor.TextArea.Focus());
    }

    /// <param name="wraps">
    /// Laid out to the viewer's width, as Markdown is: its paragraphs wrap
    /// whatever Wrap says for text (Bifora fixed the same in 0.6.6). Pictures
    /// and other pages scroll sideways instead.
    /// </param>
    private void ShowOther(Control control, bool wraps = false)
    {
        _other.HorizontalScrollBarVisibility = wraps
            ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
            : Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        _showsText = true;
        _showsOther = true;
        _editor.IsVisible = false;
        _rowsView.IsVisible = false;
        _other.IsVisible = true;
        _other.Content = control;
        _other.Focus();
    }

    private void LoadText()
    {
        var limit = Math.Min(_fileSize, TextLimit);
        var data = _reader.Bytes(0, limit);
        _truncated = _fileSize > limit;
        var complete = TextSniffer.CompletePrefixLength(data, Encoding);
        _loadedBytes = complete;
        _pendingBytes = data[complete..];
        _shownLanguage = _language;
        SetText(TextSniffer.Decode(data.AsSpan(0, complete), Encoding));
    }

    private void LoadFormatted()
    {
        if (_formatKind is not { } kind)
        {
            return;
        }
        var generation = _generation;
        if (kind == FormatKind.Picture)
        {
            SetText("");
            try
            {
                using var stream = File.OpenRead(_path);
                var bitmap = new Bitmap(stream);
                ShowOther(new Image { Source = bitmap, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                _message = $"{bitmap.PixelSize.Width} × {bitmap.PixelSize.Height}";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
            {
                _formatKind = null;
                _mode = Mode.Text;
                Display();
            }
            return;
        }
        var data = _reader.Bytes(0, Math.Min(_fileSize, TextLimit));
        var encoding = Encoding;
        var size = _workspace.Settings.ViewerFontSize;
        SetText("");
        _message = L("Impaginazione…");
        _ = Task.Run(() =>
        {
            if (kind == FormatKind.Markdown)
            {
                var blocks = MarkdownDocument.Blocks(TextSniffer.Decode(data, encoding));
                Dispatcher.UIThread.Post(() =>
                {
                    if (generation != _generation)
                    {
                        return;
                    }
                    _message = null;
                    _shownLanguage = null;
                    ShowOther(MarkdownView.Render(blocks, size, uri => _workspace.Platform.Open(uri.ToString())), wraps: true);
                    UpdateControls();
                    UpdateStatus();
                });
                return;
            }
            var result = kind == FormatKind.Json ? PrettyFormat.Json(TextSniffer.Decode(data, encoding)) : PrettyFormat.PropertyList(data);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation)
                {
                    return;
                }
                if (result is not null)
                {
                    _message = null;
                    _shownLanguage = kind == FormatKind.Json ? SyntaxLanguage.Json : SyntaxLanguage.Markup;
                    SetText(result);
                }
                else
                {
                    _mode = Mode.Text;
                    Display();
                    _message = kind == FormatKind.Json ? L("Il file non è JSON valido.") : L("Il file non è una property list.");
                }
                UpdateControls();
                UpdateStatus();
            });
        });
    }

    private void SetText(string text)
    {
        _colorizer.Clear();
        _editor.Document = new TextDocument(text);
        _lineEnding = TextSniffer.LineEndingOf(text);
        _editor.ScrollToHome();
        _editor.TextArea.ClearSelection();
        _editor.TextArea.Caret.Offset = 0;
        Highlight();
        UpdateStatus();
    }

    /// <summary>The lines shown, without the empty one after a final newline.</summary>
    private int TextLineCount
    {
        get
        {
            var document = _editor.Document;
            if (document.TextLength == 0)
            {
                return 0;
            }
            var last = document.Lines[^1];
            return document.LineCount - (last.Length == 0 ? 1 : 0);
        }
    }

    /// <summary>Colours the text in the background; a newer text or choice makes an older one's colours go unused.</summary>
    private void Highlight()
    {
        var generation = ++_highlightGeneration;
        if (!_workspace.Settings.ViewerColours || _shownLanguage is not { } language || _editor.Document.TextLength > ColourLimit)
        {
            _colorizer.Clear();
            _editor.TextArea.TextView.Redraw();
            return;
        }
        var text = _editor.Document.Text;
        _ = Task.Run(() =>
        {
            var tokens = SyntaxHighlighter.Tokens(text, language);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation == _highlightGeneration)
                {
                    _colorizer.SetTokens(tokens);
                    _editor.TextArea.TextView.Redraw();
                }
            });
        });
    }

    // Rows

    private void ShowRows(Rows kind)
    {
        _showsText = false;
        _showsOther = false;
        _rows = kind;
        _editor.IsVisible = false;
        _other.IsVisible = false;
        _other.Content = null;
        _rowsView.IsVisible = true;
        _editor.Document = new TextDocument();
        _colorizer.Clear();
        _rowsView.Cells = RowText;
        ConfigureColumns();
        if (kind == Rows.Lines)
        {
            StartIndexing();
        }
        _rowsView.RowCount = RowCount();
        _rowsView.Refresh();
        _rowsView.Focus();
    }

    private void ConfigureColumns()
    {
        _rowsView.FontFamily = SourceStyle.Font;
        _rowsView.FontSize = _workspace.Settings.ViewerFontSize;
        _rowsView.Foreground = SourceStyle.Text;
        _rowsView.DimmedForeground = SourceStyle.Dimmed;
        _rowsView.RowsBackground = SourceStyle.Background;
        var accent = SourceStyle.Palette.Accent;
        _rowsView.SelectionBackground = new SolidColorBrush(Color.FromArgb(0x60, accent.R, accent.G, accent.B)).ToImmutable();
        _rowsView.Columns = _rows == Rows.Hex
            ? [new RowColumn(HexDump.OffsetDigits(_fileSize), Dimmed: true), new RowColumn(HexDump.BytesPerRow * 3), new RowColumn(HexDump.BytesPerRow)]
            : [new RowColumn(Math.Max(4, Math.Max(1, _lineIndex.LineCount).ToString(System.Globalization.CultureInfo.InvariantCulture).Length), Dimmed: true, Right: true, Visible: _workspace.Settings.ViewerLineNumbers), new RowColumn(400)];
    }

    private int RowCount() => _rows switch
    {
        Rows.Hex => (int)Math.Min(int.MaxValue, (_fileSize + HexDump.BytesPerRow - 1) / HexDump.BytesPerRow),
        _ => _indexing is null ? _lineIndex.LineCount : 0,
    };

    private void StartIndexing()
    {
        _indexing?.Cancel();
        var source = new CancellationTokenSource();
        _indexing = source;
        _lineIndex = new LineIndex();
        _message = L("Lettura delle righe…");
        var path = _path;
        _ = Task.Run(() =>
        {
            LineIndex index;
            try
            {
                index = LineIndex.Build(path, () => source.IsCancellationRequested);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                index = new LineIndex();
            }
            Dispatcher.UIThread.Post(() =>
            {
                if (source.IsCancellationRequested || !ReferenceEquals(_indexing, source))
                {
                    return;
                }
                _indexing = null;
                _lineIndex = index;
                _message = null;
                ConfigureColumns();
                _rowsView.RowCount = RowCount();
                _rowsView.Refresh();
                UpdateStatus();
                if (_follow.IsChecked == true)
                {
                    _rowsView.ScrollToEnd();
                }
                if (_pendingLine is { } line)
                {
                    _pendingLine = null;
                    _rowsView.Select(line - 1);
                }
            });
        });
    }

    private string RowText(int row, int column)
    {
        if (_rows == Rows.Hex)
        {
            var start = (long)row * HexDump.BytesPerRow;
            var bytes = _reader.Bytes(start, Math.Min(_fileSize, start + HexDump.BytesPerRow));
            var parts = HexDump.Row(bytes, start, HexDump.OffsetDigits(_fileSize));
            return column switch
            {
                0 => parts.Offset,
                1 => parts.Hex,
                _ => parts.Text,
            };
        }
        if (row >= _lineIndex.LineCount)
        {
            return "";
        }
        if (column == 0)
        {
            return (row + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        var (lineStart, lineEnd) = _lineIndex.RangeOfLine(row);
        var end = Math.Min(lineEnd, lineStart + LongestRowLine * 4L);
        var text = LineIndex.LineText(_reader.Bytes(lineStart, end), Encoding).Replace("\t", "    ", StringComparison.Ordinal);
        if (text.Length > LongestRowLine || end < lineEnd)
        {
            text = text[..Math.Min(text.Length, LongestRowLine)] + " …";
        }
        return text;
    }

    private string SelectedRowsText()
    {
        var first = _rowsView.SelectedRow;
        if (first < 0)
        {
            return "";
        }
        var columns = _rows == Rows.Hex ? new[] { 0, 1, 2 } : [1];
        var lines = new List<string>();
        for (var row = first; row <= _rowsView.LastSelectedRow && lines.Count < 100_000; row++)
        {
            lines.Add(string.Join("  ", columns.Select(c => RowText(row, c))));
        }
        return string.Join("\n", lines);
    }

    private async Task CopyText(string text)
    {
        if (text.Length > 0 && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    // Following

    private void SetFollowing(bool on)
    {
        _followTimer?.Stop();
        _followTimer = null;
        if (!on)
        {
            return;
        }
        _followTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => CheckGrowth());
        _followTimer.Start();
        CheckGrowth();
        ScrollToEnd();
    }

    /// <summary>Shows what was added to the file since it was read. A file replaced (a log rotated) or cut short is read again.</summary>
    internal void CheckGrowth()
    {
        if (FileNode.Followed(_path) is not { } node)
        {
            return;
        }
        if (node.Inode != _fileIdentity || node.Size < _fileSize)
        {
            Reload();
            ScrollToEnd();
            return;
        }
        if (node.Size <= _fileSize)
        {
            return;
        }
        var old = _fileSize;
        _fileSize = node.Size;
        _reader.Forget(old);
        if (_showsText)
        {
            if (_mode != Mode.Text)
            {
                return;
            }
            if (_fileSize > TextLimit && Encoding.HasSingleByteNewline())
            {
                Display();
            }
            else
            {
                AppendText();
            }
        }
        else if (_rows == Rows.Lines)
        {
            if (_indexing is not null)
            {
                return;
            }
            _reader.Forget(_lineIndex.Length);
            _lineIndex.Add(_reader.Bytes(_lineIndex.Length, _fileSize));
            _rowsView.RowCount = RowCount();
            _rowsView.Refresh();
        }
        else
        {
            _rowsView.RowCount = RowCount();
            _rowsView.Refresh();
        }
        UpdateStatus();
        ScrollToEnd();
    }

    private void AppendText()
    {
        var added = _reader.Bytes(_loadedBytes, _fileSize);
        _loadedBytes = _fileSize;
        var bytes = _pendingBytes.Concat(added).ToArray();
        var complete = TextSniffer.CompletePrefixLength(bytes, Encoding);
        _pendingBytes = bytes[complete..];
        if (complete == 0)
        {
            return;
        }
        _editor.Document.Insert(_editor.Document.TextLength, TextSniffer.Decode(bytes.AsSpan(0, complete), Encoding));
        Highlight();
    }

    private void ScrollToEnd()
    {
        if (_follow.IsChecked != true)
        {
            return;
        }
        if (_showsText)
        {
            _editor.ScrollToEnd();
        }
        else
        {
            _rowsView.ScrollToEnd();
        }
    }

    // Controls

    private void UpdateControls()
    {
        _updating = true;
        for (var index = 0; index < _modeButtons.Length; index++)
        {
            _modeButtons[index].IsChecked = (int)_mode == index;
        }
        _modeButtons[(int)Mode.Formatted].IsEnabled = _formatKind is not null;
        var encodings = new List<string> { L("Automatica (%@)", _detectedEncoding.Name()) };
        encodings.AddRange(Enum.GetValues<TextEncoding>().Select(e => e.Name()));
        _encodings.ItemsSource = encodings;
        _encodings.SelectedIndex = _chosenEncoding is { } chosen ? Array.IndexOf(Enum.GetValues<TextEncoding>(), chosen) + 1 : 0;
        _encodings.IsEnabled = _mode == Mode.Text;
        _colours.IsEnabled = _showsText && !_showsOther;
        _wrap.IsEnabled = _showsText && !_showsOther;
        _numbers.IsEnabled = _mode != Mode.Hex && !_showsOther;
        _follow.IsEnabled = _mode != Mode.Formatted;
        _updating = false;
    }

    private void UpdateStatus()
    {
        var parts = new List<string>();
        var formats = new FileFormatter(_workspace.Settings.Formats);
        if (_showsText && !_showsOther)
        {
            parts.Add(L("Righe: %@", formats.Number(TextLineCount)));
        }
        else if (!_showsText && _rows == Rows.Lines && _indexing is null)
        {
            parts.Add(L("Righe: %@", formats.Number(_lineIndex.LineCount)));
        }
        parts.Add(formats.Abbreviated(_fileSize));
        if (_mode != Mode.Hex && _formatKind != FormatKind.Picture | _mode != Mode.Formatted)
        {
            parts.Add(_mode == Mode.Formatted ? "UTF-8" : Encoding.Name());
            if (_showsText && _mode == Mode.Text && _lineEnding.Name().Length > 0)
            {
                parts.Add(_lineEnding.Name());
            }
            if (_shownLanguage is { } language && _showsText && !_showsOther)
            {
                parts.Add(language.Name);
            }
        }
        if (_showsText && _truncated && _mode == Mode.Text)
        {
            parts.Add(L("mostrati i primi %@", formats.Abbreviated(TextLimit)));
        }
        if (!_showsText && _rows == Rows.Lines)
        {
            parts.Add(L("file grande: mostrato una riga alla volta"));
        }
        if (_message is { } message)
        {
            parts.Add(message);
        }
        _status.Text = string.Join("  ·  ", parts);
        _status.Foreground = SourceStyle.Dimmed;
    }

    /// <summary>The status line, for tests.</summary>
    internal string StatusText => _status.Text ?? "";

    internal string ShownText => _editor.Document.Text;

    internal bool ShowsRows => !_showsText;

    /// <summary>The page laid out (Markdown, a picture), when one is shown: for the tests.</summary>
    internal Control? LaidOutPage => _other.IsVisible ? _other.Content as Control : null;

    /// <summary>The width the laid-out page has to fill: for the tests.</summary>
    internal double PageViewportWidth => _other.Viewport.Width;

    private void ApplyPreferences()
    {
        var settings = _workspace.Settings;
        _updating = true;
        _colours.IsChecked = settings.ViewerColours;
        _numbers.IsChecked = settings.ViewerLineNumbers;
        _wrap.IsChecked = settings.ViewerWraps;
        _updating = false;
        SourceStyle.Apply(_editor, settings);
        _editor.ShowLineNumbers = settings.ViewerLineNumbers && _showsText;
        _editor.WordWrap = settings.ViewerWraps;
        Background = SourceStyle.Background;
    }

    private void SetPreference(Action<AppSettings> change)
    {
        if (_updating)
        {
            return;
        }
        change(_workspace.Settings);
        _workspace.SaveSettings();
        SourceStyle.NotifyChanged();
    }

    private void OnStyleChanged()
    {
        var colours = _colorizer;
        ApplyPreferences();
        Highlight();
        if (!_showsText)
        {
            ConfigureColumns();
            _rowsView.Refresh();
        }
        else if (_showsOther && _formatKind == FormatKind.Markdown)
        {
            Display();
        }
        _ = colours;
    }

    private void SetMode(Mode mode)
    {
        if (mode == _mode || (mode == Mode.Formatted && _formatKind is null))
        {
            UpdateControls();
            return;
        }
        _mode = mode;
        _message = null;
        if (mode == Mode.Formatted && _follow.IsChecked == true)
        {
            _follow.IsChecked = false;
            SetFollowing(false);
        }
        Display();
    }

    // Keys

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var modifiers = e.KeyModifiers;
        var mac = OperatingSystem.IsMacOS();
        if (e.Key == Key.Escape && modifiers == KeyModifiers.None)
        {
            if (!_search.IsClosed)
            {
                return;
            }
            Close();
            e.Handled = true;
            return;
        }
        e.Handled = true;
        switch (e.Key)
        {
            // Bifora closes the viewer with F3, as it opened it; Total Commander's Lister finds the next match.
            case Key.F3 when modifiers == KeyModifiers.None && mac:
                Close();
                return;
            case Key.F3 when modifiers == KeyModifiers.None:
                FindAgain(backwards: false);
                return;
            case Key.F3 when modifiers == KeyModifiers.Shift && !mac:
                FindAgain(backwards: true);
                return;
            case Key.F4 when modifiers == KeyModifiers.None:
                OpenInEditor();
                return;
        }
        if (modifiers != Primary && modifiers != (Primary | KeyModifiers.Shift))
        {
            e.Handled = false;
            return;
        }
        var shift = modifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.W when !shift:
                Close();
                break;
            case Key.D1 or Key.NumPad1 when !shift:
                SetMode(Mode.Text);
                break;
            case Key.D2 or Key.NumPad2 when !shift:
                SetMode(Mode.Hex);
                break;
            case Key.D3 or Key.NumPad3 when !shift:
                SetMode(Mode.Formatted);
                break;
            case Key.F when !shift:
                _ = Find();
                break;
            case Key.G when mac:
                FindAgain(backwards: shift);
                break;
            case Key.G when !shift:
            case Key.L when !shift && mac:
                _ = GoTo();
                break;
            case Key.R when !shift:
                Reload();
                break;
            case Key.OemPlus or Key.Add:
                ChangeFontSize(1);
                break;
            case Key.OemMinus or Key.Subtract when !shift:
                ChangeFontSize(-1);
                break;
            case Key.D0 or Key.NumPad0 when !shift:
                SetPreference(s => s.ViewerFontSize = AppSettings.DefaultViewerFontSize);
                break;
            default:
                e.Handled = false;
                break;
        }
    }

    private void ChangeFontSize(double step)
    {
        var size = _workspace.Settings.ViewerFontSize + step;
        if (size < AppSettings.SmallestViewerFontSize || size > AppSettings.LargestViewerFontSize)
        {
            _dialogs.Beep();
            return;
        }
        SetPreference(s => s.ViewerFontSize = size);
    }

    private void ShowContextMenu(Control target)
    {
        var line = CurrentLine();
        var items = new List<Control>
        {
            PaneView.Item(line is null ? L("Apri nell'editor") : L("Apri nell'editor a questa riga"), OpenInEditor),
            PaneView.Item(line is null ? L("Copia percorso") : L("Copia percorso e riga"), () => _ = CopyText(line is { } l ? $"{_displayPath}:{l}" : _displayPath)),
            new Separator(),
            PaneView.Item(L("Vai alla riga…"), () => _ = GoTo()),
            PaneView.Item(L("Cerca…"), () => _ = Find()),
        };
        if (_showsText && _editor.TextArea.Selection.Length > 0)
        {
            items.Insert(0, PaneView.Item(L("Copia"), () => _ = CopyText(_editor.SelectedText)));
            items.Insert(1, new Separator());
        }
        new ContextMenu { ItemsSource = items }.Open(target);
    }

    /// <summary>
    /// The line the reader is at, from 1: where the selection is, else the
    /// first one on screen. Null in hexadecimal and laid out, whose rows are
    /// not lines of the file.
    /// </summary>
    internal int? CurrentLine()
    {
        if (_mode != Mode.Text)
        {
            return null;
        }
        if (_showsText)
        {
            if (_editor.TextArea.Selection.IsEmpty && _editor.CaretOffset == 0)
            {
                var view = _editor.TextArea.TextView;
                return view.GetDocumentLineByVisualTop(view.ScrollOffset.Y)?.LineNumber ?? 1;
            }
            return _editor.TextArea.Caret.Line;
        }
        var row = _rowsView.SelectedRow >= 0 ? _rowsView.SelectedRow : _rowsView.FirstVisibleRow;
        return row + 1;
    }

    /// <summary>F4: the file in the editor, at the line the reader is at when the editor takes one; without a line in hexadecimal and laid out.</summary>
    private void OpenInEditor() => _workspace.OpenInEditor([_path], CurrentLine());

    private async Task Find()
    {
        if (_showsText && !_showsOther)
        {
            _search.Open();
            _search.Reactivate();
            return;
        }
        if (_showsOther)
        {
            _dialogs.Beep();
            return;
        }
        var text = await _dialogs.AskText(L("Cerca"), L("Testo da cercare:"), _lastSearch, L("Cerca"));
        if (string.IsNullOrEmpty(text))
        {
            return;
        }
        _lastSearch = text;
        SearchRows(FirstSelectedOffset());
    }

    private void FindAgain(bool backwards)
    {
        if (_showsText && !_showsOther)
        {
            if (_search.IsClosed && _search.SearchPattern.Length == 0)
            {
                _ = Find();
                return;
            }
            if (backwards)
            {
                _search.FindPrevious();
            }
            else
            {
                _search.FindNext();
            }
            return;
        }
        if (backwards || _lastSearch.Length == 0)
        {
            _dialogs.Beep();
            return;
        }
        var row = _rowsView.SelectedRow;
        SearchRows(row < 0 ? 0 : OffsetOfRow(_rowsView.LastSelectedRow + 1));
    }

    private long OffsetOfRow(int row) => _rows == Rows.Hex
        ? (long)row * HexDump.BytesPerRow
        : row < _lineIndex.Starts.Count ? _lineIndex.Starts[row] : _fileSize;

    private long FirstSelectedOffset() => _rowsView.SelectedRow < 0 ? 0 : OffsetOfRow(_rowsView.SelectedRow);

    /// <summary>Looks for the text in the bytes of the file from <paramref name="start"/> on, ignoring the case of plain letters, and goes back to the top once.</summary>
    private void SearchRows(long start)
    {
        _searching?.Cancel();
        var source = new CancellationTokenSource();
        _searching = source;
        System.Text.Encoding encoding;
        try
        {
            encoding = Encoding.StringEncoding();
        }
        catch (ArgumentException)
        {
            encoding = System.Text.Encoding.UTF8;
        }
        var needle = encoding.GetBytes(_lastSearch).Select(Lower).ToArray();
        var path = _path;
        _message = L("Ricerca…");
        UpdateStatus();
        _ = Task.Run(() =>
        {
            var found = Search(needle, path, start, source.Token);
            if (found is null && start > 0 && !source.IsCancellationRequested)
            {
                found = Search(needle, path, 0, source.Token);
            }
            Dispatcher.UIThread.Post(() =>
            {
                if (source.IsCancellationRequested)
                {
                    return;
                }
                _searching = null;
                if (found is { } offset)
                {
                    _message = null;
                    _rowsView.Select(_rows == Rows.Hex ? (int)(offset / HexDump.BytesPerRow) : _lineIndex.LineContaining(offset));
                }
                else
                {
                    _message = L("«%@» non trovato", _lastSearch);
                    _dialogs.Beep();
                }
                UpdateStatus();
            });
        });
    }

    private static byte Lower(byte value) => value is >= 65 and <= 90 ? (byte)(value + 32) : value;

    internal static long? Search(byte[] needle, string path, long start, CancellationToken token)
    {
        if (needle.Length == 0)
        {
            return null;
        }
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Position = start;
            var buffer = new byte[4 << 20];
            var carry = Array.Empty<byte>();
            var at = start;
            while (!token.IsCancellationRequested)
            {
                var read = stream.Read(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    break;
                }
                var bytes = new byte[carry.Length + read];
                carry.CopyTo(bytes, 0);
                for (var index = 0; index < read; index++)
                {
                    bytes[carry.Length + index] = Lower(buffer[index]);
                }
                var found = bytes.AsSpan().IndexOf(needle);
                if (found >= 0)
                {
                    return at - carry.Length + found;
                }
                carry = bytes[Math.Max(0, bytes.Length - (needle.Length - 1))..];
                at += read;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    private async Task GoTo()
    {
        if (_mode == Mode.Hex)
        {
            var answer = await _dialogs.AskText(L("Vai all'offset"), L("Offset in esadecimale:"), "", L("Vai"));
            if (answer is null)
            {
                return;
            }
            var digits = answer.Trim().ToLowerInvariant();
            if (digits.StartsWith("0x", StringComparison.Ordinal))
            {
                digits = digits[2..];
            }
            if (!long.TryParse(digits, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var offset)
                || offset < 0 || offset >= Math.Max(1, _fileSize))
            {
                _dialogs.Beep();
                return;
            }
            _rowsView.Select((int)(offset / HexDump.BytesPerRow));
            return;
        }
        var count = _showsText ? TextLineCount : _lineIndex.LineCount;
        if (count == 0 || _showsOther)
        {
            _dialogs.Beep();
            return;
        }
        var typed = await _dialogs.AskText(L("Vai alla riga"), L("Numero della riga, da 1 a %@:", count.ToString(System.Globalization.CultureInfo.InvariantCulture)), "", L("Vai"));
        if (int.TryParse(typed?.Trim(), System.Globalization.CultureInfo.InvariantCulture, out var number) && number >= 1 && number <= count)
        {
            Reveal(number);
        }
    }

    /// <summary>Selects a line, from 1, and brings it into view; in a large file whose lines are still being found, as soon as they are.</summary>
    public void Reveal(int number)
    {
        if (_mode != Mode.Text)
        {
            return;
        }
        if (_showsText)
        {
            if (number < 1 || number > _editor.Document.LineCount)
            {
                return;
            }
            var line = _editor.Document.GetLineByNumber(number);
            _editor.Select(line.Offset, line.Length);
            _editor.TextArea.Caret.Offset = line.Offset;
            _editor.ScrollToLine(number);
            Dispatcher.UIThread.Post(() => _editor.ScrollToLine(number), DispatcherPriority.Background);
            _editor.TextArea.Focus();
        }
        else if (_indexing is not null)
        {
            _pendingLine = number;
        }
        else
        {
            _rowsView.Select(number - 1);
        }
    }

    // Window

    protected override void OnClosed(EventArgs e)
    {
        _onClose?.Invoke();
        _onClose = null;
        SetFollowing(false);
        _indexing?.Cancel();
        _searching?.Cancel();
        _generation++;
        SourceStyle.Changed -= OnStyleChanged;
        OpenViewers.Remove(this);
        if (WindowState == WindowState.Normal)
        {
            _workspace.Settings.ViewerWidth = Width;
            _workspace.Settings.ViewerHeight = Height;
            _workspace.SaveSettings();
        }
        base.OnClosed(e);
    }

    // Tests

    internal void SetModeForTests(int mode) => SetMode((Mode)mode);

    internal void FollowForTests()
    {
        _follow.IsChecked = true;
        SetFollowing(true);
    }

    internal static string Encode(string text) => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text));
}
