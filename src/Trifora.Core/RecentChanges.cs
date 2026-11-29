namespace Trifora.Core;

/// <summary>
/// What changed lately: files modified since a moment, and folders with
/// such files somewhere inside. Meant to show at a glance what a build, a
/// script or an agent has just touched.
/// </summary>
/// <remarks>Ported from Bifora's <c>RecentChanges.swift</c>.</remarks>
public static class RecentChanges
{
    /// <summary>The periods offered.</summary>
    public static IReadOnlyList<TimeSpan> Periods { get; } =
        [TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1), TimeSpan.FromHours(4), TimeSpan.FromHours(24)];

    /// <summary>The moment from which changes count: the one marked, else the start of the period before <paramref name="now"/>.</summary>
    public static DateTime Threshold(TimeSpan period, DateTime? mark, DateTime? now = null) => mark ?? (now ?? DateTime.Now) - period;

    public static bool IsRecent(DateTime? modified, DateTime threshold) => modified is { } date && date >= threshold;

    /// <summary>Folders git keeps for itself: they change at every command and say nothing about the files.</summary>
    internal static readonly IReadOnlySet<string> Skipped = new HashSet<string>(StringComparer.Ordinal) { ".git" };

    /// <summary>
    /// Whether something in <paramref name="folder"/>, down through its
    /// subfolders, was created, changed, renamed or removed since
    /// <paramref name="threshold"/>. At most <paramref name="limit"/> entries
    /// are looked at; past them the answer is no. Links are not followed.
    /// </summary>
    public static bool FolderHasChanges(string folder, DateTime threshold, int limit = 20_000, Func<bool>? shouldStop = null)
    {
        // The folder itself changes when something in it comes or goes.
        try
        {
            if (!Directory.Exists(folder))
            {
                return false;
            }
            if (Directory.GetLastWriteTime(folder) >= threshold)
            {
                return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true, RecurseSubdirectories = false };
        var pending = new Stack<string>();
        pending.Push(folder);
        var seen = 0;
        while (pending.TryPop(out var current))
        {
            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(current).EnumerateFileSystemInfos("*", options).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var entry in entries)
            {
                seen++;
                if (seen > limit || (seen % 256 == 0 && shouldStop?.Invoke() == true))
                {
                    return false;
                }
                if (Skipped.Contains(entry.Name))
                {
                    continue;
                }
                // On Windows the time of a folder in its parent's listing is
                // updated lazily: a file removed inside does not show there.
                var modified = OperatingSystem.IsWindows() && entry is DirectoryInfo ? Directory.GetLastWriteTime(entry.FullName) : entry.LastWriteTime;
                if (modified >= threshold)
                {
                    return true;
                }
                if (entry is DirectoryInfo && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    pending.Push(entry.FullName);
                }
            }
        }
        return false;
    }
}
