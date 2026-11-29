using System.Globalization;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>The columns of a file list. Every column sorts by what it shows.</summary>
/// <remarks>Ported from Bifora's <c>FileColumns.swift</c>.</remarks>
public static class SortKeys
{
    public static IReadOnlyList<SortKey> All { get; } = Enum.GetValues<SortKey>();

    /// <summary>The name saved in the settings, as Bifora saves it: <c>ext</c>, <c>link</c>…</summary>
    public static string RawValue(this SortKey key) => key switch
    {
        SortKey.Extension => "ext",
        SortKey.LinkTarget => "link",
        _ => key.ToString().ToLowerInvariant(),
    };

    /// <summary>The key saved as <paramref name="raw"/>; null for one not known.</summary>
    public static SortKey? FromRawValue(string raw) =>
        All.Where(k => k.RawValue() == raw).Select(k => (SortKey?)k).FirstOrDefault();

    /// <summary>The title of the column, in its header and in the menus.</summary>
    public static string Title(this SortKey key) => key switch
    {
        SortKey.Name => L("Nome"),
        SortKey.Extension => L("Est."),
        SortKey.Size => L("Dimensione"),
        SortKey.Date => L("Modificato"),
        SortKey.Created => L("Creato"),
        SortKey.Changed => L("Attributi cambiati"),
        SortKey.Accessed => L("Ultimo accesso"),
        SortKey.Added => L("Aggiunto"),
        SortKey.Kind => L("Tipo"),
        // Windows has attributes instead of permission bits.
        SortKey.Permissions => OperatingSystem.IsWindows() ? L("Attributi") : L("Permessi"),
        SortKey.Owner => L("Proprietario"),
        SortKey.Group => L("Gruppo"),
        SortKey.LinkTarget => L("Destinazione link"),
        SortKey.Tags => L("Etichette"),
        SortKey.Allocated => L("Su disco"),
        SortKey.Flags => L("Flag"),
        _ => L("Link fisici"),
    };

    /// <summary>What the column shows, for the tooltip of its header.</summary>
    public static string Help(this SortKey key) => key switch
    {
        SortKey.Name => L("Nome del file"),
        SortKey.Extension => L("Estensione del nome"),
        SortKey.Size => L("Dimensione del file; Spazio la calcola per le cartelle"),
        SortKey.Date => L("Data dell'ultima modifica del contenuto"),
        SortKey.Created => L("Data di creazione"),
        SortKey.Changed => L("Ultima modifica di permessi, proprietario o link (ctime)"),
        SortKey.Accessed => L("Data dell'ultima lettura"),
        SortKey.Added => L("Data in cui il file è stato messo nella cartella"),
        SortKey.Kind => L("Tipo di file, secondo l'estensione del nome"),
        SortKey.Permissions => OperatingSystem.IsWindows()
            ? L("Attributi: r sola lettura, a archivio, h nascosto, s di sistema")
            : L("Permessi di lettura, scrittura ed esecuzione; @ attributi estesi, + ACL"),
        SortKey.Owner => L("Utente proprietario"),
        SortKey.Group => L("Gruppo proprietario"),
        SortKey.LinkTarget => L("Dove punta il link simbolico"),
        SortKey.Tags => L("Etichette del Finder"),
        SortKey.Allocated => L("Spazio occupato sul disco"),
        SortKey.Flags => L("Flag del file system (chflags)"),
        _ => L("Numero di link fisici"),
    };

    public static double DefaultWidth(this SortKey key) => key switch
    {
        SortKey.Name => 280,
        SortKey.Extension => 56,
        SortKey.Size or SortKey.Allocated => 86,
        SortKey.Date or SortKey.Created or SortKey.Changed or SortKey.Accessed or SortKey.Added => 126,
        SortKey.Kind => 150,
        SortKey.Permissions => 96,
        SortKey.Owner or SortKey.Group => 80,
        SortKey.LinkTarget => 220,
        SortKey.Tags => 110,
        SortKey.Flags => 90,
        _ => 50,
    };

    public static double MinimumWidth(this SortKey key) => key switch
    {
        SortKey.Name => 120,
        SortKey.Extension or SortKey.Links => 36,
        _ => 60,
    };

    /// <summary>Numbers line up on the right.</summary>
    public static bool IsRightAligned(this SortKey key) => key is SortKey.Size or SortKey.Allocated or SortKey.Links;

    /// <summary>Whether the column needs the <see cref="FileDetails"/> of the rows.</summary>
    public static bool NeedsDetails(this SortKey key) =>
        key is not (SortKey.Name or SortKey.Extension or SortKey.Size or SortKey.Date);

    /// <summary>The columns grouped as the menus list them.</summary>
    public static IReadOnlyList<IReadOnlyList<SortKey>> Groups { get; } =
    [
        [SortKey.Name, SortKey.Extension, SortKey.Size, SortKey.Allocated],
        [SortKey.Date, SortKey.Created, SortKey.Changed, SortKey.Accessed, SortKey.Added],
        [SortKey.Kind, SortKey.Tags, SortKey.LinkTarget],
        [SortKey.Permissions, SortKey.Owner, SortKey.Group, SortKey.Flags, SortKey.Links],
    ];
}

/// <summary>
/// Which columns a panel shows after the name, in which order and how wide.
/// The name is always there and always first.
/// </summary>
/// <remarks>Ported from Bifora's <c>FileColumns.swift</c>. Each side of the window keeps its own, in the settings.</remarks>
public sealed class ColumnLayout : IEquatable<ColumnLayout>
{
    public readonly record struct Column(SortKey Key, double Width)
    {
        public Column(SortKey key) : this(key, key.DefaultWidth())
        {
        }
    }

    private List<Column> _columns;

    public ColumnLayout(IEnumerable<Column> columns)
    {
        var seen = new HashSet<SortKey> { SortKey.Name };
        _columns = columns.Where(c => seen.Add(c.Key)).ToList();
    }

    public ColumnLayout(IEnumerable<SortKey> keys) : this(keys.Select(k => new Column(k)))
    {
    }

    public IReadOnlyList<Column> Columns => _columns;

    /// <summary>Extension, size and date of modification.</summary>
    public static ColumnLayout Standard => new([SortKey.Extension, SortKey.Size, SortKey.Date]);

    public IReadOnlyList<SortKey> Keys => _columns.Select(c => c.Key).ToList();

    public bool Contains(SortKey key) => key == SortKey.Name || _columns.Any(c => c.Key == key);

    public double? WidthOf(SortKey key) => _columns.Where(c => c.Key == key).Select(c => (double?)c.Width).FirstOrDefault();

    /// <summary>The columns whose rows need <see cref="FileDetails"/>.</summary>
    public IReadOnlySet<SortKey> DetailColumns => Keys.Where(k => k.NeedsDetails()).ToHashSet();

    /// <summary>A copy, to change without changing this one.</summary>
    public ColumnLayout Clone() => new(_columns);

    /// <summary>Shows a hidden column, at the end, or hides a shown one. The name cannot be hidden.</summary>
    public void Toggle(SortKey key)
    {
        if (key == SortKey.Name)
        {
            return;
        }
        var index = _columns.FindIndex(c => c.Key == key);
        if (index >= 0)
        {
            _columns.RemoveAt(index);
        }
        else
        {
            _columns.Add(new Column(key));
        }
    }

    public void SetWidth(double width, SortKey key)
    {
        var index = _columns.FindIndex(c => c.Key == key);
        if (index >= 0)
        {
            _columns[index] = _columns[index] with
            {
                Width = Math.Max(key.MinimumWidth(), Math.Round(width, MidpointRounding.AwayFromZero)),
            };
        }
    }

    /// <summary>Puts the shown columns in the order of <paramref name="keys"/>; those not named keep their place after them.</summary>
    public void Reorder(IEnumerable<SortKey> keys)
    {
        var ordered = keys.Distinct().SelectMany(k => _columns.Where(c => c.Key == k).Take(1)).ToList();
        var seen = ordered.Select(c => c.Key).ToHashSet();
        ordered.AddRange(_columns.Where(c => seen.Add(c.Key)));
        _columns = ordered;
    }

    /// <summary>Moves the shown column at <paramref name="from"/> to <paramref name="to"/> (indexes among the shown columns).</summary>
    public void Move(int from, int to)
    {
        if (from < 0 || from >= _columns.Count)
        {
            return;
        }
        var column = _columns[from];
        _columns.RemoveAt(from);
        _columns.Insert(Math.Clamp(to, 0, _columns.Count), column);
    }

    /// <summary>For the settings: "date:126" per column.</summary>
    public IReadOnlyList<string> Encoded =>
        _columns.Select(c => c.Key.RawValue() + ":" + ((long)c.Width).ToString(CultureInfo.InvariantCulture)).ToList();

    /// <summary>Unknown columns are skipped; nothing saved means the standard layout.</summary>
    public static ColumnLayout Decode(IEnumerable<string>? encoded)
    {
        if (encoded is null)
        {
            return Standard;
        }
        var columns = new List<Column>();
        foreach (var entry in encoded)
        {
            var parts = entry.Split(':', 2);
            if (SortKeys.FromRawValue(parts[0]) is not { } key)
            {
                continue;
            }
            var width = parts.Length > 1 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                ? Math.Max(key.MinimumWidth(), value)
                : key.DefaultWidth();
            columns.Add(new Column(key, width));
        }
        return new ColumnLayout(columns);
    }

    public bool Equals(ColumnLayout? other) => other is not null && _columns.SequenceEqual(other._columns);

    public override bool Equals(object? obj) => Equals(obj as ColumnLayout);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var column in _columns)
        {
            hash.Add(column);
        }
        return hash.ToHashCode();
    }

    public override string ToString() => string.Join(", ", Encoded);
}
