using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Trifora.Core;

internal static partial class MarkdownParser
{
    [GeneratedRegex(@"^`+")]
    private static partial Regex Ticks();

    [GeneratedRegex(@"^[ \t]*(?:\n[ \t]*)?")]
    private static partial Regex SpaceNewlineSpace();

    [GeneratedRegex(@"^[ \t]*(?:\n|$)")]
    private static partial Regex SpaceAtEndOfLine();

    [GeneratedRegex(@"^<(?:[^<>\n\\\x00]|\\.)*>")]
    private static partial Regex LinkDestinationBraces();

    [GeneratedRegex(@"^\[(?:[^\\\[\]]|\\.){0,1000}\]", RegexOptions.Singleline)]
    private static partial Regex LinkLabel();

    [GeneratedRegex(@"^(?:""(?:\\.|[^""\\\x00])*""|'(?:\\.|[^'\\\x00])*'|\((?:\\.|[^()\\\x00])*\))", RegexOptions.Singleline)]
    private static partial Regex LinkTitle();

    [GeneratedRegex(@"^<([a-zA-Z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*)>")]
    private static partial Regex EmailAutolink();

    [GeneratedRegex(@"^<[A-Za-z][A-Za-z0-9.+-]{1,31}:[^<>\x00-\x20]*>")]
    private static partial Regex Autolink();

    [GeneratedRegex("^(?:" + OpenTag + "|" + CloseTag + @"|<!-->|<!--->|<!---->|<!--(?:(?!-->)[\s\S])*?[^-]-->|[<][?][\s\S]*?[?][>]|<![A-Za-z]+[^>]*>|<!\[CDATA\[[\s\S]*?\]\]>)", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"^&(?:#x[a-f0-9]{1,6}|#[0-9]{1,7}|[a-z][a-z0-9]{1,31});", RegexOptions.IgnoreCase)]
    private static partial Regex EntityHere();

    /// <summary>Where plain text stops: what may begin something else.</summary>
    private static readonly SearchValues<char> Special = SearchValues.Create("\n`[]\\!<&*_~w:");

    /// <summary>The text of the blocks: emphasis, code, links and the rest.</summary>
    private sealed class InlineParser(Dictionary<string, (string Destination, string Title)> references)
    {
        private sealed class Delimiter
        {
            public char Character;
            public int Count;
            public int OriginalCount;
            public required Node Node;
            public Delimiter? Previous;
            public Delimiter? Next;
            public bool CanOpen;
            public bool CanClose;
        }

        private sealed class Bracket
        {
            public required Node Node;
            public Bracket? Previous;
            public Delimiter? PreviousDelimiter;
            public int Index;
            public bool Image;
            public bool Active = true;
            public bool BracketAfter;
        }

        private string _subject = "";
        private int _position;
        private Delimiter? _delimiters;
        private Bracket? _brackets;

        public void ProcessBlocks(Node node)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            for (var child = node.FirstChild; child is not null; child = child.Next)
            {
                if (child.Type is NodeType.Paragraph or NodeType.Heading or NodeType.TableCell)
                {
                    Parse(child);
                }
                else
                {
                    ProcessBlocks(child);
                }
            }
        }

        private void Parse(Node block)
        {
            // Only the end is trimmed: spaces at the start of a line after a
            // reference stay, as in cmark.
            _subject = block.Content.ToString().TrimEnd(' ', '\t', '\n', '\r', '\v', '\f');
            block.Content.Clear();
            _position = 0;
            _delimiters = null;
            _brackets = null;
            _scannedForBackticks = false;
            while (ParseInline(block))
            {
            }
            ProcessEmphasis(null);
            Consolidate(block);
            FindEmailAddresses(block);
        }

        private char Peek() => _position < _subject.Length ? _subject[_position] : '\0';

        private bool AtEnd => _position >= _subject.Length;

        private Match MatchHere(Regex regex)
        {
            var match = regex.Match(_subject, _position, _subject.Length - _position);
            if (match.Success)
            {
                _position += match.Length;
            }
            return match;
        }

        private static Node Text(string text) => new(NodeType.Text) { Literal = text };

        private bool ParseInline(Node block)
        {
            if (AtEnd)
            {
                return false;
            }
            var c = _subject[_position];
            var parsed = c switch
            {
                '\n' => ParseNewline(block),
                '\\' => ParseBackslash(block),
                '`' => ParseBackticks(block),
                '*' or '_' => HandleDelimiter(c, block),
                '~' => HandleDelimiter(c, block),
                '[' => ParseOpenBracket(block),
                '!' => ParseBang(block),
                ']' => ParseCloseBracket(block),
                '<' => ParseAutolink(block) || ParseHtmlTag(block),
                '&' => ParseEntity(block),
                'w' => ParseWww(block),
                ':' => ParseUrl(block),
                _ => ParseString(block),
            };
            if (!parsed)
            {
                _position++;
                block.AppendChild(Text(c.ToString()));
            }
            return true;
        }

        private bool ParseString(Node block)
        {
            var rest = _subject.AsSpan(_position);
            var end = rest.IndexOfAny(Special);
            if (end == 0)
            {
                return false;
            }
            if (end < 0)
            {
                end = rest.Length;
            }
            var text = rest[..end];
            // What ends a line goes without its spaces.
            if (end < rest.Length && rest[end] == '\n')
            {
                text = text.TrimEnd(" \t\v\f\r");
            }
            block.AppendChild(Text(text.ToString()));
            _position += end;
            return true;
        }

        private bool ParseNewline(Node block)
        {
            // Two spaces before the end of a line break it.
            var hard = _position >= 2 && _subject[_position - 1] == ' ' && _subject[_position - 2] == ' ';
            _position++;
            block.AppendChild(new Node(hard ? NodeType.LineBreak : NodeType.SoftBreak));
            while (Peek() is ' ' or '\t')
            {
                _position++;
            }
            return true;
        }

        private bool ParseBackslash(Node block)
        {
            _position++;
            if (Peek() == '\n')
            {
                _position++;
                block.AppendChild(new Node(NodeType.LineBreak));
            }
            else if (!AtEnd && IsAsciiPunctuation(Peek()))
            {
                block.AppendChild(Text(Peek().ToString()));
                _position++;
            }
            else
            {
                block.AppendChild(Text("\\"));
            }
            return true;
        }

        private bool ParseBackticks(Node block)
        {
            var ticks = MatchHere(Ticks());
            if (!ticks.Success)
            {
                return false;
            }
            var afterOpenTicks = _position;
            var end = ClosingBackticks(ticks.Length);
            if (end == 0)
            {
                // No closing backticks of the same length: they are text.
                _position = afterOpenTicks;
                block.AppendChild(Text(ticks.Value));
                return true;
            }
            var contents = _subject[afterOpenTicks..(end - ticks.Length)].Replace('\n', ' ');
            if (contents.Length > 0 && contents.AsSpan().ContainsAnyExcept(' ') && contents[0] == ' ' && contents[^1] == ' ')
            {
                contents = contents[1..^1];
            }
            block.AppendChild(new Node(NodeType.Code) { Literal = contents });
            _position = end;
            return true;
        }

        private const int MaxBackticks = 80;
        private readonly int[] _backticks = new int[MaxBackticks + 1];
        private bool _scannedForBackticks;

        /// <summary>
        /// Where the backticks that close a code span end, or 0. As in cmark,
        /// where each length of backticks was last seen is remembered, so that
        /// the text is read once: a later opener gives up when the last run of
        /// its length seen is behind it.
        /// </summary>
        private int ClosingBackticks(int length)
        {
            if (length > MaxBackticks || (_scannedForBackticks && _backticks[length] <= _position))
            {
                return 0;
            }
            var at = _position;
            while (true)
            {
                while (at < _subject.Length && _subject[at] != '`')
                {
                    at++;
                }
                if (at >= _subject.Length)
                {
                    break;
                }
                var count = 0;
                while (at < _subject.Length && _subject[at] == '`')
                {
                    at++;
                    count++;
                }
                if (count <= MaxBackticks)
                {
                    _backticks[count] = at - count;
                }
                if (count == length)
                {
                    return at;
                }
            }
            _scannedForBackticks = true;
            return 0;
        }

        /// <summary>A run of <c>*</c>, <c>_</c> or <c>~</c>, and whether it can open or close emphasis.</summary>
        private (int Count, bool CanOpen, bool CanClose)? ScanDelimiters(char c)
        {
            var start = _position;
            var count = 0;
            while (_position < _subject.Length && _subject[_position] == c)
            {
                count++;
                _position++;
            }
            if (count == 0)
            {
                return null;
            }
            // Tildes, the marks of strikethrough, are looked past when
            // judging what is on either side, as cmark-gfm does.
            var beforeAt = start - 1;
            while (beforeAt >= 0 && _subject[beforeAt] == '~' && c != '~')
            {
                beforeAt--;
            }
            var afterAt = _position;
            while (afterAt < _subject.Length && _subject[afterAt] == '~' && c != '~')
            {
                afterAt++;
            }
            var before = beforeAt < 0 ? '\n' : CodePointBefore(_subject, beforeAt + 1);
            var after = afterAt >= _subject.Length ? '\n' : CodePointAt(_subject, afterAt);
            _position = start;
            var afterIsWhitespace = IsUnicodeWhitespace(after);
            var afterIsPunctuation = IsPunctuation(after);
            var beforeIsWhitespace = IsUnicodeWhitespace(before);
            var beforeIsPunctuation = IsPunctuation(before);
            var leftFlanking = !afterIsWhitespace && (!afterIsPunctuation || beforeIsWhitespace || beforeIsPunctuation);
            var rightFlanking = !beforeIsWhitespace && (!beforeIsPunctuation || afterIsWhitespace || afterIsPunctuation);
            if (c == '_')
            {
                return (count, leftFlanking && (!rightFlanking || beforeIsPunctuation), rightFlanking && (!leftFlanking || afterIsPunctuation));
            }
            return (count, leftFlanking, rightFlanking);
        }

        private static int CodePointAt(string text, int index) =>
            char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1])
                ? char.ConvertToUtf32(text[index], text[index + 1])
                : text[index];

        private static int CodePointBefore(string text, int index) =>
            char.IsLowSurrogate(text[index - 1]) && index >= 2 && char.IsHighSurrogate(text[index - 2])
                ? char.ConvertToUtf32(text[index - 2], text[index - 1])
                : text[index - 1];

        private bool HandleDelimiter(char c, Node block)
        {
            if (ScanDelimiters(c) is not { } run)
            {
                return false;
            }
            var node = Text(_subject.Substring(_position, run.Count));
            _position += run.Count;
            block.AppendChild(node);
            // Strikethrough takes one or two tildes.
            if (c == '~' && (run.Count > 2 || !(run.CanOpen || run.CanClose)))
            {
                return true;
            }
            _delimiters = new Delimiter
            {
                Character = c,
                Count = run.Count,
                OriginalCount = run.Count,
                Node = node,
                Previous = _delimiters,
                CanOpen = run.CanOpen,
                CanClose = run.CanClose,
            };
            if (_delimiters.Previous is not null)
            {
                _delimiters.Previous.Next = _delimiters;
            }
            return true;
        }

        private void RemoveDelimiter(Delimiter delimiter)
        {
            if (delimiter.Previous is not null)
            {
                delimiter.Previous.Next = delimiter.Next;
            }
            if (delimiter.Next is null)
            {
                _delimiters = delimiter.Previous;
            }
            else
            {
                delimiter.Next.Previous = delimiter.Previous;
            }
        }

        private void ProcessEmphasis(Delimiter? stackBottom)
        {
            var openersBottom = new Dictionary<(char, int), Delimiter?>();
            var closer = _delimiters;
            while (closer is not null && closer.Previous != stackBottom)
            {
                closer = closer.Previous;
            }
            while (closer is not null)
            {
                if (!closer.CanClose)
                {
                    closer = closer.Next;
                    continue;
                }
                var bottomKey = (closer.Character, closer.OriginalCount % 3);
                openersBottom.TryGetValue(bottomKey, out var bottom);
                var opener = closer.Previous;
                var openerFound = false;
                while (opener is not null && opener != stackBottom && (bottom is null || opener != bottom))
                {
                    if (opener.CanOpen && opener.Character == closer.Character)
                    {
                        // A closer that can also open does not match an opener
                        // when their lengths add up to a multiple of three.
                        var oddMatch = (closer.CanOpen || opener.CanClose) && closer.OriginalCount % 3 != 0
                            && (opener.OriginalCount + closer.OriginalCount) % 3 == 0;
                        if (!oddMatch)
                        {
                            openerFound = true;
                            break;
                        }
                    }
                    opener = opener.Previous;
                }
                var oldCloser = closer;
                if (!openerFound)
                {
                    closer = closer.Next;
                }
                else if (closer.Character == '~')
                {
                    closer = InsertStrikethrough(opener!, closer);
                }
                else
                {
                    closer = InsertEmphasis(opener!, closer);
                }
                if (!openerFound)
                {
                    openersBottom[bottomKey] = oldCloser.Previous;
                    if (!oldCloser.CanOpen)
                    {
                        RemoveDelimiter(oldCloser);
                    }
                }
            }
            while (_delimiters is not null && _delimiters != stackBottom)
            {
                RemoveDelimiter(_delimiters);
            }
        }

        private Delimiter? InsertEmphasis(Delimiter opener, Delimiter closer)
        {
            var use = closer.Count >= 2 && opener.Count >= 2 ? 2 : 1;
            var openerNode = opener.Node;
            var closerNode = closer.Node;
            opener.Count -= use;
            closer.Count -= use;
            openerNode.Literal = openerNode.Literal[..^use];
            closerNode.Literal = closerNode.Literal[..^use];
            var emphasis = new Node(use == 1 ? NodeType.Emphasis : NodeType.Strong);
            MoveBetween(openerNode, closerNode, emphasis);
            openerNode.InsertAfter(emphasis);
            // The delimiters in between can no longer match.
            var between = closer.Previous;
            while (between is not null && between != opener)
            {
                var previous = between.Previous;
                RemoveDelimiter(between);
                between = previous;
            }
            if (opener.Count == 0)
            {
                openerNode.Unlink();
                RemoveDelimiter(opener);
            }
            if (closer.Count == 0)
            {
                closerNode.Unlink();
                var next = closer.Next;
                RemoveDelimiter(closer);
                return next;
            }
            return closer;
        }

        private Delimiter? InsertStrikethrough(Delimiter opener, Delimiter closer)
        {
            var next = closer.Next;
            // Only runs of the same length make a strikethrough.
            if (opener.Node.Literal.Length == closer.Node.Literal.Length)
            {
                var strike = opener.Node;
                strike.Type = NodeType.Strikethrough;
                strike.Literal = "";
                MoveBetween(strike, closer.Node, strike);
                closer.Node.Unlink();
            }
            var delimiter = closer;
            while (delimiter is not null && delimiter != opener)
            {
                var previous = delimiter.Previous;
                RemoveDelimiter(delimiter);
                delimiter = previous;
            }
            RemoveDelimiter(opener);
            return next;
        }

        /// <summary>Moves the nodes after <paramref name="start"/> and before <paramref name="end"/> (or to the last) into <paramref name="into"/>.</summary>
        private static void MoveBetween(Node start, Node? end, Node into)
        {
            var node = start.Next;
            while (node is not null && node != end)
            {
                var next = node.Next;
                into.AppendChild(node);
                node = next;
            }
        }

        // Links

        private void AddBracket(Node node, int index, bool image)
        {
            if (_brackets is not null)
            {
                _brackets.BracketAfter = true;
            }
            _brackets = new Bracket { Node = node, Previous = _brackets, PreviousDelimiter = _delimiters, Index = index, Image = image };
        }

        private bool ParseOpenBracket(Node block)
        {
            var start = _position;
            _position++;
            var node = Text("[");
            block.AppendChild(node);
            AddBracket(node, start, false);
            return true;
        }

        private bool ParseBang(Node block)
        {
            var start = _position;
            _position++;
            if (Peek() == '[')
            {
                _position++;
                var node = Text("![");
                block.AppendChild(node);
                AddBracket(node, start + 1, true);
            }
            else
            {
                block.AppendChild(Text("!"));
            }
            return true;
        }

        private bool ParseCloseBracket(Node block)
        {
            _position++;
            var start = _position;
            var opener = _brackets;
            if (opener is null)
            {
                block.AppendChild(Text("]"));
                return true;
            }
            if (!opener.Active)
            {
                block.AppendChild(Text("]"));
                _brackets = opener.Previous;
                return true;
            }
            var isImage = opener.Image;
            var save = _position;
            string? destination = null;
            var matched = false;
            if (Peek() == '(')
            {
                _position++;
                MatchHere(SpaceNewlineSpace());
                if (ParseLinkDestination() is { } found)
                {
                    destination = found;
                    MatchHere(SpaceNewlineSpace());
                    if (_position > 0 && IsUnicodeWhitespace(_subject[_position - 1]))
                    {
                        ParseLinkTitle();
                    }
                    MatchHere(SpaceNewlineSpace());
                    if (Peek() == ')')
                    {
                        _position++;
                        matched = true;
                    }
                }
                if (!matched)
                {
                    _position = save;
                }
            }
            if (!matched)
            {
                // A reference: [text][label], [label][] or [label].
                var beforeLabel = _position;
                var length = ParseLinkLabel();
                string? label = null;
                if (length > 2)
                {
                    label = _subject.Substring(beforeLabel, length);
                }
                else if (!opener.BracketAfter)
                {
                    label = _subject[opener.Index..start];
                }
                if (length == 0)
                {
                    _position = save;
                }
                if (label is not null && references.TryGetValue(NormalizeReference(label), out var reference))
                {
                    destination = reference.Destination;
                    matched = true;
                }
            }
            if (!matched)
            {
                _brackets = opener.Previous;
                _position = start;
                block.AppendChild(Text("]"));
                return true;
            }
            var link = new Node(isImage ? NodeType.Image : NodeType.Link) { Destination = destination ?? "" };
            MoveBetween(opener.Node, null, link);
            block.AppendChild(link);
            ProcessEmphasis(opener.PreviousDelimiter);
            _brackets = opener.Previous;
            opener.Node.Unlink();
            // No links in links: the brackets before cannot make one any more.
            if (!isImage)
            {
                for (var earlier = _brackets; earlier is not null; earlier = earlier.Previous)
                {
                    if (!earlier.Image)
                    {
                        earlier.Active = false;
                    }
                }
            }
            return true;
        }

        private int ParseLinkLabel()
        {
            var match = LinkLabel().Match(_subject, _position, _subject.Length - _position);
            if (!match.Success)
            {
                return 0;
            }
            _position += match.Length;
            return match.Length;
        }

        private string? ParseLinkTitle()
        {
            var title = MatchHere(LinkTitle());
            return title.Success ? Unescape(title.Value[1..^1]) : null;
        }

        private string? ParseLinkDestination()
        {
            var braces = MatchHere(LinkDestinationBraces());
            if (braces.Success)
            {
                return Unescape(braces.Value[1..^1]);
            }
            if (Peek() == '<')
            {
                return null;
            }
            var save = _position;
            var parentheses = 0;
            while (!AtEnd)
            {
                var c = Peek();
                if (c == '\\' && _position + 1 < _subject.Length && IsAsciiPunctuation(_subject[_position + 1]))
                {
                    _position += 2;
                }
                else if (c == '(')
                {
                    _position++;
                    parentheses++;
                }
                else if (c == ')')
                {
                    if (parentheses < 1)
                    {
                        break;
                    }
                    _position++;
                    parentheses--;
                }
                else if (c <= ' ')
                {
                    break;
                }
                else
                {
                    _position++;
                }
            }
            if (_position == save && Peek() != ')')
            {
                return null;
            }
            if (parentheses != 0)
            {
                return null;
            }
            return Unescape(_subject[save.._position]);
        }

        /// <summary>A definition such as <c>[label]: url "title"</c> at the start of the text; its length, or 0.</summary>
        public int ParseReference(string text)
        {
            _subject = text;
            _position = 0;
            var length = ParseLinkLabel();
            if (length == 0)
            {
                return 0;
            }
            var rawLabel = _subject[..length];
            if (Peek() != ':')
            {
                return 0;
            }
            _position++;
            MatchHere(SpaceNewlineSpace());
            if (ParseLinkDestination() is not { } destination)
            {
                return 0;
            }
            var beforeTitle = _position;
            MatchHere(SpaceNewlineSpace());
            var title = _position != beforeTitle ? ParseLinkTitle() : null;
            if (title is null)
            {
                _position = beforeTitle;
            }
            var atLineEnd = true;
            if (!MatchHere(SpaceAtEndOfLine()).Success)
            {
                if (title is null)
                {
                    atLineEnd = false;
                }
                else
                {
                    // The title must end its line: without it, maybe the rest is fine.
                    title = null;
                    _position = beforeTitle;
                    atLineEnd = MatchHere(SpaceAtEndOfLine()).Success;
                }
            }
            if (!atLineEnd)
            {
                return 0;
            }
            var label = NormalizeReference(rawLabel);
            if (label.Length == 0)
            {
                return 0;
            }
            references.TryAdd(label, (destination, title ?? ""));
            return _position;
        }

        private bool ParseAutolink(Node block)
        {
            if (MatchHere(EmailAutolink()) is { Success: true } email)
            {
                var address = email.Value[1..^1];
                block.AppendChild(LinkNode("mailto:" + address, address));
                return true;
            }
            if (MatchHere(Autolink()) is { Success: true } url)
            {
                var target = url.Value[1..^1];
                block.AppendChild(LinkNode(target, target));
                return true;
            }
            return false;
        }

        private static Node LinkNode(string destination, string text)
        {
            var link = new Node(NodeType.Link) { Destination = destination };
            link.AppendChild(Text(text));
            return link;
        }

        private bool ParseHtmlTag(Node block)
        {
            var tag = MatchHere(HtmlTag());
            if (!tag.Success)
            {
                return false;
            }
            block.AppendChild(new Node(NodeType.HtmlInline) { Literal = tag.Value });
            return true;
        }

        private bool ParseEntity(Node block)
        {
            var entity = MatchHere(EntityHere());
            if (!entity.Success)
            {
                return false;
            }
            block.AppendChild(Text(DecodeEntity(entity.Value)));
            return true;
        }

        // Links found in the text, as GitHub finds them

        /// <summary>Not a space and not punctuation.</summary>
        private static bool IsHostCharacter(string text, int index)
        {
            var c = CodePointAt(text, index);
            return !IsUnicodeWhitespace(c) && !IsPunctuation(c);
        }

        /// <summary>
        /// How much of <paramref name="text"/> from <paramref name="start"/> is a
        /// domain; 0 when it has an underscore in its last two parts or (unless
        /// <paramref name="allowShort"/>) no dot.
        /// </summary>
        private static int CheckDomain(string text, int start, bool allowShort)
        {
            var size = text.Length - start;
            int i, dots = 0, underscoresBefore = 0, underscores = 0;
            for (i = 1; i < size - 1; i++)
            {
                if (text[start + i] == '\\' && i < size - 2)
                {
                    i++;
                }
                var c = text[start + i];
                if (c == '_')
                {
                    underscores++;
                }
                else if (c == '.')
                {
                    underscoresBefore = underscores;
                    underscores = 0;
                    dots++;
                }
                else if (!IsHostCharacter(text, start + i) && c != '-')
                {
                    break;
                }
            }
            if (underscoresBefore > 0 || underscores > 0)
            {
                return 0;
            }
            return allowShort || dots > 0 ? i : 0;
        }

        /// <summary>The end of a link found in the text, without the punctuation that follows it.</summary>
        private static int TrimLinkEnd(string text, int start, int end)
        {
            var less = text.IndexOf('<', start, end - start);
            if (less >= 0)
            {
                end = less;
            }
            while (end > start)
            {
                var last = text[end - 1];
                if ("?!.,:*_~'\"".Contains(last, StringComparison.Ordinal))
                {
                    end--;
                }
                else if (last == ';')
                {
                    // An entity at the end, such as &amp;, is not part of it.
                    var newEnd = end - 2;
                    while (newEnd > start && char.IsAsciiLetter(text[newEnd]))
                    {
                        newEnd--;
                    }
                    end = newEnd < end - 2 && text[newEnd] == '&' ? newEnd : end - 1;
                }
                else if (last == ')')
                {
                    int opening = 0, closing = 0;
                    for (var i = start; i < end; i++)
                    {
                        if (text[i] == '(')
                        {
                            opening++;
                        }
                        else if (text[i] == ')')
                        {
                            closing++;
                        }
                    }
                    if (closing <= opening)
                    {
                        break;
                    }
                    end--;
                }
                else
                {
                    break;
                }
            }
            return end;
        }

        private int EndOfLink(int start, int from)
        {
            var end = from;
            while (end < _subject.Length && !char.IsWhiteSpace(_subject[end]) && _subject[end] != '<')
            {
                end++;
            }
            return TrimLinkEnd(_subject, start, end);
        }

        /// <summary><c>www.example.com</c>: a link to it over HTTP.</summary>
        private bool ParseWww(Node block)
        {
            if (_brackets is not null || !_subject.AsSpan(_position).StartsWith("www.", StringComparison.Ordinal))
            {
                return false;
            }
            if (_position > 0 && !"*_~(".Contains(_subject[_position - 1], StringComparison.Ordinal) && !char.IsWhiteSpace(_subject[_position - 1]))
            {
                return false;
            }
            var domain = CheckDomain(_subject, _position, allowShort: false);
            if (domain == 0)
            {
                return false;
            }
            var end = EndOfLink(_position, _position + domain);
            if (end == _position)
            {
                return false;
            }
            var text = _subject[_position..end];
            _position = end;
            block.AppendChild(LinkNode("http://" + text, text));
            return true;
        }

        /// <summary><c>https://example.com</c>, <c>http://</c> or <c>ftp://</c>, found at the colon.</summary>
        private bool ParseUrl(Node block)
        {
            if (_brackets is not null || _subject.Length - _position < 4 || !_subject.AsSpan(_position).StartsWith("://", StringComparison.Ordinal))
            {
                return false;
            }
            var rewind = 0;
            while (rewind < _position && char.IsAsciiLetter(_subject[_position - rewind - 1]))
            {
                rewind++;
            }
            var start = _position - rewind;
            var scheme = _subject[start.._position].ToLowerInvariant();
            if (scheme is not ("http" or "https" or "ftp") || !IsHostCharacter(_subject, _position + 3))
            {
                return false;
            }
            var domain = CheckDomain(_subject, _position + 3, allowShort: true);
            if (domain == 0)
            {
                return false;
            }
            var end = EndOfLink(start, _position + 3 + domain);
            if (end == start)
            {
                return false;
            }
            // The scheme was read as text: it moves into the link.
            if (!Unput(block, rewind))
            {
                return false;
            }
            var text = _subject[start..end];
            _position = end;
            block.AppendChild(LinkNode(text, text));
            return true;
        }

        /// <summary>Takes the last <paramref name="count"/> characters off the text read so far.</summary>
        private static bool Unput(Node block, int count)
        {
            var nodes = new List<Node>();
            var length = 0;
            for (var node = block.LastChild; node is { Type: NodeType.Text } && length < count; node = node.Previous)
            {
                nodes.Add(node);
                length += node.Literal.Length;
            }
            if (length < count)
            {
                return false;
            }
            foreach (var node in nodes)
            {
                var take = Math.Min(count, node.Literal.Length);
                node.Literal = node.Literal[..^take];
                count -= take;
            }
            return true;
        }

        /// <summary>Text next to text becomes one piece of text.</summary>
        private static void Consolidate(Node parent)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            var node = parent.FirstChild;
            while (node is not null)
            {
                if (node.Type == NodeType.Text && node.Next is { Type: NodeType.Text })
                {
                    var text = new StringBuilder(node.Literal);
                    while (node.Next is { Type: NodeType.Text } next)
                    {
                        text.Append(next.Literal);
                        next.Unlink();
                    }
                    node.Literal = text.ToString();
                }
                else
                {
                    Consolidate(node);
                }
                node = node.Next;
            }
        }

        /// <summary>E-mail addresses in the text, outside links, become links to write to them.</summary>
        private static void FindEmailAddresses(Node parent)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            for (var node = parent.FirstChild; node is not null; node = node.Next)
            {
                if (node.Type == NodeType.Text)
                {
                    node = SplitEmail(node);
                }
                else if (node.Type != NodeType.Link)
                {
                    FindEmailAddresses(node);
                }
            }
        }

        /// <summary>Splits a text at its first address; returns the link made, or the text.</summary>
        private static Node SplitEmail(Node node)
        {
            var text = node.Literal;
            var offset = 0;
            while (offset < text.Length)
            {
                var at = text.IndexOf('@', offset);
                if (at < 0)
                {
                    break;
                }
                var rewind = 0;
                while (rewind < at - offset)
                {
                    var c = text[at - rewind - 1];
                    if (char.IsAsciiLetterOrDigit(c) || c is '.' or '+' or '-' or '_')
                    {
                        rewind++;
                        continue;
                    }
                    break;
                }
                if (rewind == 0)
                {
                    offset = at + 1;
                    continue;
                }
                int end, dots = 0;
                var again = false;
                for (end = 1; at + end < text.Length; end++)
                {
                    var c = text[at + end];
                    if (char.IsAsciiLetterOrDigit(c))
                    {
                        continue;
                    }
                    if (c == '@')
                    {
                        again = true;
                        break;
                    }
                    if (c == '.' && at + end + 1 < text.Length && char.IsAsciiLetterOrDigit(text[at + end + 1]))
                    {
                        dots++;
                    }
                    else if (c is not ('-' or '_'))
                    {
                        break;
                    }
                }
                if (again)
                {
                    offset = at + 1;
                    continue;
                }
                if (end < 2 || dots == 0 || (!char.IsAsciiLetter(text[at + end - 1]) && text[at + end - 1] != '.'))
                {
                    offset = at + end;
                    continue;
                }
                var linkEnd = TrimLinkEnd(text, at, at + end);
                if (linkEnd == at)
                {
                    offset = at + 1;
                    continue;
                }
                var start = at - rewind;
                var address = text[start..linkEnd];
                node.Literal = text[..start];
                var link = LinkNode("mailto:" + address, address);
                node.InsertAfter(link);
                if (linkEnd < text.Length)
                {
                    var rest = Text(text[linkEnd..]);
                    link.InsertAfter(rest);
                }
                return link;
            }
            return node;
        }
    }
}
