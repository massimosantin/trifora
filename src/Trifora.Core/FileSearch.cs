using System.Diagnostics;
using System.Text;

namespace Trifora.Core;

/// <summary>What a search looks for.</summary>
/// <param name="Directory">Where the search starts.</param>
/// <remarks>
/// Ported from Bifora's <c>FileSearch.swift</c>. Bifora's
/// <c>searchPackages</c> is left out: Trifora has no packages, and goes
/// into an app bundle as into any folder.
/// </remarks>
public sealed record SearchCriteria(string Directory)
{
    /// <summary>
    /// One or more <c>;</c>-separated names or wildcard patterns. A name
    /// without wildcards is looked for anywhere in the file name. Empty:
    /// every file.
    /// </summary>
    public string Name { get; init; } = "";

    public bool IncludeSubfolders { get; init; } = true;
    public bool IncludeHidden { get; init; }

    /// <summary>Text the file must contain. Empty: any content.</summary>
    public string Text { get; init; } = "";

    public bool CaseSensitive { get; init; }

    /// <summary>
    /// Size limits in bytes, both included. With either set, only files
    /// match: a folder has no size of its own.
    /// </summary>
    public long? MinimumSize { get; init; }

    /// <inheritdoc cref="MinimumSize"/>
    public long? MaximumSize { get; init; }

    /// <summary>Limits on the modification date, both included.</summary>
    public DateTime? ModifiedFrom { get; init; }

    /// <inheritdoc cref="ModifiedFrom"/>
    public DateTime? ModifiedTo { get; init; }
}

/// <summary>
/// One search through a directory tree. <see cref="Run"/> blocks, so call
/// it off the UI thread; <see cref="Cancel"/> may come from any thread.
/// </summary>
/// <remarks>Ported from Bifora's <c>FileSearch.swift</c>.</remarks>
public sealed class FileSearch
{
    /// <param name="Truncated">The search stopped at <see cref="MaximumResults"/>.</param>
    public sealed record Summary(int Found = 0, bool Cancelled = false, bool Truncated = false);

    /// <summary>A search matching more than this stops: the list would be of no use.</summary>
    public const int MaximumResults = 20_000;

    private readonly SearchCriteria _criteria;
    private volatile bool _cancelled;

    public FileSearch(SearchCriteria criteria)
    {
        _criteria = criteria;
    }

    /// <summary>Called on the searching thread with the matches found since the last call.</summary>
    public Action<IReadOnlyList<FileItem>>? OnMatches { get; set; }

    /// <summary>
    /// Called on the searching thread, a few times a second, with the
    /// directory being searched.
    /// </summary>
    public Action<string>? OnDirectory { get; set; }

    /// <summary>Thread-safe: may be called while <see cref="Run"/> is executing.</summary>
    public void Cancel() => _cancelled = true;

    private bool IsCancelled => _cancelled;

    /// <summary>
    /// What was typed in the name field as a wildcard pattern: a part
    /// without <c>*</c> or <c>?</c> matches anywhere in the name
    /// (<c>rel</c> → <c>*rel*</c>).
    /// </summary>
    public static string PatternFromTyped(string typed)
    {
        var parts = typed.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Contains('*', StringComparison.Ordinal) || p.Contains('?', StringComparison.Ordinal) ? p : $"*{p}*")
            .ToList();
        return parts.Count == 0 ? "*" : string.Join(';', parts);
    }

    public Summary Run()
    {
        var found = 0;
        var truncated = false;
        var pattern = PatternFromTyped(_criteria.Name);
        var matchesEveryName = pattern == "*";
        var batch = new List<FileItem>();
        var lastDelivery = Stopwatch.GetTimestamp();
        long lastDirectory = 0;

        void Deliver()
        {
            if (batch.Count > 0)
            {
                OnMatches?.Invoke(batch.ToList());
            }
            batch.Clear();
            lastDelivery = Stopwatch.GetTimestamp();
        }

        foreach (var entry in Walk(_criteria.Directory))
        {
            if (IsCancelled)
            {
                break;
            }
            var isSymlink = entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget is not null;
            var isDirectory = entry is DirectoryInfo && !isSymlink;
            if (isDirectory && (lastDirectory == 0 || Stopwatch.GetElapsedTime(lastDirectory).TotalSeconds > 0.15))
            {
                lastDirectory = Stopwatch.GetTimestamp();
                OnDirectory?.Invoke(entry.FullName);
            }
            var name = entry.Name;
            if (!matchesEveryName && !Wildcard.Matches(name, pattern))
            {
                continue;
            }
            var size = entry is FileInfo file && !isSymlink ? file.Length : 0;
            if (_criteria.MinimumSize is not null || _criteria.MaximumSize is not null)
            {
                if (isDirectory || size < (_criteria.MinimumSize ?? 0) || size > (_criteria.MaximumSize ?? long.MaxValue))
                {
                    continue;
                }
            }
            var modified = entry.LastWriteTimeUtc;
            if (_criteria.ModifiedFrom is not null || _criteria.ModifiedTo is not null)
            {
                if (modified < (_criteria.ModifiedFrom?.ToUniversalTime() ?? DateTime.MinValue)
                    || modified > (_criteria.ModifiedTo?.ToUniversalTime() ?? DateTime.MaxValue))
                {
                    continue;
                }
            }
            if (_criteria.Text.Length > 0)
            {
                // Only the content of real files can match a text; reading a
                // named pipe would wait for a writer.
                if (isDirectory || isSymlink || FileNode.Of(entry.FullName) is not { Kind: NodeKind.File }
                    || !FileContains(entry.FullName, _criteria.Text, _criteria.CaseSensitive, () => IsCancelled))
                {
                    continue;
                }
            }
            batch.Add(new FileItem
            {
                Path = entry.FullName,
                Name = name,
                // As in a panel: a link to a folder opens like one.
                IsDirectory = isDirectory || (isSymlink && System.IO.Directory.Exists(entry.FullName)),
                IsSymlink = isSymlink,
                IsHidden = IsHidden(entry),
                Size = size,
                Modified = entry.LastWriteTime,
            });
            found++;
            if (found >= MaximumResults)
            {
                truncated = true;
                break;
            }
            if (batch.Count >= 200 || Stopwatch.GetElapsedTime(lastDelivery).TotalSeconds > 0.2)
            {
                Deliver();
            }
        }
        Deliver();
        return new Summary(found, IsCancelled, truncated);
    }

    private static bool IsHidden(FileSystemInfo entry) =>
        entry.Attributes.HasFlag(FileAttributes.Hidden) || entry.Name.StartsWith('.');

    /// <summary>
    /// Everything under <paramref name="root"/> the criteria let in, never
    /// following links. A directory that cannot be read is skipped, not the
    /// end of the search.
    /// </summary>
    private IEnumerable<FileSystemInfo> Walk(string root)
    {
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true, RecurseSubdirectories = false };
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(root));
        while (pending.Count > 0 && !IsCancelled)
        {
            var folder = pending.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = folder.EnumerateFileSystemInfos("*", options).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            var subfolders = new List<DirectoryInfo>();
            foreach (var entry in entries)
            {
                if (!_criteria.IncludeHidden && IsHidden(entry))
                {
                    continue;
                }
                yield return entry;
                if (_criteria.IncludeSubfolders && entry is DirectoryInfo directory
                    && !(entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget is not null))
                {
                    subfolders.Add(directory);
                }
            }
            // Pushed backwards, so that folders are read in the order listed.
            for (var i = subfolders.Count - 1; i >= 0; i--)
            {
                pending.Push(subfolders[i]);
            }
        }
    }

    /// <summary>
    /// Whether a file contains a text. The file is read in pieces, so its
    /// size does not matter; text is taken as UTF-8, or UTF-16 when the file
    /// says so with its first bytes.
    /// </summary>
    internal static bool FileContains(string path, string text, bool caseSensitive, Func<bool>? shouldStop = null)
    {
        if (text.Length == 0)
        {
            return false;
        }
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 0, FileOptions.SequentialScan);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        using (stream)
        {
            try
            {
                return Contains(stream, text, caseSensitive, shouldStop);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    private static bool Contains(Stream stream, string text, bool caseSensitive, Func<bool>? shouldStop)
    {
        const int chunkSize = 1 << 20;
        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var needle = Encoding.UTF8.GetBytes(text);
        // Kept from one piece to the next, so that a match across the cut
        // is not missed: enough bytes for the text in any encoding, even.
        var overlap = (needle.Length * 4 + 8) & ~1;
        var buffer = new byte[overlap + chunkSize];

        var read = stream.ReadAtLeast(buffer.AsSpan(0, chunkSize), chunkSize, throwOnEndOfStream: false);
        if (read == 0)
        {
            return false;
        }
        Encoding? utf16 = buffer[0] == 0xFF && buffer[1] == 0xFE ? Encoding.Unicode
            : buffer[0] == 0xFE && buffer[1] == 0xFF ? Encoding.BigEndianUnicode
            : null;
        // The buffer holds what was carried over, then the new piece.
        var carried = 0;
        while (true)
        {
            if (shouldStop?.Invoke() == true)
            {
                return false;
            }
            var piece = buffer.AsSpan(0, carried + read);
            if (utf16 is not null)
            {
                if (utf16.GetString(piece[..(piece.Length & ~1)]).Contains(text, comparison))
                {
                    return true;
                }
            }
            else if (caseSensitive)
            {
                if (piece.IndexOf(needle) >= 0)
                {
                    return true;
                }
            }
            else if (Encoding.UTF8.GetString(piece).Contains(text, comparison))
            {
                return true;
            }
            // An even number of bytes, to stay aligned on UTF-16 units.
            var keep = Math.Min(overlap, read) & ~1;
            piece[^keep..].CopyTo(buffer);
            carried = keep;
            read = stream.ReadAtLeast(buffer.AsSpan(carried, chunkSize), chunkSize, throwOnEndOfStream: false);
            if (read == 0)
            {
                return false;
            }
        }
    }
}
