using System.Globalization;
using System.Xml.Linq;

namespace Trifora.Core;

/// <summary>
/// An icon read from an SVG file of Lucide's kind: shapes in a square of
/// <see cref="Size"/> units, drawn with lines of <see cref="StrokeWidth"/>
/// (or filled, when the SVG fills them), in the colour of the text around.
/// Each shape becomes the data of a path, which Avalonia draws.
/// </summary>
public sealed record SvgIcon(double Size, IReadOnlyList<string> Paths, bool Stroked, double StrokeWidth)
{
    public static SvgIcon Parse(string svg)
    {
        var root = XDocument.Parse(svg).Root ?? throw new FormatException("An SVG without a root element.");
        var size = 24.0;
        if (Attribute(root, "viewBox") is { } viewBox)
        {
            var numbers = viewBox.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
            if (numbers.Length == 4)
            {
                size = Number(numbers[2]);
            }
        }
        var stroked = Attribute(root, "stroke") is { } stroke && stroke != "none";
        var strokeWidth = Attribute(root, "stroke-width") is { } width ? Number(width) : 1;
        var paths = new List<string>();
        foreach (var element in root.Descendants())
        {
            // A shape that draws nothing: Tabler's frame, Phosphor's background.
            if (Attribute(element, stroked ? "stroke" : "fill") == "none")
            {
                continue;
            }
            if (PathOf(element) is { } path)
            {
                paths.Add(path);
            }
        }
        return new SvgIcon(size, paths, stroked, strokeWidth);
    }

    private static string? PathOf(XElement element)
    {
        double A(string name) => Attribute(element, name) is { } value ? Number(value) : 0;
        switch (element.Name.LocalName)
        {
            case "path":
                return Attribute(element, "d");
            case "line":
                return Invariant($"M{A("x1")} {A("y1")}L{A("x2")} {A("y2")}");
            case "circle":
            {
                var (cx, cy, r) = (A("cx"), A("cy"), A("r"));
                return Ellipse(cx, cy, r, r);
            }
            case "ellipse":
                return Ellipse(A("cx"), A("cy"), A("rx"), A("ry"));
            case "rect":
            {
                var (x, y, w, h) = (A("x"), A("y"), A("width"), A("height"));
                var rx = Attribute(element, "rx") is not null ? A("rx") : A("ry");
                var ry = Attribute(element, "ry") is not null ? A("ry") : rx;
                if (rx <= 0)
                {
                    return Invariant($"M{x} {y}H{x + w}V{y + h}H{x}Z");
                }
                return Invariant($"M{x + rx} {y}H{x + w - rx}A{rx} {ry} 0 0 1 {x + w} {y + ry}V{y + h - ry}A{rx} {ry} 0 0 1 {x + w - rx} {y + h}")
                    + Invariant($"H{x + rx}A{rx} {ry} 0 0 1 {x} {y + h - ry}V{y + ry}A{rx} {ry} 0 0 1 {x + rx} {y}Z");
            }
            case "polyline":
            case "polygon":
            {
                var points = (Attribute(element, "points") ?? "").Split([' ', ',', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (points.Length < 4)
                {
                    return null;
                }
                var data = "M" + points[0] + " " + points[1];
                for (var i = 2; i + 1 < points.Length; i += 2)
                {
                    data += "L" + points[i] + " " + points[i + 1];
                }
                return element.Name.LocalName == "polygon" ? data + "Z" : data;
            }
            default:
                return null;
        }
    }

    private static string Ellipse(double cx, double cy, double rx, double ry) =>
        Invariant($"M{cx - rx} {cy}A{rx} {ry} 0 1 0 {cx + rx} {cy}A{rx} {ry} 0 1 0 {cx - rx} {cy}Z");

    private static string? Attribute(XElement element, string name) => element.Attribute(name)?.Value.Trim();

    private static double Number(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
