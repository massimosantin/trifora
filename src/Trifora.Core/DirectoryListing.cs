using System.Globalization;

namespace Trifora.Core;

public enum SortKey { Name, Extension, Size, Date }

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

    /// <summary>Reads the content of <paramref name="directory"/> (unsorted, without the ".." entry).</summary>
    /// <remarks>
    /// .NET reports dotfiles as hidden on Unix and the Hidden attribute on
    /// Windows, so one rule covers the three systems.
    /// </remarks>
    public static IReadOnlyList<FileItem> Load(string directory, bool showHidden)
    {
        var info = new DirectoryInfo(directory);
        var result = new List<FileItem>();
        foreach (var entry in info.EnumerateFileSystemInfos("*", new EnumerationOptions
        {
            AttributesToSkip = 0,
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
        }))
        {
            var hidden = entry.Attributes.HasFlag(FileAttributes.Hidden) || entry.Name.StartsWith('.');
            if (hidden && !showHidden)
            {
                continue;
            }

            // Links carry the reparse-point attribute on every system: only
            // those need the extra call that reads where they point.
            var isSymlink = entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget is not null;
            var isDirectory = entry is DirectoryInfo;
            if (isSymlink)
            {
                // The entry describes the link itself: follow it to know
                // whether Enter should navigate into it.
                isDirectory = Directory.Exists(entry.FullName);
            }

            result.Add(new FileItem
            {
                Path = entry.FullName,
                Name = entry.Name,
                IsDirectory = isDirectory,
                IsSymlink = isSymlink,
                IsHidden = hidden,
                Size = entry is FileInfo file && !isDirectory ? SafeLength(file) : 0,
                Modified = entry.LastWriteTime,
            });
        }
        return result;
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
        var list = items.ToList();
        var sizes = folderSizes ?? new Dictionary<string, long>();
        list.Sort((a, b) => Compare(a, b, order, sizes));
        return list;
    }

    internal static int CompareNames(string a, string b) =>
        CultureInfo.CurrentCulture.CompareInfo.Compare(a, b, NameOptions);

    private static int Compare(FileItem a, FileItem b, FileSortOrder order, IReadOnlyDictionary<string, long> folderSizes)
    {
        if (a.IsNavigable != b.IsNavigable)
        {
            return a.IsNavigable ? -1 : 1;
        }

        var byName = CompareNames(a.Name, b.Name);
        var primary = order.Key switch
        {
            SortKey.Name => byName,
            SortKey.Extension when !a.IsNavigable => CompareNames(a.Extension, b.Extension),
            SortKey.Size when !a.IsNavigable => a.Size.CompareTo(b.Size),
            SortKey.Size when folderSizes.Count > 0 =>
                folderSizes.GetValueOrDefault(a.Name, -1).CompareTo(folderSizes.GetValueOrDefault(b.Name, -1)),
            SortKey.Date => (a.Modified ?? DateTime.MinValue).CompareTo(b.Modified ?? DateTime.MinValue),
            _ => 0,
        };
        if (primary != 0)
        {
            return order.Descending ? -primary : primary;
        }
        return byName;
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
