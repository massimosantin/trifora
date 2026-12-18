using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// Recent changes: the rows of files modified lately, and of folders with
/// such files somewhere inside, have a yellow background.
/// </summary>
/// <remarks>As Bifora's recent changes in <c>PanelViewController.swift</c>.</remarks>
public sealed partial class Workspace
{
    private Timer? _recentTimer;
    private readonly Dictionary<Side, HashSet<string>> _recentFolders = new()
    {
        [Side.Left] = new(Paths.Comparer),
        [Side.Right] = new(Paths.Comparer),
    };
    private readonly int[] _recentGeneration = new int[2];

    /// <summary>Every how often the folders are looked into again, files written in place noticed, old rows uncoloured.</summary>
    internal static TimeSpan RecentInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>From when changes are highlighted; null when they are not.</summary>
    public DateTime? RecentThreshold => Settings.HighlightsRecentChanges
        ? RecentChanges.Threshold(TimeSpan.FromMinutes(Settings.RecentChangesPeriodMinutes), Settings.RecentChangesMark)
        : null;

    public bool IsRecent(FilePanel panel, FileItem item)
    {
        if (item.IsParentEntry || RecentThreshold is not { } threshold)
        {
            return false;
        }
        return RecentChanges.IsRecent(Local(item.Modified), threshold) || (item.IsDirectory && _recentFolders[panel.Side].Contains(item.Path));
    }

    /// <summary>How many rows of a panel are highlighted, for its status line.</summary>
    public int RecentCount(FilePanel panel) => RecentThreshold is null ? 0 : panel.Items.Count(i => IsRecent(panel, i));

    /// <summary>What the tooltip of a highlighted row says.</summary>
    public string RecentDescription(FileItem item) =>
        Local(item.Modified) is { } modified && RecentThreshold is { } threshold && modified >= threshold
            ? L("Modificato %@", Formatter.Date(modified))
            : L("Contiene file modificati da poco");

    private void StartRecentChanges() => FollowRecentChanges();

    /// <summary>Dates of archives come in UTC, those of folders in local time.</summary>
    private static DateTime? Local(DateTime? date) => date is { Kind: DateTimeKind.Utc } utc ? utc.ToLocalTime() : date;

    /// <summary>Settings → For Developers, or View → Highlight Changes from Now: the rows are looked at again.</summary>
    public void RecentSettingsChanged()
    {
        FollowRecentChanges();
        foreach (var side in new[] { Side.Left, Side.Right })
        {
            if (RecentThreshold is null)
            {
                _recentFolders[side].Clear();
            }
            CheckRecentChanges(Panel(side));
            GitChanged?.Invoke(side);
        }
        Changed?.Invoke();
    }

    private void FollowRecentChanges()
    {
        if (!Settings.HighlightsRecentChanges)
        {
            _recentTimer?.Dispose();
            _recentTimer = null;
            return;
        }
        _recentTimer ??= new Timer(_ => _post(() =>
        {
            CheckRecentChanges(Left);
            CheckRecentChanges(Right);
        }), null, RecentInterval, RecentInterval);
    }

    /// <summary>A new listing of a panel: what is recent in it is looked for again.</summary>
    private void RecentListChanged(FilePanel panel)
    {
        if (RecentThreshold is not null)
        {
            CheckRecentChanges(panel);
        }
    }

    /// <summary>
    /// Looks, in the background, into the folders of the list for recent
    /// changes, and at the dates of its files, which a file written in place
    /// changes without its folder telling. A look under way is dropped.
    /// </summary>
    private void CheckRecentChanges(FilePanel panel)
    {
        var side = panel.Side;
        var generation = Interlocked.Increment(ref _recentGeneration[(int)side]);
        if (RecentThreshold is not { } threshold)
        {
            return;
        }
        var inArchive = panel.InArchive;
        var folders = inArchive ? [] : panel.Items.Where(i => i.IsDirectory && !i.IsParentEntry && !i.IsSymlink).Select(i => i.Path).ToList();
        var files = inArchive ? [] : panel.Items.Where(i => !i.IsDirectory && !i.IsParentEntry).Select(i => (i.Path, i.Modified)).ToList();
        bool Stopped() => generation != Volatile.Read(ref _recentGeneration[(int)side]);
        _ = Task.Run(() =>
        {
            var found = new HashSet<string>(Paths.Comparer);
            foreach (var folder in folders)
            {
                if (Stopped())
                {
                    return;
                }
                if (RecentChanges.FolderHasChanges(folder, threshold, shouldStop: Stopped))
                {
                    found.Add(folder);
                }
            }
            var stale = files.Any(file =>
            {
                try
                {
                    return File.Exists(file.Path) && File.GetLastWriteTime(file.Path) != file.Modified;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    return false;
                }
            });
            _post(() =>
            {
                if (Stopped())
                {
                    return;
                }
                _recentFolders[side] = found;
                if (stale)
                {
                    panel.Refresh();
                }
                GitChanged?.Invoke(side);
                Changed?.Invoke();
            });
        });
    }

    /// <summary>View → Highlight Changes from Now: changes count from this moment; chosen again, from the period.</summary>
    private void ToggleRecentMark()
    {
        if (Settings.HighlightsRecentChanges && Settings.RecentChangesMark is not null)
        {
            Settings.RecentChangesMark = null;
        }
        else
        {
            Settings.RecentChangesMark = DateTime.Now;
            Settings.HighlightsRecentChanges = true;
        }
        RecentSettingsChanged();
    }
}
