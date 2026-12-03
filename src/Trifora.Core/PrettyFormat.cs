using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Trifora.Core;

/// <summary>A file that can be shown laid out rather than as it is written.</summary>
/// <remarks>Ported from Bifora's <c>FormattedKind</c> (<c>PrettyFormat.swift</c>).</remarks>
public enum FormattedKind
{
    Json,
    PropertyList,
    Markdown,
}

/// <summary>
/// Data shown in a form easier to read: JSON laid out one value per line,
/// property lists (binary ones too) as XML.
/// </summary>
/// <remarks>Ported from Bifora's <c>PrettyFormat.swift</c>.</remarks>
public static class PrettyFormat
{
    /// <summary>JSON as Foundation reads it: trailing commas allowed, no comments.</summary>
    private static readonly JsonDocumentOptions FoundationJson = new() { MaxDepth = 512, AllowTrailingCommas = true };

    /// <summary>
    /// The JSON laid out again, two spaces per level. Keys keep their order
    /// and values are left exactly as written. Null when the text is not
    /// JSON.
    /// </summary>
    public static string? Json(string text)
    {
        var first = text.AsSpan().TrimStart();
        if (first.IsEmpty || first[0] is not ('{' or '['))
        {
            return null;
        }
        try
        {
            using var document = JsonDocument.Parse(text, FoundationJson);
            if (!NumbersFit(document.RootElement))
            {
                return null;
            }
        }
        catch (JsonException)
        {
            return null;
        }

        var output = new StringBuilder(text.Length * 2);
        var depth = 0;
        var inString = false;
        var escaped = false;

        void Newline()
        {
            output.Append('\n');
            output.Append(' ', depth * 2);
        }

        (int Index, char Character)? NextSignificant(int index)
        {
            for (var next = index + 1; next < text.Length; next++)
            {
                if (text[next] is not (' ' or '\n' or '\r' or '\t'))
                {
                    return (next, text[next]);
                }
            }
            return null;
        }

        for (var index = 0; index < text.Length; index++)
        {
            var c = text[index];
            if (inString)
            {
                output.Append(c);
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    inString = false;
                }
                continue;
            }
            switch (c)
            {
                case '"':
                    inString = true;
                    output.Append(c);
                    break;
                case '{' or '[':
                    output.Append(c);
                    // An empty object or array stays on one line.
                    if (NextSignificant(index) is { } next && next.Character == (c == '{' ? '}' : ']'))
                    {
                        output.Append(next.Character);
                        index = next.Index;
                    }
                    else
                    {
                        depth++;
                        Newline();
                    }
                    break;
                case '}' or ']':
                    depth = Math.Max(0, depth - 1);
                    Newline();
                    output.Append(c);
                    break;
                case ',':
                    output.Append(c);
                    Newline();
                    break;
                case ':':
                    output.Append(": ");
                    break;
                case ' ' or '\n' or '\r' or '\t':
                    break;
                default:
                    output.Append(c);
                    break;
            }
        }
        return output.Append('\n').ToString();
    }

    /// <summary>Whether every number is one a double can hold, as Foundation requires.</summary>
    private static bool NumbersFit(JsonElement element)
    {
        var pending = new Stack<JsonElement>();
        pending.Push(element);
        while (pending.TryPop(out var current))
        {
            switch (current.ValueKind)
            {
                case JsonValueKind.Number when !current.TryGetDouble(out var number) || !double.IsFinite(number):
                    return false;
                case JsonValueKind.Array:
                    foreach (var item in current.EnumerateArray())
                    {
                        pending.Push(item);
                    }
                    break;
                case JsonValueKind.Object:
                    foreach (var property in current.EnumerateObject())
                    {
                        pending.Push(property.Value);
                    }
                    break;
            }
        }
        return true;
    }

    /// <summary>What a file is, by its name and the beginning of its bytes; null when it has no form of its own to show.</summary>
    public static FormattedKind? KindOf(string name, ReadOnlySpan<byte> sample)
    {
        if (IsBinaryPropertyList(sample) || name.EndsWith(".plist", StringComparison.OrdinalIgnoreCase))
        {
            return FormattedKind.PropertyList;
        }
        if (TextSniffer.IsBinary(sample))
        {
            return null;
        }
        var language = SyntaxLanguage.ForFile(name);
        if (language == SyntaxLanguage.Markdown)
        {
            return FormattedKind.Markdown;
        }
        var first = sample.TrimStart("\t\n\r "u8);
        return language == SyntaxLanguage.Json || (!first.IsEmpty && first[0] is (byte)'{' or (byte)'[') ? FormattedKind.Json : null;
    }

    /// <summary>True for the bytes of a binary property list.</summary>
    public static bool IsBinaryPropertyList(ReadOnlySpan<byte> data) => data.StartsWith("bplist"u8);

    /// <summary>
    /// A property list, binary or XML, as XML text. Null when the bytes are
    /// not a property list.
    /// </summary>
    public static string? PropertyList(ReadOnlySpan<byte> data)
    {
        // The old text format would take almost any word for a list.
        var head = Encoding.UTF8.GetString(data[..Math.Min(256, data.Length)]);
        if (!IsBinaryPropertyList(data) && !head.Contains("<plist", StringComparison.Ordinal) && !head.Contains("<?xml", StringComparison.Ordinal))
        {
            return null;
        }
        var value = IsBinaryPropertyList(data) ? PropertyLists.ReadBinary(data) : PropertyLists.ReadXml(data);
        return value is null ? null : PropertyLists.WriteXml(value);
    }
}

/// <summary>Bytes as rows of hexadecimal numbers, as in a hex editor.</summary>
/// <remarks>Ported from Bifora's <c>PrettyFormat.swift</c>.</remarks>
public static class HexDump
{
    public const int BytesPerRow = 16;

    /// <summary>How many digits the offsets need for a file of this size: eight at least.</summary>
    public static int OffsetDigits(long size) =>
        Math.Max(8, Math.Max(0, size - 1).ToString("x", CultureInfo.InvariantCulture).Length);

    /// <summary>
    /// One row: its offset, the bytes in hexadecimal (a wider gap after the
    /// eighth) and the bytes as characters, a dot for those that are not
    /// printable.
    /// </summary>
    public static (string Offset, string Hex, string Text) Row(ReadOnlySpan<byte> bytes, long offset, int offsetDigits)
    {
        var offsetText = offset.ToString("X", CultureInfo.InvariantCulture).PadLeft(offsetDigits, '0');
        var hex = new StringBuilder(BytesPerRow * 3 + 1);
        var text = new StringBuilder(BytesPerRow);
        for (var position = 0; position < BytesPerRow; position++)
        {
            if (position == 8)
            {
                hex.Append(' ');
            }
            if (position < bytes.Length)
            {
                var b = bytes[position];
                hex.Append(b.ToString("X2", CultureInfo.InvariantCulture));
                text.Append(b is >= 32 and < 127 ? (char)b : '.');
            }
            else
            {
                hex.Append("  ");
            }
            if (position < BytesPerRow - 1)
            {
                hex.Append(' ');
            }
        }
        return (offsetText, hex.ToString(), text.ToString());
    }
}
