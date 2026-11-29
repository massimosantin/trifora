using System.Globalization;
using System.IO.Enumeration;

namespace Trifora.Core;

/// <summary>
/// A column of a file list, and what the list is sorted by. <see cref="Date"/>
/// is the date of modification. New keys go at the end: the settings save them by number.
/// </summary>
public enum SortKey
{
    Name, Extension, Size, Date,
    Created, Changed, Accessed, Added,
    Kind, Permissions, Owner, Group,
    LinkTarget, Tags, Allocated, Flags, Links,
}

/// <remarks>
/// Bifora stores "ascending"; here the flag is <see cref="Descending"/> so that
/// <c>default(FileSortOrder)</c> and <c>new FileSortOrder()</c> mean "by name, ascending".
/// </remarks>
public readonly record struct FileSortOrder(SortKey Key = SortKey.Name, bool Descending = false);

/// <summary>Reads and sorts the content of a directory.</summary>
/// <remarks>Ported from Bifora's <c>DirectoryLoader.swift</c>.</remarks>
public static class DirectoryListing
{
    // Natural, case-insensitive order: "file2" before "file10", like Finder
    // and Bifora's localizedStandardCompare.
    private const CompareOptions NameOptions = CompareOptions.IgnoreCase | CompareOptions.NumericOrdering;

    /// <summary>
    /// Reads the content of <paramref name="directory"/> (unsorted, without the ".." entry).
    /// With <paramref name="details"/>, each row also carries the
    /// <see cref="FileDetails"/> those columns need.
    /// </summary>
    /// <remarks>
    /// .NET reports dotfiles as hidden on Unix and the Hidden attribute on
    /// Windows, so one rule covers the three systems.
    /// </remarks>
    public static IReadOnlyList<FileItem> Load(string directory, bool showHidden, IReadOnlySet<SortKey>? details = null)
    {
        var withDetails = details is { Count: > 0 };
        // The entries as the system gives them, without a FileSystemInfo for
        // each: a folder of tens of thousands of files lists in a fraction
        // of the time (see R-01 in Bifora's TESTING.md).
        var entries = new FileSystemEnumerable<FileItem?>(directory, (ref FileSystemEntry entry) => Item(ref entry, showHidden), new EnumerationOptions
        {
            AttributesToSkip = 0,
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
        });
        var result = new List<FileItem>();
        foreach (var item in entries)
        {
            if (item is not null)
            {
                result.Add(withDetails ? item with { Details = FileDetails.Read(item.Path, details!) } : item);
            }
        }
        return result;
    }

    private static FileItem? Item(ref FileSystemEntry entry, bool showHidden)
    {
        var attributes = entry.Attributes;
        var name = entry.FileName;
        var hidden = attributes.HasFlag(FileAttributes.Hidden) || name.StartsWith('.');
        if (hidden && !showHidden)
        {
            return null;
        }
        if (attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            // Links carry the reparse-point attribute on every system: only
            // those need the extra calls that read where they point.
            return LinkItem(entry.ToFileSystemInfo(), hidden);
        }
        var isDirectory = entry.IsDirectory;
        return new FileItem
        {
            Path = entry.ToFullPath(),
            Name = name.ToString(),
            IsDirectory = isDirectory,
            IsHidden = hidden,
            Size = isDirectory ? 0 : entry.Length,
            Modified = entry.LastWriteTimeUtc.LocalDateTime,
        };
    }

    private static FileItem LinkItem(FileSystemInfo entry, bool hidden)
    {
        var isSymlink = entry.LinkTarget is not null;
        // The entry describes the link itself: follow it to know whether
        // Enter should navigate into it.
        var isDirectory = isSymlink ? Directory.Exists(entry.FullName) : entry is DirectoryInfo;
        return new FileItem
        {
            Path = entry.FullName,
            Name = entry.Name,
            IsDirectory = isDirectory,
            IsSymlink = isSymlink,
            IsHidden = hidden,
            Size = entry is FileInfo file && !isDirectory ? SafeLength(file) : 0,
            Modified = entry.LastWriteTime,
        };
    }

    /// <summary>
    /// Directories first, then files, each group ordered by <paramref name="order"/>.
    /// When sorting by extension or size, directories stay sorted by name.
    /// </summary>
    /// <remarks>
    /// By size, folders in <paramref name="folderSizes"/> (by name) go by
    /// theirs, ahead of those not measured.
    /// </remarks>
    public static IReadOnlyList<FileItem> Sort(
        IEnumerable<FileItem> items, FileSortOrder order, IReadOnlyDictionary<string, long>? folderSizes = null)
    {
        var sizes = folderSizes ?? new Dictionary<string, long>();
        // The collation keys of the names, made once: comparing two of them
        // is a comparison of bytes, where comparing the names themselves goes
        // through the rules of the language each time. Tens of thousands of
        // names sort several times faster.
        // Extensions repeat: one key for each.
        var extensions = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        byte[]? ExtensionKey(string extension)
        {
            if (!extensions.TryGetValue(extension, out var key))
            {
                extensions[extension] = key = SortKeyOf(extension);
            }
            return key;
        }
        var keyed = items.Select(item => new Keyed(item, SortKeyOf(item.Name), order.Key == SortKey.Extension ? ExtensionKey(item.Extension) : null)).ToArray();
        Array.Sort(keyed, (a, b) => Compare(a, b, order, sizes));
        var result = new List<FileItem>(keyed.Length);
        foreach (var entry in keyed)
        {
            result.Add(entry.Item);
        }
        return result;
    }

    internal static int CompareNames(string a, string b) =>
        CultureInfo.CurrentCulture.CompareInfo.Compare(a, b, NameOptions);

    /// <summary>A row with the collation keys of its name and extension; null where the system cannot make them.</summary>
    private readonly record struct Keyed(FileItem Item, byte[]? Name, byte[]? Extension);

    private static byte[]? SortKeyOf(string text)
    {
        try
        {
            return CultureInfo.CurrentCulture.CompareInfo.GetSortKey(text, NameOptions).KeyData;
        }
        catch (Exception e) when (e is ArgumentException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    private static int CompareKeys(byte[]? a, byte[]? b, string x, string y) =>
        a is not null && b is not null ? a.AsSpan().SequenceCompareTo(b) : CompareNames(x, y);

    private static int Compare(Keyed x, Keyed y, FileSortOrder order, IReadOnlyDictionary<string, long> folderSizes)
    {
        var a = x.Item;
        var b = y.Item;
        if (a.IsNavigable != b.IsNavigable)
        {
            return a.IsNavigable ? -1 : 1;
        }

        var byName = CompareKeys(x.Name, y.Name, a.Name, b.Name);
        var primary = order.Key switch
        {
            SortKey.Name => byName,
            SortKey.Extension => a.IsNavigable ? 0 : CompareKeys(x.Extension, y.Extension, a.Extension, b.Extension),
            SortKey.Size when !a.IsNavigable => a.Size.CompareTo(b.Size),
            SortKey.Size when folderSizes.Count > 0 =>
                folderSizes.GetValueOrDefault(a.Name, -1).CompareTo(folderSizes.GetValueOrDefault(b.Name, -1)),
            SortKey.Size => 0,
            SortKey.Date => (a.Modified ?? DateTime.MinValue).CompareTo(b.Modified ?? DateTime.MinValue),
            SortKey.Allocated => a.IsNavigable ? 0 : (a.Details?.Allocated ?? 0).CompareTo(b.Details?.Allocated ?? 0),
            _ => CompareDetails(a.Details, b.Details, order.Key),
        };
        if (primary != 0)
        {
            return order.Descending ? -primary : primary;
        }
        return byName;
    }

    private const FileAttributes ShownAttributes =
        FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive;

    private static int CompareDetails(FileDetails? a, FileDetails? b, SortKey key)
    {
        // Rows without details (an archive, an unreadable file) come first.
        if (a is null || b is null)
        {
            return (a is null ? 0 : 1).CompareTo(b is null ? 0 : 1);
        }
        static int Dates(DateTime? x, DateTime? y) => (x ?? DateTime.MinValue).CompareTo(y ?? DateTime.MinValue);
        return key switch
        {
            SortKey.Created => Dates(a.Created, b.Created),
            SortKey.Changed => Dates(a.Changed, b.Changed),
            SortKey.Accessed => Dates(a.Accessed, b.Accessed),
            SortKey.Added => Dates(a.Added, b.Added),
            SortKey.Kind => CompareNames(a.Kind ?? "", b.Kind ?? ""),
            SortKey.Permissions => a.WindowsAttributes is { } x && b.WindowsAttributes is { } y
                ? (x & ShownAttributes).CompareTo(y & ShownAttributes)
                : (a.Mode & 0xFFF).CompareTo(b.Mode & 0xFFF),
            SortKey.Owner => CompareNames(a.OwnerText(OwnerStyle.Name), b.OwnerText(OwnerStyle.Name)),
            SortKey.Group => CompareNames(a.GroupText(OwnerStyle.Name), b.GroupText(OwnerStyle.Name)),
            SortKey.LinkTarget => CompareNames(a.LinkTarget ?? "", b.LinkTarget ?? ""),
            SortKey.Tags => CompareNames(string.Join(',', a.Tags), string.Join(',', b.Tags)),
            SortKey.Flags => a.Flags.CompareTo(b.Flags),
            SortKey.Links => a.Links.CompareTo(b.Links),
            _ => 0,
        };
    }

    private static long SafeLength(FileInfo file)
    {
        try
        {
            return file.Length;
        }
        catch (IOException)
        {
            // A broken symlink, or a file removed while listing.
            return 0;
        }
    }
}
