using Avalonia.Media;
using SkiaSharp;
using Trifora.App.Views;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>Trifora's own: the touches of Windows 11 (DECISIONS.md, "Windows 11's look").</summary>
public class FluentLookTests
{
    [Fact]
    public void The_active_panel_has_a_line_unless_the_theme_colours_its_bar()
    {
        Assert.True(new Palette(Theme.System, false, Colors.DodgerBlue).HeaderIsLine);
        Assert.True(new Palette(Theme.System, true, Colors.DodgerBlue).HeaderIsLine);
        Assert.All(Theme.BuiltIn.Where(t => t.Id != Theme.SystemId), t => Assert.False(new Palette(t, false, Colors.DodgerBlue).HeaderIsLine));
        // Any colour of the bar given, the bar is drawn, so that the colour shows.
        Assert.False(new Palette(Theme.System.WithColor(ThemeRole.HeaderText, ThemeColor.Of("#000000")), false, Colors.DodgerBlue).HeaderIsLine);
        Assert.False(new Palette(Theme.System.WithColor(ThemeRole.HeaderInactive, ThemeColor.Of("#DDDDDD")), false, Colors.DodgerBlue).HeaderIsLine);
    }

    [Fact]
    public void The_font_of_Windows_11_is_one_Skia_finds()
    {
        if (Program.WindowsFont() is not { } font)
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "Segoe UI Variable is not installed: Windows 10 keeps Segoe UI.");
            return;
        }
        using var typeface = SKFontManager.Default.MatchFamily(font);
        Assert.Equal(font, typeface?.FamilyName);
    }
}
