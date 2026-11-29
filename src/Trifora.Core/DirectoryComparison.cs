using System.Text;

namespace Trifora.Core;

/// <summary>What a file or folder is on one side of a comparison.</summary>
/// <param name="Size">Bytes of a file; for a symbolic link, the length of its target.</param>
/// <param name="Modified">The modification date, in UTC.</param>
/// <remarks>Ported from Bifora's <c>DirectoryComparison.swift</c>.</remarks>
public sealed record ComparedItem(string Path, string Name, ComparedItem.Kinds Kind, long Size = 0, DateTime? Modified = null)
{
    public enum Kinds { File, Directory, Symlink, Other }
}

/// <summary>How the two sides of a row compare.</summary>
public enum ComparisonState
{
    LeftOnly,
    RightOnly,
    /// <summary>Same size and date (or same content, when compared by content).</summary>
    Equal,
    LeftNewer,
    RightNewer,
    /// <summary>Not the same, with no date to tell which is newer.</summary>
    Different,
    /// <summary>A file on one side, a folder on the other.</summary>
    KindMismatch,
    /// <summary>A folder whose content could not be read on one of the sides.</summary>
    Unreadable,
}

/// <summary>What synchronizing does with a row.</summary>
public enum SyncAction { None, CopyToRight, CopyToLeft, DeleteLeft, DeleteRight }

/// <summary>Which way the files go when synchronizing.</summary>
public enum SyncDirection { Both, LeftToRight, RightToLeft }

/// <summary>
/// One row of a comparison: a path found on the left, on the right or on
/// both sides.
/// </summary>
/// <param name="Path">Relative to the two folders compared, components joined by "/" on every system.</param>
public sealed record ComparisonEntry(string Path, ComparedItem? Left, ComparedItem? Right, ComparisonState State)
{
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];

    /// <summary>True when the row is a folder on every side where it exists.</summary>
    public bool IsDirectory =>
        (Left is null || Left.Kind == ComparedItem.Kinds.Directory) && (Right is null || Right.Kind == ComparedItem.Kinds.Directory);

    /// <summary>
    /// The action a synchronization in <paramref name="direction"/> starts
    /// from. With <paramref name="deleteExtra"/>, a one-way synchronization
    /// makes the destination a copy of the source: what the source lacks is
    /// deleted and what differs is overwritten, newer or not.
    /// </summary>
    public SyncAction ProposedAction(SyncDirection direction, bool deleteExtra = false) => direction switch
    {
        SyncDirection.Both => State switch
        {
            ComparisonState.LeftOnly or ComparisonState.LeftNewer => SyncAction.CopyToRight,
            ComparisonState.RightOnly or ComparisonState.RightNewer => SyncAction.CopyToLeft,
            _ => SyncAction.None,
        },
        SyncDirection.LeftToRight => State switch
        {
            ComparisonState.LeftOnly or ComparisonState.LeftNewer or ComparisonState.Different => SyncAction.CopyToRight,
            ComparisonState.RightOnly => deleteExtra ? SyncAction.DeleteRight : SyncAction.None,
            ComparisonState.RightNewer or ComparisonState.KindMismatch => deleteExtra ? SyncAction.CopyToRight : SyncAction.None,
            _ => SyncAction.None,
        },
        _ => State switch
        {
            ComparisonState.RightOnly or ComparisonState.RightNewer or ComparisonState.Different => SyncAction.CopyToLeft,
            ComparisonState.LeftOnly => deleteExtra ? SyncAction.DeleteLeft : SyncAction.None,
            ComparisonState.LeftNewer or ComparisonState.KindMismatch => deleteExtra ? SyncAction.CopyToLeft : SyncAction.None,
            _ => SyncAction.None,
        },
    };

    /// <summary>
    /// Whether <paramref name="action"/> can be chosen for this row: a copy
    /// needs its source, a deletion something to delete. Nothing is done to
    /// a folder that could not be read, since what it holds is unknown.
    /// </summary>
    public bool Allows(SyncAction action)
    {
        if (State == ComparisonState.Unreadable)
        {
            return action == SyncAction.None;
        }
        return action switch
        {
            SyncAction.CopyToRight or SyncAction.DeleteLeft => Left is not null,
            SyncAction.CopyToLeft or SyncAction.DeleteRight => Right is not null,
            _ => true,
        };
    }
}

/// <summary>The choices that shape a comparison.</summary>
public sealed record ComparisonOptions
{
    /// <summary>Goes into the folders found on both sides.</summary>
    public bool IncludeSubfolders { get; init; } = true;

    /// <summary>
    /// Files of the same size are read and compared byte by byte: equal
    /// content means equal files, whatever their dates.
    /// </summary>
    public bool ByContent { get; init; }

    /// <summary>Only size (and content) count, never the date.</summary>
    public bool IgnoreDates { get; init; }

    /// <summary>
    /// Dates exactly one hour apart count as equal, as happens after a
    /// change of daylight saving time on volumes that store local time.
    /// </summary>
    public bool IgnoreHourShift { get; init; }

    public bool IncludeHidden { get; init; }

    /// <summary>
    /// Names of the files to compare, as <c>*.txt; *.md</c>; empty for all.
    /// Folders are always compared.
    /// </summary>
    public string Pattern { get; init; } = "";

    /// <summary>
    /// Dates closer than this are equal: some volumes keep them to the
    /// second, FAT to two seconds.
    /// </summary>
    public TimeSpan DateTolerance { get; init; } = TimeSpan.FromSeconds(2);
}

/// <summary>
/// Compares two folders, and the folders inside them, by name. Create it,
/// then call <see cref="Run"/> on a background thread; <see cref="Cancel"/>
/// may be called from any thread meanwhile.
/// </summary>
/// <remarks>Ported from Bifora's <c>DirectoryComparison.swift</c>.</remarks>
public sealed class DirectoryComparison
{
    private volatile bool _cancelled;
    private bool _caseSensitive = true;
    private List<ComparisonEntry> _entries = [];

    public DirectoryComparison(string left, string right, ComparisonOptions options)
    {
        Left = Paths.Standardize(left);
        Right = Paths.Standardize(right);
        Options = options;
    }

    public string Left { get; }
    public string Right { get; }
    public ComparisonOptions Options { get; }

    /// <summary>
    /// Called on the thread of <see cref="Run"/> with each folder it reads,
    /// relative to the two compared.
    /// </summary>
    public Action<string>? OnFolder { get; set; }

    public bool IsCancelled => _cancelled;

    /// <summary>Thread-safe: may be called while <see cref="Run"/> is executing.</summary>
    public void Cancel() => _cancelled = true;

    /// <summary>
    /// The rows in the order of a tree: in every folder the subfolders
    /// first, then the files, each by name; a folder found on one side only
    /// is followed by what it holds. Folders found on both sides have no
    /// row of their own: only what differs inside them does.
    /// </summary>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    /// <exception cref="IOException">When one of the two folders cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">When one of the two folders may not be read.</exception>
    public IReadOnlyList<ComparisonEntry> Run()
    {
        // A name matches whatever its capitals when either volume ignores them.
        _caseSensitive = NameMatching.IsCaseSensitive(Left) && NameMatching.IsCaseSensitive(Right);
        _entries = [];
        var leftItems = Read(Left);
        var rightItems = Read(Right);
        Walk("", leftItems, rightItems);
        return _entries;
    }

    // Walking

    private void Walk(string path, IReadOnlyList<ComparedItem>? leftItems, IReadOnlyList<ComparedItem>? rightItems)
    {
        CheckCancelled();
        OnFolder?.Invoke(path);
        foreach (var (l, r) in Pairs(leftItems ?? [], rightItems ?? []))
        {
            CheckCancelled();
            var name = (l ?? r)!.Name;
            var childPath = path.Length == 0 ? name : path + "/" + name;
            var leftIsFolder = l?.Kind == ComparedItem.Kinds.Directory;
            var rightIsFolder = r?.Kind == ComparedItem.Kinds.Directory;

            if (l is not null && r is not null && !(leftIsFolder && rightIsFolder))
            {
                _entries.Add(new ComparisonEntry(childPath, l, r, Compare(l, r)));
                continue;
            }
            if (l is null || r is null)
            {
                var item = (l ?? r)!;
                var state = l is not null ? ComparisonState.LeftOnly : ComparisonState.RightOnly;
                _entries.Add(new ComparisonEntry(childPath, l, r, state));
                if (item.Kind != ComparedItem.Kinds.Directory || !Options.IncludeSubfolders)
                {
                    continue;
                }
                // A folder on one side only, then all it holds.
                if (TryRead(item.Path) is not { } content)
                {
                    _entries[^1] = _entries[^1] with { State = ComparisonState.Unreadable };
                    continue;
                }
                Walk(childPath, l is not null ? content : null, r is not null ? content : null);
                continue;
            }
            // A folder on both sides.
            if (!Options.IncludeSubfolders)
            {
                continue;
            }
            var leftContent = TryRead(l.Path);
            var rightContent = TryRead(r.Path);
            if (leftContent is null || rightContent is null)
            {
                _entries.Add(new ComparisonEntry(childPath, l, r, ComparisonState.Unreadable));
                continue;
            }
            Walk(childPath, leftContent, rightContent);
        }
    }

    /// <summary>The items of the two sides that go together, in the order of the rows.</summary>
    private List<(ComparedItem? Left, ComparedItem? Right)> Pairs(IReadOnlyList<ComparedItem> leftItems, IReadOnlyList<ComparedItem> rightItems)
    {
        var byKey = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<(ComparedItem? Left, ComparedItem? Right)>();
        foreach (var item in leftItems)
        {
            byKey.TryAdd(NameMatching.Key(item.Name, _caseSensitive), result.Count);
            result.Add((item, null));
        }
        foreach (var item in rightItems)
        {
            if (byKey.Remove(NameMatching.Key(item.Name, _caseSensitive), out var index))
            {
                result[index] = (result[index].Left, item);
            }
            else
            {
                result.Add((null, item));
            }
        }
        return result
            .OrderBy(pair => IsFolderRow(pair) ? 0 : 1)
            .ThenBy(pair => (pair.Left ?? pair.Right)!.Name, Comparer<string>.Create(DirectoryListing.CompareNames))
            .ToList();
    }

    private static bool IsFolderRow((ComparedItem? Left, ComparedItem? Right) pair) =>
        (pair.Left is null || pair.Left.Kind == ComparedItem.Kinds.Directory)
        && (pair.Right is null || pair.Right.Kind == ComparedItem.Kinds.Directory);

    // Comparing

    private enum Order { Same, LeftNewer, RightNewer }

    private ComparisonState Compare(ComparedItem l, ComparedItem r)
    {
        if (l.Kind != r.Kind)
        {
            return l.Kind == ComparedItem.Kinds.Directory || r.Kind == ComparedItem.Kinds.Directory
                ? ComparisonState.KindMismatch
                : ComparisonState.Different;
        }
        var order = Options.IgnoreDates ? Order.Same : DateOrder(l.Modified, r.Modified);
        if (l.Kind == ComparedItem.Kinds.Symlink)
        {
            return LinkTarget(l.Path) == LinkTarget(r.Path) ? ComparisonState.Equal : State(order);
        }
        if (Options.ByContent && l.Kind == ComparedItem.Kinds.File)
        {
            if (l.Size == r.Size && SameContent(l.Path, r.Path, () => IsCancelled))
            {
                return ComparisonState.Equal;
            }
            return State(order);
        }
        if (order == Order.Same)
        {
            return l.Size == r.Size ? ComparisonState.Equal : ComparisonState.Different;
        }
        return State(order);
    }

    private static ComparisonState State(Order order) => order switch
    {
        Order.LeftNewer => ComparisonState.LeftNewer,
        Order.RightNewer => ComparisonState.RightNewer,
        _ => ComparisonState.Different,
    };

    private Order DateOrder(DateTime? l, DateTime? r)
    {
        if (l is not { } left || r is not { } right)
        {
            return Order.Same;
        }
        var difference = left - right;
        var tolerance = Options.DateTolerance;
        if (difference.Duration() <= tolerance)
        {
            return Order.Same;
        }
        if (Options.IgnoreHourShift && (difference.Duration() - TimeSpan.FromHours(1)).Duration() <= tolerance)
        {
            return Order.Same;
        }
        return difference > TimeSpan.Zero ? Order.LeftNewer : Order.RightNewer;
    }

    private static string? LinkTarget(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>True when the two files hold the same bytes.</summary>
    internal static bool SameContent(string a, string b, Func<bool> shouldStop)
    {
        try
        {
            return FileBytes.FirstDifference(a, b, shouldStop) is null && !shouldStop();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Reading

    private List<ComparedItem>? TryRead(string directory)
    {
        try
        {
            return Read(directory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The content of a folder that the options let in.</summary>
    private List<ComparedItem> Read(string directory)
    {
        var pattern = Options.Pattern.Trim();
        var result = new List<ComparedItem>();
        // Read whole here, so that an unreadable folder fails at once.
        var entries = new DirectoryInfo(directory).EnumerateFileSystemInfos("*", new EnumerationOptions
        {
            AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false,
        }).ToList();
        foreach (var entry in entries)
        {
            var name = entry.Name;
            var hidden = entry.Attributes.HasFlag(FileAttributes.Hidden) || name.StartsWith('.');
            if (hidden && !Options.IncludeHidden)
            {
                continue;
            }
            // The entry describes a link itself, never what it points to.
            var target = entry.Attributes.HasFlag(FileAttributes.ReparsePoint) ? entry.LinkTarget : null;
            var kind = target is not null ? ComparedItem.Kinds.Symlink
                : entry is DirectoryInfo ? ComparedItem.Kinds.Directory
                : IsRegularFile(entry.FullName) ? ComparedItem.Kinds.File
                : ComparedItem.Kinds.Other;
            if (kind != ComparedItem.Kinds.Directory && pattern.Length > 0 && !Wildcard.Matches(name, pattern))
            {
                continue;
            }
            var size = kind switch
            {
                ComparedItem.Kinds.Symlink => Encoding.UTF8.GetByteCount(target!),
                ComparedItem.Kinds.Directory => 0,
                _ => entry is FileInfo file ? file.Length : 0,
            };
            result.Add(new ComparedItem(entry.FullName, name, kind, size, entry.LastWriteTimeUtc));
        }
        return result;
    }

    /// <summary>Tells a file from a named pipe, a socket or a device, which are never read.</summary>
    private static bool IsRegularFile(string path) =>
        OperatingSystem.IsWindows() || FileNode.Of(path) is { Kind: NodeKind.File };

    private void CheckCancelled()
    {
        if (IsCancelled)
        {
            throw new OperationCanceledException();
        }
    }
}

/// <summary>How names are matched between two folders.</summary>
/// <remarks>Ported from Bifora's <c>DirectoryComparison.swift</c>.</remarks>
public static class NameMatching
{
    /// <summary>
    /// The form of <paramref name="name"/> that a matching name shares:
    /// Unicode in its composed form (volumes store accents either way), and
    /// without capitals when they do not count.
    /// </summary>
    public static string Key(string name, bool caseSensitive)
    {
        var composed = name.IsNormalized(NormalizationForm.FormC) ? name : name.Normalize(NormalizationForm.FormC);
        return caseSensitive ? composed : composed.ToUpperInvariant();
    }

    /// <summary>
    /// Whether the volume of <paramref name="path"/> tells names apart by
    /// their capitals. A path that does not exist (yet) is judged by the
    /// folder above it.
    /// </summary>
    /// <remarks>
    /// Bifora asks the volume. .NET cannot, so the name of the path (or of
    /// the folder above it) is looked up with its capitals swapped: on a
    /// volume that ignores them it leads to the same item. Windows is taken
    /// as ignoring them; where no name has letters to swap, the usual rule
    /// of the system decides (<see cref="Paths.Comparison"/>).
    /// </remarks>
    public static bool IsCaseSensitive(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }
        for (var current = Paths.Standardize(path); Path.GetDirectoryName(current) is { } parent; current = parent)
        {
            var name = Path.GetFileName(current);
            var swapped = SwapCase(name);
            if (swapped == name || FileNode.Of(current) is not { } node)
            {
                continue;
            }
            return FileNode.Of(Path.Combine(parent, swapped)) is not { } other || !other.SameObject(node);
        }
        return Paths.Comparison == StringComparison.Ordinal;
    }

    private static string SwapCase(string name) => string.Create(name.Length, name, (span, source) =>
    {
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            span[i] = char.IsUpper(c) ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c);
        }
    });
}

/// <summary>The names to mark in each of the two panels.</summary>
public sealed class PanelMarks
{
    public HashSet<string> Left { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Right { get; } = new(StringComparer.Ordinal);
    public bool IsEmpty => Left.Count == 0 && Right.Count == 0;
}

/// <summary>The two panels compared by name: what each one should mark.</summary>
/// <remarks>Ported from Bifora's <c>DirectoryComparison.swift</c>.</remarks>
public static class PanelComparison
{
    /// <summary>
    /// The names to mark in each list: what the other list lacks, and the
    /// newer of two files with the same name. Two files of the same date
    /// but different size are both marked, as are a file and a folder with
    /// the same name. Folders on both sides are not looked into.
    /// </summary>
    /// <param name="dateTolerance">Dates closer than this are equal; two seconds when not given.</param>
    public static PanelMarks Marks(IReadOnlyList<FileItem> left, IReadOnlyList<FileItem> right, bool caseSensitive, TimeSpan? dateTolerance = null)
    {
        var tolerance = dateTolerance ?? TimeSpan.FromSeconds(2);
        Dictionary<string, FileItem> Rows(IReadOnlyList<FileItem> items)
        {
            var result = new Dictionary<string, FileItem>(StringComparer.Ordinal);
            foreach (var item in items.Where(i => !i.IsParentEntry))
            {
                result.TryAdd(NameMatching.Key(item.Name, caseSensitive), item);
            }
            return result;
        }
        var leftRows = Rows(left);
        var rightRows = Rows(right);
        var marks = new PanelMarks();
        foreach (var (key, l) in leftRows)
        {
            if (!rightRows.TryGetValue(key, out var r))
            {
                marks.Left.Add(l.Name);
                continue;
            }
            if (l.IsDirectory != r.IsDirectory)
            {
                marks.Left.Add(l.Name);
                marks.Right.Add(r.Name);
                continue;
            }
            if (l.IsDirectory)
            {
                continue;
            }
            var difference = Instant(l.Modified) - Instant(r.Modified);
            if (difference > tolerance)
            {
                marks.Left.Add(l.Name);
            }
            else if (difference < -tolerance)
            {
                marks.Right.Add(r.Name);
            }
            else if (l.Size != r.Size)
            {
                marks.Left.Add(l.Name);
                marks.Right.Add(r.Name);
            }
        }
        foreach (var (key, r) in rightRows)
        {
            if (!leftRows.ContainsKey(key))
            {
                marks.Right.Add(r.Name);
            }
        }
        return marks;
    }

    private static DateTime Instant(DateTime? date) => date?.ToUniversalTime() ?? DateTime.MinValue;
}
