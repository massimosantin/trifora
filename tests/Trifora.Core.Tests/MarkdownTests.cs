namespace Trifora.Core.Tests;

/// <summary>Ported from Bifora's MarkdownTests.swift, with cases of how Foundation reads Markdown.</summary>
public class MarkdownTests
{
    private const string Document = """
        # Title

        Some **bold**, *italic*, `code` and ~~gone~~ text,
        with a [link](https://example.com).

        ## Steps

        1. First
        2. Second
           - inside

        - one
        - two

        > Quoted words

        ```swift
        let x = 1
        print(x)
        ```

        ---

        | Name | Size |
        |------|------|
        | a    | 1    |
        | b    | 2    |
        """;

    private static MarkdownBlockKind.ListItem Item(string marker, int depth) => new(marker, depth);

    [Fact]
    public void Reads_the_blocks()
    {
        var blocks = MarkdownDocument.Blocks(Document);
        Assert.Equal<MarkdownBlockKind>(
        [
            new MarkdownBlockKind.Heading(1), new MarkdownBlockKind.Paragraph(), new MarkdownBlockKind.Heading(2),
            Item("1.", 1), Item("2.", 1), Item("•", 2),
            Item("•", 1), Item("•", 1),
            new MarkdownBlockKind.Paragraph(), new MarkdownBlockKind.Code("swift"), new MarkdownBlockKind.Rule(),
            new MarkdownBlockKind.TableRow(true), new MarkdownBlockKind.TableRow(false), new MarkdownBlockKind.TableRow(false),
        ], blocks.Select(b => b.Kind));
        Assert.Equal("Title", blocks[0].Text);
        Assert.Equal("First", blocks[3].Text);
        Assert.Equal("inside", blocks[5].Text);
        Assert.Equal("Quoted words", blocks[8].Text);
        Assert.Equal(1, blocks[8].QuoteDepth);
        Assert.Equal(0, blocks[0].QuoteDepth);
        Assert.Equal("let x = 1\nprint(x)", blocks[9].Text);
        Assert.Equal("Name\tSize", blocks[11].Text);
        Assert.Equal("b\t2", blocks[13].Text);
    }

    [Fact]
    public void Keeps_how_words_are_written()
    {
        var paragraph = MarkdownDocument.Blocks(Document)[1];
        MarkdownSpan? Span(string text) => paragraph.Spans.FirstOrDefault(s => s.Text == text);
        Assert.True(Span("bold")?.Bold);
        Assert.False(Span("bold")?.Italic);
        Assert.True(Span("italic")?.Italic);
        Assert.True(Span("code")?.Code);
        Assert.True(Span("gone")?.Strikethrough);
        Assert.Equal(new Uri("https://example.com"), Span("link")?.Link);
        // The line break inside the paragraph is a space.
        Assert.Contains("text, with a link.", paragraph.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Plain_text_stays_a_paragraph()
    {
        Assert.Equal([new MarkdownBlock(new MarkdownBlockKind.Paragraph(), [new MarkdownSpan("just words")])],
            MarkdownDocument.Blocks("just words"));
        Assert.Empty(MarkdownDocument.Blocks(""));
    }

    // What follows is how Foundation's parser gives Markdown to Bifora,
    // checked on macOS against it.

    private static string Show(string source) => string.Join("\n", MarkdownDocument.Blocks(source).Select(Show));

    private static string Show(MarkdownBlock block)
    {
        var spans = block.Spans.Select(s =>
        {
            var marks = (s.Bold ? "B" : "") + (s.Italic ? "I" : "") + (s.Code ? "C" : "") + (s.Strikethrough ? "S" : "")
                + (s.Link is { } link ? "<" + link.OriginalString + ">" : "");
            return marks.Length == 0 ? s.Text : marks + ":" + s.Text;
        });
        return block.Kind.GetType().Name + (block.QuoteDepth > 0 ? $" q{block.QuoteDepth}" : "") + " [" + string.Join("|", spans) + "]";
    }

    [Theory]
    [InlineData("***", "Rule [⸻]")]
    [InlineData("3. three\n4. four", "ListItem [three]\nListItem [four]")]
    [InlineData("1) paren", "ListItem [paren]")]
    [InlineData("~~~ js extra\nx\n~~~", "Code [x]")]
    [InlineData("    indented code\n    more", "Code [indented code\nmore]")]
    [InlineData("a\\\nb  \nc", "Paragraph [a|\n|b|\n|c]")]
    [InlineData("&amp; &copy; \\* &#65; &Rarr; &bogus;", "Paragraph [& © * A ↠ &bogus;]")]
    [InlineData("***bold italic*** __b__ _i_ ~single~", "Paragraph [BI:bold italic| |B:b| |I:i| |S:single]")]
    [InlineData("> outer\n> > inner\n> back", "Paragraph q1 [outer]\nParagraph q2 [inner| |back]")]
    [InlineData("> - quoted list", "ListItem q1 [quoted list]")]
    [InlineData("- a\n    - b\n        - c", "ListItem [a]\nListItem [b]\nListItem [c]")]
    [InlineData("Setext *em*\n===", "Heading [Setext |I:em]")]
    [InlineData("## Closed heading ##", "Heading [Closed heading]")]
    [InlineData("#NoSpace", "Paragraph [#NoSpace]")]
    [InlineData("**not closed", "Paragraph [**not closed]")]
    [InlineData("foo_bar_baz", "Paragraph [foo_bar_baz]")]
    [InlineData("`` code with ` tick ``", "Paragraph [C:code with ` tick]")]
    [InlineData("- [ ] task", "ListItem [[ ] task]")]
    public void Reads_as_Foundation_does(string source, string expected)
    {
        Assert.Equal(expected, Show(source));
    }

    [Fact]
    public void Shows_HTML_as_written()
    {
        // Pieces of HTML one after the other are one block; inline HTML is a span of its own.
        Assert.Equal("Paragraph [<div>a</div>\n<div>b</div>\npara\n<div>c</div>\n]", Show("<div>a</div>\n\n<div>b</div>\npara\n<div>c</div>"));
        Assert.Equal("Paragraph [<!-- comment -->\n]\nParagraph [text]", Show("<!-- comment -->\ntext"));
        Assert.Equal("Paragraph [inline |<b>|html|</b>| here]", Show("inline <b>html</b> here"));
        Assert.Equal("ListItem [item]\nListItem [<div>x</div>\n]", Show("- item\n\n  <div>x</div>"));
    }

    [Fact]
    public void Reads_tables_as_Foundation_does()
    {
        // Empty cells are left out; extra cells too; text after a table is a row.
        Assert.Equal("TableRow [a|\t|c]\nTableRow [1|\t|2]", Show("| a | | c |\n|---|---|---|\n| 1 | 2 | |"));
        Assert.Equal("TableRow [a|\t|b]\nTableRow [1|\t|2]\nTableRow [text row]\nListItem [list]",
            Show("| a | b |\n| - | - |\n| 1 | 2 | 3 |\ntext row\n- list"));
        // The lines before the header stay a paragraph.
        Assert.Equal("Paragraph [Table:]\nTableRow [a|\t|b]", Show("Table:\n| a | b |\n| - | - |"));
        Assert.Equal("TableRow [B:x| y|\t|C:z]", Show("| **x** y | `z` |\n|-|-|"));
        Assert.Equal("TableRow [a|\t|b]\nTableRow [1|\t|2]", Show("a | b\n--|--\n1 | 2"));
    }

    [Fact]
    public void Reads_links_as_Foundation_does()
    {
        Assert.Equal("Paragraph [<https://auto.example>:https://auto.example| and |<http://www.example.com>:www.example.com| and |<mailto:a@b.co>:a@b.co]",
            Show("<https://auto.example> and www.example.com and a@b.co"));
        Assert.Equal("Paragraph [<https://x.y/p.q>:https://x.y/p.q|). and (|<http://www.z.com/a_(b)>:www.z.com/a_(b)|)]",
            Show("https://x.y/p.q). and (www.z.com/a_(b))"));
        // In the text of a link, emphasis, code and breaks do not show.
        Assert.Equal("Paragraph [<http://x>:code x a bc]", Show("[`code` x *a* b\n~~c~~](http://x)"));
        Assert.Equal("Paragraph [B:a |B<z>:x y|B: b]", Show("**a [x *y*](z) b**"));
        // References, and targets that are not addresses.
        Assert.Equal("Paragraph [para |</url>:a| |<has%20space>:b| [c]]", Show("[a]: /url\n[b]: <has space> 'tit'\npara [a] [b] [c]"));
        Assert.Equal("Paragraph [e f |<https://x/%C3%A9>:k| |<a%7Bb%7Dc>:l]", Show("[e]() [f](<>) [k](https://x/é) [l](a{b}c)"));
        Assert.Equal("Paragraph [themes]", Show("[themes]([https://github.com/x])"));
        // An image shows its description, or a placeholder.
        Assert.Equal("Paragraph [alt img| after]", Show("![*alt* img](i.png) after"));
        Assert.Equal("Paragraph [￼]", Show("![](x.png)"));
    }

    [Fact]
    public void Ends_emphasis_as_Foundation_does()
    {
        // The end of an inner emphasis ends the outer one too.
        Assert.Equal("Paragraph [I:a b| c]", Show("*a *b* c*"));
        Assert.Equal("Paragraph [I:a |BI:b|I: c]", Show("*a **b** c*"));
        Assert.Equal("Paragraph [B:a b| c]", Show("**a **b** c**"));
        Assert.Equal("Paragraph [S:a b| c]", Show("~~a ~~b~~ c~~"));
        // Next to emphasis, a tilde counts as a letter.
        Assert.Equal("Paragraph [#|I:~a#|*]", Show("#*~a#**"));
        Assert.Equal("Paragraph [#*%a#**]", Show("#*%a#**"));
    }

    [Fact]
    public void Reads_odd_text_like_cmark()
    {
        // A paragraph of references only, then a line of dashes: the dashes are text.
        Assert.Equal("Paragraph [---]", Show("[r]: /u\n---"));
        // An HTML comment may not end with "--->".
        Assert.Equal("Paragraph [a <!-- x ---> b]", Show("a <!-- x ---> b"));
        Assert.Equal("Paragraph [a |<!-->| b]", Show("a <!--> b"));
        // Once a later run of backticks is known to be the last, an opener before it gives up.
        Assert.Equal("Paragraph [a ```js| |C:c|-`c`]", Show("a ```js\n`c`-`c`"));
        // A tab that a list item half uses leaves its spaces to the code.
        Assert.Equal("ListItem [a]\nCode [ interface X {\n \tb]", Show("- a\n\n\t```ts\n\tinterface X {\n\t\tb\n\t```"));
    }

    [Fact]
    public void Survives_text_nested_beyond_reason()
    {
        var deep = new string('*', 100_000) + "a" + new string('*', 100_000);
        var blocks = MarkdownDocument.Blocks(deep);
        Assert.Contains("a", string.Concat(blocks.Select(b => b.Text)), StringComparison.Ordinal);
        var quotes = string.Concat(Enumerable.Repeat("> ", 100_000)) + "x";
        Assert.NotEmpty(MarkdownDocument.Blocks(quotes));
    }
}
