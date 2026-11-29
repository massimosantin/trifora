using System.Globalization;

namespace Trifora.Core.Tests;

[Collection(nameof(SharedLanguage))]
public class FormattingTests
{
    private static readonly CultureInfo Italy = CultureInfo.GetCultureInfo("it-IT");
    private static readonly CultureInfo Usa = CultureInfo.GetCultureInfo("en-US");
    private static readonly DateTime Sample = new(2026, 12, 31, 23, 59, 0, DateTimeKind.Utc);

    private static FileFormatter Formatter(FormatSettings settings, CultureInfo? culture = null) =>
        new(settings, culture ?? Italy, TimeZoneInfo.Utc);

    [Fact]
    public void Writes_dates_in_each_style()
    {
        string Date(DateStyle style, CultureInfo? culture = null, string custom = "") =>
            Formatter(new FormatSettings(DateStyle: style, CustomDatePattern: custom), culture).Date(Sample);

        Assert.Equal("31/12/2026 23:59", Date(DateStyle.DayMonthYear));
        Assert.Equal("2026-12-31 23:59", Date(DateStyle.Iso));
        Assert.Equal("31.12.2026 23:59", Date(DateStyle.Dotted));
        Assert.Equal("12/31/2026 11:59 PM", Date(DateStyle.MonthDayYear, Usa));
        Assert.Equal("2026/12/31", Date(DateStyle.Custom, custom: "yyyy/MM/dd"));
        Assert.Equal("31/12/2026 23:59", Date(DateStyle.Custom, custom: "  "));
        // The system style follows the region, with a four-digit year.
        Assert.StartsWith("31/12/2026", Date(DateStyle.System));
        Assert.StartsWith("12/31/2026", Date(DateStyle.System, Usa));
    }

    [Fact]
    public void Understands_Bifora_custom_patterns()
    {
        string Date(string pattern) =>
            Formatter(new FormatSettings(DateStyle: DateStyle.Custom, CustomDatePattern: pattern)).Date(Sample);

        Assert.Equal("gio 31 dicembre 2026", Date("EEE d MMMM yyyy"));
        Assert.Equal("giovedì", Date("EEEE"));
        Assert.Equal("31", Date("d"));
        Assert.Equal("ore 23:59", Date("'ore' HH:mm"));
        Assert.Equal("it's 23", Date("'it''s' HH"));
    }

    [Fact]
    public void Separates_thousands()
    {
        string Number(NumberStyle style, long value, CultureInfo? culture = null) =>
            Formatter(new FormatSettings(NumberStyle: style), culture).Number(value);

        Assert.Equal("1.234.567", Number(NumberStyle.PointComma, 1_234_567));
        Assert.Equal("1,234,567", Number(NumberStyle.CommaPoint, 1_234_567));
        Assert.Equal("1'234'567", Number(NumberStyle.ApostrophePoint, 1_234_567));
        Assert.Equal("1 234 567", Number(NumberStyle.SpaceComma, 1_234_567));
        Assert.Equal("999", Number(NumberStyle.PointComma, 999));
        Assert.Equal("1.000", Number(NumberStyle.PointComma, 1000));
        Assert.Equal("0", Number(NumberStyle.PointComma, 0));
        Assert.Equal("-12.345", Number(NumberStyle.PointComma, -12_345));
        Assert.Equal("1,234,567", Number(NumberStyle.System, 1_234_567, Usa));
        Assert.Equal("1.234.567", Number(NumberStyle.System, 1_234_567, Italy));
    }

    [Fact]
    public void Abbreviates_sizes_like_the_Finder()
    {
        Localization.Use("it");
        var comma = Formatter(new FormatSettings(NumberStyle: NumberStyle.PointComma));
        Assert.Equal("0 byte", comma.Size(0));
        Assert.Equal("1 byte", comma.Size(1));
        Assert.Equal("999 byte", comma.Size(999));
        Assert.Equal("1 KB", comma.Size(1000));
        Assert.Equal("1 KB", comma.Size(1499));
        Assert.Equal("2 KB", comma.Size(1500));
        Assert.Equal("999 KB", comma.Size(999_499));
        Assert.Equal("1 MB", comma.Size(999_500));
        Assert.Equal("1,3 MB", comma.Size(1_250_000));
        Assert.Equal("1,2 MB", comma.Size(1_200_000));
        Assert.Equal("227,81 GB", comma.Size(227_810_000_000));
        Assert.Equal("2 TB", comma.Size(2_000_000_000_000));
        Assert.Equal("1,2 MB", comma.ColumnSize(1_200_000));
        Assert.Equal("1.2 MB", Formatter(new FormatSettings(NumberStyle: NumberStyle.CommaPoint)).Size(1_200_000));
    }

    [Fact]
    public void Shows_exact_bytes_when_asked()
    {
        Localization.Use("it");
        var exact = Formatter(new FormatSettings(NumberStyle: NumberStyle.PointComma, SizeStyle: SizeStyle.Bytes));
        Assert.Equal("1.234.567", exact.ColumnSize(1_234_567));
        Assert.Equal("1.234.567 byte", exact.Size(1_234_567));
        Assert.Equal("1 byte", exact.Size(1));
        Assert.Equal("0", exact.ColumnSize(0));
        // Free space stays readable whatever the style.
        Assert.Equal("227,81 GB", exact.Abbreviated(227_810_000_000));
    }
}
