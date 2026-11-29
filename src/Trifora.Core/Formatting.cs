using System.Globalization;
using System.Text;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>How dates are written in the file lists.</summary>
/// <remarks>Ported from Bifora's <c>Formatting.swift</c>; patterns use Bifora's (ICU) letters.</remarks>
public enum DateStyle
{
    /// <summary>The order and separators of the system region.</summary>
    System,
    /// <summary>31/12/2026 23:59</summary>
    DayMonthYear,
    /// <summary>12/31/2026 11:59 PM</summary>
    MonthDayYear,
    /// <summary>2026-12-31 23:59</summary>
    Iso,
    /// <summary>31.12.2026 23:59</summary>
    Dotted,
    /// <summary>A pattern typed by the user.</summary>
    Custom,
}

/// <summary>Which characters separate thousands and decimals.</summary>
public enum NumberStyle
{
    System,
    /// <summary>1.234,56</summary>
    PointComma,
    /// <summary>1,234.56</summary>
    CommaPoint,
    /// <summary>1 234,56</summary>
    SpaceComma,
    /// <summary>1'234.56</summary>
    ApostrophePoint,
}

/// <summary>How file sizes are shown.</summary>
public enum SizeStyle
{
    /// <summary>Rounded with a unit: 1,2 MB.</summary>
    Abbreviated,
    /// <summary>The exact number of bytes: 1.234.567.</summary>
    Bytes,
}

public static class FormatStyles
{
    /// <summary>The ICU pattern of a fixed date style; null for System and Custom.</summary>
    public static string? Pattern(this DateStyle style) => style switch
    {
        DateStyle.DayMonthYear => "dd/MM/yyyy HH:mm",
        DateStyle.MonthDayYear => "MM/dd/yyyy h:mm a",
        DateStyle.Iso => "yyyy-MM-dd HH:mm",
        DateStyle.Dotted => "dd.MM.yyyy HH:mm",
        _ => null,
    };

    public static (string Grouping, string Decimal) Separators(this NumberStyle style, CultureInfo culture) => style switch
    {
        NumberStyle.PointComma => (".", ","),
        NumberStyle.CommaPoint => (",", "."),
        NumberStyle.SpaceComma => (" ", ","),
        NumberStyle.ApostrophePoint => ("'", "."),
        _ => (culture.NumberFormat.NumberGroupSeparator, culture.NumberFormat.NumberDecimalSeparator),
    };
}

/// <summary>The formats chosen in the settings, independent of the language.</summary>
public sealed record FormatSettings(
    DateStyle DateStyle = DateStyle.DayMonthYear,
    string CustomDatePattern = "dd/MM/yyyy HH:mm",
    NumberStyle NumberStyle = NumberStyle.System,
    SizeStyle SizeStyle = SizeStyle.Abbreviated);

/// <summary>Writes dates, numbers and sizes according to some <see cref="FormatSettings"/>.</summary>
public sealed class FileFormatter
{
    private readonly string _datePattern;
    private readonly string _grouping;
    private readonly string _decimal;
    private readonly TimeZoneInfo _timeZone;

    public FormatSettings Settings { get; }
    public CultureInfo Culture { get; }

    public FileFormatter(FormatSettings? settings = null, CultureInfo? culture = null, TimeZoneInfo? timeZone = null)
    {
        Settings = settings ?? new FormatSettings();
        Culture = culture ?? CultureInfo.CurrentCulture;
        _timeZone = timeZone ?? TimeZoneInfo.Local;
        (_grouping, _decimal) = Settings.NumberStyle.Separators(Culture);
        _datePattern = Settings.DateStyle switch
        {
            // The region decides order and separators; the year stays whole.
            DateStyle.System => SystemPattern(Culture),
            DateStyle.Custom => IcuDatePattern.ToDotNet(
                string.IsNullOrWhiteSpace(Settings.CustomDatePattern)
                    ? DateStyle.DayMonthYear.Pattern()!
                    : Settings.CustomDatePattern.Trim()),
            _ => IcuDatePattern.ToDotNet(Settings.DateStyle.Pattern()!),
        };
    }

    public string Date(DateTime date)
    {
        var local = date.Kind == DateTimeKind.Unspecified ? date : TimeZoneInfo.ConvertTime(date, _timeZone);
        return local.ToString(_datePattern, Culture);
    }

    /// <summary>A whole number with thousands separated: 1.234.567.</summary>
    public string Number(long value)
    {
        var digits = value == long.MinValue ? "9223372036854775808" : Math.Abs(value).ToString(CultureInfo.InvariantCulture);
        var result = new StringBuilder();
        var first = digits.Length % 3;
        if (first == 0)
        {
            first = 3;
        }
        result.Append(digits, 0, first);
        for (var i = first; i < digits.Length; i += 3)
        {
            result.Append(_grouping).Append(digits, i, 3);
        }
        return (value < 0 ? "-" : "") + result;
    }

    /// <summary>A number with at most <paramref name="maxDecimals"/> decimals, without trailing zeros.</summary>
    public string DecimalNumber(double value, int maxDecimals)
    {
        if (maxDecimals <= 0)
        {
            return Number((long)Math.Round(value, MidpointRounding.AwayFromZero));
        }
        var scale = (long)Math.Pow(10, maxDecimals);
        var scaled = (long)Math.Round(value * scale, MidpointRounding.AwayFromZero);
        var whole = Number(scaled / scale);
        var fraction = Math.Abs(scaled % scale).ToString(CultureInfo.InvariantCulture).PadLeft(maxDecimals, '0').TrimEnd('0');
        return fraction.Length == 0 ? whole : whole + _decimal + fraction;
    }

    /// <summary>A size for a sentence, always with its unit: "1,2 MB", "1.234.567 byte".</summary>
    public string Size(long bytes) => Settings.SizeStyle switch
    {
        SizeStyle.Bytes => bytes == 1 ? L("1 byte") : L("%@ byte", Number(bytes)),
        _ => Abbreviated(bytes),
    };

    /// <summary>A size for the Size column, where exact byte counts need no unit.</summary>
    public string ColumnSize(long bytes) => Settings.SizeStyle == SizeStyle.Bytes ? Number(bytes) : Abbreviated(bytes);

    /// <summary>
    /// A rounded size whatever the size style, in decimal units as the Finder
    /// uses them: whole kilobytes, one decimal for megabytes, two from gigabytes up.
    /// </summary>
    public string Abbreviated(long bytes)
    {
        if (bytes < 1000)
        {
            return bytes == 1 ? L("1 byte") : L("%@ byte", Number(bytes));
        }
        (string Name, int Decimals)[] units = [("KB", 0), ("MB", 1), ("GB", 2), ("TB", 2), ("PB", 2)];
        var value = bytes / 1000.0;
        var index = 0;
        static double Rounded(double v, int decimals)
        {
            var scale = Math.Pow(10, decimals);
            return Math.Round(v * scale, MidpointRounding.AwayFromZero) / scale;
        }
        // 999.999 bytes round to 1000 KB, which reads better as 1 MB.
        while (index < units.Length - 1 && Rounded(value, units[index].Decimals) >= 1000)
        {
            value /= 1000;
            index++;
        }
        return DecimalNumber(value, units[index].Decimals) + " " + units[index].Name;
    }

    private static string SystemPattern(CultureInfo culture)
    {
        var date = culture.DateTimeFormat.ShortDatePattern;
        if (!date.Contains("yyyy", StringComparison.Ordinal))
        {
            date = date.Replace("yy", "yyyy", StringComparison.Ordinal);
        }
        // Two-digit days and months, as macOS's "ddMMyyyy" template gives.
        date = TwoDigits(date, 'd');
        date = TwoDigits(date, 'M');
        return date + " " + culture.DateTimeFormat.ShortTimePattern;
    }

    private static string TwoDigits(string pattern, char letter)
    {
        var result = new StringBuilder();
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == letter)
            {
                var run = 1;
                while (i + run < pattern.Length && pattern[i + run] == letter)
                {
                    run++;
                }
                result.Append(letter, run == 1 ? 2 : run);
                i += run - 1;
            }
            else
            {
                result.Append(pattern[i]);
            }
        }
        return result.ToString();
    }
}

/// <summary>
/// Turns a date pattern written with ICU letters, as Bifora's settings take
/// them (<c>EEE d MMMM yyyy</c>, <c>h:mm a</c>), into a .NET custom format.
/// </summary>
public static class IcuDatePattern
{
    public static string ToDotNet(string pattern)
    {
        var result = new StringBuilder();
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '\'')
            {
                // 'quoted text', with '' for a quote.
                var end = i + 1;
                var literal = new StringBuilder();
                while (end < pattern.Length)
                {
                    if (pattern[end] == '\'')
                    {
                        if (end + 1 < pattern.Length && pattern[end + 1] == '\'')
                        {
                            literal.Append('\'');
                            end += 2;
                            continue;
                        }
                        break;
                    }
                    literal.Append(pattern[end]);
                    end++;
                }
                if (end == i + 1 && end < pattern.Length && pattern[end] == '\'')
                {
                    result.Append("\\'");
                    i = end;
                    continue;
                }
                AppendLiteral(result, literal.ToString());
                i = end;
                continue;
            }
            if (!char.IsAsciiLetter(c))
            {
                AppendLiteral(result, c.ToString());
                continue;
            }
            var run = 1;
            while (i + run < pattern.Length && pattern[i + run] == c)
            {
                run++;
            }
            result.Append(c switch
            {
                'y' or 'u' => run == 2 ? "yy" : "yyyy",
                'M' or 'L' => new string('M', Math.Min(run, 4)),
                'd' => run >= 2 ? "dd" : "d",
                'E' or 'e' or 'c' => run >= 4 ? "dddd" : "ddd",
                'H' or 'k' => run >= 2 ? "HH" : "H",
                'h' or 'K' => run >= 2 ? "hh" : "h",
                'm' => run >= 2 ? "mm" : "m",
                's' => run >= 2 ? "ss" : "s",
                'S' => new string('f', Math.Min(run, 7)),
                'a' => "tt",
                'z' or 'Z' or 'x' or 'X' or 'O' => "zzz",
                _ => Quote(new string(c, run)),
            });
            i += run - 1;
        }
        // A format of one letter would be a standard format in .NET.
        return result.Length == 1 ? "%" + result : result.ToString();
    }

    private static void AppendLiteral(StringBuilder result, string text)
    {
        foreach (var c in text)
        {
            if (char.IsAsciiLetter(c) || c is '\\' or '"' or '\'' or '%' or '/' or ':')
            {
                // ':' and '/' would become the culture's separators in .NET.
                result.Append('\\');
            }
            result.Append(c);
        }
    }

    private static string Quote(string text)
    {
        var result = new StringBuilder();
        AppendLiteral(result, text);
        return result.ToString();
    }
}
