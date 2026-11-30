namespace Trifora.Core;

/// <summary>A long archive operation that runs off the UI thread and can be cancelled: <see cref="ArchiveJob"/> and <see cref="ArchiveEdit"/>.</summary>
public interface IArchiveTask
{
    /// <summary>Called on the thread running the task with each member processed.</summary>
    Action<string>? OnItem { get; set; }

    void Run();

    void Cancel();
}

/// <summary>
/// Changes what an archive holds: members removed, files added.
/// An archive cannot be changed in place in every format, so the whole of it
/// is taken out into a scratch folder next to it, changed there and packed
/// again in the same format (and with the same password, for a protected
/// zip). The archive is replaced only when the new one is complete: a failure
/// or a cancel leaves it as it was.
/// </summary>
/// <remarks>Ported from Bifora's <c>ArchiveEdit.swift</c>.</remarks>
public sealed class ArchiveEdit : IArchiveTask
{
    /// <summary>A file or folder on disk that goes into the archive as <paramref name="Member"/> (a path without leading or trailing <c>/</c>).</summary>
    public sealed record Addition(string Source, string Member);

    private readonly string _archive;
    private readonly IReadOnlyList<string> _removing;
    private readonly IReadOnlyList<Addition> _adding;
    private readonly string? _passphrase;
    private readonly Lock _gate = new();
    private ArchiveJob? _current;
    private volatile bool _cancelled;

    /// <param name="passphrase">Opens a protected zip, and protects the new one.</param>
    public ArchiveEdit(string archive, IReadOnlyList<string>? removing = null, IReadOnlyList<Addition>? adding = null, string? passphrase = null)
    {
        _archive = archive;
        _removing = removing ?? [];
        _adding = adding ?? [];
        _passphrase = passphrase;
    }

    public Action<string>? OnItem { get; set; }

    /// <summary>Whether the archive is of a format Trifora can write again.</summary>
    public static bool CanEdit(string archive) => Archive.CanCreate(Path.GetFileName(archive));

    public void Run()
    {
        if (!CanEdit(_archive))
        {
            throw new ArchiveException(ArchiveException.Reason.ReadOnly);
        }
        CheckCancelled();
        var name = Path.GetFileName(_archive);
        var folder = Path.GetDirectoryName(Path.GetFullPath(_archive))!;
        // On the same disk as the archive, so that nothing is copied twice.
        var work = Path.Combine(folder, $".trifora-edit-{Guid.NewGuid():N}"[..22]);
        var content = Path.Combine(work, "content");
        var partial = Path.Combine(folder, $".{Guid.NewGuid():N}"[..9] + "-" + name);
        try
        {
            Directory.CreateDirectory(content);
            Perform(ArchiveJob.Extract(_archive, null, content, _passphrase));

            foreach (var member in _removing)
            {
                var path = Inside(content, member);
                if (FileNode.Of(path) is null)
                {
                    throw new ArchiveException(ArchiveException.Reason.NotFound, member);
                }
                FileOperation.DeleteItem(path);
                CheckCancelled();
            }
            foreach (var addition in _adding)
            {
                var target = Inside(content, addition.Member);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (FileNode.Of(target) is not null)
                {
                    FileOperation.DeleteItem(target);
                }
                CopyTree(addition.Source, target);
                OnItem?.Invoke(addition.Member);
                CheckCancelled();
            }

            var names = Directory.EnumerateFileSystemEntries(content).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToList();
            // Written under a temporary name with the same extension, which
            // decides the format, and put in place only when complete.
            var encrypt = _passphrase is not null && Archive.CanEncrypt(name);
            Perform(ArchiveJob.Create(partial, content, names, encrypt ? _passphrase : null));
            CheckCancelled();
            File.Move(partial, _archive, overwrite: true);
            Archive.Forget(_archive);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (File.Exists(partial))
            {
                File.Delete(partial);
            }
            if (e is ArchiveException)
            {
                throw;
            }
            throw new ArchiveException(ArchiveException.Reason.Failed, e.Message, e);
        }
        finally
        {
            if (Directory.Exists(work))
            {
                try
                {
                    FileOperation.DeleteItem(work);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _cancelled = true;
            _current?.Cancel();
        }
    }

    private void Perform(ArchiveJob job)
    {
        job.OnItem = OnItem;
        lock (_gate)
        {
            CheckCancelled();
            _current = job;
        }
        try
        {
            job.Run();
        }
        finally
        {
            lock (_gate)
            {
                _current = null;
            }
        }
    }

    private void CheckCancelled()
    {
        if (_cancelled)
        {
            throw new ArchiveException(ArchiveException.Reason.Cancelled);
        }
    }

    /// <summary>The path of a member in the scratch folder; a member that would leave it is refused.</summary>
    private static string Inside(string content, string member)
    {
        var normalised = Archive.Normalise(member) ?? throw new ArchiveException(ArchiveException.Reason.NotFound, member);
        return Path.Combine(content, normalised.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>A file, a link or a whole folder copied, with the dates of its files.</summary>
    private static void CopyTree(string source, string target)
    {
        var info = new FileInfo(source);
        if (info.LinkTarget is { } link)
        {
            if (Directory.Exists(source))
            {
                Directory.CreateSymbolicLink(target, link);
            }
            else
            {
                File.CreateSymbolicLink(target, link);
            }
            return;
        }
        if (Directory.Exists(source))
        {
            Directory.CreateDirectory(target);
            foreach (var entry in Directory.EnumerateFileSystemEntries(source))
            {
                CopyTree(entry, Path.Combine(target, Path.GetFileName(entry)));
            }
            Directory.SetLastWriteTimeUtc(target, Directory.GetLastWriteTimeUtc(source));
            return;
        }
        File.Copy(source, target, overwrite: true);
        File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source));
    }
}
