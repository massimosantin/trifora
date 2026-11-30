using System.Collections.Concurrent;
using Avalonia.Media;

namespace Trifora.App.Views;

/// <summary>
/// Whether a family of the system can be drawn, and whether its letters are
/// all as wide; asked once each. Skia cannot read some fonts the system
/// lists (Type 1 fonts on Linux, such as URW's base 35): asking for one
/// throws a plain <see cref="Exception"/>, and drawing with one would too, so
/// such families are left out of the lists and a saved one is not used.
/// </summary>
internal static class FontCheck
{
    private static readonly ConcurrentDictionary<string, (bool Usable, bool FixedPitch)> Known = new(StringComparer.Ordinal);

    public static (bool Usable, bool FixedPitch) Probe(string family) => Known.GetOrAdd(family, static name =>
    {
#pragma warning disable CA1031 // Any failure of the font engine means the family cannot be used.
        try
        {
            return FontManager.Current.TryGetGlyphTypeface(new Typeface(name), out var face) ? (true, face.Metrics.IsFixedPitch) : (false, false);
        }
        catch (Exception)
        {
            return (false, false);
        }
#pragma warning restore CA1031
    });

    /// <summary><paramref name="family"/> when it can be drawn; null (the default font) when it cannot, or when none is given.</summary>
    public static string? Usable(string? family) =>
        string.IsNullOrWhiteSpace(family) || family.Contains(',', StringComparison.Ordinal) || Probe(family).Usable ? family : null;
}
