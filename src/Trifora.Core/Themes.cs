using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>What a theme gives a colour to. The names are those of Bifora's theme files.</summary>
/// <remarks>Ported from Bifora's <c>Themes.swift</c>; themes exported by one app open in the other.</remarks>
public enum ThemeRole
{
    // The file lists.
    PanelBackground, Text, Folder, Dimmed, Marked, Secret, BrokenLink, Cursor, CursorInactive, Recent,
    // The bar above each list.
    HeaderActive, HeaderInactive, HeaderText,
    // The locations dropdown and the star, apart from the tabs.
    Locations, Bookmarks,
    // The Git column.
    GitStaged, GitUnstaged, GitConflict,
    // The command line and its output.
    CommandBackground, CommandText, OutputBackground, OutputText, OutputCommand,
    // The viewer and the other source windows.
    ViewerBackground, ViewerText,
    SyntaxComment, SyntaxString, SyntaxNumber, SyntaxKeyword, SyntaxPreprocessor,
    SyntaxTag, SyntaxAttribute, SyntaxHeading, SyntaxAdded, SyntaxRemoved,
}

public enum ThemeRoleGroup { Panels, Header, Git, CommandLine, Viewer, Syntax }

public static class ThemeRoles
{
    /// <summary>The key of a role in theme files: <c>panelBackground</c>.</summary>
    public static string Key(this ThemeRole role)
    {
        var name = role.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    public static ThemeRole? FromKey(string key) =>
        key.Length > 0 && Enum.TryParse<ThemeRole>(char.ToUpperInvariant(key[0]) + key[1..], out var role) && role.Key() == key
            ? role
            : null;

    public static ThemeRoleGroup Group(this ThemeRole role) => role switch
    {
        <= ThemeRole.Recent => ThemeRoleGroup.Panels,
        <= ThemeRole.Bookmarks => ThemeRoleGroup.Header,
        <= ThemeRole.GitConflict => ThemeRoleGroup.Git,
        <= ThemeRole.OutputCommand => ThemeRoleGroup.CommandLine,
        <= ThemeRole.ViewerText => ThemeRoleGroup.Viewer,
        _ => ThemeRoleGroup.Syntax,
    };
}

/// <summary>
/// A colour for the light appearance and one for the dark, as <c>#RRGGBB</c>
/// or <c>#RRGGBBAA</c>; one left null is the colour of the system theme there.
/// </summary>
public sealed record ThemeColor(
    [property: JsonPropertyName("light")] string? Light,
    [property: JsonPropertyName("dark")] string? Dark)
{
    /// <summary>The same in both appearances.</summary>
    public static ThemeColor Of(string both) => new(both, both);

    public string? Value(bool dark) => dark ? Dark : Light;

    /// <summary>Red, green, blue and alpha of <c>#RGB</c>, <c>#RRGGBB</c> or <c>#RRGGBBAA</c>, 0…1.</summary>
    public static (double Red, double Green, double Blue, double Alpha)? Components(string hex)
    {
        var text = hex.Trim();
        if (text.StartsWith('#'))
        {
            text = text[1..];
        }
        if (text.Length == 3)
        {
            text = string.Concat(text.Select(c => $"{c}{c}"));
        }
        if (text.Length is not (6 or 8) || !ulong.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }
        var full = text.Length == 6 ? value << 8 | 0xFF : value;
        double Part(int shift) => ((full >> shift) & 0xFF) / 255.0;
        return (Part(24), Part(16), Part(8), Part(0));
    }

    /// <summary><c>#RRGGBB</c>, or <c>#RRGGBBAA</c> when not opaque.</summary>
    public static string Hex(double red, double green, double blue, double alpha = 1)
    {
        static string Byte(double v) => ((int)Math.Round(Math.Clamp(v, 0, 1) * 255, MidpointRounding.AwayFromZero)).ToString("X2", CultureInfo.InvariantCulture);
        return "#" + Byte(red) + Byte(green) + Byte(blue) + (alpha < 0.999 ? Byte(alpha) : "");
    }
}

/// <summary>Names that match <see cref="Patterns"/> (as for Select Group, <c>*.zip;*.7z</c>) are written in <see cref="Color"/>.</summary>
public sealed record FileColorRule(
    [property: JsonPropertyName("patterns")] string Patterns,
    [property: JsonPropertyName("color")] ThemeColor Color);

/// <summary>The colours of Trifora: those of its parts, and those of names by kind.</summary>
public sealed record Theme
{
    public const string SystemId = "system";

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("colors")]
    public IReadOnlyDictionary<string, ThemeColor> Colors { get; init; } = new Dictionary<string, ThemeColor>();

    [JsonPropertyName("files")]
    public IReadOnlyList<FileColorRule> Files { get; init; } = [];

    public static Theme Make(string id, string name, IReadOnlyDictionary<ThemeRole, ThemeColor>? colors = null, IReadOnlyList<FileColorRule>? files = null) => new()
    {
        Id = id,
        Name = name,
        Colors = (colors ?? new Dictionary<ThemeRole, ThemeColor>()).ToDictionary(c => c.Key.Key(), c => c.Value),
        Files = files ?? [],
    };

    [JsonIgnore]
    public bool IsBuiltIn => BuiltIn.Any(t => t.Id == Id);

    public ThemeColor? Color(ThemeRole role) => Colors.GetValueOrDefault(role.Key());

    /// <summary>A copy with the colour of a role changed; null, or one with neither value, removes it.</summary>
    public Theme WithColor(ThemeRole role, ThemeColor? color)
    {
        var colors = Colors.ToDictionary(c => c.Key, c => c.Value);
        if (color is null || (color.Light is null && color.Dark is null))
        {
            colors.Remove(role.Key());
        }
        else
        {
            colors[role.Key()] = color;
        }
        return this with { Colors = colors };
    }

    /// <summary>The colour of a name, by the first rule it matches; folders never.</summary>
    public ThemeColor? FileColor(string name, bool isDirectory) =>
        isDirectory ? null : Files.FirstOrDefault(r => Wildcard.Matches(name, r.Patterns))?.Color;

    // Ready-made

    public static IReadOnlyList<Theme> BuiltIn => [System, Classic, Solarized, Contrast];

    public static Theme? BuiltInWithId(string id) => BuiltIn.FirstOrDefault(t => t.Id == id);

    /// <summary>The colours of the system, as Bifora had them before themes.</summary>
    public static Theme System => Make(SystemId, L("Sistema"));

    private const string Archives = "*.zip;*.tar;*.gz;*.tgz;*.bz2;*.xz;*.7z;*.rar;*.dmg;*.pkg";
    private const string Pictures = "*.png;*.jpg;*.jpeg;*.gif;*.heic;*.tif;*.tiff;*.webp;*.svg;*.pdf";
    private const string Scripts = "*.sh;*.command;*.zsh;*.bash;*.py;*.rb;*.pl;Makefile;Dockerfile";

    private static ThemeColor C(string both) => ThemeColor.Of(both);
    private static ThemeColor Both(string light, string dark) => new(light, dark);

    /// <summary>Blue background and cyan names, as on the commanders of DOS; the same in light and dark.</summary>
    public static Theme Classic => Make("classic", L("Classico blu"), new Dictionary<ThemeRole, ThemeColor>
    {
        [ThemeRole.PanelBackground] = C("#000080"), [ThemeRole.Text] = C("#55FFFF"), [ThemeRole.Folder] = C("#FFFFFF"),
        [ThemeRole.Dimmed] = C("#00AAAA"), [ThemeRole.Marked] = C("#FFFF55"), [ThemeRole.Secret] = C("#FF55FF"),
        [ThemeRole.BrokenLink] = C("#FF5555"),
        [ThemeRole.Cursor] = C("#00AAAAB3"), [ThemeRole.CursorInactive] = C("#00AAAA4D"), [ThemeRole.Recent] = C("#AAAA0040"),
        [ThemeRole.HeaderActive] = C("#00AAAA"), [ThemeRole.HeaderInactive] = C("#000060"), [ThemeRole.HeaderText] = C("#000000"),
        [ThemeRole.Locations] = C("#00AAAA"), [ThemeRole.Bookmarks] = C("#AAAA00"),
        [ThemeRole.GitStaged] = C("#55FF55"), [ThemeRole.GitUnstaged] = C("#FFFF55"), [ThemeRole.GitConflict] = C("#FF5555"),
        [ThemeRole.CommandBackground] = C("#000000"), [ThemeRole.CommandText] = C("#AAAAAA"),
        [ThemeRole.OutputBackground] = C("#000000"), [ThemeRole.OutputText] = C("#AAAAAA"), [ThemeRole.OutputCommand] = C("#FFFF55"),
        [ThemeRole.ViewerBackground] = C("#000080"), [ThemeRole.ViewerText] = C("#FFFFFF"),
        [ThemeRole.SyntaxComment] = C("#AAAAAA"), [ThemeRole.SyntaxString] = C("#FFFF55"), [ThemeRole.SyntaxNumber] = C("#FF55FF"),
        [ThemeRole.SyntaxKeyword] = C("#55FFFF"), [ThemeRole.SyntaxPreprocessor] = C("#FF5555"), [ThemeRole.SyntaxTag] = C("#55FFFF"),
        [ThemeRole.SyntaxAttribute] = C("#55FF55"), [ThemeRole.SyntaxHeading] = C("#FFFF55"),
        [ThemeRole.SyntaxAdded] = C("#55FF55"), [ThemeRole.SyntaxRemoved] = C("#FF5555"),
    }, [new(Archives, C("#FF55FF")), new(Scripts, C("#55FF55")), new(Pictures, C("#FFFF55"))]);

    /// <summary>The palette of Ethan Schoonover, light and dark.</summary>
    public static Theme Solarized
    {
        get
        {
            const string blue = "#268BD2", red = "#DC322F", green = "#859900", yellow = "#B58900", violet = "#6C71C4",
                magenta = "#D33682", cyan = "#2AA198", orange = "#CB4B16";
            return Make("solarized", "Solarized", new Dictionary<ThemeRole, ThemeColor>
            {
                [ThemeRole.PanelBackground] = Both("#FDF6E3", "#002B36"), [ThemeRole.Text] = Both("#586E75", "#93A1A1"), [ThemeRole.Folder] = C(blue),
                [ThemeRole.Dimmed] = Both("#93A1A1", "#586E75"), [ThemeRole.Marked] = C(red), [ThemeRole.Secret] = C(violet),
                [ThemeRole.BrokenLink] = C(orange),
                [ThemeRole.Cursor] = Both("#268BD247", "#268BD259"), [ThemeRole.CursorInactive] = Both("#93A1A133", "#586E7540"), [ThemeRole.Recent] = C("#B5890033"),
                [ThemeRole.HeaderActive] = C(blue), [ThemeRole.HeaderInactive] = Both("#EEE8D5", "#073642"), [ThemeRole.HeaderText] = Both("#FDF6E3", "#FDF6E3"),
                [ThemeRole.Locations] = C(violet), [ThemeRole.Bookmarks] = C(yellow),
                [ThemeRole.GitStaged] = C(green), [ThemeRole.GitUnstaged] = C(yellow), [ThemeRole.GitConflict] = C(red),
                [ThemeRole.CommandBackground] = Both("#EEE8D5", "#073642"), [ThemeRole.CommandText] = Both("#586E75", "#93A1A1"),
                [ThemeRole.OutputBackground] = Both("#FDF6E3", "#002B36"), [ThemeRole.OutputText] = Both("#657B83", "#839496"), [ThemeRole.OutputCommand] = C(blue),
                [ThemeRole.ViewerBackground] = Both("#FDF6E3", "#002B36"), [ThemeRole.ViewerText] = Both("#657B83", "#839496"),
                [ThemeRole.SyntaxComment] = Both("#93A1A1", "#586E75"), [ThemeRole.SyntaxString] = C(cyan), [ThemeRole.SyntaxNumber] = C(magenta),
                [ThemeRole.SyntaxKeyword] = C(green), [ThemeRole.SyntaxPreprocessor] = C(orange), [ThemeRole.SyntaxTag] = C(blue),
                [ThemeRole.SyntaxAttribute] = C(yellow), [ThemeRole.SyntaxHeading] = C(violet),
                [ThemeRole.SyntaxAdded] = C(green), [ThemeRole.SyntaxRemoved] = C(red),
            }, [new(Archives, C(magenta)), new(Scripts, C(green)), new(Pictures, C(yellow))]);
        }
    }

    /// <summary>Black on white, or white on black, and strong colours.</summary>
    public static Theme Contrast => Make("contrast", L("Alto contrasto"), new Dictionary<ThemeRole, ThemeColor>
    {
        [ThemeRole.PanelBackground] = Both("#FFFFFF", "#000000"), [ThemeRole.Text] = Both("#000000", "#FFFFFF"), [ThemeRole.Folder] = Both("#0000CC", "#66CCFF"),
        [ThemeRole.Dimmed] = Both("#555555", "#AAAAAA"), [ThemeRole.Marked] = Both("#CC0000", "#FF5555"), [ThemeRole.Secret] = Both("#8800AA", "#FF77FF"),
        [ThemeRole.BrokenLink] = Both("#CC5500", "#FFAA00"),
        [ThemeRole.Cursor] = Both("#0000FF40", "#FFFF0059"), [ThemeRole.CursorInactive] = Both("#00000026", "#FFFFFF33"), [ThemeRole.Recent] = Both("#FFCC0059", "#AA880066"),
        [ThemeRole.HeaderActive] = Both("#0000CC", "#FFFF00"), [ThemeRole.HeaderInactive] = Both("#DDDDDD", "#333333"), [ThemeRole.HeaderText] = Both("#FFFFFF", "#000000"),
        [ThemeRole.Locations] = Both("#8800AA", "#FF77FF"), [ThemeRole.Bookmarks] = Both("#AA5500", "#FFAA00"),
        [ThemeRole.GitStaged] = Both("#007700", "#55FF55"), [ThemeRole.GitUnstaged] = Both("#AA5500", "#FFAA00"), [ThemeRole.GitConflict] = Both("#CC0000", "#FF5555"),
        [ThemeRole.CommandBackground] = Both("#FFFFFF", "#000000"), [ThemeRole.CommandText] = Both("#000000", "#FFFFFF"),
        [ThemeRole.OutputBackground] = Both("#FFFFFF", "#000000"), [ThemeRole.OutputText] = Both("#000000", "#FFFFFF"), [ThemeRole.OutputCommand] = Both("#0000CC", "#FFFF00"),
        [ThemeRole.ViewerBackground] = Both("#FFFFFF", "#000000"), [ThemeRole.ViewerText] = Both("#000000", "#FFFFFF"),
        [ThemeRole.SyntaxComment] = Both("#007700", "#55FF55"), [ThemeRole.SyntaxString] = Both("#AA0000", "#FF7777"), [ThemeRole.SyntaxNumber] = Both("#0000CC", "#77AAFF"),
        [ThemeRole.SyntaxKeyword] = Both("#880088", "#FF77FF"), [ThemeRole.SyntaxPreprocessor] = Both("#AA5500", "#FFAA00"), [ThemeRole.SyntaxTag] = Both("#0000CC", "#77AAFF"),
        [ThemeRole.SyntaxAttribute] = Both("#006666", "#55FFFF"), [ThemeRole.SyntaxHeading] = Both("#880088", "#FF77FF"),
        [ThemeRole.SyntaxAdded] = Both("#007700", "#55FF55"), [ThemeRole.SyntaxRemoved] = Both("#AA0000", "#FF7777"),
    });
}

/// <summary>The themes made by the user, kept as JSON, and their files.</summary>
public static class ThemeLibrary
{
    public static string Encode(IReadOnlyList<Theme> themes) =>
        JsonSerializer.Serialize(themes.ToList(), ThemeJson.Default.ListTheme);

    public static IReadOnlyList<Theme> Decode(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, ThemeJson.Default.ListTheme) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// A theme read from a file: one theme, or the first of a list. Roles it
    /// does not know and colours it cannot read are left out; it gets a new
    /// id, so it never replaces a theme already there.
    /// </summary>
    public static Theme? Import(string json, string newId)
    {
        Theme? theme = null;
        try
        {
            theme = JsonSerializer.Deserialize(json, ThemeJson.Default.Theme);
        }
        catch (JsonException)
        {
            try
            {
                theme = JsonSerializer.Deserialize(json, ThemeJson.Default.ListTheme)?.FirstOrDefault();
            }
            catch (JsonException)
            {
            }
        }
        if (theme is null)
        {
            return null;
        }
        static string? Valid(string? hex) => hex is not null && ThemeColor.Components(hex) is not null ? hex : null;
        var colors = new Dictionary<string, ThemeColor>();
        foreach (var (key, color) in theme.Colors)
        {
            if (ThemeRoles.FromKey(key) is null)
            {
                continue;
            }
            var clean = new ThemeColor(Valid(color.Light), Valid(color.Dark));
            if (clean.Light is not null || clean.Dark is not null)
            {
                colors[key] = clean;
            }
        }
        var name = theme.Name?.Trim() ?? "";
        return theme with
        {
            Id = newId,
            Name = name.Length == 0 ? L("Tema importato") : name,
            Colors = colors,
            Files = theme.Files.Where(f => !string.IsNullOrWhiteSpace(f.Patterns)).ToList(),
        };
    }

    /// <summary>
    /// The colour of a new rule: one that reads well on the background of the
    /// theme, blue on a light one, orange on a dark one, in each appearance.
    /// </summary>
    public static ThemeColor NewRuleColor(Theme theme)
    {
        static string Pick(string? hex, bool dark)
        {
            var isDark = hex is not null && ThemeColor.Components(hex) is { } c ? 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue < 0.5 : dark;
            return isDark ? "#FFAA55" : "#0066CC";
        }
        var background = theme.Color(ThemeRole.PanelBackground);
        return new ThemeColor(Pick(background?.Light, dark: false), Pick(background?.Dark, dark: true));
    }

    /// <summary><paramref name="name"/>, or "name 2", "name 3"… when it is taken.</summary>
    public static string UniqueName(string name, IEnumerable<Theme> themes)
    {
        var taken = themes.Select(t => t.Name).ToHashSet();
        if (!taken.Contains(name))
        {
            return name;
        }
        var number = 2;
        while (taken.Contains($"{name} {number}"))
        {
            number++;
        }
        return $"{name} {number}";
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Theme))]
[JsonSerializable(typeof(List<Theme>), TypeInfoPropertyName = "ListTheme")]
internal sealed partial class ThemeJson : JsonSerializerContext;
