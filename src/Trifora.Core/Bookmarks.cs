namespace Trifora.Core;

/// <summary>A directory to jump to, with the name it goes by in the menu.</summary>
/// <remarks>Ported from Bifora's <c>Bookmarks.swift</c>.</remarks>
public sealed record Bookmark(string Title, string Path)
{
    /// <summary>A bookmark named after the directory itself.</summary>
    public static Bookmark For(string directory)
    {
        var standard = Paths.Standardize(directory);
        return new Bookmark(Paths.LastComponent(standard), standard);
    }
}

/// <summary>The bookmarks: an ordered list of directories shared by both panels.</summary>
public sealed class BookmarkList
{
    private readonly List<Bookmark> _items;

    public BookmarkList(IEnumerable<Bookmark>? items = null) => _items = items?.ToList() ?? [];

    public IReadOnlyList<Bookmark> Items => _items;

    /// <summary>Reads the list as kept in the settings; entries without a path are dropped.</summary>
    public static BookmarkList Decode(IEnumerable<IReadOnlyDictionary<string, string>>? encoded)
    {
        var items = new List<Bookmark>();
        foreach (var entry in encoded ?? [])
        {
            if (!entry.TryGetValue("path", out var path) || string.IsNullOrEmpty(path))
            {
                continue;
            }
            entry.TryGetValue("title", out var title);
            items.Add(new Bookmark(string.IsNullOrEmpty(title) ? Paths.LastComponent(path) : title, path));
        }
        return new BookmarkList(items);
    }

    public IReadOnlyList<Dictionary<string, string>> Encode() =>
        _items.Select(b => new Dictionary<string, string> { ["title"] = b.Title, ["path"] = b.Path }).ToList();

    /// <summary>The position of the bookmark for a directory, if it has one.</summary>
    public int? IndexOf(string directory)
    {
        var index = _items.FindIndex(b => Paths.Same(b.Path, directory));
        return index < 0 ? null : index;
    }

    /// <summary>Adds a directory at the end. Returns false when it is already there.</summary>
    public bool Add(string directory, string? title = null)
    {
        if (IndexOf(directory) is not null)
        {
            return false;
        }
        var bookmark = Bookmark.For(directory);
        var trimmed = title?.Trim();
        _items.Add(string.IsNullOrEmpty(trimmed) ? bookmark : bookmark with { Title = trimmed });
        return true;
    }

    public void RemoveAt(int index)
    {
        if (index >= 0 && index < _items.Count)
        {
            _items.RemoveAt(index);
        }
    }

    /// <summary>
    /// Moves a bookmark one place up (<paramref name="offset"/> -1) or down (+1).
    /// Returns its new position, or null when it cannot move that way.
    /// </summary>
    public int? Move(int index, int offset)
    {
        var target = index + offset;
        if (index < 0 || index >= _items.Count || target < 0 || target >= _items.Count)
        {
            return null;
        }
        (_items[index], _items[target]) = (_items[target], _items[index]);
        return target;
    }

    /// <summary>Changes the name; an empty one goes back to the name of the directory.</summary>
    public void Rename(int index, string title)
    {
        if (index < 0 || index >= _items.Count)
        {
            return;
        }
        var trimmed = title.Trim();
        _items[index] = _items[index] with
        {
            Title = trimmed.Length == 0 ? Paths.LastComponent(_items[index].Path) : trimmed,
        };
    }

    /// <summary>Changes the directory, <c>~</c> allowed. An empty or relative path is ignored.</summary>
    public void SetPath(int index, string path)
    {
        if (index < 0 || index >= _items.Count)
        {
            return;
        }
        var expanded = Paths.ExpandTilde(path.Trim());
        if (expanded.Length == 0 || !System.IO.Path.IsPathFullyQualified(expanded))
        {
            return;
        }
        _items[index] = _items[index] with { Path = Paths.Standardize(expanded) };
    }
}

/// <summary>
/// The folders visited lately, by both panels and every tab: the latest
/// first, each once, up to <see cref="Limit"/>. Local folders by path,
/// others (a server, later) by their address.
/// </summary>
public sealed class FolderHistory
{
    private readonly List<string> _entries;

    public FolderHistory(IEnumerable<string>? entries = null, int limit = 40)
    {
        Limit = limit;
        _entries = (entries ?? []).Take(limit).ToList();
    }

    public int Limit { get; }
    public IReadOnlyList<string> Entries => _entries;

    /// <summary>Notes a visit: the folder moves to the top.</summary>
    public void Add(string location)
    {
        var entry = Entry(location);
        _entries.RemoveAll(e => string.Equals(e, entry, IsAddress(entry) ? StringComparison.Ordinal : Paths.Comparison));
        _entries.Insert(0, entry);
        if (_entries.Count > Limit)
        {
            _entries.RemoveRange(Limit, _entries.Count - Limit);
        }
    }

    public void Clear() => _entries.Clear();

    public static string Entry(string location) => IsAddress(location) ? location : Paths.Standardize(location);

    /// <summary>An address such as <c>sftp://host/folder</c>, rather than a local path.</summary>
    public static bool IsAddress(string entry) => entry.Contains("://", StringComparison.Ordinal);
}
