using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Trifora.Core;

namespace Trifora.App.Views;

/// <summary>
/// The colours in use: those of the theme chosen, for the light or dark
/// appearance, and the system's where the theme gives none (always, for the
/// System theme).
/// </summary>
public sealed class Palette
{
    private readonly Theme _theme;
    private readonly bool _dark;
    private readonly Dictionary<string, IBrush> _cache = new(StringComparer.Ordinal);

    public Palette(Theme theme, bool dark, Color accent)
    {
        _theme = theme;
        _dark = dark;
        Accent = accent;
    }

    public bool IsDark => _dark;

    /// <summary>Whether the names of secret files have their colour (Settings → For Developers).</summary>
    public bool MarksSecrets { get; init; } = true;
    public Color Accent { get; }
    public Theme Theme => _theme;

    /// <summary>The palette for the application's current appearance.</summary>
    public static Palette Current(Theme theme)
    {
        var app = Application.Current;
        var dark = app?.ActualThemeVariant == ThemeVariant.Dark;
        var accent = app is not null && app.TryGetResource("SystemAccentColor", app.ActualThemeVariant, out var value) && value is Avalonia.Media.Color c
            ? c
            : Avalonia.Media.Color.FromRgb(0x00, 0x7A, 0xFF);
        return new Palette(theme, dark, accent);
    }

    /// <summary>
    /// The active panel is told by a line under its path, as Windows 11 does,
    /// when the theme gives no colour to the bar; a theme that gives one keeps it.
    /// </summary>
    public bool HeaderIsLine => new[] { ThemeRole.HeaderActive, ThemeRole.HeaderInactive, ThemeRole.HeaderText }.All(r => _theme.Color(r)?.Value(_dark) is null);

    public Color Color(ThemeRole role)
    {
        if (_theme.Color(role)?.Value(_dark) is { } hex && Parse(hex) is { } color)
        {
            return color;
        }
        return SystemColor(role);
    }

    public IBrush Brush(ThemeRole role) => Cached(role.Key(), () => Color(role));

    /// <summary>A text readable on a light wash of the colour of <paramref name="role"/>: that colour, towards black or white.</summary>
    public Color TextOn(ThemeRole role)
    {
        var tint = Color(role);
        var end = _dark ? 255 : 0;
        byte Mix(byte value) => (byte)Math.Round(value * 0.45 + end * 0.55);
        return Avalonia.Media.Color.FromRgb(Mix(tint.R), Mix(tint.G), Mix(tint.B));
    }

    /// <summary>Black or white, whichever reads better on <paramref name="fill"/>.</summary>
    public static Color Contrasting(Color fill) =>
        (0.299 * fill.R + 0.587 * fill.G + 0.114 * fill.B) / 255 > 0.55 ? Avalonia.Media.Color.FromArgb(0xCC, 0, 0, 0) : Colors.White;

    /// <summary>The colour a theme rule gives a name, or null.</summary>
    public IBrush? FileBrush(string name, bool isDirectory)
    {
        if (_theme.FileColor(name, isDirectory)?.Value(_dark) is { } hex && Parse(hex) is { } color)
        {
            return Cached("file:" + hex, () => color);
        }
        return null;
    }

    private IBrush Cached(string key, Func<Color> make)
    {
        if (!_cache.TryGetValue(key, out var brush))
        {
            brush = new SolidColorBrush(make()).ToImmutable();
            _cache[key] = brush;
        }
        return brush;
    }

    public static Color? Parse(string hex) =>
        ThemeColor.Components(hex) is { } c
            ? Avalonia.Media.Color.FromArgb(Byte(c.Alpha), Byte(c.Red), Byte(c.Green), Byte(c.Blue))
            : null;

    private static byte Byte(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);

    /// <summary>The colours of the System theme: those of the system, as Bifora had them before themes.</summary>
    private Color SystemColor(ThemeRole role)
    {
        Color Pick(uint light, uint dark) => Avalonia.Media.Color.FromUInt32(_dark ? dark : light);
        var accent = Accent;
        return role switch
        {
            ThemeRole.PanelBackground => Pick(0xFFFFFFFF, 0xFF1E1E1E),
            ThemeRole.Text or ThemeRole.Folder => Pick(0xFF1D1D1F, 0xFFE8E8E8),
            ThemeRole.Dimmed => Pick(0xFF8E8E93, 0xFF8E8E93),
            ThemeRole.Marked => Pick(0xFFD70015, 0xFFFF453A),
            ThemeRole.Secret => Pick(0xFF8944AB, 0xFFDA8FFF),
            ThemeRole.BrokenLink => Pick(0xFFC93400, 0xFFFF9F0A),
            ThemeRole.Cursor => Avalonia.Media.Color.FromArgb(0x47, accent.R, accent.G, accent.B),
            ThemeRole.CursorInactive => Pick(0x26000000, 0x33FFFFFF),
            ThemeRole.Recent => Pick(0x40FFCC00, 0x40AA8800),
            ThemeRole.HeaderActive => accent,
            ThemeRole.HeaderInactive => Pick(0xFFE3E3E6, 0xFF3A3A3C),
            ThemeRole.HeaderText => Pick(0xFFFFFFFF, 0xFFFFFFFF),
            // As Bifora: the indigo and the yellow of macOS.
            ThemeRole.Locations => Pick(0xFF5856D6, 0xFF5E5CE6),
            ThemeRole.Bookmarks => Pick(0xFFFFCC00, 0xFFFFD60A),
            ThemeRole.CommandBackground => Pick(0xFFFFFFFF, 0xFF262626),
            ThemeRole.CommandText or ThemeRole.OutputText or ThemeRole.ViewerText => Pick(0xFF1D1D1F, 0xFFE0E0E0),
            ThemeRole.OutputBackground or ThemeRole.ViewerBackground => Pick(0xFFF7F7F7, 0xFF1A1A1A),
            ThemeRole.OutputCommand => accent,
            ThemeRole.GitStaged or ThemeRole.SyntaxAdded => Pick(0xFF248A3D, 0xFF30D158),
            ThemeRole.GitUnstaged => Pick(0xFFB25000, 0xFFFFD60A),
            ThemeRole.GitConflict or ThemeRole.SyntaxRemoved => Pick(0xFFD70015, 0xFFFF453A),
            // As Bifora: the system colours of macOS.
            ThemeRole.SyntaxComment => Pick(0xFF34C759, 0xFF30D158),
            ThemeRole.SyntaxString => Pick(0xFFFF3B30, 0xFFFF453A),
            ThemeRole.SyntaxNumber or ThemeRole.SyntaxTag => Pick(0xFF007AFF, 0xFF0A84FF),
            ThemeRole.SyntaxKeyword => Pick(0xFFFF2D55, 0xFFFF375F),
            ThemeRole.SyntaxPreprocessor => Pick(0xFFFF9500, 0xFFFF9F0A),
            ThemeRole.SyntaxAttribute => Pick(0xFF30B0C7, 0xFF40C8E0),
            ThemeRole.SyntaxHeading => Pick(0xFFAF52DE, 0xFFBF5AF2),
            _ => Pick(0xFF1D1D1F, 0xFFE8E8E8),
        };
    }
}
