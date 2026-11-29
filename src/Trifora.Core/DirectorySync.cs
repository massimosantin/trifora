namespace Trifora.Core;

/// <summary>
/// What synchronizing two folders does, worked out from the rows of their
/// comparison and the action chosen for each.
/// </summary>
/// <remarks>Ported from Bifora's <c>DirectorySync.swift</c>.</remarks>
public sealed class SyncPlan
{
    public SyncPlan()
    {
    }

    /// <summary>
    /// <paramref name="entries"/> in the order <see cref="DirectoryComparison"/>
    /// gives them, <paramref name="actions"/> one per entry. A folder that is
    /// copied or deleted along with all it holds becomes a single step; when
    /// only part of it is, the folder is made at the destination (or left
    /// where it is) and the chosen items are handled one by one.
    /// </summary>
    public SyncPlan(IReadOnlyList<ComparisonEntry> entries, IReadOnlyList<SyncAction> actions, string left, string right)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(actions.Count, entries.Count, nameof(actions));
        var leftRoot = Paths.Standardize(left);
        var rightRoot = Paths.Standardize(right);

        for (var i = 0; i < entries.Count; i++)
        {
            var (entry, action) = (entries[i], actions[i]);
            if (entry.IsDirectory || !entry.Allows(action))
            {
                continue;
            }
            switch (action)
            {
                case SyncAction.CopyToRight:
                    FilesToRight++;
                    BytesToRight += entry.Left?.Size ?? 0;
                    break;
                case SyncAction.CopyToLeft:
                    FilesToLeft++;
                    BytesToLeft += entry.Right?.Size ?? 0;
                    break;
                case SyncAction.DeleteLeft:
                    DeletionsLeft++;
                    break;
                case SyncAction.DeleteRight:
                    DeletionsRight++;
                    break;
            }
        }

        var index = 0;
        while (index < entries.Count)
        {
            var entry = entries[index];
            var action = entry.Allows(actions[index]) ? actions[index] : SyncAction.None;
            var end = SubtreeEnd(index, entries);
            if (entry.IsDirectory && end > index + 1)
            {
                var whole = Enumerable.Range(index + 1, end - index - 1).All(i => actions[i] == action);
                if (action != SyncAction.None && whole)
                {
                    Add(entry, action, leftRoot, rightRoot);
                    index = end;
                    continue;
                }
                // Part of the folder: it is made where it is copied to, so
                // that it is there even if none of its files are chosen.
                if (action == SyncAction.CopyToRight && entry.Right is null)
                {
                    Directories.Add(Under(rightRoot, entry.Path));
                }
                else if (action == SyncAction.CopyToLeft && entry.Left is null)
                {
                    Directories.Add(Under(leftRoot, entry.Path));
                }
                index++;
                continue;
            }
            if (action != SyncAction.None)
            {
                Add(entry, action, leftRoot, rightRoot);
            }
            index++;
        }
    }

    /// <summary>Folders to make first, each before the ones inside it.</summary>
    public List<string> Directories { get; } = [];

    /// <summary>
    /// Files and whole folders to copy, in either direction; what is
    /// already at a destination is replaced.
    /// </summary>
    public List<TransferPair> Copies { get; } = [];

    /// <summary>What to delete, last.</summary>
    public List<string> Removals { get; } = [];

    // Files (not folders) going each way and their bytes, and those to
    // delete on each side: for the summary shown before starting.
    public int FilesToRight { get; private set; }
    public long BytesToRight { get; private set; }
    public int FilesToLeft { get; private set; }
    public long BytesToLeft { get; private set; }
    public int DeletionsLeft { get; private set; }
    public int DeletionsRight { get; private set; }

    public bool IsEmpty => Directories.Count == 0 && Copies.Count == 0 && Removals.Count == 0;

    /// <summary>The index after the last row inside the folder at <paramref name="index"/>.</summary>
    public static int SubtreeEnd(int index, IReadOnlyList<ComparisonEntry> entries)
    {
        var prefix = entries[index].Path + "/";
        var end = index + 1;
        while (end < entries.Count && entries[end].Path.StartsWith(prefix, StringComparison.Ordinal))
        {
            end++;
        }
        return end;
    }

    /// <summary>The path of a row (components joined by "/") inside one of the two folders.</summary>
    public static string Under(string root, string relative) =>
        Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    private void Add(ComparisonEntry entry, SyncAction action, string leftRoot, string rightRoot)
    {
        switch (action)
        {
            case SyncAction.CopyToRight when entry.Left is { } source:
                Copies.Add(new TransferPair(source.Path, entry.Right?.Path ?? Under(rightRoot, entry.Path)));
                break;
            case SyncAction.CopyToLeft when entry.Right is { } source:
                Copies.Add(new TransferPair(source.Path, entry.Left?.Path ?? Under(leftRoot, entry.Path)));
                break;
            case SyncAction.DeleteLeft when entry.Left is { } item:
                Removals.Add(item.Path);
                break;
            case SyncAction.DeleteRight when entry.Right is { } item:
                Removals.Add(item.Path);
                break;
        }
    }
}

/// <summary>
/// Carries out a <see cref="SyncPlan"/>: makes the folders, copies
/// (replacing what is there without asking: the choice was made row by
/// row), then deletes. Call <see cref="Run"/> on a background thread; the
/// callbacks come on that thread.
/// </summary>
/// <remarks>Ported from Bifora's <c>DirectorySync.swift</c>.</remarks>
public sealed class SyncOperation
{
    private readonly bool _toTrash;
    private readonly Lock _gate = new();
    private bool _cancelled;
    private FileOperation? _running;

    /// <param name="toTrash">What is deleted goes to the trash.</param>
    public SyncOperation(SyncPlan plan, bool toTrash = true)
    {
        Plan = plan;
        _toTrash = toTrash;
    }

    public SyncPlan Plan { get; }

    public Action<FileOperation.Progress>? OnProgress { get; set; }
    public Func<string, Exception, FileOperation.ErrorChoice>? OnError { get; set; }
    public Func<string, Exception, FileOperation.TrashChoice>? OnTrashFailed { get; set; }

    /// <summary>Moves an item to the trash of its system; given by the platform layer.</summary>
    public Action<string>? MoveToTrash { get; set; }

    public bool IsCancelled
    {
        get
        {
            lock (_gate)
            {
                return _cancelled;
            }
        }
    }

    /// <summary>Thread-safe: stops the step under way and the ones after it.</summary>
    public void Cancel()
    {
        FileOperation? current;
        lock (_gate)
        {
            _cancelled = true;
            current = _running;
        }
        current?.Cancel();
    }

    public FileOperation.Summary Run()
    {
        var summary = new FileOperation.Summary();
        foreach (var directory in Plan.Directories)
        {
            if (IsCancelled)
            {
                summary.Cancelled = true;
                return summary;
            }
            try
            {
                Directory.CreateDirectory(directory);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                summary.Failures.Add(new FileOperation.Failure(directory, e.Message));
            }
        }

        var steps = new List<FileOperation>();
        if (Plan.Copies.Count > 0)
        {
            steps.Add(FileOperation.Copy(Plan.Copies));
        }
        if (Plan.Removals.Count > 0)
        {
            steps.Add(FileOperation.Remove(Plan.Removals, _toTrash));
        }
        for (var number = 0; number < steps.Count; number++)
        {
            var step = steps[number];
            var first = number;
            step.OnProgress = progress => OnProgress?.Invoke(progress with
            {
                Fraction = progress.Fraction is { } f ? (first + f) / steps.Count : null,
            });
            step.OnConflict = (_, _) => FileOperation.ConflictChoice.OverwriteAll;
            step.OnError = OnError;
            step.OnTrashFailed = OnTrashFailed;
            step.MoveToTrash = MoveToTrash;
            bool stopped;
            lock (_gate)
            {
                _running = step;
                stopped = _cancelled;
            }
            if (stopped)
            {
                summary.Cancelled = true;
                break;
            }
            var result = step.Run();
            lock (_gate)
            {
                _running = null;
            }
            summary.Failures.AddRange(result.Failures);
            if (result.Cancelled)
            {
                summary.Cancelled = true;
                break;
            }
        }
        return summary;
    }
}
