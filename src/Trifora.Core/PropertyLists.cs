using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Trifora.Core;

/// <summary>
/// Apple's property lists, read from their binary or XML form and written
/// as XML exactly as macOS writes them: what Bifora gets from Foundation's
/// <c>PropertyListSerialization</c>, which .NET does not have.
/// </summary>
/// <remarks>
/// Values are strings, <see cref="long"/> or <see cref="ulong"/>, doubles,
/// booleans, <see cref="Date"/>, byte arrays, lists, dictionaries (as lists of
/// pairs) and <see cref="Uid"/>.
/// </remarks>
internal static partial class PropertyLists
{
    /// <summary>A reference in a keyed archive, written as a dictionary with the key <c>CF$UID</c>.</summary>
    internal readonly record struct Uid(ulong Value);

    /// <summary>
    /// A date, as seconds since 1 January 2001 in UTC: dates such as the
    /// year 0 that macOS writes for "long ago" do not fit a <see cref="DateTime"/>.
    /// </summary>
    internal readonly record struct Date(double Seconds);

    /// <summary>1 January 2001, in days since 1 January 1970.</summary>
    private const long ReferenceDay = 11323;
    private const int MaxDepth = 512;

    // Binary

    /// <summary>The value of a binary property list (<c>bplist00</c>); null when the bytes are not one.</summary>
    public static object? ReadBinary(ReadOnlySpan<byte> data)
    {
        try
        {
            return new BinaryReader(data.ToArray()).Read();
        }
        catch (Exception e) when (e is FormatException or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    private sealed class BinaryReader(byte[] data)
    {
        private long[] _offsets = [];
        private int _referenceSize;
        private readonly HashSet<long> _open = [];

        public object Read()
        {
            if (data.Length < 8 + 32 || !data.AsSpan().StartsWith("bplist0"u8))
            {
                throw new FormatException();
            }
            var trailer = data.AsSpan(data.Length - 32);
            var offsetSize = trailer[6];
            _referenceSize = trailer[7];
            var count = BinaryPrimitives.ReadUInt64BigEndian(trailer[8..]);
            var top = BinaryPrimitives.ReadUInt64BigEndian(trailer[16..]);
            var table = BinaryPrimitives.ReadUInt64BigEndian(trailer[24..]);
            if (offsetSize is < 1 or > 8 || _referenceSize is < 1 or > 8 || count == 0 || top >= count
                || table < 8 || table >= (ulong)(data.Length - 32) || count > (ulong)(data.Length - 32 - (long)table) / offsetSize)
            {
                throw new FormatException();
            }
            _offsets = new long[count];
            for (var i = 0; i < _offsets.Length; i++)
            {
                var offset = Unsigned((long)table + (long)i * offsetSize, offsetSize);
                if (offset < 8 || offset >= (ulong)table)
                {
                    throw new FormatException();
                }
                _offsets[i] = (long)offset;
            }
            return Object((long)top, 0);
        }

        private ulong Unsigned(long at, int size)
        {
            ulong value = 0;
            for (var i = 0; i < size; i++)
            {
                value = (value << 8) | data[checked((int)(at + i))];
            }
            return value;
        }

        /// <summary>The length in the low nibble of a marker, or in the integer that follows it.</summary>
        private (long Length, long Start) Length(long at)
        {
            var nibble = data[at] & 0x0F;
            if (nibble != 0x0F)
            {
                return (nibble, at + 1);
            }
            var marker = data[at + 1];
            if ((marker & 0xF0) != 0x10 || (marker & 0x0F) > 3)
            {
                throw new FormatException();
            }
            var size = 1 << (marker & 0x0F);
            var length = Unsigned(at + 2, size);
            if (length > int.MaxValue)
            {
                throw new FormatException();
            }
            return ((long)length, at + 2 + size);
        }

        private byte[] Bytes(long start, long count)
        {
            if (start + count > data.Length - 32)
            {
                throw new FormatException();
            }
            return data.AsSpan(checked((int)start), checked((int)count)).ToArray();
        }

        private object Object(long reference, int depth)
        {
            if (reference < 0 || reference >= _offsets.Length || depth > MaxDepth)
            {
                throw new FormatException();
            }
            var at = _offsets[reference];
            var marker = data[at];
            switch (marker >> 4)
            {
                case 0x0:
                    return marker switch
                    {
                        0x08 => false,
                        0x09 => true,
                        _ => throw new FormatException(),
                    };
                case 0x1:
                    return Integer(at, marker & 0x0F);
                case 0x2:
                    return (marker & 0x0F) switch
                    {
                        2 => (double)BinaryPrimitives.ReadSingleBigEndian(Bytes(at + 1, 4)),
                        3 => BinaryPrimitives.ReadDoubleBigEndian(Bytes(at + 1, 8)),
                        _ => throw new FormatException(),
                    };
                case 0x3:
                    if (marker != 0x33)
                    {
                        throw new FormatException();
                    }
                    return CheckedDate(BinaryPrimitives.ReadDoubleBigEndian(Bytes(at + 1, 8)));
                case 0x4:
                {
                    var (length, start) = Length(at);
                    return Bytes(start, length);
                }
                case 0x5:
                {
                    var (length, start) = Length(at);
                    return Encoding.Latin1.GetString(Bytes(start, length));
                }
                case 0x6:
                {
                    var (length, start) = Length(at);
                    return Encoding.BigEndianUnicode.GetString(Bytes(start, length * 2));
                }
                case 0x8:
                    return new Uid(Unsigned(at + 1, (marker & 0x0F) + 1));
                case 0xA or 0xC:
                {
                    var (length, start) = Length(at);
                    var references = References(start, length);
                    Enter(reference);
                    var items = references.Select(r => Object(r, depth + 1)).ToList();
                    _open.Remove(reference);
                    return items;
                }
                case 0xD:
                {
                    var (length, start) = Length(at);
                    var references = References(start, length * 2);
                    Enter(reference);
                    var pairs = new List<KeyValuePair<string, object>>((int)length);
                    for (var i = 0; i < length; i++)
                    {
                        if (Object(references[i], depth + 1) is not string key)
                        {
                            throw new FormatException();
                        }
                        pairs.Add(KeyValuePair.Create(key, Object(references[i + (int)length], depth + 1)));
                    }
                    _open.Remove(reference);
                    return pairs;
                }
                default:
                    throw new FormatException();
            }
        }

        /// <summary>A container must not hold itself.</summary>
        private void Enter(long reference)
        {
            if (!_open.Add(reference))
            {
                throw new FormatException();
            }
        }

        private long[] References(long start, long count)
        {
            if (start + count * _referenceSize > data.Length - 32)
            {
                throw new FormatException();
            }
            var references = new long[count];
            for (var i = 0; i < count; i++)
            {
                references[i] = (long)Unsigned(start + i * _referenceSize, _referenceSize);
            }
            return references;
        }

        [SuppressMessage("Performance", "CA1859", Justification = "A long or a ulong, boxed as every value of a list")]
        private object Integer(long at, int power)
        {
            switch (power)
            {
                case 0 or 1 or 2:
                    return (long)Unsigned(at + 1, 1 << power);
                case 3:
                    return (long)Unsigned(at + 1, 8);
                case 4:
                {
                    // 128 bits: what fits in 64 of them.
                    var high = Unsigned(at + 1, 8);
                    var low = Unsigned(at + 9, 8);
                    if (high == 0)
                    {
                        return low;
                    }
                    if (high == ulong.MaxValue && low > long.MaxValue)
                    {
                        return (long)low;
                    }
                    throw new FormatException();
                }
                default:
                    throw new FormatException();
            }
        }
    }

    private static Date CheckedDate(double seconds) =>
        double.IsFinite(seconds) && Math.Abs(seconds) < 1e14 ? new Date(seconds) : throw new FormatException();

    /// <summary>The day of the proleptic Gregorian calendar, counted from 1 January 1970.</summary>
    private static long DaysFromCivil(long year, int month, int day)
    {
        year -= month <= 2 ? 1 : 0;
        var era = (year >= 0 ? year : year - 399) / 400;
        var yearOfEra = year - era * 400;
        var dayOfYear = (153 * (month > 2 ? month - 3 : month + 9) + 2) / 5 + day - 1;
        var dayOfEra = yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear;
        return era * 146097 + dayOfEra - 719468;
    }

    private static (long Year, int Month, int Day) CivilFromDays(long days)
    {
        days += 719468;
        var era = (days >= 0 ? days : days - 146096) / 146097;
        var dayOfEra = days - era * 146097;
        var yearOfEra = (dayOfEra - dayOfEra / 1460 + dayOfEra / 36524 - dayOfEra / 146096) / 365;
        var dayOfYear = dayOfEra - (365 * yearOfEra + yearOfEra / 4 - yearOfEra / 100);
        var monthIndex = (5 * dayOfYear + 2) / 153;
        var day = (int)(dayOfYear - (153 * monthIndex + 2) / 5 + 1);
        var month = (int)(monthIndex < 10 ? monthIndex + 3 : monthIndex - 9);
        return (yearOfEra + era * 400 + (month <= 2 ? 1 : 0), month, day);
    }

    /// <summary>A date as XML property lists write it: <c>2026-11-29T10:20:30Z</c>, whole seconds.</summary>
    private static string FormatDate(Date date)
    {
        var seconds = (long)Math.Floor(date.Seconds);
        var days = (long)Math.Floor(seconds / 86400.0);
        var time = seconds - days * 86400;
        var (year, month, day) = CivilFromDays(days + ReferenceDay);
        return string.Create(CultureInfo.InvariantCulture,
            $"{year:0000}-{month:00}-{day:00}T{time / 3600:00}:{time / 60 % 60:00}:{time % 60:00}Z");
    }

    private static Date ParseDate(string text)
    {
        var match = XmlDate().Match(text.Trim());
        if (!match.Success)
        {
            throw new FormatException();
        }
        int Part(int group) => int.Parse(match.Groups[group].ValueSpan, CultureInfo.InvariantCulture);
        var days = DaysFromCivil(Part(1), Part(2), Part(3)) - ReferenceDay;
        return new Date(days * 86400.0 + Part(4) * 3600 + Part(5) * 60 + Part(6));
    }

    [GeneratedRegex(@"^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})Z$")]
    private static partial Regex XmlDate();

    // XML

    /// <summary>The value of an XML property list; null when the bytes are not one.</summary>
    public static object? ReadXml(ReadOnlySpan<byte> data)
    {
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
            };
            using var stream = new MemoryStream(data.ToArray(), writable: false);
            using var reader = XmlReader.Create(stream, settings);
            var root = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root;
            if (root is null)
            {
                return null;
            }
            if (root.Name.LocalName == "plist")
            {
                root = OnlyChild(root);
                if (root is null)
                {
                    return null;
                }
            }
            return Value(root, 0);
        }
        catch (Exception e) when (e is XmlException or FormatException or OverflowException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static XElement? OnlyChild(XElement element)
    {
        CheckNoText(element);
        var children = element.Elements().ToList();
        return children.Count == 1 ? children[0] : throw new FormatException();
    }

    /// <summary>Between the elements of a container there may only be spaces.</summary>
    private static void CheckNoText(XElement element)
    {
        if (element.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))
        {
            throw new FormatException();
        }
    }

    private static object Value(XElement element, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new FormatException();
        }
        switch (element.Name.LocalName)
        {
            case "string":
                return element.Value;
            case "true" when element.IsEmpty || element.Value.Length == 0:
                return true;
            case "false" when element.IsEmpty || element.Value.Length == 0:
                return false;
            case "integer":
                return ParseInteger(element.Value);
            case "real":
                return ParseReal(element.Value);
            case "date":
                return ParseDate(element.Value);
            case "data":
                return Convert.FromBase64String(string.Concat(element.Value.Where(c => !char.IsWhiteSpace(c))));
            case "array":
                CheckNoText(element);
                return element.Elements().Select(e => Value(e, depth + 1)).ToList();
            case "dict":
            {
                CheckNoText(element);
                var children = element.Elements().ToList();
                if (children.Count % 2 != 0)
                {
                    throw new FormatException();
                }
                var pairs = new List<KeyValuePair<string, object>>(children.Count / 2);
                for (var i = 0; i < children.Count; i += 2)
                {
                    if (children[i].Name.LocalName != "key")
                    {
                        throw new FormatException();
                    }
                    pairs.Add(KeyValuePair.Create(children[i].Value, Value(children[i + 1], depth + 1)));
                }
                return pairs;
            }
            default:
                throw new FormatException();
        }
    }

    [SuppressMessage("Performance", "CA1859", Justification = "A long or a ulong, boxed as every value of a list")]
    private static object ParseInteger(string text)
    {
        var negative = text.StartsWith('-');
        var digits = negative || text.StartsWith('+') ? text[1..] : text;
        ulong magnitude;
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            magnitude = ulong.Parse(digits.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        }
        else
        {
            magnitude = ulong.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
        }
        if (!negative)
        {
            return magnitude <= long.MaxValue ? (long)magnitude : magnitude;
        }
        return magnitude <= (ulong)long.MaxValue + 1 ? (long)(0 - magnitude) : throw new OverflowException();
    }

    private static double ParseReal(string text)
    {
        var trimmed = text.Trim();
        var unsigned = trimmed.TrimStart('+', '-');
        if (unsigned.Equals("nan", StringComparison.OrdinalIgnoreCase))
        {
            return double.NaN;
        }
        if (unsigned.Equals("inf", StringComparison.OrdinalIgnoreCase) || unsigned.Equals("infinity", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed.StartsWith('-') ? double.NegativeInfinity : double.PositiveInfinity;
        }
        return double.Parse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    // Writing

    /// <summary>The value as the XML macOS writes: tabs, keys in order, data in lines of base64.</summary>
    public static string WriteXml(object value)
    {
        var output = new StringBuilder();
        output.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        output.Append("<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">\n");
        output.Append("<plist version=\"1.0\">\n");
        Write(output, value, 0);
        output.Append("</plist>\n");
        return output.ToString();
    }

    private static void Write(StringBuilder output, object value, int indent)
    {
        output.Append('\t', indent);
        switch (value)
        {
            case string text:
                output.Append("<string>").Append(Escape(text)).Append("</string>\n");
                break;
            case bool flag:
                output.Append(flag ? "<true/>\n" : "<false/>\n");
                break;
            case long or ulong:
                output.Append("<integer>").Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append("</integer>\n");
                break;
            case double real:
                output.Append("<real>").Append(Real(real)).Append("</real>\n");
                break;
            case Date date:
                output.Append("<date>").Append(FormatDate(date)).Append("</date>\n");
                break;
            case byte[] bytes:
            {
                output.Append("<data>\n");
                // Indents count against the 76 characters of a line.
                var width = 76 - 8 * Math.Min(indent, 8);
                var base64 = Convert.ToBase64String(bytes);
                for (var start = 0; start < base64.Length; start += width)
                {
                    output.Append('\t', indent).Append(base64.AsSpan(start, Math.Min(width, base64.Length - start))).Append('\n');
                }
                output.Append('\t', indent).Append("</data>\n");
                break;
            }
            case Uid uid:
                output.Append("<dict>\n");
                output.Append('\t', indent + 1).Append("<key>CF$UID</key>\n");
                output.Append('\t', indent + 1).Append("<integer>").Append(uid.Value.ToString(CultureInfo.InvariantCulture)).Append("</integer>\n");
                output.Append('\t', indent).Append("</dict>\n");
                break;
            case List<object> items when items.Count == 0:
                output.Append("<array/>\n");
                break;
            case List<object> items:
                output.Append("<array>\n");
                foreach (var item in items)
                {
                    Write(output, item, indent + 1);
                }
                output.Append('\t', indent).Append("</array>\n");
                break;
            case List<KeyValuePair<string, object>> pairs when pairs.Count == 0:
                output.Append("<dict/>\n");
                break;
            case List<KeyValuePair<string, object>> pairs:
                output.Append("<dict>\n");
                // The same key twice: the last one wins, as in a dictionary.
                var unique = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var (key, item) in pairs)
                {
                    unique[key] = item;
                }
                foreach (var key in unique.Keys.Order(StringComparer.Ordinal))
                {
                    output.Append('\t', indent + 1).Append("<key>").Append(Escape(key)).Append("</key>\n");
                    Write(output, unique[key], indent + 1);
                }
                output.Append('\t', indent).Append("</dict>\n");
                break;
            default:
                throw new ArgumentException("Not a property list value", nameof(value));
        }
    }

    /// <summary>A real as Core Foundation writes it: 17 significant digits, as C's <c>%.17g</c>.</summary>
    private static string Real(double value)
    {
        if (double.IsNaN(value))
        {
            return "nan";
        }
        if (double.IsInfinity(value))
        {
            return value > 0 ? "+infinity" : "-infinity";
        }
        if (value == 0)
        {
            return "0.0";
        }
        return value.ToString("G17", CultureInfo.InvariantCulture).Replace('E', 'e');
    }

    private static string Escape(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal);
}
