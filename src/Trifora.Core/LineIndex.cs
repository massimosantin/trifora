namespace Trifora.Core;

/// <summary>
/// Where every line of a file starts, found in its bytes a piece at a time:
/// a file of any size can then be shown one line at a time, without
/// reading it all. Lines end with the byte 10 (<c>\n</c>), so the encoding
/// must be one where that byte is always a newline (UTF-8, the Latin ones).
/// </summary>
/// <remarks>Ported from Bifora's <c>LineIndex.swift</c>.</remarks>
public sealed class LineIndex
{
    private readonly List<long> _starts = [0];

    /// <summary>Offset of the first byte of each line. The first line starts at 0.</summary>
    public IReadOnlyList<long> Starts => _starts;

    /// <summary>How many bytes have been looked at.</summary>
    public long Length { get; private set; }

    /// <summary>Reads <paramref name="bytes"/>, which follow those read so far.</summary>
    public void Add(ReadOnlySpan<byte> bytes)
    {
        var position = 0;
        while (position < bytes.Length)
        {
            var found = bytes[position..].IndexOf((byte)10);
            if (found < 0)
            {
                break;
            }
            position += found + 1;
            _starts.Add(Length + position);
        }
        Length += bytes.Length;
    }

    /// <summary>
    /// The number of lines. A file that ends with a newline has no empty
    /// line after it; an empty file has none.
    /// </summary>
    public int LineCount
    {
        get
        {
            if (Length <= 0)
            {
                return 0;
            }
            return _starts[^1] == Length ? _starts.Count - 1 : _starts.Count;
        }
    }

    /// <summary>The bytes of a line, without the <c>\n</c> or <c>\r\n</c> that ends it.</summary>
    /// <returns>The first byte of the line and the one after its last.</returns>
    public (long Start, long End) RangeOfLine(int line)
    {
        var start = _starts[line];
        var end = line + 1 < _starts.Count ? _starts[line + 1] - 1 : Length;
        return (start, Math.Max(start, end));
    }

    /// <summary>The line a byte belongs to.</summary>
    public int LineContaining(long offset)
    {
        // The last start at or before the offset.
        int low = 0, high = _starts.Count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (_starts[middle] <= offset)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }
        return low;
    }

    /// <summary>
    /// Indexes a whole file, a megabyte at a time. <paramref name="shouldStop"/>
    /// is asked between pieces; when it says yes, what was read so far is returned.
    /// </summary>
    public static LineIndex Build(string path, Func<bool>? shouldStop = null)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
        var index = new LineIndex();
        var buffer = new byte[1 << 20];
        while (shouldStop?.Invoke() != true)
        {
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (read == 0)
            {
                break;
            }
            index.Add(buffer.AsSpan(0, read));
        }
        return index;
    }

    /// <summary>
    /// The text of a line, from its bytes: without a final <c>\r</c>, and
    /// with tabs left as they are.
    /// </summary>
    public static string LineText(ReadOnlySpan<byte> bytes, TextEncoding encoding)
    {
        var body = bytes;
        if (!body.IsEmpty && body[^1] == 13)
        {
            body = body[..^1];
        }
        return TextSniffer.Decode(body, encoding);
    }
}
