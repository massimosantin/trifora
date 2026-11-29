using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Views;

/// <summary>
/// How the viewer and the comparison show text: the font, the colours of the
/// theme for the text and its syntax, and a read-only editor set up for reading.
/// </summary>
/// <remarks>As Bifora's <c>SourceStyle</c> in <c>TextViews.swift</c>.</remarks>
public static class SourceStyle
{
    /// <summary>The palette in use, set by the main window as the appearance changes.</summary>
    public static Palette Palette { get; set; } = new(Theme.System, false, Colors.DodgerBlue);

    /// <summary>Raised when the palette or the viewer's settings change, so open viewers draw again.</summary>
    public static event Action? Changed;

    public static void NotifyChanged() => Changed?.Invoke();

    /// <summary>The family chosen in Settings → Appearance → Fonts; null for the system's fixed-width one.</summary>
    public static string? Family { get; set; }

    public static FontFamily Font => new(string.IsNullOrWhiteSpace(Family) ? MainWindow.DefaultMonospace() : Family);

    public static IBrush Brush(SyntaxKind kind) => Palette.Brush(kind switch
    {
        SyntaxKind.Comment => ThemeRole.SyntaxComment,
        SyntaxKind.String => ThemeRole.SyntaxString,
        SyntaxKind.Number => ThemeRole.SyntaxNumber,
        SyntaxKind.Keyword => ThemeRole.SyntaxKeyword,
        SyntaxKind.Preprocessor => ThemeRole.SyntaxPreprocessor,
        SyntaxKind.Tag => ThemeRole.SyntaxTag,
        SyntaxKind.Attribute => ThemeRole.SyntaxAttribute,
        SyntaxKind.Heading => ThemeRole.SyntaxHeading,
        SyntaxKind.Added => ThemeRole.SyntaxAdded,
        _ => ThemeRole.SyntaxRemoved,
    });

    public static IBrush Text => Palette.Brush(ThemeRole.ViewerText);
    public static IBrush Background => Palette.Brush(ThemeRole.ViewerBackground);

    /// <summary>The numbers beside the lines: the text's colour, fainter.</summary>
    public static IBrush Dimmed
    {
        get
        {
            var color = Palette.Color(ThemeRole.ViewerText);
            return new SolidColorBrush(Color.FromArgb(0x80, color.R, color.G, color.B)).ToImmutable();
        }
    }

    /// <summary>A read-only editor in the viewer's font and colours.</summary>
    public static TextEditor MakeEditor(AppSettings settings)
    {
        var editor = new TextEditor
        {
            IsReadOnly = true,
            Document = new TextDocument(),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        editor.Options.EnableHyperlinks = false;
        editor.Options.EnableEmailHyperlinks = false;
        editor.Options.IndentationSize = 4;
        editor.Options.AllowScrollBelowDocument = false;
        editor.Options.HighlightCurrentLine = false;
        editor.TextArea.Caret.CaretBrush = Brushes.Transparent;
        Apply(editor, settings);
        return editor;
    }

    public static void Apply(TextEditor editor, AppSettings settings)
    {
        editor.FontFamily = Font;
        editor.FontSize = settings.ViewerFontSize;
        editor.Background = Background;
        editor.Foreground = Text;
        editor.LineNumbersForeground = Dimmed;
        var accent = Palette.Accent;
        editor.TextArea.SelectionBrush = new SolidColorBrush(Color.FromArgb(0x60, accent.R, accent.G, accent.B)).ToImmutable();
        editor.TextArea.SelectionForeground = null;
        editor.TextArea.SelectionBorder = null;
    }
}

/// <summary>The colours of a text's syntax, given as tokens over the whole text.</summary>
public sealed class SyntaxColorizer : DocumentColorizingTransformer
{
    private SyntaxToken[] _tokens = [];

    public void SetTokens(IReadOnlyList<SyntaxToken> tokens) => _tokens = [.. tokens.OrderBy(t => t.Location)];

    public void Clear() => _tokens = [];

    protected override void ColorizeLine(DocumentLine line)
    {
        if (_tokens.Length == 0)
        {
            return;
        }
        var start = line.Offset;
        var end = line.EndOffset;
        // The first token that ends after the start of the line.
        int low = 0, high = _tokens.Length;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_tokens[middle].Location + _tokens[middle].Length <= start)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        for (var index = low; index < _tokens.Length && _tokens[index].Location < end; index++)
        {
            var token = _tokens[index];
            var from = Math.Max(start, token.Location);
            var to = Math.Min(end, token.Location + token.Length);
            if (to > from)
            {
                var brush = SourceStyle.Brush(token.Kind);
                ChangeLinePart(from, to, element => element.TextRunProperties.SetForegroundBrush(brush));
            }
        }
    }
}
