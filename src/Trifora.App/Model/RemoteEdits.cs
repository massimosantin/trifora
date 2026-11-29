using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// Files of servers being edited on this computer (F4): each save of the
/// copy goes back to the server it came from, as long as Trifora is open.
/// </summary>
/// <remarks>As Bifora's <c>RemoteEdits.swift</c>: the copies are looked at every second; one saved and left alone for a second goes up.</remarks>
internal sealed class RemoteEdits : IDisposable
{
    private sealed class Watched(RemoteLocation location, IRemoteFileSystem connection)
    {
        /// <summary>The server and the path of the file there.</summary>
        public RemoteLocation Location { get; } = location;

        /// <summary>The shared connection: each upload takes a sibling of it.</summary>
        public IRemoteFileSystem Connection { get; } = connection;

        public FilePanel? Panel { get; set; }

        /// <summary>The date of the copy when it last matched the server.</summary>
        public DateTime? Synced { get; set; }

        public bool Uploading { get; set; }
    }

    private readonly Workspace _workspace;
    private readonly Dictionary<string, Watched> _watched = new(StringComparer.Ordinal);
    private Timer? _timer;

    public RemoteEdits(Workspace workspace)
    {
        _workspace = workspace;
    }

    /// <summary>Raised on the UI thread after an upload, with the copy and the error, if any: lets the tests wait for it.</summary>
    public event Action<string, RemoteException?>? Uploaded;

    /// <summary>Where the copy of a file of a server is edited: under the temporary folder, by server and path.</summary>
    public static string CacheFile(RemoteLocation location, string group = "Trifora-edit")
    {
        var parts = new List<string> { Path.GetTempPath(), group, LocalName(location.Scheme + "-" + location.Title) };
        parts.AddRange(location.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(LocalName));
        return Path.Combine([.. parts]);
    }

    /// <summary>A name of a server as a name of this system: what Windows does not take becomes <c>_</c>.</summary>
    private static string LocalName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) || c == ':' ? '_' : c).ToArray());
        return cleaned is "." or ".." ? "_" + cleaned : cleaned;
    }

    private static DateTime? Date(string local) => File.Exists(local) ? File.GetLastWriteTimeUtc(local) : null;

    /// <summary>False when the copy has changes not on the server yet: it is opened as it is, not read again.</summary>
    public bool NeedsDownload(string local) =>
        !_watched.TryGetValue(local, out var entry) || !File.Exists(local) || (!entry.Uploading && Date(local) == entry.Synced);

    public bool IsWatching(string local) => _watched.ContainsKey(local);

    /// <summary>Starts following the saves of <paramref name="local"/>, a copy of <paramref name="location"/>.</summary>
    public void Watch(string local, RemoteLocation location, IRemoteFileSystem connection, FilePanel? panel)
    {
        var known = _watched.TryGetValue(local, out var entry);
        var downloaded = !known || NeedsDownload(local);
        entry ??= new Watched(location, connection);
        entry.Panel = panel;
        if (!entry.Uploading && downloaded)
        {
            entry.Synced = Date(local);
        }
        _watched[local] = entry;
        _timer ??= new Timer(_ => _workspace.Post(Check), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>The copies saved since they matched the server, once the editor has left them alone for a second, go up again.</summary>
    internal void Check()
    {
        foreach (var (local, entry) in _watched.ToList())
        {
            if (entry.Uploading || Date(local) is not { } date || date == entry.Synced || DateTime.UtcNow - date < TimeSpan.FromSeconds(1))
            {
                continue;
            }
            Upload(local, entry, date);
        }
    }

    private void Upload(string local, Watched entry, DateTime date)
    {
        entry.Uploading = true;
        var connection = entry.Connection.Sibling();
        var step = new TransferStep(TransferStep.StepKind.Upload, local, entry.Location.Path, new FileInfo(local).Length);
        _ = Task.Run(() =>
        {
            RemoteException? failure = null;
            try
            {
                connection.Connect();
                connection.Perform([step], (_, _) => { });
            }
            catch (RemoteException e)
            {
                failure = e;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failure = new RemoteException(RemoteException.Reason.Failed, e.Message, e);
            }
            finally
            {
                connection.Dispose();
            }
            _workspace.Post(() => Finished(local, entry, date, failure));
        });
    }

    private void Finished(string local, Watched entry, DateTime date, RemoteException? failure)
    {
        // A failed upload is not tried again until the next save.
        entry.Uploading = false;
        entry.Synced = date;
        if (failure is not null)
        {
            _ = _workspace.Dialogs.ShowError(failure.Message);
        }
        else
        {
            _workspace.Notice(L("«%@» salvato su %@", Path.GetFileName(local), entry.Location.Title));
            if (entry.Panel is { Remote: { } shown } panel && shown.Server == entry.Location.Server && shown.Path == entry.Location.Parent?.Path)
            {
                panel.Refresh();
            }
        }
        Uploaded?.Invoke(local, failure);
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }
}
