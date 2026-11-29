using System.Text;

namespace Trifora.Core;

/// <summary>How the bytes of a file are read as text in the viewer.</summary>
/// <remarks>Ported from Bifora's <c>TextDecoding.swift</c>, in the same order.</remarks>
public enum TextEncoding
{
    Utf8,
    Utf16LittleEndian,
    Utf16BigEndian,
    WindowsLatin1,
    MacRoman,
}

/// <summary>How the lines of a text end.</summary>
public enum LineEnding
{
    Lf,
    Crlf,
    Cr,
    Mixed,
    None,
}

public static class TextEncodings
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private static readonly Encoding Utf16LittleEndian = new UnicodeEncoding(bigEndian: false, byteOrderMark: false);
    private static readonly Encoding Utf16BigEndian = new UnicodeEncoding(bigEndian: true, byteOrderMark: false);
    // The code pages are in .NET itself, but are only reached through their provider.
    private static readonly Encoding WindowsLatin1 = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
    private static readonly Encoding MacRoman = CodePagesEncodingProvider.Instance.GetEncoding(10000)!;

    /// <summary>The .NET encoding that reads and writes these bytes.</summary>
    public static Encoding StringEncoding(this TextEncoding encoding) => encoding switch
    {
        TextEncoding.Utf16LittleEndian => Utf16LittleEndian,
        TextEncoding.Utf16BigEndian => Utf16BigEndian,
        TextEncoding.WindowsLatin1 => WindowsLatin1,
        TextEncoding.MacRoman => MacRoman,
        _ => Utf8,
    };

    /// <summary>The usual name of the encoding, the same in every language.</summary>
    public static string Name(this TextEncoding encoding) => encoding switch
    {
        TextEncoding.Utf16LittleEndian => "UTF-16 LE",
        TextEncoding.Utf16BigEndian => "UTF-16 BE",
        TextEncoding.WindowsLatin1 => "Windows Latin 1",
        TextEncoding.MacRoman => "Mac Roman",
        _ => "UTF-8",
    };

    /// <summary>
    /// True when a line ends with a single byte 10, so that lines can be
    /// found in the bytes without decoding them.
    /// </summary>
    public static bool HasSingleByteNewline(this TextEncoding encoding) =>
        encoding is not (TextEncoding.Utf16LittleEndian or TextEncoding.Utf16BigEndian);

    public static string Name(this LineEnding ending) => ending switch
    {
        LineEnding.Lf => "LF",
        LineEnding.Crlf => "CRLF",
        LineEnding.Cr => "CR",
        LineEnding.Mixed => "LF/CRLF",
        _ => "",
    };
}

/// <summary>
/// Looks at the first bytes of a file to tell text from binary data and
/// guess the encoding.
/// </summary>
/// <remarks>Ported from Bifora's <c>TextDecoding.swift</c>.</remarks>
public static class TextSniffer
{
    /// <summary>How many bytes are enough to judge.</summary>
    public const int SampleSize = 64 * 1024;

    /// <summary>The encoding announced by a byte order mark, and its length.</summary>
    public static (TextEncoding Encoding, int Length)? ByteOrderMark(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            return (TextEncoding.Utf8, 3);
        }
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            return (TextEncoding.Utf16LittleEndian, 2);
        }
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            return (TextEncoding.Utf16BigEndian, 2);
        }
        return null;
    }

    /// <summary>
    /// True for bytes that are not text: a NUL byte, or many control
    /// characters. Text in UTF-16 with its byte order mark is text.
    /// </summary>
    public static bool IsBinary(ReadOnlySpan<byte> sample)
    {
        if (ByteOrderMark(sample) is { } mark && mark.Encoding != TextEncoding.Utf8)
        {
            return false;
        }
        if (sample.IsEmpty)
        {
            return false;
        }
        var controls = 0;
        foreach (var b in sample)
        {
            if (b == 0)
            {
                return true;
            }
            // Tab, line feed, form feed, carriage return and escape (the
            // colours of a log) are at home in text.
            if (b < 0x20 && b is not (9 or 10 or 12 or 13 or 27))
            {
                controls++;
            }
        }
        return controls * 10 > sample.Length;
    }

    /// <summary>
    /// The encoding of a text: the one of its byte order mark, UTF-8 when
    /// the bytes are valid UTF-8, Windows Latin 1 otherwise. A sample taken
    /// from a longer file (<paramref name="isWholeFile"/> false) may end in
    /// half a character.
    /// </summary>
    public static TextEncoding EncodingOf(ReadOnlySpan<byte> sample, bool isWholeFile = true)
    {
        if (ByteOrderMark(sample) is { } mark)
        {
            return mark.Encoding;
        }
        return IsValidUtf8(sample, allowingCutEnd: !isWholeFile) ? TextEncoding.Utf8 : TextEncoding.WindowsLatin1;
    }

    /// <summary>
    /// Whether the bytes are UTF-8. With <paramref name="allowingCutEnd"/>, a
    /// character cut in half at the end (a sample taken from a longer file)
    /// is accepted.
    /// </summary>
    public static bool IsValidUtf8(ReadOnlySpan<byte> data, bool allowingCutEnd = false)
    {
        var index = 0;
        while (index < data.Length)
        {
            int length = data[index] switch
            {
                <= 0x7F => 1,
                >= 0xC2 and <= 0xDF => 2,
                >= 0xE0 and <= 0xEF => 3,
                >= 0xF0 and <= 0xF4 => 4,
                _ => 0,
            };
            if (length == 0)
            {
                return false;
            }
            if (index + length > data.Length)
            {
                if (!allowingCutEnd)
                {
                    return false;
                }
                foreach (var b in data[(index + 1)..])
                {
                    if ((b & 0xC0) != 0x80)
                    {
                        return false;
                    }
                }
                return true;
            }
            for (var offset = 1; offset < length; offset++)
            {
                if ((data[index + offset] & 0xC0) != 0x80)
                {
                    return false;
                }
            }
            index += length;
        }
        return true;
    }

    /// <summary>
    /// How many bytes at the start of <paramref name="data"/> make whole
    /// characters: what is left over waits for the bytes that follow.
    /// </summary>
    public static int CompletePrefixLength(ReadOnlySpan<byte> data, TextEncoding encoding)
    {
        switch (encoding)
        {
            case TextEncoding.Utf16LittleEndian or TextEncoding.Utf16BigEndian:
                return data.Length - data.Length % 2;
            case TextEncoding.WindowsLatin1 or TextEncoding.MacRoman:
                return data.Length;
        }
        var tail = data[Math.Max(0, data.Length - 4)..];
        // Back from the end to the first byte of the last character.
        for (var back = 1; back <= tail.Length; back++)
        {
            var b = tail[^back];
            if ((b & 0xC0) == 0x80)
            {
                continue;
            }
            int length = b switch
            {
                >= 0xC0 and <= 0xDF => 2,
                >= 0xE0 and <= 0xEF => 3,
                >= 0xF0 and <= 0xF7 => 4,
                _ => 1,
            };
            return length > back ? data.Length - back : data.Length;
        }
        return data.Length;
    }

    /// <summary>
    /// The bytes as text. Bytes that are not valid in the encoding become
    /// replacement characters instead of losing the whole text.
    /// </summary>
    public static string Decode(ReadOnlySpan<byte> data, TextEncoding encoding)
    {
        var body = data;
        if (ByteOrderMark(data) is { } mark && mark.Encoding == encoding)
        {
            body = data[mark.Length..];
        }
        // Windows Latin 1 gives the five bytes it leaves undefined the
        // control characters of the same number, as Windows does.
        return encoding.StringEncoding().GetString(body);
    }

    /// <summary>How the lines of a text end.</summary>
    public static LineEnding LineEndingOf(string text)
    {
        bool lf = false, crlf = false, cr = false;
        var units = text.AsSpan(0, Math.Min(text.Length, SampleSize));
        for (var index = 0; index < units.Length; index++)
        {
            if (units[index] == '\r')
            {
                if (index + 1 < units.Length && units[index + 1] == '\n')
                {
                    crlf = true;
                    index++;
                }
                else
                {
                    cr = true;
                }
            }
            else if (units[index] == '\n')
            {
                lf = true;
            }
        }
        return (lf, crlf, cr) switch
        {
            (false, false, false) => LineEnding.None,
            (true, false, false) => LineEnding.Lf,
            (false, true, false) => LineEnding.Crlf,
            (false, false, true) => LineEnding.Cr,
            _ => LineEnding.Mixed,
        };
    }
}

/// <summary>The lines of a text, without what ends them: <c>\n</c>, <c>\r\n</c> or <c>\r</c>.</summary>
public static class TextLines
{
    public static IReadOnlyList<string> Split(string text)
    {
        var lines = new List<string>();
        if (text.Length == 0)
        {
            return lines;
        }
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var c = text[index];
            if (c is not ('\n' or '\r'))
            {
                continue;
            }
            lines.Add(text[start..index]);
            if (c == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
            {
                index++;
            }
            start = index + 1;
        }
        lines.Add(text[start..]);
        // A text that ends with a newline has no empty last line.
        if (lines.Count > 1 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }
        return lines;
    }
}
