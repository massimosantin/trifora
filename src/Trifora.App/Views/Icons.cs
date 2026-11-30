using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Platform;
using Trifora.Core;

namespace Trifora.App.Views;

/// <summary>
/// The icons of Trifora: Lucide's (ISC; Assets/Icons, with its licence), the
/// line drawings closest to the SF Symbols Bifora takes from macOS, which
/// only Apple's systems may show. Drawn in the colour of the text around
/// them, so they dim with a disabled button and follow the light and dark themes.
/// </summary>
public static class Icons
{
    /// <summary>Lucide draws with lines of 2 units in 24; a little thinner reads better at 16 pixels.</summary>
    private const double LineWeight = 0.875;

    private static readonly ConcurrentDictionary<string, SvgIcon?> s_loaded = new(StringComparer.Ordinal);

    /// <summary>Whether Assets/Icons has the icon <paramref name="name"/> (Lucide's name, "folder-plus").</summary>
    public static bool Exists(string name) => Load(name) is not null;

    /// <summary>The icon <paramref name="name"/>, <paramref name="size"/> pixels square; null when there is none.</summary>
    public static Control? Create(string name, double size = 16)
    {
        if (Load(name) is not { } icon)
        {
            return null;
        }
        var canvas = new Canvas { Width = icon.Size, Height = icon.Size };
        foreach (var data in icon.Paths)
        {
            var path = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(data) };
            // The foreground the text here would have: a button's, dimmed when it is disabled.
            var foreground = path.GetObservable(TextElement.ForegroundProperty);
            if (icon.Stroked)
            {
                path.StrokeThickness = icon.StrokeWidth * LineWeight;
                path.StrokeLineCap = PenLineCap.Round;
                path.StrokeJoin = PenLineJoin.Round;
                path.Bind(Shape.StrokeProperty, foreground);
            }
            else
            {
                path.Bind(Shape.FillProperty, foreground);
            }
            canvas.Children.Add(path);
        }
        return new Viewbox { Width = size, Height = size, Child = canvas };
    }

    private static SvgIcon? Load(string name) => s_loaded.GetOrAdd(name, static name =>
    {
        var uri = new Uri($"avares://Trifora/Assets/Icons/{name}.svg");
        if (!AssetLoader.Exists(uri))
        {
            return null;
        }
        using var reader = new StreamReader(AssetLoader.Open(uri));
        return SvgIcon.Parse(reader.ReadToEnd());
    });
}
