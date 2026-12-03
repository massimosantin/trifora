using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// Panels on a folder of an SFTP server or of a container: listing it,
/// copying and moving between it and this computer (or two servers),
/// viewing, opening and editing a copy, renaming, new folder, delete;
/// connecting, the containers, disconnecting.
/// </summary>
/// <remarks>
/// As Bifora's <c>MainWindowController+Remote.swift</c> and the remote parts
/// of <c>PanelViewController.swift</c> and <c>PaneController.swift</c>.
/// </remarks>
public sealed partial class Workspace
{
    private RemoteSessions? _remote;
    private RemoteEdits? _remoteEdits;

    /// <summary>The connections to servers and containers, and what is known of them.</summary>
    public RemoteSessions Remote => _remote ??= new RemoteSessions(Settings, new DialogPrompts(this));

    internal RemoteEdits RemoteEdits => _remoteEdits ??= new RemoteEdits(this);

    /// <summary>The container dialog; set by the window (the tests give their own).</summary>
    public IRemoteDialogs? RemoteDialogs { get; set; }

    /// <summary>Raised on the UI thread when a remote listing has ended, shown or failed: lets the tests wait for it.</summary>
    public event Action<FilePanel>? RemoteListed;

    internal void Notice(string text) => ShowNotice(text);

    // Listing

    /// <summary>Lists a folder of a server in the background, connecting (and asking what is needed) first.</summary>
    private void ListRemote(FilePanel panel, RemoteRequest request)
    {
        var location = request.Location;
        var generation = panel.BeginRemote(L("Connessione a %@…", location.Title));
        var connection = Remote.Connection(location);
        _ = Task.Run(() =>
        {
            try
            {
                connection.Connect();
                var target = location.Path.Length == 0 ? location with { Path = connection.Home() } : location;
                var entries = connection.List(target.Path);
                var items = entries.Select(e => new FileItem
                {
                    Path = target.Child(e.Name).Address,
                    Name = e.Name,
                    IsDirectory = e.IsDirectory,
                    IsSymlink = e.IsSymlink,
                    IsHidden = e.Name.StartsWith('.'),
                    Size = e.Size,
                    Modified = e.Modified,
                }).ToList();
                _post(() =>
                {
                    LearnCommands(connection);
                    Remote.Remember(target);
                    panel.ShowRemote(generation, target, items, request.CursorName, request.RecordHistory);
                    Changed?.Invoke();
                    RemoteListed?.Invoke(panel);
                });
            }
            catch (RemoteException e)
            {
                _post(async () =>
                {
                    panel.FailRemote(generation, e.IsCancelled ? null : e.Message, LocalFallback(panel));
                    RemoteListed?.Invoke(panel);
                    if (!e.IsCancelled && !request.Quiet && generation == panel.RemoteGeneration)
                    {
                        await _dialogs.ShowError(e.Message);
                    }
                });
            }
        });
    }

    /// <summary>Where a panel goes when it leaves a server: the last folder of this computer it showed, else home.</summary>
    private static string LocalFallback(FilePanel panel) =>
        panel.Tab.Back.LastOrDefault(d => !RemoteLocation.IsAddress(d) && Directory.Exists(d)) ?? Paths.Home;

    // Commands

    /// <summary>Commands that need files on this computer in the active panel (dimmed on a server), and those that need them in the other one too.</summary>
    private static readonly HashSet<CommandId> LocalOnly =
    [
        CommandId.Pack, CommandId.PackWithPassword, CommandId.Unpack, CommandId.Checksums, CommandId.MultiRename,
        CommandId.CompareFiles, CommandId.MakeSymbolicLink, CommandId.ToggleExecutable, CommandId.Reveal,
        CommandId.FindFiles, CommandId.FindFilesAlternate, CommandId.SearchInFiles, CommandId.CompareFolders, CommandId.SynchronizeFolders,
        CommandId.AddBookmark, CommandId.PasteFiles, CommandId.CopyFiles, CommandId.CalculateFolderSizes, CommandId.DiskUsage,
        CommandId.CleanUpBuildFolders, CommandId.NewFile, CommandId.ChangeAttributes,
    ];

    private static readonly HashSet<CommandId> NeedsLocalOther =
    [
        CommandId.MakeSymbolicLink, CommandId.CompareFiles, CommandId.CompareFolders, CommandId.SynchronizeFolders,
    ];

    /// <summary>Whether a command can run with a server in one of the panels.</summary>
    private bool RemoteAllows(CommandId id)
    {
        var activeRemote = Active.IsRemote || RemoteLocation.IsAddress(Active.Directory);
        var otherRemote = Other.IsRemote || RemoteLocation.IsAddress(Other.Directory);
        if (id == CommandId.Disconnect)
        {
            return activeRemote;
        }
        if (id is CommandId.OpenTerminalHere or CommandId.RunInTerminal && activeRemote)
        {
            // ssh or docker exec there, unless the server takes no commands.
            return CommandLineUnavailable is null;
        }
        return !(activeRemote && LocalOnly.Contains(id)) && !(otherRemote && NeedsLocalOther.Contains(id));
    }

    /// <summary>The commands that work otherwise on a server; false when the command is not one of them.</summary>
    private async Task<bool> ExecuteRemote(CommandId id)
    {
        if (IsKubernetesCommand(id))
        {
            return await ExecuteKubernetes(id);
        }
        switch (id)
        {
            case CommandId.ConnectSftp:
                await ConnectSftp();
                return true;
            case CommandId.OpenContainer:
                await OpenContainer();
                return true;
            case CommandId.Disconnect:
                Disconnect();
                return true;
            case CommandId.Copy or CommandId.Move when Active.IsRemote || Other.IsRemote || RemoteLocation.IsAddress(Other.Directory):
                await RemoteTransfer(id == CommandId.Move);
                return true;
        }
        if (id is CommandId.OpenTerminalHere or CommandId.RunInTerminal && RemotePlace(Active) is not null)
        {
            var command = id == CommandId.RunInTerminal ? CommandText.Trim() : null;
            if (command is not null)
            {
                History.Add(command);
                CommandText = "";
                CommandTextReplaced?.Invoke();
            }
            OpenRemoteTerminal(command);
            return true;
        }
        if (!Active.IsRemote)
        {
            return false;
        }
        switch (id)
        {
            case CommandId.Edit:
                await RemoteEdit();
                return true;
            case CommandId.NewFolder:
                await RemoteNewFolder();
                return true;
            case CommandId.Rename:
                await RemoteRename(Active, Active.CursorItem, typed: null);
                return true;
            case CommandId.Trash or CommandId.TrashAlternate or CommandId.Delete or CommandId.DeleteAlternate:
                await RemoteDelete();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Go → Connect to SFTP Server: the SFTP Servers window, or where there is none (the tests) an address to type, opened in the active panel.</summary>
    private async Task ConnectSftp()
    {
        if (RemoteDialogs is IServerDialogs servers)
        {
            servers.ShowServers(new ServersSession(this));
            return;
        }
        var recent = Remote.Recent;
        var last = recent.Count > 0 ? recent[0].Address : "";
        var typed = await _dialogs.AskText(L("Connetti a un server SFTP"),
            L("Indirizzo, per esempio utente@server:/cartella o sftp://utente@server:2222/cartella. Valgono anche gli host di ~/.ssh/config."),
            last, L("Connetti"));
        if (typed is null || typed.Trim().Length == 0)
        {
            return;
        }
        if (RemoteLocation.Parse(typed) is not { } location)
        {
            await _dialogs.Inform(L("Indirizzo non valido"), L("Scrivi utente@server, utente@server:/cartella o sftp://utente@server/cartella."));
            return;
        }
        Active.Navigate(location.Address);
    }

    /// <summary>Go → Open Docker Container: one of those running, and a folder in it (its working folder when none is given).</summary>
    private async Task OpenContainer()
    {
        if (!Remote.HasDocker)
        {
            await _dialogs.Inform(L("Docker non trovato"), L("Trifora usa il comando docker, o podman, di Docker Desktop, OrbStack, Rancher Desktop o Podman, o quello del sistema."));
            return;
        }
        var panel = Active;
        await Remote.RefreshContainers();
        var containers = Remote.Containers;
        if (containers.Count == 0)
        {
            await _dialogs.Inform(L("Nessun contenitore in esecuzione"), Remote.ContainersProblem ?? L("Avvia un contenitore, poi riprova."));
            return;
        }
        string name;
        var folder = "";
        if ((RemoteDialogs ?? _dialogs as IRemoteDialogs) is { } dialogs)
        {
            if (await dialogs.AskContainer(containers) is not { } chosen)
            {
                return;
            }
            (name, folder) = chosen;
        }
        else
        {
            var typed = await _dialogs.AskText(L("Apri un contenitore"),
                L("I file del contenitore si sfogliano, si copiano e si modificano come quelli di un server SFTP.") + "\n\n" + string.Join(", ", containers.Select(c => c.Name)),
                containers[0].Name, L("Apri"));
            if (string.IsNullOrWhiteSpace(typed))
            {
                return;
            }
            name = typed.Trim();
        }
        var location = RemoteLocation.IsAddress(name) ? RemoteLocation.Parse(name) : RemoteLocation.Container(name, folder.Trim().StartsWith('/') ? folder.Trim() : "");
        if (location is null)
        {
            _dialogs.Beep();
            return;
        }
        panel.Navigate(location.Address);
    }

    /// <summary>Go → Disconnect from Server: the connection is closed, what was typed for it forgotten, and the panel comes back to this computer.</summary>
    private void Disconnect()
    {
        var panel = Active;
        if (RemoteLocation.Parse(panel.Directory) is not { } location)
        {
            _dialogs.Beep();
            return;
        }
        Remote.Disconnect(location);
        panel.Navigate(LocalFallback(panel));
        Changed?.Invoke();
    }

    /// <summary>A typed line that is an address (or <c>cd</c> to one) moves the active panel there instead of running.</summary>
    private bool NavigateFromCommandLine(string command)
    {
        var target = command.StartsWith("cd ", StringComparison.Ordinal) ? command[3..].Trim().Trim('"', '\'') : command;
        if (!RemoteLocation.IsAddress(target) || RemoteLocation.Parse(target) is not { } location)
        {
            return false;
        }
        History.Add(command);
        CommandText = "";
        CommandTextReplaced?.Invoke();
        Active.Navigate(location.Address);
        return true;
    }

    // Running

    /// <summary>Stops the connections a remote job is using.</summary>
    private sealed class RemoteControl(RemoteSessions sessions) : IDisposable
    {
        private readonly Lock _gate = new();
        private readonly List<IRemoteFileSystem> _connections = [];
        private volatile bool _cancelled;

        /// <summary>A connection of its own to the server of <paramref name="location"/>, ready to use.</summary>
        public IRemoteFileSystem Connection(RemoteLocation location)
        {
            var connection = sessions.Connection(location).Sibling();
            lock (_gate)
            {
                _connections.Add(connection);
            }
            if (_cancelled)
            {
                connection.Cancel();
            }
            connection.Connect();
            return connection;
        }

        public void Cancel()
        {
            _cancelled = true;
            List<IRemoteFileSystem> all;
            lock (_gate)
            {
                all = [.. _connections];
            }
            foreach (var connection in all)
            {
                connection.Cancel();
            }
        }

        public bool IsCancelled => _cancelled;

        public void Dispose()
        {
            lock (_gate)
            {
                foreach (var connection in _connections)
                {
                    connection.Dispose();
                }
                _connections.Clear();
            }
        }
    }

    /// <summary>
    /// Runs remote work off the UI thread with a progress sheet (which can
    /// send it to the background); the error it ended with, already shown
    /// unless it was cancelled.
    /// </summary>
    private async Task<RemoteException?> RunRemote(string title, FilePanel? marks, Action<RemoteControl, Action<string, double?>> work)
    {
        if (OperationRunning)
        {
            _dialogs.Beep();
            return new RemoteException(RemoteException.Reason.Cancelled);
        }
        var control = new RemoteControl(Remote);
        var tracker = new OperationTracker(this, title, control.Cancel, marks);
        tracker.Start(background: false);
        RemoteException? error = null;
        try
        {
            await Task.Run(() => work(control, (name, fraction) => _post(() => tracker.Update(new FileOperation.Progress(fraction, name)))));
        }
        catch (RemoteException e)
        {
            error = e;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            error = control.IsCancelled || e is OperationCanceledException
                ? new RemoteException(RemoteException.Reason.Cancelled)
                : new RemoteException(RemoteException.Reason.Failed, e.Message, e);
        }
        finally
        {
            tracker.End();
            LastRunInBackground = tracker.InBackground;
            control.Dispose();
        }
        if (error is null && !tracker.InBackground)
        {
            marks?.MarkAll(false);
        }
        if (error is { IsCancelled: false })
        {
            await _dialogs.ShowError(error.Message);
        }
        return error;
    }

    private static string RemotePath(FileItem item) => RemoteLocation.Parse(item.Path)?.Path ?? item.Path;

    /// <summary>Size and date of one side of a conflict.</summary>
    private string Describe(FileFacts facts) =>
        string.Join(", ", new[] { facts.IsDirectory ? L("cartella") : Formatter.Size(facts.Size), facts.Modified is { } date ? Formatter.Date(date) : null }
            .OfType<string>());

    // Copy and move

    /// <summary>
    /// F5 and F6 with a server on one side or both: the plan is made file by
    /// file, each file already there is asked about before anything is
    /// copied, and the progress follows the files.
    /// </summary>
    private async Task RemoteTransfer(bool move)
    {
        var source = Active;
        var target = Other;
        var items = source.Targets();
        var from = source.Remote;
        var to = target.Remote;
        if (items.Count == 0 || source.InArchive || source.InResults || target.InArchive || target.InResults
            || (RemoteLocation.IsAddress(target.Directory) && to is null) || (RemoteLocation.IsAddress(source.Directory) && from is null))
        {
            _dialogs.Beep();
            return;
        }
        if (from is null && !await SendSecretsAnyway(items.Select(i => i.Path).ToList()))
        {
            return;
        }
        var destination = to is not null ? to.Title + ":" + to.Path : Abbreviate(target.Directory);
        var described = items.Count == 1 ? $"«{items[0].Name}»" : L("%d elementi", items.Count);
        if (!await _dialogs.Confirm(move ? L("Spostare %@?", described) : L("Copiare %@?", described), L("In %@.", destination), move ? L("Sposta") : L("Copia")))
        {
            return;
        }
        // Into a pod of production, or out of one with a move.
        if (!await ConfirmProduction(move ? L("spostare %@", described) : L("copiare %@", described), to)
            || (move && !await ConfirmProduction(L("togliere %@ da lì", described), from)))
        {
            return;
        }
        var picked = items.Select(i => new RemoteTreeEntry(RemotePath(i), i.Name, i.IsDirectory, i.Size, i.Modified)).ToList();
        var localSources = items.Select(i => i.Path).ToList();
        var localDestination = target.Directory;
        var blocked = new List<string>();
        bool? always = null;
        string Place(string folder) => to is not null ? to.Title + ":" + folder : Abbreviate(folder);
        bool Decide(TransferStep step, FileFacts found)
        {
            if (always is { } decided)
            {
                return decided;
            }
            var folder = to is not null ? Core.RemoteTransfer.RemoteParent(step.Target) : Path.GetDirectoryName(step.Target) ?? "";
            var choice = Ask(() => _dialogs.AskConflict(step.Name, Place(folder), Describe(found), Describe(step.Facts)));
            switch (choice)
            {
                case FileOperation.ConflictChoice.OverwriteAll:
                    always = true;
                    return true;
                case FileOperation.ConflictChoice.SkipAll:
                    always = false;
                    return false;
                case FileOperation.ConflictChoice.Overwrite:
                    return true;
                case FileOperation.ConflictChoice.Skip:
                    return false;
                default:
                    throw new RemoteException(RemoteException.Reason.Cancelled);
            }
        }
        var error = await RunRemote(move ? L("Spostamento in corso") : L("Copia in corso"), source, (control, report) =>
        {
            void Progress(TransferStep step, double fraction) => report(step.Name, fraction);
            if (from is not null && to is null)
            {
                var connection = control.Connection(from);
                var plan = DownloadPlan(picked, connection, localDestination, report);
                var (steps, places) = Core.RemoteTransfer.Resolve(plan, FileFacts.Local, Decide);
                blocked.AddRange(places);
                connection.Perform(steps, Progress);
                if (move)
                {
                    connection.RemoveSources(steps);
                }
            }
            else if (from is null && to is not null)
            {
                var connection = control.Connection(to);
                var plan = Core.RemoteTransfer.UploadSteps(localSources, to.Path);
                var found = connection.Existing(to.Path, localSources.Select(Core.RemoteTransfer.LastName).ToHashSet(StringComparer.Ordinal));
                var (steps, places) = Core.RemoteTransfer.Resolve(plan, p => found.GetValueOrDefault(p), Decide);
                blocked.AddRange(places);
                connection.Perform(steps, Progress);
                if (move)
                {
                    TrashSources(localSources, to.Path, plan, steps);
                }
            }
            else if (from is not null && to is not null)
            {
                var reader = control.Connection(from);
                var rest = picked;
                if (move && from.Server == to.Server)
                {
                    // On the same server a move is a rename, unless the name is taken: then it is copied, file by file.
                    var taken = reader.List(to.Path).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
                    var free = picked.Where(p => !taken.Contains(p.Relative)).ToList();
                    if (free.Count > 0)
                    {
                        report(free[0].Relative, null);
                        reader.Rename(free.Select(p => (p.Path, to.Child(p.Relative).Path)).ToList());
                    }
                    rest = picked.Where(p => taken.Contains(p.Relative)).ToList();
                    if (rest.Count == 0)
                    {
                        return;
                    }
                }
                // Between servers, through a folder of this computer.
                var staging = Path.Combine(Path.GetTempPath(), "Trifora-sftp-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(staging);
                try
                {
                    var downloads = DownloadPlan(rest, reader, staging, report);
                    var uploads = Core.RemoteTransfer.UploadSteps(downloads, staging, to.Path);
                    var writer = control.Connection(to);
                    var found = writer.Existing(to.Path, rest.Select(r => r.Relative).ToHashSet(StringComparer.Ordinal));
                    var (steps, places) = Core.RemoteTransfer.Resolve(uploads, p => found.GetValueOrDefault(p), Decide);
                    blocked.AddRange(places);
                    var wanted = steps.Select(s => s.Source).ToHashSet(StringComparer.Ordinal);
                    var needed = downloads.Where(d => wanted.Contains(d.Target)).ToList();
                    reader.Perform(needed, (step, fraction) => report(step.Name, fraction / 2));
                    writer.Perform(steps, (step, fraction) => report(step.Name, 0.5 + fraction / 2));
                    if (move)
                    {
                        reader.RemoveSources(needed);
                    }
                }
                finally
                {
                    try
                    {
                        FileOperation.DeleteItem(staging);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }
        });
        Left.Refresh();
        Right.Refresh();
        if (error is null && blocked.Count > 0)
        {
            await _dialogs.Inform(L("Alcuni elementi non sono stati copiati"),
                L("Al loro posto c'è una cartella dove andrebbe un file, o un file dove andrebbe una cartella: %@.",
                    string.Join(", ", blocked.Take(8).Select(Core.RemoteTransfer.LastName))));
        }
    }

    /// <summary>
    /// Before files leave this computer for a server: those that may hold
    /// secrets (.env, private keys, credentials, keys and tokens inside small
    /// files) are named, and the copy goes on only if asked to, as Bifora does.
    /// </summary>
    private async Task<bool> SendSecretsAnyway(IReadOnlyList<string> sources) =>
        (await AskAboutSecrets(sources, L("mandarli sul server"), offersExclude: false)).Choice != SecretsChoice.Cancel;

    /// <summary>The steps that copy items of a server, folders with all they hold.</summary>
    private static IReadOnlyList<TransferStep> DownloadPlan(IReadOnlyList<RemoteTreeEntry> items, IRemoteFileSystem connection, string folder, Action<string, double?> report)
    {
        var trees = new Dictionary<string, IReadOnlyList<RemoteTreeEntry>>(StringComparer.Ordinal);
        foreach (var item in items.Where(i => i.IsDirectory))
        {
            report(item.Relative, null);
            trees[item.Path] = connection.Tree(item.Path);
        }
        return Core.RemoteTransfer.DownloadSteps(items, trees, folder);
    }

    /// <summary>After a move from this computer: an item all copied goes to the Trash whole; of one with files left behind, only the files that were copied, and the folders that emptied. Of a link to a folder, only the link ever goes.</summary>
    private void TrashSources(IReadOnlyList<string> sources, string folder, IReadOnlyList<TransferStep> plan, IReadOnlyList<TransferStep> copied)
    {
        var done = copied.Select(s => s.Target).ToHashSet(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            var top = Core.RemoteTransfer.Join(folder, Core.RemoteTransfer.LastName(source));
            var inside = plan.Where(s => s.Target == top || s.Target.StartsWith(top + "/", StringComparison.Ordinal)).ToList();
            if (inside.All(s => done.Contains(s.Target)))
            {
                Platform.MoveToTrash(source);
                continue;
            }
            // A link with something left behind: what it leads to is not what was moved.
            if (FileNode.Of(source) is { Kind: NodeKind.Symlink })
            {
                continue;
            }
            foreach (var step in inside.Where(s => s.CopiesFile && done.Contains(s.Target)))
            {
                Platform.MoveToTrash(step.Source);
            }
            var folders = inside.Where(s => !s.CopiesFile && done.Contains(s.Target)).Select(s => s.Source)
                .OrderByDescending(s => s.Length).ToList();
            foreach (var emptied in folders.Where(f => Directory.Exists(f) && !Directory.EnumerateFileSystemEntries(f).Any()))
            {
                Platform.MoveToTrash(emptied);
            }
        }
    }

    // Files on the server

    /// <summary>Copies a file of the server under the temporary folder (or to <paramref name="place"/>): what F3 views and Return opens.</summary>
    private async Task<string?> Fetch(FileItem item, FilePanel panel, string? place = null)
    {
        if (panel.Remote is not { } shown || item.IsParentEntry || item.IsDirectory || RemoteLocation.Parse(item.Path) is not { } location)
        {
            _dialogs.Beep();
            return null;
        }
        var local = place ?? RemoteEdits.CacheFile(location, "Trifora-remote");
        var step = new TransferStep(TransferStep.StepKind.Download, location.Path, local, item.Size, item.Modified);
        var error = await RunRemote(L("Lettura dal server"), null, (control, report) =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(local)!);
            if (File.Exists(local))
            {
                File.Delete(local);
            }
            control.Connection(shown).Perform([step], (s, fraction) => report(s.Name, fraction));
        });
        return error is null && File.Exists(local) ? local : null;
    }

    /// <summary>F3 (and Compare Files) on a server: a copy on this computer.</summary>
    private Task<string?> RemoteLocalFile(FileItem item, FilePanel panel) => Fetch(item, panel);

    /// <summary>Return on a server: a folder opens; a link is tried as a folder, else opened as a file; a file is copied here and opened in its application.</summary>
    private async Task OpenRemote(FileItem item)
    {
        var panel = Active;
        if (item.IsDirectory)
        {
            panel.Navigate(item.Path);
            return;
        }
        if (item.IsSymlink && RemoteLocation.Parse(item.Path) is { } link && panel.Remote is { } shown)
        {
            var connection = Remote.Connection(shown);
            var isFolder = await Task.Run(() =>
            {
                try
                {
                    connection.List(link.Path);
                    return true;
                }
                catch (RemoteException)
                {
                    return false;
                }
            });
            if (isFolder)
            {
                panel.Navigate(link.Address);
                return;
            }
        }
        if (Archive.IsArchiveName(item.Name))
        {
            await EnterRemoteArchive(item, panel);
            return;
        }
        if (await Fetch(item, panel) is not { } local)
        {
            return;
        }
        try
        {
            Platform.Open(local);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            await _dialogs.ShowError(e.Message);
        }
    }

    /// <summary>
    /// Return on an archive of a server or a container: a copy is taken to
    /// this computer and entered. ".." at its top goes back to the server's
    /// folder, with the cursor on the archive, and the copy is deleted once no
    /// tab shows it. The copy can only be read: changing it would not change
    /// the server.
    /// </summary>
    /// <param name="tried">The name is not an archive's: Open as Archive tries it as one, and says so when it is not.</param>
    private async Task EnterRemoteArchive(FileItem item, FilePanel panel, bool tried = false)
    {
        var origin = panel.Directory;
        var folder = Path.Combine(NestedArchives.Root, "server-" + Guid.NewGuid().ToString("N")[..8]);
        var copy = Path.Combine(folder, item.Name);
        if (await Fetch(item, panel, copy) is not { } local)
        {
            DeleteQuietly(folder);
            return;
        }
        if (!Archive.CanBrowse(local))
        {
            DeleteQuietly(folder);
            if (tried)
            {
                await SayNotAnArchive(item.Name);
                return;
            }
            try
            {
                Platform.Open(local);
            }
            catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                await _dialogs.ShowError(e.Message);
            }
            return;
        }
        _nested.Add(folder, local, origin, item.Name);
        if (!panel.Navigate(local))
        {
            await _dialogs.ShowError(panel.Error ?? L("Non è possibile leggere l'archivio."));
        }
    }

    private static void DeleteQuietly(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                FileOperation.DeleteItem(folder);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>F4 on a server: the files are copied here and opened in the editor; each save goes back to the server.</summary>
    private async Task RemoteEdit()
    {
        var panel = Active;
        var marked = panel.Targets().Where(i => !i.IsDirectory && panel.IsMarked(i)).ToList();
        var items = marked.Count > 0 ? marked : panel.CursorItem is { IsParentEntry: false, IsDirectory: false } cursor ? [cursor] : [];
        if (panel.Remote is not { } shown || items.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        // Each save goes back there: asked once, before editing.
        if (!await ConfirmProduction(L("modificare %@, e rimandarlo a ogni salvataggio", items.Count == 1 ? $"«{items[0].Name}»" : L("%d elementi", items.Count)), shown))
        {
            return;
        }
        var shared = Remote.Connection(shown);
        var files = items.Select(i => RemoteLocation.Parse(i.Path)).OfType<RemoteLocation>()
            .Select(l => (Location: l, Local: RemoteEdits.CacheFile(l))).ToList();
        var fresh = files.Where(f => RemoteEdits.NeedsDownload(f.Local))
            .Select(f => new TransferStep(TransferStep.StepKind.Download, f.Location.Path, f.Local)).ToList();
        if (fresh.Count > 0)
        {
            var error = await RunRemote(L("Lettura dal server"), null, (control, report) =>
            {
                foreach (var step in fresh)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(step.Target)!);
                }
                control.Connection(shown).Perform(fresh, (step, fraction) => report(step.Name, fraction));
            });
            if (error is not null)
            {
                return;
            }
        }
        foreach (var (location, local) in files)
        {
            RemoteEdits.Watch(local, location, shared, panel);
            try
            {
                Platform.Edit(local);
            }
            catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
            {
                await _dialogs.ShowError(e.Message);
                return;
            }
        }
        ShowNotice(files.Count == 1
            ? L("Ogni salvataggio di «%@» torna sul server", Path.GetFileName(files[0].Local))
            : L("Ogni salvataggio di questi %d file torna sul server", files.Count));
    }

    /// <summary>A name typed for a file of a server: one name, no slash.</summary>
    private async Task<bool> CheckRemoteName(string name)
    {
        if (name.Contains('/', StringComparison.Ordinal) || name is "." or "..")
        {
            await _dialogs.ShowError(L("Il nome «%@» non è valido.", name));
            return false;
        }
        return true;
    }

    private async Task RemoteNewFolder()
    {
        var panel = Active;
        if (panel.Remote is not { } location)
        {
            _dialogs.Beep();
            return;
        }
        if (!await ConfirmProduction(L("creare una cartella"), location))
        {
            return;
        }
        var name = (await _dialogs.AskText(L("Nuova cartella"), L("Nome della cartella da creare in %@:", location.Name), "", L("Crea")))?.Trim();
        if (string.IsNullOrEmpty(name) || !await CheckRemoteName(name))
        {
            return;
        }
        var error = await RunRemote(L("Nuova cartella"), null, (control, _) => control.Connection(location).MakeDirectory(location.Child(name).Path));
        if (error is null)
        {
            panel.Navigate(panel.Directory, name, recordHistory: false);
        }
    }

    /// <summary>Renames an item on a server to the name typed in place, or, with none, to one asked for.</summary>
    private async Task RemoteRename(FilePanel panel, FileItem? cursor, string? typed)
    {
        if (panel.Remote is not { } location || cursor is not { IsParentEntry: false } item)
        {
            _dialogs.Beep();
            return;
        }
        // The same name typed in place: nothing to do, and nothing to confirm.
        if (typed?.Trim() == item.Name || !await ConfirmProduction(L("rinominare «%@»", item.Name), location))
        {
            return;
        }
        var name = (typed ?? await _dialogs.AskText(L("Rinomina"), L("Nuovo nome per «%@»:", item.Name), item.Name, L("Rinomina"), selectBaseName: !item.IsDirectory))?.Trim();
        if (string.IsNullOrEmpty(name) || name == item.Name || !await CheckRemoteName(name))
        {
            return;
        }
        var from = RemotePath(item);
        var error = await RunRemote(L("Rinomina in corso"), null, (control, _) => control.Connection(location).Rename([(from, location.Child(name).Path)]));
        if (error is null)
        {
            panel.Navigate(panel.Directory, name, recordHistory: false);
        }
    }

    /// <summary>F8 and Shift+F8 on a server: there is no Trash there, so both delete for good, after saying so.</summary>
    private async Task RemoteDelete()
    {
        var panel = Active;
        var items = panel.Targets();
        if (panel.Remote is not { } location || items.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        var described = items.Count == 1 ? $"«{items[0].Name}»" : L("%d elementi", items.Count);
        if (!await ConfirmProduction(L("eliminare %@", described), location))
        {
            return;
        }
        var confirmed = await _dialogs.Confirm(
            location.IsContainer ? L("Eliminare definitivamente %@ dal contenitore?", described) : L("Eliminare definitivamente %@ dal server?", described),
            (location.IsContainer ? L("In un contenitore non c'è il Cestino.") : L("Su un server non c'è il Cestino.")) + "\n\n" + L("L'operazione non può essere annullata."),
            L("Elimina"), destructive: true);
        if (!confirmed)
        {
            return;
        }
        var targets = items.Select(i => (RemotePath(i), i.IsDirectory && !i.IsSymlink)).ToList();
        await RunRemote(L("Eliminazione in corso"), panel, (control, report) => control.Connection(location).Remove(targets, name => report(name, null)));
        panel.Refresh();
    }

    /// <summary>The questions of ssh, asked in Trifora's dialogs from the thread that connects; a password can be kept in the system's store.</summary>
    private sealed class DialogPrompts(Workspace workspace) : ISshPrompts, IRememberingPrompts
    {
        private readonly Dictionary<string, string> _remember = new(StringComparer.Ordinal);
        private readonly Lock _gate = new();

        public bool TakeRemember(RemoteLocation server, string password)
        {
            lock (_gate)
            {
                return _remember.Remove(server.ServerAddress, out var typed) && typed == password;
            }
        }

        public bool TrustNewHost(RemoteLocation server, string keyType, string fingerprint) =>
            workspace.Ask(() => workspace._dialogs.Confirm(
                L("Server mai visto: %@", server.Title),
                L("La sua chiave %1$@ ha l'impronta %2$@.", keyType, fingerprint) + "\n\n" + L("Connettersi e ricordare la sua chiave?"),
                L("Connetti")));

        public string? Passphrase(RemoteLocation server, string keyFile, bool again) =>
            workspace.Ask(() => workspace._dialogs.AskPassword(L("Connessione a %@", server.Title),
                again ? L("La passphrase di %@ non è quella giusta. Riprova.", Abbreviate(keyFile)) : L("La chiave %@ è protetta da una passphrase.", Abbreviate(keyFile))));

        public string? Password(RemoteLocation server, bool again)
        {
            var title = L("Password per %@", server.Title);
            var message = again ? L("La password non è stata accettata. Riprova.") : L("La password di %@ su %@:", server.User ?? workspace.Remote.Options.DefaultUser, server.Host);
            if (workspace.RemoteDialogs is not IServerDialogs dialogs)
            {
                return workspace.Ask(() => workspace._dialogs.AskPassword(title, message));
            }
            var store = workspace.Remote.Secrets;
            var answer = workspace.Ask(() => dialogs.AskServerPassword(title, message, store.IsAvailable ? SecretTexts.Remember(store.Kind) : null));
            lock (_gate)
            {
                _remember.Remove(server.ServerAddress);
                if (answer is { Remember: true } kept)
                {
                    _remember[server.ServerAddress] = kept.Password;
                }
            }
            return answer?.Password;
        }
    }
}
