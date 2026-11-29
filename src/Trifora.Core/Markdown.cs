using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Trifora.Core;

/// <summary>A piece of the text of a Markdown block, with how it is written.</summary>
/// <remarks>Ported from Bifora's <c>Markdown.swift</c>.</remarks>
public sealed record MarkdownSpan(
    string Text,
    bool Bold = false,
    bool Italic = false,
    bool Code = false,
    bool Strikethrough = false,
    Uri? Link = null);

/// <summary>What a Markdown block is.</summary>
public abstract record MarkdownBlockKind
{
    public sealed record Paragraph() : MarkdownBlockKind;

    public sealed record Heading(int Level) : MarkdownBlockKind;

    /// <summary><paramref name="Marker"/> is "•" or "3.", <paramref name="Depth"/> 1 for a list at the top.</summary>
    public sealed record ListItem(string Marker, int Depth) : MarkdownBlockKind;

    public sealed record Code(string? Language) : MarkdownBlockKind;

    public sealed record Rule() : MarkdownBlockKind;

    /// <summary>One row of a table: its cells, in order.</summary>
    public sealed record TableRow(bool Header) : MarkdownBlockKind;
}

/// <summary>A block of a Markdown document, as the viewer lays it out.</summary>
/// <param name="Kind">What the block is.</param>
/// <param name="Spans">Its text. For a table row, the cells are separated by a span holding a tab.</param>
/// <param name="QuoteDepth">How many quotes the block is in.</param>
public sealed record MarkdownBlock(MarkdownBlockKind Kind, IReadOnlyList<MarkdownSpan> Spans, int QuoteDepth = 0)
{
    public string Text => string.Concat(Spans.Select(s => s.Text));

    public bool Equals(MarkdownBlock? other) =>
        other is not null && Kind == other.Kind && QuoteDepth == other.QuoteDepth && Spans.SequenceEqual(other.Spans);

    public override int GetHashCode() => HashCode.Combine(Kind, QuoteDepth, Spans.Count);
}

/// <summary>Markdown (CommonMark with GitHub's tables, strikethrough and links) turned into blocks.</summary>
/// <remarks>
/// Ported from Bifora's <c>Markdown.swift</c>. Bifora reads Markdown with
/// Foundation's parser, which .NET does not have: <see cref="MarkdownParser"/>
/// follows the same specification, and the blocks come out as Foundation
/// gives them to Bifora (a rule holds "⸻", HTML stays as written, empty
/// table cells are left out).
/// </remarks>
public static class MarkdownDocument
{
    /// <summary>What Foundation puts in a thematic break.</summary>
    private const string RuleText = "⸻";

    public static IReadOnlyList<MarkdownBlock> Blocks(string source)
    {
        try
        {
            var output = new Output();
            Emit(MarkdownParser.Parse(source), new Context(0, 0, null), output);
            return output.Blocks;
        }
        catch (InsufficientExecutionStackException)
        {
            // Nested beyond reason: the text as it is, as Bifora shows what
            // Foundation cannot read.
            return [new MarkdownBlock(new MarkdownBlockKind.Paragraph(), [new MarkdownSpan(source)])];
        }
    }

    /// <summary>Where a block is: in how many quotes and lists, and in which list item.</summary>
    private sealed record Context(int QuoteDepth, int ListDepth, MarkdownBlockKind.ListItem? Item);

    private sealed class Output
    {
        public List<MarkdownBlock> Blocks { get; } = [];

        /// <summary>The container of the HTML that ended the blocks so far, if HTML did.</summary>
        public MarkdownParser.Node? HtmlParent { get; set; }

        /// <summary>A block without text is not shown at all.</summary>
        public void Add(MarkdownBlockKind kind, List<MarkdownSpan> spans, Context context)
        {
            if (spans.Exists(s => s.Text.Length > 0))
            {
                Blocks.Add(new MarkdownBlock(kind, spans, context.QuoteDepth));
                HtmlParent = null;
            }
        }
    }

    private static void Emit(MarkdownParser.Node node, Context context, Output output)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (node.Type)
        {
            case MarkdownParser.NodeType.Document:
                EmitChildren(node, context, output);
                break;
            case MarkdownParser.NodeType.BlockQuote:
                EmitChildren(node, context with { QuoteDepth = context.QuoteDepth + 1 }, output);
                break;
            case MarkdownParser.NodeType.List:
            {
                var ordinal = node.List!.Start;
                for (var item = node.FirstChild; item is not null; item = item.Next, ordinal++)
                {
                    // The list the item is in decides its marker; lists inside
                    // lists make it deeper.
                    var marker = node.List.Ordered ? $"{ordinal}." : "•";
                    var depth = context.ListDepth + 1;
                    EmitChildren(item, context with { ListDepth = depth, Item = new MarkdownBlockKind.ListItem(marker, depth) }, output);
                }
                break;
            }
            case MarkdownParser.NodeType.Paragraph:
                output.Add(context.Item ?? (MarkdownBlockKind)new MarkdownBlockKind.Paragraph(), Spans(node), context);
                break;
            case MarkdownParser.NodeType.HtmlBlock:
                // HTML shows as written. Pieces of HTML in the same container
                // with nothing shown between them are a single block, as
                // Foundation gives them.
                if (output.HtmlParent is not null && output.HtmlParent == node.Parent)
                {
                    var last = output.Blocks[^1];
                    output.Blocks[^1] = last with { Spans = [new MarkdownSpan(last.Text + node.Literal)] };
                    break;
                }
                output.Add(context.Item ?? (MarkdownBlockKind)new MarkdownBlockKind.Paragraph(), [new MarkdownSpan(node.Literal)], context);
                output.HtmlParent = node.Literal.Length > 0 ? node.Parent : output.HtmlParent;
                break;
            case MarkdownParser.NodeType.Heading:
                output.Add(new MarkdownBlockKind.Heading(node.Level), Spans(node), context);
                break;
            case MarkdownParser.NodeType.ThematicBreak:
                output.Add(new MarkdownBlockKind.Rule(), [new MarkdownSpan(RuleText)], context);
                break;
            case MarkdownParser.NodeType.CodeBlock:
            {
                if (node.Literal.Length == 0)
                {
                    break;
                }
                // A code block ends with its own line break.
                var text = node.Literal.EndsWith('\n') ? node.Literal[..^1] : node.Literal;
                var language = string.IsNullOrEmpty(node.Info) ? null : node.Info;
                output.Blocks.Add(new MarkdownBlock(new MarkdownBlockKind.Code(language), [new MarkdownSpan(text)], context.QuoteDepth));
                output.HtmlParent = null;
                break;
            }
            case MarkdownParser.NodeType.Table:
                for (var row = node.FirstChild; row is not null; row = row.Next)
                {
                    // Each cell has its spans; an empty one has none and is left out.
                    var spans = new List<MarkdownSpan>();
                    for (var cell = row.FirstChild; cell is not null; cell = cell.Next)
                    {
                        var cellSpans = Spans(cell);
                        if (cellSpans.Count == 0)
                        {
                            continue;
                        }
                        if (spans.Count > 0)
                        {
                            spans.Add(new MarkdownSpan("\t"));
                        }
                        spans.AddRange(cellSpans);
                    }
                    output.Add(new MarkdownBlockKind.TableRow(row.Header), spans, context);
                }
                break;
        }
    }

    private static void EmitChildren(MarkdownParser.Node node, Context context, Output output)
    {
        for (var child = node.FirstChild; child is not null; child = child.Next)
        {
            Emit(child, context, output);
        }
    }

    /// <summary>How a piece of text is written; pieces written alike go together.</summary>
    private enum Piece { Text, SoftBreak, LineBreak, Html, Image }

    /// <summary>
    /// How the text is written at the point reached. As in Foundation, the
    /// end of an emphasis ends it for the rest of the text even inside another
    /// one (<c>*a *b* c*</c> leaves <c>c</c> upright), and in the text of a link
    /// or image emphasis, code and line breaks do not show.
    /// </summary>
    private sealed class Style
    {
        public bool Bold;
        public bool Italic;
        public bool Strikethrough;
        public Uri? Link;
        public bool InLink;
        public bool InImage;

        public bool Formatted => !InLink && !InImage;

        public MarkdownSpan Span(string text, bool code = false) => new(text, Bold, Italic, code && Formatted, Strikethrough, Link);
    }

    /// <summary>What Foundation shows for an image without a description.</summary>
    private const string ObjectReplacement = "\uFFFC";

    /// <summary>The spans of the inline content of a block.</summary>
    private static List<MarkdownSpan> Spans(MarkdownParser.Node block)
    {
        var pieces = new List<(MarkdownSpan Span, Piece Piece)>();
        Collect(block, new Style(), pieces);
        var spans = new List<MarkdownSpan>(pieces.Count);
        Piece? last = null;
        foreach (var (span, piece) in pieces)
        {
            if (span.Text.Length == 0)
            {
                continue;
            }
            if (last == piece && spans[^1] is var previous && previous with { Text = span.Text } == span)
            {
                // Breaks one after the other are one break.
                if (piece is not (Piece.SoftBreak or Piece.LineBreak))
                {
                    spans[^1] = previous with { Text = previous.Text + span.Text };
                }
            }
            else
            {
                spans.Add(span);
            }
            last = piece;
        }
        return spans;
    }

    private static void Collect(MarkdownParser.Node parent, Style style, List<(MarkdownSpan, Piece)> pieces)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        for (var node = parent.FirstChild; node is not null; node = node.Next)
        {
            var text = style.InImage ? Piece.Image : Piece.Text;
            switch (node.Type)
            {
                case MarkdownParser.NodeType.Text:
                    pieces.Add((style.Span(node.Literal), text));
                    break;
                case MarkdownParser.NodeType.Code:
                    pieces.Add((style.Span(node.Literal, code: true), text));
                    break;
                case MarkdownParser.NodeType.SoftBreak when style.Formatted:
                    pieces.Add((style.Span(" "), Piece.SoftBreak));
                    break;
                case MarkdownParser.NodeType.LineBreak when style.Formatted:
                    pieces.Add((style.Span("\n"), Piece.LineBreak));
                    break;
                case MarkdownParser.NodeType.HtmlInline:
                    pieces.Add((style.Span(node.Literal), style.Formatted ? Piece.Html : text));
                    break;
                case MarkdownParser.NodeType.Emphasis when style.Formatted:
                    style.Italic = true;
                    Collect(node, style, pieces);
                    style.Italic = false;
                    break;
                case MarkdownParser.NodeType.Strong when style.Formatted:
                    style.Bold = true;
                    Collect(node, style, pieces);
                    style.Bold = false;
                    break;
                case MarkdownParser.NodeType.Strikethrough when style.Formatted:
                    style.Strikethrough = true;
                    Collect(node, style, pieces);
                    style.Strikethrough = false;
                    break;
                case MarkdownParser.NodeType.Emphasis or MarkdownParser.NodeType.Strong or MarkdownParser.NodeType.Strikethrough:
                    Collect(node, style, pieces);
                    break;
                case MarkdownParser.NodeType.Link when style.InLink:
                    // An address written in the text of a link takes the link's.
                    Collect(node, style, pieces);
                    break;
                case MarkdownParser.NodeType.Link:
                    style.Link = LinkTarget(node.Destination);
                    style.InLink = true;
                    Collect(node, style, pieces);
                    style.Link = null;
                    style.InLink = false;
                    break;
                case MarkdownParser.NodeType.Image:
                {
                    // An image shows its description.
                    var count = pieces.Count;
                    var inImage = style.InImage;
                    style.InImage = true;
                    Collect(node, style, pieces);
                    style.InImage = inImage;
                    if (!style.InLink && !pieces.Skip(count).Any(p => p.Item1.Text.Length > 0))
                    {
                        pieces.Add((style.Span(ObjectReplacement), Piece.Image));
                    }
                    break;
                }
            }
        }
    }

    /// <summary>
    /// The address of a link, as Foundation's <c>URL(string:)</c> makes it:
    /// characters not allowed in an address are percent-encoded, and a
    /// target that is not an address (empty, or a colon in the first part of
    /// a relative one) makes no link.
    /// </summary>
    internal static Uri? LinkTarget(string destination)
    {
        if (destination.Length == 0)
        {
            return null;
        }
        var scheme = SchemeLength(destination);
        var encoded = new StringBuilder(destination.Length);
        var authorityEnd = -1;
        if (scheme > 0 && destination.AsSpan(scheme).StartsWith("//"))
        {
            var end = destination.AsSpan(scheme + 2).IndexOfAny("/?#");
            authorityEnd = end < 0 ? destination.Length : scheme + 2 + end;
        }
        var inFragment = false;
        var index = 0;
        Span<byte> bytes = stackalloc byte[4];
        foreach (var rune in destination.EnumerateRunes())
        {
            var value = rune.Value;
            var valid = value is > 0x20 and < 0x7F && !"\"<>\\^`{|}".Contains((char)value, StringComparison.Ordinal);
            // Square brackets belong to the host (an IPv6 address) only.
            if (value is '[' or ']' && index >= authorityEnd)
            {
                valid = false;
            }
            if (value == '%' && !(index + 2 < destination.Length && char.IsAsciiHexDigit(destination[index + 1]) && char.IsAsciiHexDigit(destination[index + 2])))
            {
                valid = false;
            }
            if (value == '#')
            {
                valid = !inFragment;
                inFragment = true;
            }
            if (valid)
            {
                encoded.Append((char)value);
            }
            else
            {
                var length = rune.EncodeToUtf8(bytes);
                foreach (var b in bytes[..length])
                {
                    encoded.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
                }
            }
            index += rune.Utf16SequenceLength;
        }
        var text = encoded.ToString();
        if (scheme > 0)
        {
            return Uri.TryCreate(text, UriKind.Absolute, out var absolute) ? absolute : null;
        }
        var firstPart = text.AsSpan(0, text.AsSpan().IndexOfAny("/?#") is var stop and >= 0 ? stop : text.Length);
        if (firstPart.Contains(':'))
        {
            return null;
        }
        return Uri.TryCreate(text, UriKind.Relative, out var relative) ? relative : null;
    }

    /// <summary>The length of the scheme and its colon (<c>https:</c>), or 0.</summary>
    private static int SchemeLength(string address)
    {
        if (address.Length == 0 || !char.IsAsciiLetter(address[0]))
        {
            return 0;
        }
        for (var i = 1; i < address.Length; i++)
        {
            var c = address[i];
            if (c == ':')
            {
                return i + 1;
            }
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.'))
            {
                return 0;
            }
        }
        return 0;
    }
}
