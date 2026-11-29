using System.Text;

namespace Trifora.Core.Tests;

/// <summary>Ported from the TextDecoding and LineIndex suites of Bifora's ViewerTests.swift.</summary>
public class TextDecodingTests
{
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void Tells_text_from_binary()
    {
        Assert.False(TextSniffer.IsBinary(Utf8("hello\nworld\r\n\tok \u001B[31mred\u001B[0m")));
        Assert.True(TextSniffer.IsBinary([0x50, 0x4B, 0x03, 0x04, 0x00, 0x00]));
        Assert.True(TextSniffer.IsBinary([1, 2, 3, 4, 5, 6, 65]));
        Assert.False(TextSniffer.IsBinary([]));
        // UTF-16 is full of zeros, but its byte order mark says it is text.
        Assert.False(TextSniffer.IsBinary([0xFF, 0xFE, 0x41, 0x00, 0x42, 0x00]));
    }

    [Fact]
    public void Guesses_the_encoding()
    {
        Assert.Equal(TextEncoding.Utf8, TextSniffer.EncodingOf(Utf8("plain")));
        Assert.Equal(TextEncoding.Utf8, TextSniffer.EncodingOf(Utf8("città")));
        Assert.Equal(TextEncoding.WindowsLatin1, TextSniffer.EncodingOf([0x63, 0x69, 0x74, 0x74, 0xE0]));
        Assert.Equal(TextEncoding.Utf8, TextSniffer.EncodingOf([0xEF, 0xBB, 0xBF, 0x41]));
        Assert.Equal(TextEncoding.Utf16BigEndian, TextSniffer.EncodingOf([0xFE, 0xFF, 0x00, 0x41]));
        // A sample that cuts a character in two is still UTF-8.
        var cut = Utf8("abcè")[..^1];
        Assert.Equal(TextEncoding.Utf8, TextSniffer.EncodingOf(cut, isWholeFile: false));
        Assert.Equal(TextEncoding.WindowsLatin1, TextSniffer.EncodingOf(cut));
        Assert.False(TextSniffer.IsValidUtf8(cut));
    }

    [Fact]
    public void Decodes()
    {
        Assert.Equal("AB", TextSniffer.Decode([0xEF, 0xBB, 0xBF, 0x41, 0x42], TextEncoding.Utf8));
        Assert.Equal("cafè", TextSniffer.Decode([0x63, 0x61, 0x66, 0xE8], TextEncoding.WindowsLatin1));
        Assert.Equal("A", TextSniffer.Decode([0xFF, 0xFE, 0x41, 0x00], TextEncoding.Utf16LittleEndian));
        // Bytes that are not UTF-8 do not lose the rest of the text.
        Assert.Equal("A�B", TextSniffer.Decode([0x41, 0xFF, 0x42], TextEncoding.Utf8));
        // The code pages that .NET keeps apart work on every system.
        Assert.Equal("€ café", TextSniffer.Decode([0x80, 0x20, 0x63, 0x61, 0x66, 0xE9], TextEncoding.WindowsLatin1));
        Assert.Equal("Ä•€", TextSniffer.Decode([0x80, 0xA5, 0xDB], TextEncoding.MacRoman));
        Assert.Equal("B", TextSniffer.Decode([0xFE, 0xFF, 0x00, 0x42], TextEncoding.Utf16BigEndian));
    }

    [Fact]
    public void Keeps_cut_characters_for_later()
    {
        var data = Utf8("aè"); // a, then two bytes
        Assert.Equal(3, TextSniffer.CompletePrefixLength(data, TextEncoding.Utf8));
        Assert.Equal(1, TextSniffer.CompletePrefixLength(data.AsSpan(0, data.Length - 1), TextEncoding.Utf8));
        Assert.Equal(0, TextSniffer.CompletePrefixLength(Utf8("€").AsSpan(0, 2), TextEncoding.Utf8));
        Assert.Equal(2, TextSniffer.CompletePrefixLength([1, 2, 3], TextEncoding.Utf16LittleEndian));
        Assert.Equal(0, TextSniffer.CompletePrefixLength([], TextEncoding.Utf8));
    }

    [Fact]
    public void Finds_line_endings()
    {
        Assert.Equal(LineEnding.Lf, TextSniffer.LineEndingOf("a\nb\n"));
        Assert.Equal(LineEnding.Crlf, TextSniffer.LineEndingOf("a\r\nb\r\n"));
        Assert.Equal(LineEnding.Cr, TextSniffer.LineEndingOf("a\rb"));
        Assert.Equal(LineEnding.Mixed, TextSniffer.LineEndingOf("a\nb\r\n"));
        Assert.Equal(LineEnding.None, TextSniffer.LineEndingOf("ab"));
    }

    [Fact]
    public void Splits_lines()
    {
        Assert.Equal(["a", "b", "c", "d"], TextLines.Split("a\nb\r\nc\rd"));
        Assert.Equal(["a"], TextLines.Split("a\n"));
        Assert.Equal(["a", ""], TextLines.Split("a\n\n"));
        Assert.Equal([""], TextLines.Split("\n"));
        Assert.Empty(TextLines.Split(""));
    }

    [Fact]
    public void Names_encodings_and_line_endings_as_Bifora()
    {
        Assert.Equal(["UTF-8", "UTF-16 LE", "UTF-16 BE", "Windows Latin 1", "Mac Roman"],
            Enum.GetValues<TextEncoding>().Select(e => e.Name()));
        Assert.Equal(["LF", "CRLF", "CR", "LF/CRLF", ""], Enum.GetValues<LineEnding>().Select(e => e.Name()));
        Assert.True(TextEncoding.MacRoman.HasSingleByteNewline());
        Assert.False(TextEncoding.Utf16BigEndian.HasSingleByteNewline());
    }
}

/// <summary>Ported from the LineIndex suite of Bifora's ViewerTests.swift.</summary>
public class LineIndexTests
{
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void Finds_lines_across_pieces()
    {
        var index = new LineIndex();
        index.Add(Utf8("one\ntw"));
        index.Add(Utf8("o\r\nthree"));
        Assert.Equal([0L, 4, 9], index.Starts);
        Assert.Equal(3, index.LineCount);
        Assert.Equal((0L, 3L), index.RangeOfLine(0));
        Assert.Equal((4L, 8L), index.RangeOfLine(1)); // "two\r": the \r goes when the line is shown
        Assert.Equal((9L, 14L), index.RangeOfLine(2));
        Assert.Equal(0, index.LineContaining(0));
        Assert.Equal(1, index.LineContaining(5));
        Assert.Equal(2, index.LineContaining(13));
    }

    [Fact]
    public void Counts_lines()
    {
        var ending = new LineIndex();
        ending.Add(Utf8("a\nb\n"));
        Assert.Equal(2, ending.LineCount);
        Assert.Equal(0, new LineIndex().LineCount);
        var blank = new LineIndex();
        blank.Add(Utf8("\n"));
        Assert.Equal(1, blank.LineCount);
        Assert.Equal((0L, 0L), blank.RangeOfLine(0));
    }

    [Fact]
    public void Reads_a_file()
    {
        using var box = new Sandbox();
        var line = new string('x', 99) + "\n";
        var path = box.File("big.txt", string.Concat(Enumerable.Repeat(line, 30_000))); // 3 MB, several pieces
        var index = LineIndex.Build(path);
        Assert.Equal(30_000, index.LineCount);
        Assert.Equal((2_999_900L, 2_999_999L), index.RangeOfLine(29_999));
        Assert.Equal("abc", LineIndex.LineText(Utf8("abc\r"), TextEncoding.Utf8));
    }

    [Fact]
    public void Stops_when_asked()
    {
        using var box = new Sandbox();
        var path = box.File("big.txt", new string('\n', 3 << 20));
        var pieces = 0;
        var index = LineIndex.Build(path, () => pieces++ == 1);
        // One megabyte read, then the question stops it.
        Assert.Equal(1L << 20, index.Length);
    }
}
