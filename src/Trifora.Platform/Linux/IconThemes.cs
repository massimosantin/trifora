using System.Globalization;

namespace Trifora.Platform.Linux;

/// <summary>
/// The icon theme of the desktop and the themes it inherits from, looked up as
/// the freedesktop.org icon theme specification says: the theme first, then
/// its parents, then <c>hicolor</c>, then <c>pixmaps</c>; in each, the folder
/// of the size asked for, else the nearest one.
/// </summary>
internal sealed class IconThemes
{
    private readonly List<IconTheme> _chain = [];
    private readonly IReadOnlyList<string> _baseDirs;
    private readonly bool _svg;

    /// <param name="name">The theme the desktop uses.</param>
    /// <param name="baseDirs">Where themes are: <c>~/.icons</c>, then the <c>icons</c> folder of each data folder.</param>
    /// <param name="svg">Whether SVG files can be drawn; when not, only PNG files are looked for.</param>
    public IconThemes(string name, IReadOnlyList<string> baseDirs, bool svg)
    {
        _baseDirs = baseDirs;
        _svg = svg;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(string theme)
        {
            if (!seen.Add(theme) || IconTheme.Load(theme, baseDirs) is not { } loaded)
            {
                return;
            }
            _chain.Add(loaded);
            foreach (var parent in loaded.Inherits)
            {
                Add(parent);
            }
        }
        Add(name);
        Add("hicolor");
    }

    /// <summary>The themes looked in, in order.</summary>
    public IEnumerable<string> Names => _chain.Select(t => t.Name);

    /// <summary>
    /// The file of the first of <paramref name="icons"/> a theme has, looking
    /// in each theme in turn: a theme's generic icon wins over a parent's
    /// particular one, as the desktops do.
    /// </summary>
    public string? Find(IEnumerable<string> icons, int size, int scale)
    {
        var names = icons.ToList();
        foreach (var theme in _chain)
        {
            foreach (var icon in names)
            {
                if (theme.Lookup(icon, size, scale, _svg) is { } file)
                {
                    return file;
                }
            }
        }
        foreach (var icon in names)
        {
            foreach (var dir in _baseDirs)
            {
                var pixmap = Path.Combine(Path.GetDirectoryName(dir) ?? dir, "pixmaps", icon + ".png");
                if (File.Exists(pixmap))
                {
                    return pixmap;
                }
            }
        }
        return null;
    }
}

/// <summary>One icon theme: its folders by size and the icons in them.</summary>
internal sealed class IconTheme
{
    private enum Kind { Fixed, Scalable, Threshold }

    private sealed record Folder(int Size, int Scale, Kind Type, int MinSize, int MaxSize, int Threshold)
    {
        public bool Matches(int size, int scale) => scale == Scale && Type switch
        {
            Kind.Fixed => size == Size,
            Kind.Scalable => MinSize <= size && size <= MaxSize,
            _ => Size - Threshold <= size && size <= Size + Threshold,
        };

        public int Distance(int size, int scale)
        {
            var wanted = size * scale;
            return Type switch
            {
                Kind.Fixed => Math.Abs(Size * Scale - wanted),
                Kind.Scalable => wanted < MinSize * Scale ? MinSize * Scale - wanted : wanted > MaxSize * Scale ? wanted - MaxSize * Scale : 0,
                _ => wanted < (Size - Threshold) * Scale ? MinSize * Scale - wanted : wanted > (Size + Threshold) * Scale ? wanted - MaxSize * Scale : 0,
            };
        }
    }

    // Each icon's files, in the order of the theme's folders.
    private readonly Dictionary<string, List<(Folder Folder, string File)>> _icons = new(StringComparer.Ordinal);

    public required string Name { get; init; }
    public required IReadOnlyList<string> Inherits { get; init; }

    /// <summary>The theme of this name in the first base folder that has its <c>index.theme</c>; null when none has.</summary>
    public static IconTheme? Load(string name, IReadOnlyList<string> baseDirs)
    {
        var roots = baseDirs.Select(b => Path.Combine(b, name)).Where(Directory.Exists).ToList();
        var index = roots.Select(r => Path.Combine(r, "index.theme")).FirstOrDefault(File.Exists);
        if (index is null)
        {
            return null;
        }
        var sections = ReadIni(index);
        if (!sections.TryGetValue("Icon Theme", out var header))
        {
            return null;
        }
        static IEnumerable<string> List(Dictionary<string, string> section, string key) =>
            section.TryGetValue(key, out var value) ? value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];

        var theme = new IconTheme { Name = name, Inherits = List(header, "Inherits").ToList() };
        foreach (var folderName in List(header, "Directories").Concat(List(header, "ScaledDirectories")).Distinct(StringComparer.Ordinal))
        {
            if (!sections.TryGetValue(folderName, out var section) || Number(section, "Size") is not { } size)
            {
                continue;
            }
            var type = section.GetValueOrDefault("Type") switch
            {
                "Fixed" => Kind.Fixed,
                "Scalable" => Kind.Scalable,
                _ => Kind.Threshold,
            };
            var folder = new Folder(size, Number(section, "Scale") ?? 1, type,
                Number(section, "MinSize") ?? size, Number(section, "MaxSize") ?? size, Number(section, "Threshold") ?? 2);
            foreach (var root in roots)
            {
                theme.Index(folder, Path.Combine(root, folderName));
            }
        }
        return theme;
    }

    private void Index(Folder folder, string path)
    {
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(path).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        foreach (var file in files)
        {
            var extension = Path.GetExtension(file);
            if (extension is not (".png" or ".svg"))
            {
                continue;
            }
            var icon = Path.GetFileNameWithoutExtension(file);
            if (!_icons.TryGetValue(icon, out var list))
            {
                _icons[icon] = list = [];
            }
            list.Add((folder, file));
        }
    }

    /// <summary>The file of an icon in the folder of this size, else in the nearest (a larger one when two are as near, and a PNG before an SVG).</summary>
    public string? Lookup(string icon, int size, int scale, bool svg)
    {
        if (!_icons.TryGetValue(icon, out var files))
        {
            return null;
        }
        bool Usable(string file) => svg || !file.EndsWith(".svg", StringComparison.Ordinal);
        foreach (var (folder, file) in files)
        {
            if (folder.Matches(size, scale) && Usable(file))
            {
                return file;
            }
        }
        string? best = null;
        var bestDistance = int.MaxValue;
        var bestPixels = 0;
        foreach (var (folder, file) in files)
        {
            if (!Usable(file))
            {
                continue;
            }
            var distance = folder.Distance(size, scale);
            var pixels = folder.Size * folder.Scale;
            var better = distance < bestDistance
                || (distance == bestDistance && pixels > bestPixels)
                || (distance == bestDistance && pixels == bestPixels && best is not null && best.EndsWith(".svg", StringComparison.Ordinal) && file.EndsWith(".png", StringComparison.Ordinal));
            if (better)
            {
                best = file;
                bestDistance = distance;
                bestPixels = pixels;
            }
        }
        return best;
    }

    private static int? Number(Dictionary<string, string> section, string key) =>
        section.TryGetValue(key, out var value) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static Dictionary<string, Dictionary<string, string>> ReadIni(string file)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        Dictionary<string, string>? current = null;
        foreach (var raw in File.ReadLines(file))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }
            if (line[0] == '[' && line[^1] == ']')
            {
                current = sections.TryGetValue(line[1..^1], out var existing) ? existing : sections[line[1..^1]] = new(StringComparer.Ordinal);
                continue;
            }
            var equals = line.IndexOf('=');
            if (current is not null && equals > 0)
            {
                current.TryAdd(line[..equals].Trim(), line[(equals + 1)..].Trim());
            }
        }
        return sections;
    }
}
