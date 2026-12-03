using System.Text;

namespace Trifora.Core.Tests;

/// <summary>Ported from the PrettyFormat suite of Bifora's ViewerTests.swift.</summary>
public class PrettyFormatTests
{
    [Theory]
    [InlineData("a.json", "", FormattedKind.Json)]
    [InlineData("response", " \n{\"a\": 1}", FormattedKind.Json)]
    [InlineData("list.txt", "[1, 2]", FormattedKind.Json)]
    [InlineData("README.md", "# Title", FormattedKind.Markdown)]
    [InlineData("notes.md", "[link](a)", FormattedKind.Markdown)]
    [InlineData("Info.PLIST", "<?xml", FormattedKind.PropertyList)]
    [InlineData("settings", "bplist00\0", FormattedKind.PropertyList)]
    [InlineData("main.swift", "import Foundation", null)]
    [InlineData("a.json", "{\0\u0001\u0002\0", null)]
    public void Knows_what_can_be_laid_out(string name, string text, FormattedKind? kind) =>
        Assert.Equal(kind, PrettyFormat.KindOf(name, Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Lays_out_JSON()
    {
        const string text = """{"b":1,"a":[1,2,{}],"s":"x, {y}: \"z\"","e":[]}""";
        Assert.Equal("""
            {
              "b": 1,
              "a": [
                1,
                2,
                {}
              ],
              "s": "x, {y}: \"z\"",
              "e": []
            }

            """, PrettyFormat.Json(text));
        Assert.Null(PrettyFormat.Json("not json"));
        Assert.Null(PrettyFormat.Json("{broken"));
    }

    [Fact]
    public void Reads_JSON_as_Foundation_does()
    {
        // Trailing commas pass, comments and numbers past a double do not.
        Assert.Equal("[\n  1,\n  2,\n  \n]\n", PrettyFormat.Json("[1,2,]"));
        Assert.Null(PrettyFormat.Json("[1 // one\n]"));
        Assert.Null(PrettyFormat.Json("[1e400]"));
        Assert.Null(PrettyFormat.Json("\"just a string\""));
    }

    /// <summary>{"name": "Bifora"}, as <c>plutil -convert binary1</c> writes it.</summary>
    private static readonly byte[] BinaryName = Convert.FromHexString(
        "62706c6973743030d10102546e616d65564269666f7261080b100000000000000101000000000000000300000000000000000000000000000017");

    [Fact]
    public void Reads_binary_property_lists()
    {
        Assert.True(PrettyFormat.IsBinaryPropertyList(BinaryName));
        var xml = PrettyFormat.PropertyList(BinaryName);
        Assert.NotNull(xml);
        Assert.Contains("<key>name</key>", xml, StringComparison.Ordinal);
        Assert.Contains("<string>Bifora</string>", xml, StringComparison.Ordinal);
        Assert.Null(PrettyFormat.PropertyList(Encoding.UTF8.GetBytes("nope")));
    }

    [Fact]
    public void Writes_property_lists_as_macOS_does()
    {
        // Written by Python's plistlib; the XML is what plutil makes of it.
        var binary = Convert.FromHexString(
            "62706c6973743030d501020304050607080e0f5362696765006300690074007400e0546c69737453756964547768656e14000000000000"
            + "0000ffffffffffffffff5961203c206220262063a5090a0b0c0d100113fffffffffffffffe234004000000000000094300010280073341"
            + "c85e19f700000008131722272b30414b51535c65666a6c00000000000001010000000000000010000000000000000000000000000000"
            + "75");
        const string expected = """
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
            	<key>big</key>
            	<integer>18446744073709551615</integer>
            	<key>città</key>
            	<string>a &lt; b &amp; c</string>
            	<key>list</key>
            	<array>
            		<integer>1</integer>
            		<integer>-2</integer>
            		<real>2.5</real>
            		<true/>
            		<data>
            		AAEC
            		</data>
            	</array>
            	<key>uid</key>
            	<dict>
            		<key>CF$UID</key>
            		<integer>7</integer>
            	</dict>
            	<key>when</key>
            	<date>2026-11-29T10:20:30Z</date>
            </dict>
            </plist>

            """;
        Assert.Equal(expected, PrettyFormat.PropertyList(binary));
        // The same list in XML, in another order, comes out the same.
        var xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0"><dict>
            <key>when</key><date>2026-11-29T10:20:30Z</date>
            <key>uid</key><dict><key>CF$UID</key><integer>7</integer></dict>
            <key>list</key><array><integer>1</integer><integer>-2</integer><real>2.5</real><true/><data>AAEC</data></array>
            <key>città</key><string>a &lt; b &amp; c</string>
            <key>big</key><integer>18446744073709551615</integer>
            </dict></plist>
            """;
        Assert.Equal(expected, PrettyFormat.PropertyList(Encoding.UTF8.GetBytes(xml)));
    }

    [Fact]
    public void Writes_what_dates_and_numbers_need()
    {
        static string? Value(string inner) => PrettyFormat.PropertyList(Encoding.UTF8.GetBytes("<plist>" + inner + "</plist>"))
            ?.Split('\n')[3];
        Assert.Equal("<real>0.10000000000000001</real>", Value("<real>0.1</real>"));
        Assert.Equal("<real>100</real>", Value("<real>100</real>"));
        Assert.Equal("<real>0.0</real>", Value("<real>-0</real>"));
        Assert.Equal("<real>1e+20</real>", Value("<real>1e20</real>"));
        Assert.Equal("<real>-infinity</real>", Value("<real>-inf</real>"));
        Assert.Equal("<integer>16</integer>", Value("<integer>0x10</integer>"));
        // macOS writes "long ago" as the year 0, which DateTime cannot hold.
        Assert.Equal("<date>0000-12-30T00:00:00Z</date>", Value("<date>0000-12-30T00:00:00Z</date>"));
        Assert.Null(Value("<date>2026-11-29</date>"));
        Assert.Null(PrettyFormat.PropertyList(Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><svg/>")));
        Assert.Null(PrettyFormat.PropertyList(Encoding.UTF8.GetBytes("<plist><dict><key>a</key></dict></plist>")));
    }

    [Fact]
    public void Dumps_bytes()
    {
        var (offset, hex, text) = HexDump.Row(Encoding.UTF8.GetBytes("Hello, world!\n"), 0x1F0, 8);
        Assert.Equal("000001F0", offset);
        Assert.Equal("48 65 6C 6C 6F 2C 20 77  6F 72 6C 64 21 0A      ", hex);
        Assert.Equal("Hello, world!.", text);
        Assert.Equal(8, HexDump.OffsetDigits(100));
        Assert.Equal(9, HexDump.OffsetDigits(0x1_0000_0001));
    }
}
