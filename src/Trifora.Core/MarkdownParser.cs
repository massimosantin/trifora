using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Trifora.Core;

/// <summary>
/// A Markdown parser: CommonMark, with GitHub's tables, strikethrough and
/// links found in the text, as Foundation reads Markdown for Bifora.
/// </summary>
/// <remarks>
/// Written for Trifora after the reference implementation of CommonMark
/// (commonmark.js) and GitHub's extensions to it (cmark-gfm): first the
/// blocks, a line at a time, then the text of each block.
/// </remarks>
internal static partial class MarkdownParser
{
    internal enum NodeType
    {
        Document, BlockQuote, List, Item, Paragraph, Heading, ThematicBreak, CodeBlock, HtmlBlock,
        Table, TableRow, TableCell,
        Text, SoftBreak, LineBreak, Code, Emphasis, Strong, Strikethrough, Link, Image, HtmlInline,
    }

    internal sealed class ListData
    {
        public bool Ordered;
        public char BulletChar;
        public int Start = 1;
        public char Delimiter;
        public int Padding;
        public int MarkerOffset;
    }

    internal sealed class Node(NodeType type)
    {
        public NodeType Type = type;
        public Node? Parent, FirstChild, LastChild, Previous, Next;
        public bool Open = true;
        /// <summary>The lines of a block, while it is read.</summary>
        public StringBuilder Content = new();
        /// <summary>The text of a code block, an HTML block or an inline node.</summary>
        public string Literal = "";
        public ListData? List;
        public int Level;
        public bool Fenced;
        public char FenceChar;
        public int FenceLength;
        public int FenceOffset;
        public string? Info;
        public int HtmlBlockType;
        public string Destination = "";
        public bool Header;
        /// <summary>A paragraph that could not become a table is not tried again.</summary>
        public bool TableVisited;
        public int Columns;

        public void AppendChild(Node child)
        {
            child.Unlink();
            child.Parent = this;
            if (LastChild is not null)
            {
                LastChild.Next = child;
                child.Previous = LastChild;
                LastChild = child;
            }
            else
            {
                FirstChild = LastChild = child;
            }
        }

        public void InsertAfter(Node sibling)
        {
            sibling.Unlink();
            sibling.Next = Next;
            if (sibling.Next is not null)
            {
                sibling.Next.Previous = sibling;
            }
            sibling.Previous = this;
            Next = sibling;
            sibling.Parent = Parent;
            if (sibling.Next is null && Parent is not null)
            {
                Parent.LastChild = sibling;
            }
        }

        public void InsertBefore(Node sibling)
        {
            sibling.Unlink();
            sibling.Previous = Previous;
            if (sibling.Previous is not null)
            {
                sibling.Previous.Next = sibling;
            }
            sibling.Next = this;
            Previous = sibling;
            sibling.Parent = Parent;
            if (sibling.Previous is null && Parent is not null)
            {
                Parent.FirstChild = sibling;
            }
        }

        public void Unlink()
        {
            if (Previous is not null)
            {
                Previous.Next = Next;
            }
            else if (Parent is not null)
            {
                Parent.FirstChild = Next;
            }
            if (Next is not null)
            {
                Next.Previous = Previous;
            }
            else if (Parent is not null)
            {
                Parent.LastChild = Previous;
            }
            Parent = Next = Previous = null;
        }
    }

    public static Node Parse(string source) => new BlockParser().Parse(source);

    // Characters

    /// <summary>ASCII punctuation, or a punctuation mark of Unicode.</summary>
    internal static bool IsPunctuation(int codePoint)
    {
        if (codePoint < 128)
        {
            return codePoint is (>= 33 and <= 47) or (>= 58 and <= 64) or (>= 91 and <= 96) or (>= 123 and <= 126);
        }
        return CharUnicodeInfo.GetUnicodeCategory(codePoint) is UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation
            or UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation
            or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.OtherPunctuation;
    }

    internal static bool IsUnicodeWhitespace(int codePoint) =>
        codePoint is 9 or 10 or 11 or 12 or 13 or 32
        || (codePoint > 127 && CharUnicodeInfo.GetUnicodeCategory(codePoint) == UnicodeCategory.SpaceSeparator);

    internal static bool IsSpaceOrTab(char c) => c is ' ' or '\t';

    internal static bool IsAsciiPunctuation(char c) => c < 128 && IsPunctuation(c);

    /// <summary>A label as references are matched: trimmed, spaces collapsed, case folded.</summary>
    internal static string NormalizeReference(string label)
    {
        var inner = label[1..^1].Trim(' ', '\t', '\r', '\n');
        return SpaceRun().Replace(inner, " ").ToLowerInvariant().ToUpperInvariant();
    }

    /// <summary>
    /// Entities, then backslash escapes, replaced by what they stand for: in
    /// this order, as cmark cleans addresses, titles and info strings.
    /// </summary>
    internal static string Unescape(string text)
    {
        if (text.Contains('&', StringComparison.Ordinal))
        {
            text = Entity().Replace(text, m => DecodeEntity(m.Value));
        }
        if (text.Contains('\\', StringComparison.Ordinal))
        {
            text = Escape().Replace(text, m => m.Value[1..]);
        }
        return text;
    }

    /// <summary>An entity such as <c>&amp;amp;</c>, <c>&amp;#65;</c> or <c>&amp;#x41;</c>; one not known stays as written.</summary>
    internal static string DecodeEntity(string entity)
    {
        if (entity.Length > 2 && entity[1] == '#')
        {
            var hex = entity[2] is 'x' or 'X';
            var digits = entity.AsSpan(hex ? 3 : 2, entity.Length - (hex ? 4 : 3));
            if (!int.TryParse(digits, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var code)
                || code == 0 || code > 0x10FFFF || code is >= 0xD800 and <= 0xDFFF)
            {
                return "\uFFFD";
            }
            return char.ConvertFromUtf32(code);
        }
        return NamedEntities.Value.TryGetValue(entity[1..^1], out var text) ? text : entity;
    }

    [GeneratedRegex(@"[ \t\r\n]+")]
    private static partial Regex SpaceRun();

    [GeneratedRegex(@"\\[!""#$%&'()*+,./:;<=>?@\[\\\]^_`{|}~-]")]
    private static partial Regex Escape();

    [GeneratedRegex(@"&(?:#[xX][a-fA-F0-9]{1,6}|#[0-9]{1,7}|[a-zA-Z][a-zA-Z0-9]{1,31});")]
    private static partial Regex Entity();

    // Patterns of the blocks

    [GeneratedRegex(@"^#{1,6}(?:[ \t]+|$)")]
    private static partial Regex AtxHeadingMarker();

    [GeneratedRegex(@"^`{3,}(?!.*`)|^~{3,}")]
    private static partial Regex CodeFence();

    [GeneratedRegex(@"^(?:`{3,}|~{3,})(?=[ \t]*$)")]
    private static partial Regex ClosingCodeFence();

    [GeneratedRegex(@"^(?:=+|-+)[ \t]*$")]
    private static partial Regex SetextHeadingLine();

    [GeneratedRegex(@"^(?:\*[ \t]*){3,}$|^(?:_[ \t]*){3,}$|^(?:-[ \t]*){3,}$")]
    private static partial Regex ThematicBreak();

    [GeneratedRegex(@"^[*+-]")]
    private static partial Regex BulletListMarker();

    [GeneratedRegex(@"^(\d{1,9})([.)])")]
    private static partial Regex OrderedListMarker();

    [GeneratedRegex(@"^[#`~*+_=<>0-9|:-]")]
    private static partial Regex MaybeSpecial();

    [GeneratedRegex(@"^[ \t]*#+[ \t]*$")]
    private static partial Regex AtxClosingOnly();

    [GeneratedRegex(@"[ \t]+#+[ \t]*$")]
    private static partial Regex AtxClosing();

    [GeneratedRegex(@"(\n *)+$")]
    private static partial Regex TrailingBlankLines();

    /// <summary>The row under the header of a table: <c>| :-- | --: |</c>.</summary>
    [GeneratedRegex(@"^\|?[ \t\v\f]*:?-+:?[ \t\v\f]*(?:\|[ \t\v\f]*:?-+:?[ \t\v\f]*)*\|?[ \t\v\f]*$")]
    private static partial Regex TableDelimiterRow();

    private const string TagName = "[A-Za-z][A-Za-z0-9-]*";
    private const string AttributeName = "[a-zA-Z_:][a-zA-Z0-9:._-]*";
    private const string AttributeValue = "(?:[^\"'=<>`\\x00-\\x20]+|'[^']*'|\"[^\"]*\")";
    private const string Attribute = "(?:\\s+" + AttributeName + "(?:\\s*=\\s*" + AttributeValue + ")?)";
    internal const string OpenTag = "<" + TagName + Attribute + "*\\s*/?>";
    internal const string CloseTag = "</" + TagName + "\\s*[>]";

    private static readonly Regex[] HtmlBlockOpen =
    [
        new("^$"),
        HtmlBlock1(),
        HtmlBlock2(),
        HtmlBlock3(),
        HtmlBlock4(),
        HtmlBlock5(),
        HtmlBlock6(),
        HtmlBlock7(),
    ];

    private static readonly Regex[] HtmlBlockClose =
    [
        new("^$"),
        HtmlBlockClose1(),
        HtmlBlockClose2(),
        HtmlBlockClose3(),
        HtmlBlockClose4(),
        HtmlBlockClose5(),
    ];

    [GeneratedRegex(@"^<(?:script|pre|textarea|style)(?:\s|>|$)", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlBlock1();

    [GeneratedRegex("^<!--")]
    private static partial Regex HtmlBlock2();

    [GeneratedRegex("^<[?]")]
    private static partial Regex HtmlBlock3();

    [GeneratedRegex("^<![A-Za-z]")]
    private static partial Regex HtmlBlock4();

    [GeneratedRegex(@"^<!\[CDATA\[")]
    private static partial Regex HtmlBlock5();

    [GeneratedRegex(@"^<[/]?(?:address|article|aside|base|basefont|blockquote|body|caption|center|col|colgroup|dd|details|dialog|dir|div|dl|dt|fieldset|figcaption|figure|footer|form|frame|frameset|h[123456]|head|header|hr|html|iframe|legend|li|link|main|menu|menuitem|nav|noframes|ol|optgroup|option|p|param|section|source|summary|table|tbody|td|tfoot|th|thead|title|tr|track|ul)(?:\s|[/]?[>]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlBlock6();

    [GeneratedRegex("^(?:" + OpenTag + "|" + CloseTag + @")\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlBlock7();

    [GeneratedRegex("</(?:script|pre|textarea|style)>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlBlockClose1();

    [GeneratedRegex("-->")]
    private static partial Regex HtmlBlockClose2();

    [GeneratedRegex(@"\?>")]
    private static partial Regex HtmlBlockClose3();

    [GeneratedRegex(">")]
    private static partial Regex HtmlBlockClose4();

    [GeneratedRegex(@"\]\]>")]
    private static partial Regex HtmlBlockClose5();

    private const int CodeIndent = 4;

    /// <summary>The blocks of a document, found a line at a time.</summary>
    private sealed partial class BlockParser
    {
        private readonly Node _document = new(NodeType.Document);
        private readonly Dictionary<string, (string Destination, string Title)> _references = new(StringComparer.Ordinal);
        private Node _tip;
        private Node _oldTip;
        private Node _lastMatchedContainer;
        private string _line = "";
        private int _offset;
        private int _column;
        private int _nextNonspace;
        private int _nextNonspaceColumn;
        private int _indent;
        private bool _indented;
        private bool _blank;
        private bool _partiallyConsumedTab;
        private bool _allClosed = true;

        public BlockParser()
        {
            _tip = _oldTip = _lastMatchedContainer = _document;
        }

        public Node Parse(string source)
        {
            // A byte order mark is not part of the text.
            if (source.StartsWith('\uFEFF'))
            {
                source = source[1..];
            }
            if (source.Contains('\0', StringComparison.Ordinal))
            {
                source = source.Replace('\0', '\uFFFD');
            }
            var lines = LineBreaks().Split(source);
            var count = lines.Length;
            // A text that ends with a newline has no empty last line.
            if (count > 0 && lines[^1].Length == 0)
            {
                count--;
            }
            for (var i = 0; i < count; i++)
            {
                IncorporateLine(lines[i]);
            }
            while (_tip != _document)
            {
                Finalize(_tip);
            }
            Finalize(_document);
            new InlineParser(_references).ProcessBlocks(_document);
            return _document;
        }

        private char Peek(int at) => at < _line.Length ? _line[at] : '\0';

        private bool HasCharAt(int at) => at < _line.Length;

        private void FindNextNonspace()
        {
            var i = _offset;
            var columns = _column;
            while (i < _line.Length)
            {
                var c = _line[i];
                if (c == ' ')
                {
                    i++;
                    columns++;
                }
                else if (c == '\t')
                {
                    i++;
                    columns += 4 - columns % 4;
                }
                else
                {
                    break;
                }
            }
            _blank = i >= _line.Length;
            _nextNonspace = i;
            _nextNonspaceColumn = columns;
            _indent = _nextNonspaceColumn - _column;
            _indented = _indent >= CodeIndent;
        }

        private void AdvanceNextNonspace()
        {
            _offset = _nextNonspace;
            _column = _nextNonspaceColumn;
            _partiallyConsumedTab = false;
        }

        private void AdvanceOffset(int count, bool columns)
        {
            while (count > 0 && _offset < _line.Length)
            {
                if (_line[_offset] == '\t')
                {
                    var charsToTab = 4 - _column % 4;
                    if (columns)
                    {
                        _partiallyConsumedTab = charsToTab > count;
                        var charsToAdvance = Math.Min(charsToTab, count);
                        _column += charsToAdvance;
                        _offset += _partiallyConsumedTab ? 0 : 1;
                        count -= charsToAdvance;
                    }
                    else
                    {
                        _partiallyConsumedTab = false;
                        _column += charsToTab;
                        _offset++;
                        count--;
                    }
                }
                else
                {
                    _partiallyConsumedTab = false;
                    _offset++;
                    _column++;
                    count--;
                }
            }
        }

        private void AddLine()
        {
            if (_partiallyConsumedTab)
            {
                _offset++;
                var charsToTab = 4 - _column % 4;
                _tip.Content.Append(' ', charsToTab);
            }
            _tip.Content.Append(_line, _offset, _line.Length - _offset).Append('\n');
        }

        private static bool CanContain(NodeType parent, NodeType child) => parent switch
        {
            NodeType.Document or NodeType.BlockQuote or NodeType.Item => child is not (NodeType.Item or NodeType.TableRow),
            NodeType.List => child == NodeType.Item,
            NodeType.Table => child == NodeType.TableRow,
            _ => false,
        };

        private static bool AcceptsLines(NodeType type) =>
            type is NodeType.Paragraph or NodeType.CodeBlock or NodeType.HtmlBlock;

        private Node AddChild(NodeType type)
        {
            while (!CanContain(_tip.Type, type))
            {
                Finalize(_tip);
            }
            var node = new Node(type);
            _tip.AppendChild(node);
            _tip = node;
            return node;
        }

        private void CloseUnmatchedBlocks()
        {
            if (_allClosed)
            {
                return;
            }
            while (_oldTip != _lastMatchedContainer)
            {
                var parent = _oldTip.Parent!;
                Finalize(_oldTip);
                _oldTip = parent;
            }
            _allClosed = true;
        }

        /// <summary>0: the line goes on in the block; 1: it does not; 2: the line is used up.</summary>
        private int Continues(Node container)
        {
            switch (container.Type)
            {
                case NodeType.Document or NodeType.List:
                    return 0;
                case NodeType.BlockQuote:
                    if (!_indented && Peek(_nextNonspace) == '>')
                    {
                        AdvanceOffset(_indent + 1, true);
                        if (IsSpaceOrTab(Peek(_offset)))
                        {
                            AdvanceOffset(1, true);
                        }
                        return 0;
                    }
                    return 1;
                case NodeType.Item:
                    if (_indent >= container.List!.MarkerOffset + container.List.Padding)
                    {
                        AdvanceOffset(container.List.MarkerOffset + container.List.Padding, true);
                    }
                    else if (_blank && container.FirstChild is not null)
                    {
                        // A blank line after an empty list item ends it.
                        AdvanceOffset(_nextNonspace - _offset, false);
                    }
                    else
                    {
                        return 1;
                    }
                    return 0;
                case NodeType.CodeBlock:
                    if (container.Fenced)
                    {
                        var match = _indent <= 3 && Peek(_nextNonspace) == container.FenceChar
                            ? ClosingCodeFence().Match(_line[_nextNonspace..])
                            : Match.Empty;
                        if (match.Success && match.Length >= container.FenceLength)
                        {
                            Finalize(container);
                            return 2;
                        }
                        // Spaces before the opening fence come off every line.
                        var i = container.FenceOffset;
                        while (i > 0 && IsSpaceOrTab(Peek(_offset)))
                        {
                            AdvanceOffset(1, true);
                            i--;
                        }
                    }
                    else if (_indent >= CodeIndent)
                    {
                        AdvanceOffset(CodeIndent, true);
                    }
                    else if (_blank)
                    {
                        AdvanceNextNonspace();
                    }
                    else
                    {
                        return 1;
                    }
                    return 0;
                case NodeType.HtmlBlock:
                    return _blank && container.HtmlBlockType is 6 or 7 ? 1 : 0;
                case NodeType.Paragraph:
                    return _blank ? 1 : 0;
                case NodeType.Table:
                    // A table goes on as long as its lines are rows.
                    return !_blank && TableRow(_line[_nextNonspace..]) is not null ? 0 : 1;
                default:
                    return 1;
            }
        }

        private void IncorporateLine(string line)
        {
            var allMatched = true;
            var container = _document;
            _oldTip = _tip;
            _offset = 0;
            _column = 0;
            _blank = false;
            _partiallyConsumedTab = false;
            _line = line;

            while (container.LastChild is { Open: true } lastChild)
            {
                container = lastChild;
                FindNextNonspace();
                var result = Continues(container);
                if (result == 2)
                {
                    return;
                }
                if (result == 1)
                {
                    allMatched = false;
                    container = container.Parent!;
                    break;
                }
            }
            _ = allMatched;

            _allClosed = container == _oldTip;
            _lastMatchedContainer = container;

            var matchedLeaf = container.Type != NodeType.Paragraph && AcceptsLines(container.Type);
            while (!matchedLeaf)
            {
                FindNextNonspace();
                // Most lines start no block: they are seen at once.
                if (!_indented && container.Type != NodeType.Table && !MaybeSpecial().IsMatch(_line.AsSpan(_nextNonspace)))
                {
                    break;
                }
                var result = StartBlock(container);
                if (result == 0)
                {
                    break;
                }
                container = _tip;
                if (result == 2)
                {
                    matchedLeaf = true;
                }
            }

            // What remains at the offset is text.
            if (!_allClosed && !_blank && _tip.Type == NodeType.Paragraph)
            {
                // A lazy line goes on with the paragraph.
                AddLine();
                return;
            }
            CloseUnmatchedBlocks();
            if (AcceptsLines(container.Type))
            {
                // A paragraph's lines lose the spaces before them; lazy ones
                // above keep them, as in cmark.
                if (container.Type == NodeType.Paragraph)
                {
                    AdvanceNextNonspace();
                }
                AddLine();
                if (container.Type == NodeType.HtmlBlock && container.HtmlBlockType is >= 1 and <= 5
                    && HtmlBlockClose[container.HtmlBlockType].IsMatch(_line.AsSpan(_offset)))
                {
                    Finalize(container);
                }
            }
            else if (_offset < _line.Length && !_blank)
            {
                AddChild(NodeType.Paragraph);
                AdvanceNextNonspace();
                AddLine();
            }
        }

        /// <summary>Tries the starts of blocks in order. 0: none; 1: a container; 2: a leaf.</summary>
        private int StartBlock(Node container)
        {
            var rest = _line.AsSpan(_nextNonspace);
            // Block quote.
            if (!_indented && Peek(_nextNonspace) == '>')
            {
                AdvanceNextNonspace();
                AdvanceOffset(1, false);
                if (IsSpaceOrTab(Peek(_offset)))
                {
                    AdvanceOffset(1, true);
                }
                CloseUnmatchedBlocks();
                AddChild(NodeType.BlockQuote);
                return 1;
            }
            // ATX heading.
            if (!_indented && AtxHeadingMarker().Match(_line[_nextNonspace..]) is { Success: true } atx)
            {
                AdvanceNextNonspace();
                AdvanceOffset(atx.Length, false);
                CloseUnmatchedBlocks();
                var heading = AddChild(NodeType.Heading);
                heading.Level = atx.Value.Trim().Length;
                var content = AtxClosing().Replace(AtxClosingOnly().Replace(_line[_offset..], ""), "");
                heading.Content.Append(content);
                AdvanceOffset(_line.Length - _offset, false);
                return 2;
            }
            // Fenced code block.
            if (!_indented && CodeFence().Match(_line[_nextNonspace..]) is { Success: true } fence)
            {
                CloseUnmatchedBlocks();
                var code = AddChild(NodeType.CodeBlock);
                code.Fenced = true;
                code.FenceLength = fence.Length;
                code.FenceChar = fence.Value[0];
                // In characters, as cmark counts it: a tab is one.
                code.FenceOffset = _nextNonspace - _offset;
                AdvanceNextNonspace();
                AdvanceOffset(fence.Length, false);
                return 2;
            }
            // HTML block.
            if (!_indented && Peek(_nextNonspace) == '<')
            {
                var text = _line[_nextNonspace..];
                for (var type = 1; type <= 7; type++)
                {
                    if (HtmlBlockOpen[type].IsMatch(text)
                        // The seventh kind cannot interrupt a paragraph, but, as in
                        // cmark, it may follow one lazily.
                        && (type < 7 || container.Type != NodeType.Paragraph))
                    {
                        CloseUnmatchedBlocks();
                        var html = AddChild(NodeType.HtmlBlock);
                        html.HtmlBlockType = type;
                        return 2;
                    }
                }
            }
            // Setext heading.
            if (!_indented && container.Type == NodeType.Paragraph && SetextHeadingLine().IsMatch(rest))
            {
                CloseUnmatchedBlocks();
                var content = ResolveReferences(container.Content.ToString());
                if (content.Length > 0)
                {
                    var heading = new Node(NodeType.Heading) { Level = rest[0] == '=' ? 1 : 2 };
                    heading.Content.Append(content);
                    container.InsertAfter(heading);
                    container.Unlink();
                    _tip = heading;
                    AdvanceOffset(_line.Length - _offset, false);
                    return 2;
                }
                // A paragraph of references only: as in cmark, no other block
                // starts here, and the line is text.
                container.Content.Clear();
                return 0;
            }
            // Thematic break.
            if (!_indented && ThematicBreak().IsMatch(rest))
            {
                CloseUnmatchedBlocks();
                AddChild(NodeType.ThematicBreak);
                AdvanceOffset(_line.Length - _offset, false);
                return 2;
            }
            // List item.
            if ((!_indented || container.Type == NodeType.List) && ParseListMarker(container) is { } data)
            {
                CloseUnmatchedBlocks();
                if (_tip.Type != NodeType.List || !ListsMatch(container.List!, data))
                {
                    var list = AddChild(NodeType.List);
                    list.List = data;
                }
                var item = AddChild(NodeType.Item);
                item.List = data;
                return 1;
            }
            // Indented code block.
            if (_indented && _tip.Type != NodeType.Paragraph && !_blank)
            {
                AdvanceOffset(CodeIndent, true);
                CloseUnmatchedBlocks();
                AddChild(NodeType.CodeBlock);
                return 2;
            }
            // Table: a paragraph whose last line is its header, then the
            // delimiter row; or a row of a table already open.
            if (!_indented && container.Type == NodeType.Paragraph && !container.TableVisited && TableDelimiterRow().IsMatch(rest))
            {
                return StartTable(container) ? 2 : 0;
            }
            if (!_indented && container.Type == NodeType.Table && !_blank && TableRow(_line[_nextNonspace..]) is { } cells)
            {
                CloseUnmatchedBlocks();
                AddRow(container, cells, header: false);
                AdvanceOffset(_line.Length - _offset, false);
                return 2;
            }
            return 0;
        }

        private static bool ListsMatch(ListData a, ListData b) =>
            a.Ordered == b.Ordered && a.Delimiter == b.Delimiter && a.BulletChar == b.BulletChar;

        private ListData? ParseListMarker(Node container)
        {
            if (_indent >= 4)
            {
                return null;
            }
            var rest = _line.AsSpan(_nextNonspace);
            var data = new ListData { MarkerOffset = _indent };
            int length;
            if (BulletListMarker().IsMatch(rest))
            {
                data.BulletChar = rest[0];
                length = 1;
            }
            else if (OrderedListMarker().Match(_line[_nextNonspace..]) is { Success: true } ordered
                     && (container.Type != NodeType.Paragraph || ordered.Groups[1].Value == "1"))
            {
                data.Ordered = true;
                data.Start = int.Parse(ordered.Groups[1].Value, CultureInfo.InvariantCulture);
                data.Delimiter = ordered.Groups[2].Value[0];
                length = ordered.Length;
            }
            else
            {
                return null;
            }
            // The marker must be followed by a space, a tab or the end of the line.
            var next = _nextNonspace + length;
            if (HasCharAt(next) && !IsSpaceOrTab(Peek(next)))
            {
                return null;
            }
            // An empty item cannot interrupt a paragraph.
            if (container.Type == NodeType.Paragraph && _line.AsSpan(next).TrimStart(" \t").IsEmpty)
            {
                return null;
            }
            AdvanceNextNonspace();
            AdvanceOffset(length, true);
            var spacesStartColumn = _column;
            var spacesStartOffset = _offset;
            do
            {
                AdvanceOffset(1, true);
            }
            while (_column - spacesStartColumn < 5 && IsSpaceOrTab(Peek(_offset)));
            var blankItem = !HasCharAt(_offset);
            var spacesAfterMarker = _column - spacesStartColumn;
            if (spacesAfterMarker >= 5 || spacesAfterMarker < 1 || blankItem)
            {
                data.Padding = length + 1;
                _column = spacesStartColumn;
                _offset = spacesStartOffset;
                if (IsSpaceOrTab(Peek(_offset)))
                {
                    AdvanceOffset(1, true);
                }
            }
            else
            {
                data.Padding = length + spacesAfterMarker;
            }
            return data;
        }

        private bool StartTable(Node paragraph)
        {
            var delimiter = TableRow(_line[_nextNonspace..]);
            var content = paragraph.Content.ToString();
            var lines = content.TrimEnd('\n').Split('\n');
            var header = TableRow(lines[^1]);
            if (delimiter is null || header is null || header.Count != delimiter.Count)
            {
                paragraph.TableVisited = true;
                return false;
            }
            CloseUnmatchedBlocks();
            var table = new Node(NodeType.Table) { Columns = header.Count };
            paragraph.InsertAfter(table);
            paragraph.Unlink();
            if (lines.Length > 1)
            {
                // The lines before the header stay a paragraph, as cmark-gfm
                // makes it: without looking for references in it.
                var before = new Node(NodeType.Paragraph) { Open = false };
                before.Content.Append(string.Join('\n', lines[..^1]).Replace("\\|", "|", StringComparison.Ordinal).Trim());
                table.InsertBefore(before);
            }
            _tip = table;
            AddRow(table, header, header: true);
            _tip = table;
            AdvanceOffset(_line.Length - _offset, false);
            return true;
        }

        private void AddRow(Node table, List<string> cells, bool header)
        {
            var row = new Node(NodeType.TableRow) { Header = header, Open = false };
            // Cells past the header's are left out; missing ones are empty.
            for (var i = 0; i < table.Columns; i++)
            {
                var cell = new Node(NodeType.TableCell) { Open = false };
                cell.Content.Append(i < cells.Count ? cells[i] : "");
                row.AppendChild(cell);
            }
            table.AppendChild(row);
            _tip = table;
        }

        /// <summary>
        /// The cells of a row of a table, trimmed and with <c>\|</c> made <c>|</c>;
        /// null when the line has none.
        /// </summary>
        internal static List<string>? TableRow(string line)
        {
            var cells = new List<string>();
            var offset = 0;
            var length = line.Length;
            // The leading pipe, if any.
            offset += CellEnd(line, offset);
            var expectMoreCells = true;
            while (offset < length && expectMoreCells)
            {
                var cellLength = CellLength(line, offset);
                var pipeLength = CellEnd(line, offset + cellLength);
                if (cellLength > 0 || pipeLength > 0)
                {
                    cells.Add(line.Substring(offset, cellLength).Replace("\\|", "|", StringComparison.Ordinal).Trim(' ', '\t', '\v', '\f', '\r', '\n'));
                }
                offset += cellLength + pipeLength;
                if (pipeLength > 0)
                {
                    continue;
                }
                // The last cell: only spaces may follow.
                while (offset < length && line[offset] is ' ' or '\t' or '\v' or '\f' or '\r')
                {
                    offset++;
                }
                expectMoreCells = false;
            }
            return offset != length || cells.Count == 0 ? null : cells;
        }

        private static int CellLength(string line, int offset)
        {
            var i = offset;
            while (i < line.Length && line[i] is not ('|' or '\r' or '\n'))
            {
                i += line[i] == '\\' && i + 1 < line.Length && line[i + 1] == '|' ? 2 : 1;
            }
            return i - offset;
        }

        private static int CellEnd(string line, int offset)
        {
            if (offset >= line.Length || line[offset] != '|')
            {
                return 0;
            }
            var i = offset + 1;
            while (i < line.Length && line[i] is ' ' or '\t' or '\v' or '\f')
            {
                i++;
            }
            return i - offset;
        }

        /// <summary>Takes the definitions of references off the start of a paragraph.</summary>
        private string ResolveReferences(string content)
        {
            while (content.Length > 0 && content[0] == '[')
            {
                var used = new InlineParser(_references).ParseReference(content);
                if (used == 0)
                {
                    break;
                }
                content = content[used..];
            }
            return content;
        }

        private void Finalize(Node block)
        {
            var above = block.Parent;
            block.Open = false;
            switch (block.Type)
            {
                case NodeType.Paragraph:
                {
                    var original = block.Content.ToString();
                    var content = ResolveReferences(original);
                    if (content.Length != original.Length)
                    {
                        block.Content.Clear().Append(content);
                        if (string.IsNullOrWhiteSpace(content))
                        {
                            block.Unlink();
                        }
                    }
                    break;
                }
                case NodeType.CodeBlock:
                    if (block.Fenced)
                    {
                        // The first line is the info string.
                        var content = block.Content.ToString();
                        var newline = content.IndexOf('\n', StringComparison.Ordinal);
                        var first = newline < 0 ? content : content[..newline];
                        block.Info = Unescape(first.Trim(' ', '\t', '\n'));
                        block.Literal = newline < 0 ? "" : content[(newline + 1)..];
                    }
                    else
                    {
                        block.Literal = TrailingBlankLines().Replace(block.Content.ToString(), "\n");
                    }
                    break;
                case NodeType.HtmlBlock:
                    block.Literal = block.Content.ToString();
                    break;
            }
            _tip = above ?? _document;
        }

        [GeneratedRegex(@"\r\n|\n|\r")]
        private static partial Regex LineBreaks();
    }
}
