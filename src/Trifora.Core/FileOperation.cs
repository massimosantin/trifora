using System.Diagnostics;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>
/// A copy, move, trash or delete job. Create it, set the callbacks, then call
/// <see cref="Run"/> on a background thread. Callbacks are invoked on that
/// same thread: <see cref="OnConflict"/> and <see cref="OnError"/> block the
/// job until they return.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>FileOperation.swift</c>. Not kept, unlike Bifora:
/// extended attributes, ACLs and file system flags (macOS's copyfile).
/// </remarks>
public sealed class FileOperation
{
    public enum Kinds { Copy, Move, Trash, Delete }
    public enum ConflictChoice { Overwrite, OverwriteAll, Skip, SkipAll, Cancel }
    public enum ErrorChoice { Skip, SkipAll, Cancel }

    /// <summary>
    /// What to do with an item that cannot go to the trash, as on a network
    /// volume without one: delete it for good, or leave it where it is.
    /// </summary>
    public enum TrashChoice { Delete, DeleteAll, Skip, Cancel }

    /// <param name="Fraction">0…1, or null while the amount of work is unknown.</param>
    public sealed record Progress(double? Fraction, string CurrentName);

    public sealed record Failure(string Path, string Message);

    public sealed class Summary
    {
        public List<Failure> Failures { get; } = [];
        public bool Cancelled { get; internal set; }
    }

    /// <summary>What each file or folder weighs in the progress besides its bytes.</summary>
    private const long ItemWeight = 32 * 1024;

    /// <summary>Files up to this size are copied in one call, larger ones in chunks with progress.</summary>
    private const long ChunkedFrom = 8 * 1024 * 1024;

    private readonly IReadOnlyList<TransferPair> _pairs;
    private readonly IReadOnlyList<string> _items;
    private readonly Summary _summary = new();
    private volatile bool _cancelled;

    private long _totalBytes;
    private long _doneBytes;
    private long _totalItems;
    private long _doneItems;
    private double? _itemFraction;
    private string _currentName = "";
    private long _lastReport = -1;
    private bool? _stickyOverwrite;
    private bool _skipAllErrors;
    private bool _deleteAllUntrashable;

    private FileOperation(Kinds kind, IReadOnlyList<TransferPair> pairs, IReadOnlyList<string> items)
    {
        Kind = kind;
        _pairs = pairs;
        _items = items;
    }

    public Kinds Kind { get; }

    public Action<Progress>? OnProgress { get; set; }
    public Func<string, string, ConflictChoice>? OnConflict { get; set; }
    public Func<string, Exception, ErrorChoice>? OnError { get; set; }

    /// <summary>
    /// Asked when moving an item to the trash fails. Without it the failure is
    /// handled as any other error, and nothing is deleted.
    /// </summary>
    public Func<string, Exception, TrashChoice>? OnTrashFailed { get; set; }

    /// <summary>Moves an item to the trash of its system; given by the platform layer.</summary>
    public Action<string>? MoveToTrash { get; set; }

    /// <summary>Lets the tests move as across volumes: copy, then remove.</summary>
    internal bool ForcesCopy { get; set; }

    public static FileOperation Copy(IReadOnlyList<TransferPair> pairs) => new(Kinds.Copy, pairs, []);
    public static FileOperation Move(IReadOnlyList<TransferPair> pairs) => new(Kinds.Move, pairs, []);
    public static FileOperation Remove(IReadOnlyList<string> paths, bool toTrash) =>
        new(toTrash ? Kinds.Trash : Kinds.Delete, [], paths);

    public bool IsCancelled => _cancelled;

    /// <summary>Thread-safe: may be called while <see cref="Run"/> is executing.</summary>
    public void Cancel() => _cancelled = true;

    public Summary Run()
    {
        try
        {
            if (Kind is Kinds.Copy or Kinds.Move)
            {
                RunTransfer();
            }
            else
            {
                RunRemove();
            }
        }
        catch (OperationCanceledException)
        {
            _summary.Cancelled = true;
        }
        return _summary;
    }

    // Remove

    private void RunRemove()
    {
        for (var index = 0; index < _items.Count; index++)
        {
            var path = _items[index];
            CheckCancelled();
            _currentName = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
            _itemFraction = (double)index / _items.Count;
            Report(force: true);
            Guarded(path, () =>
            {
                if (Kind == Kinds.Delete)
                {
                    DeleteItem(path);
                    return;
                }
                try
                {
                    if (MoveToTrash is null)
                    {
                        throw new PlatformNotSupportedException(L("Il cestino non è disponibile."));
                    }
                    MoveToTrash(path);
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    if (IsCancelled)
                    {
                        throw new OperationCanceledException();
                    }
                    // Still there and the user agrees: deleted for good.
                    if (OnTrashFailed is null || FileNode.Of(path) is null)
                    {
                        throw;
                    }
                    if (DeletesWithoutTrash(path, error))
                    {
                        DeleteItem(path);
                    }
                }
            });
        }
    }

    private bool DeletesWithoutTrash(string path, Exception error)
    {
        if (_deleteAllUntrashable)
        {
            return true;
        }
        switch (OnTrashFailed?.Invoke(path, error) ?? TrashChoice.Skip)
        {
            case TrashChoice.Delete:
                return true;
            case TrashChoice.DeleteAll:
                _deleteAllUntrashable = true;
                return true;
            case TrashChoice.Skip:
                return false;
            default:
                Cancel();
                throw new OperationCanceledException();
        }
    }

    /// <summary>Deletes a file, a link or a whole folder, without following links.</summary>
    public static void DeleteItem(string path)
    {
        var node = FileNode.Of(path) ?? throw new FileNotFoundException(null, path);
        if (node.Kind == NodeKind.Directory)
        {
            // Directory.Delete(recursive) does not follow links inside the folder.
            ClearReadOnly(path);
            Directory.Delete(path, recursive: true);
        }
        else
        {
            if (OperatingSystem.IsWindows())
            {
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            }
            File.Delete(path);
        }
    }

    private static void ClearReadOnly(string folder)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", new EnumerationOptions
        {
            RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true,
        }))
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                entry.Attributes &= ~FileAttributes.ReadOnly;
            }
        }
    }

    // Copy and move

    private void RunTransfer()
    {
        Report(force: true);
        foreach (var pair in _pairs)
        {
            var (bytes, items) = TreeStats(pair.Source, () => IsCancelled);
            _totalBytes += bytes;
            _totalItems += items;
        }
        foreach (var pair in _pairs)
        {
            CheckCancelled();
            Guarded(pair.Source, () =>
            {
                var parent = Path.GetDirectoryName(Paths.Standardize(pair.Destination));
                if (parent is not null)
                {
                    Directory.CreateDirectory(parent);
                }
                Transfer(pair.Source, pair.Destination);
            });
        }
        Report(force: true); // the last one may have been dropped by the throttle
    }

    private void Transfer(string src, string dst)
    {
        CheckCancelled();
        var source = FileNode.Of(src) ?? throw new FileNotFoundException(L("«%@» non esiste.", Path.GetFileName(src)), src);
        _currentName = Path.GetFileName(Path.TrimEndingDirectorySeparator(src));
        Report();

        if (FileNode.Of(dst) is { } existing)
        {
            var samePath = string.Equals(Paths.Standardize(src), Paths.Standardize(dst), Paths.Comparison);
            if (existing.SameObject(source) || (existing.Inode == 0 && samePath))
            {
                // Same object on disk. The only legitimate case is changing the
                // letter case of a name on a case-insensitive volume.
                if (Kind == Kinds.Move && !string.Equals(src, dst, StringComparison.Ordinal))
                {
                    RenameCase(src, dst, source.Kind == NodeKind.Directory);
                    Account(TreeStats(dst));
                    return;
                }
                throw new FileOperationException(FileOperationException.Reason.SameFile, _currentName);
            }
            if (source.Kind == NodeKind.Directory && existing.Kind == NodeKind.Directory)
            {
                TransferChildren(src, dst);
                if (Kind == Kinds.Move)
                {
                    TryRemoveEmptyFolder(src); // stays if something was skipped
                }
                Account(items: 1);
                return;
            }
            if (!ResolveConflict(src, dst))
            {
                Account(TreeStats(src));
                return;
            }
            DeleteItem(dst);
        }

        if (Kind == Kinds.Move && !ForcesCopy && SameVolume(source, dst))
        {
            var stats = source.Kind == NodeKind.Directory ? TreeStats(src) : (source.Kind == NodeKind.File ? source.Size : 0, 1);
            if (source.Kind == NodeKind.Directory)
            {
                Directory.Move(src, dst);
            }
            else
            {
                File.Move(src, dst);
            }
            Account(stats);
            return;
        }

        switch (source.Kind)
        {
            case NodeKind.Directory:
                // Taken now: moving the contents out changes the folder's dates.
                var info = new DirectoryInfo(src);
                var (written, accessed, created) = (info.LastWriteTimeUtc, info.LastAccessTimeUtc, info.CreationTimeUtc);
                Directory.CreateDirectory(dst);
                TransferChildren(src, dst);
                // Dates and permissions last, so the copies above do not alter them.
                CopyPermissions(src, dst, isDirectory: true);
                SetTimes(new DirectoryInfo(dst), written, accessed, created);
                if (Kind == Kinds.Move)
                {
                    TryRemoveEmptyFolder(src);
                }
                break;
            case NodeKind.Symlink:
                CopyLink(src, dst);
                if (Kind == Kinds.Move)
                {
                    File.Delete(src);
                }
                break;
            case NodeKind.File:
                CopyFile(src, dst, source.Size);
                if (Kind == Kinds.Move)
                {
                    DeleteItem(src);
                }
                break;
            case NodeKind.Fifo when !OperatingSystem.IsWindows():
                FileNode.MakeFifo(dst, source.Mode);
                var fifo = new FileInfo(src);
                SetTimes(new FileInfo(dst), fifo.LastWriteTimeUtc, fifo.LastAccessTimeUtc, null);
                if (Kind == Kinds.Move)
                {
                    File.Delete(src);
                }
                break;
            default:
                throw new FileOperationException(FileOperationException.Reason.SpecialFile, _currentName);
        }
        Account(items: 1);
    }

    private static void RenameCase(string src, string dst, bool isDirectory)
    {
        // Through a temporary name: some systems refuse a rename to the same name.
        var temporary = Path.Combine(Path.GetDirectoryName(Paths.Standardize(src))!, $".trifora-rename-{Guid.NewGuid():N}");
        if (isDirectory)
        {
            Directory.Move(src, temporary);
            Directory.Move(temporary, dst);
        }
        else
        {
            File.Move(src, temporary);
            File.Move(temporary, dst);
        }
    }

    private static void TryRemoveEmptyFolder(string path)
    {
        try
        {
            Directory.Delete(path, recursive: false);
        }
        catch (IOException)
        {
            // Not empty: something was skipped.
        }
        catch (UnauthorizedAccessException)
        {
            // A read-only parent: the folder stays, like its contents.
        }
    }

    private static bool SameVolume(FileNode source, string destination)
    {
        var parent = Path.GetDirectoryName(Paths.Standardize(destination));
        return parent is not null && FileNode.Of(parent) is { } folder && folder.Device == source.Device;
    }

    private static void CopyLink(string src, string dst)
    {
        var info = new FileInfo(src);
        var target = info.LinkTarget ?? throw new IOException(L("«%@» non esiste.", info.Name));
        if (OperatingSystem.IsWindows() && Directory.Exists(src))
        {
            Directory.CreateSymbolicLink(dst, target);
        }
        else
        {
            File.CreateSymbolicLink(dst, target);
        }
    }

    private void TransferChildren(string src, string dst)
    {
        foreach (var child in Directory.EnumerateFileSystemEntries(src, "*", new EnumerationOptions
        {
            AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false,
        }).ToList())
        {
            CheckCancelled();
            Guarded(child, () => Transfer(child, Path.Combine(dst, Path.GetFileName(child))));
        }
    }

    /// <summary>
    /// Copies one regular file: small ones in one call, large ones in chunks
    /// with byte-level progress. A failure leaves no truncated copy behind.
    /// </summary>
    private void CopyFile(string src, string dst, long size)
    {
        var baseBytes = _doneBytes;
        try
        {
            if (size < ChunkedFrom)
            {
                File.Copy(src, dst, overwrite: false);
            }
            else
            {
                CopyInChunks(src, dst, baseBytes);
            }
            // Dates first: Windows refuses them on a file already read-only.
            var info = new FileInfo(src);
            SetTimes(new FileInfo(dst), info.LastWriteTimeUtc, info.LastAccessTimeUtc, info.CreationTimeUtc);
            CopyPermissions(src, dst, isDirectory: false);
        }
        catch
        {
            // The file did not exist before: what is there is a truncated copy.
            try
            {
                File.Delete(dst);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            _doneBytes = baseBytes;
            if (IsCancelled)
            {
                throw new OperationCanceledException();
            }
            throw;
        }
        _doneBytes = baseBytes + size;
        Report();
    }

    private void CopyInChunks(string src, string dst, long baseBytes)
    {
        const int bufferSize = 1024 * 1024;
        using var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize, FileOptions.SequentialScan);
        using var output = new FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize);
        try
        {
            output.SetLength(input.Length);
        }
        catch (IOException)
        {
            // Preallocation is only an optimisation; a full disk fails below anyway.
        }
        var buffer = new byte[bufferSize];
        long copied = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            CheckCancelled();
            output.Write(buffer, 0, read);
            copied += read;
            _doneBytes = baseBytes + copied;
            Report();
        }
        output.SetLength(copied);
    }

    private static void CopyPermissions(string src, string dst, bool isDirectory)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!isDirectory)
            {
                File.SetAttributes(dst, File.GetAttributes(src));
            }
            return;
        }
        try
        {
            File.SetUnixFileMode(dst, File.GetUnixFileMode(src));
        }
        catch (UnauthorizedAccessException)
        {
            // Not the owner: the copy keeps the default permissions.
        }
    }

    private static void SetTimes(FileSystemInfo target, DateTime written, DateTime accessed, DateTime? created)
    {
        try
        {
            if (created is { } c && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()))
            {
                target.CreationTimeUtc = c;
            }
            target.LastAccessTimeUtc = accessed;
            target.LastWriteTimeUtc = written;
        }
        catch (IOException)
        {
            // A volume that cannot keep dates (some network shares) is not an error.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    // Helpers

    private void Account((long Bytes, long Items) stats)
    {
        _doneBytes += stats.Bytes;
        Account(stats.Items);
    }

    private void Account(long items)
    {
        _doneItems += items;
        Report();
    }

    private void CheckCancelled()
    {
        if (IsCancelled)
        {
            throw new OperationCanceledException();
        }
    }

    /// <returns>True to overwrite, false to skip.</returns>
    private bool ResolveConflict(string src, string dst)
    {
        if (_stickyOverwrite is { } sticky)
        {
            return sticky;
        }
        switch (OnConflict?.Invoke(src, dst) ?? ConflictChoice.Skip)
        {
            case ConflictChoice.Overwrite:
                return true;
            case ConflictChoice.OverwriteAll:
                _stickyOverwrite = true;
                return true;
            case ConflictChoice.Skip:
                return false;
            case ConflictChoice.SkipAll:
                _stickyOverwrite = false;
                return false;
            default:
                Cancel();
                throw new OperationCanceledException();
        }
    }

    /// <summary>
    /// Runs <paramref name="body"/>; a failure is recorded and, unless the user
    /// cancels, the job continues with the next item.
    /// </summary>
    private void Guarded(string path, Action body)
    {
        try
        {
            body();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PlatformNotSupportedException or NotSupportedException or ArgumentException)
        {
            if (IsCancelled)
            {
                throw new OperationCanceledException();
            }
            _summary.Failures.Add(new Failure(path, error.Message));
            if (_skipAllErrors)
            {
                return;
            }
            switch (OnError?.Invoke(path, error) ?? ErrorChoice.Skip)
            {
                case ErrorChoice.Skip:
                    return;
                case ErrorChoice.SkipAll:
                    _skipAllErrors = true;
                    return;
                default:
                    Cancel();
                    throw new OperationCanceledException();
            }
        }
    }

    private void Report(bool force = false)
    {
        if (OnProgress is null)
        {
            return;
        }
        var now = Stopwatch.GetTimestamp();
        if (!force && _lastReport >= 0 && Stopwatch.GetElapsedTime(_lastReport, now).TotalMilliseconds < 50)
        {
            return;
        }
        _lastReport = now;
        double? fraction;
        var total = _totalBytes + _totalItems * ItemWeight;
        if (_itemFraction is { } itemFraction)
        {
            fraction = itemFraction;
        }
        else if (total > 0)
        {
            fraction = Math.Min(1, (double)(_doneBytes + _doneItems * ItemWeight) / total);
        }
        else
        {
            fraction = null;
        }
        OnProgress(new Progress(fraction, _currentName));
    }

    /// <summary>Total size in bytes of the regular files under <paramref name="path"/> (links are not followed).</summary>
    public static long TreeSize(string path, Func<bool>? shouldStop = null) => TreeStats(path, shouldStop).Bytes;

    /// <summary>The bytes of the regular files under a path, and how many items there are in all, the path included.</summary>
    internal static (long Bytes, long Items) TreeStats(string path, Func<bool>? shouldStop = null)
    {
        if (FileNode.Of(path) is not { } node)
        {
            return (0, 0);
        }
        if (node.Kind != NodeKind.Directory)
        {
            return (node.Kind == NodeKind.File ? node.Size : 0, 1);
        }
        long bytes = 0;
        long items = 1;
        try
        {
            foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions
            {
                RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true,
            }))
            {
                if (shouldStop?.Invoke() == true)
                {
                    break;
                }
                items++;
                if (entry is FileInfo file && file.LinkTarget is null)
                {
                    bytes += file.Length;
                }
            }
        }
        catch (IOException)
        {
            // An unreadable folder counts for what could be read.
        }
        catch (UnauthorizedAccessException)
        {
        }
        return (bytes, items);
    }
}
