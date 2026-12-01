using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>Archives: entering them, extracting, packing, passwords.</summary>
/// <remarks>As in Bifora's <c>MainWindowController.swift</c> (pack, unpack, extract).</remarks>
public sealed partial class Workspace
{
    /// <summary>The passwords typed for protected archives, kept until Trifora quits.</summary>
    private readonly Dictionary<string, string> _passwords = new(Paths.Comparer);

    /// <summary>The copies of archives found in archives that the panels have entered.</summary>
    private readonly NestedArchives _nested = new();

    /// <summary>Whether a tab of either panel shows <paramref name="folder"/> or something inside it.</summary>
    private bool ShownByATab(string folder) =>
        new[] { Left, Right }.Where(p => p is not null).SelectMany(p => p.Tabs).Any(t => Paths.IsInside(t.Directory, folder));

    /// <summary>
    /// File → Open as Archive (Ctrl+Page Down): a folder opens; any file is
    /// entered as an archive whatever its name (a .docx, an .epub, a .pak that
    /// is a zip), on a server or in a container through a copy; a file that is
    /// not one Trifora can read gets a message saying so (Bifora e4d0e84).
    /// </summary>
    private async Task EnterArchive()
    {
        if (Active.CursorItem is not { IsParentEntry: false } item)
        {
            _dialogs.Beep();
            return;
        }
        if (item.IsNavigable)
        {
            await Open(item);
            return;
        }
        if (Active.IsRemote)
        {
            await EnterRemoteArchive(item, Active, tried: !Archive.IsArchiveName(item.Name));
            return;
        }
        if (item.InArchive)
        {
            _dialogs.Beep();
            return;
        }
        if (!Archive.CanBrowse(item.Path))
        {
            await SayNotAnArchive(item.Name);
            return;
        }
        if (!Active.Navigate(item.Path))
        {
            await _dialogs.ShowError(Active.Error ?? L("Non è possibile leggere l'archivio."));
        }
    }

    /// <summary>Open as Archive on a file that is not one Trifora can read.</summary>
    private Task SayNotAnArchive(string name) =>
        _dialogs.Inform(L("«%@» non si apre come archivio", name),
            L("Non è in un formato che Trifora sa leggere: zip (anche jar, apk, docx, epub…), tar con o senza compressione, 7z e rar."));

    /// <summary>The path inside the archive of a row of an archive panel.</summary>
    private static string Member(FileItem item, string archive) =>
        Path.GetRelativePath(archive, item.Path).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>Where the members of an archive go, from what was typed: as for copies, a folder or (one member) a new name.</summary>
    private static IReadOnlyList<TransferPair> ResolveOutOfArchive(IReadOnlyList<FileItem> sources, string typed, FilePanel panel)
    {
        var trimmed = typed.Trim();
        if (trimmed.Length == 0)
        {
            throw new FileOperationException(FileOperationException.Reason.EmptyDestination);
        }
        var expanded = Paths.ExpandTilde(trimmed);
        var target = Paths.Standardize(Path.IsPathFullyQualified(expanded) ? expanded : Path.Combine(Paths.Parent(panel.Archive!.Archive)!, expanded));
        var intoDirectory = trimmed.EndsWith('/') || trimmed.EndsWith(Path.DirectorySeparatorChar) || Directory.Exists(target) || sources.Count > 1;
        return sources.Select(s => new TransferPair(s.Path, intoDirectory ? Path.Combine(target, s.Name) : target)).ToList();
    }

    /// <summary>
    /// F5 in an archive: the members, extracted, then moved where they go with
    /// the usual questions. With <paramref name="removing"/> (F6) those that
    /// reached their place are then deleted from the archive; those skipped stay in it.
    /// </summary>
    private async Task ExtractMembers(string archive, IReadOnlyList<TransferPair> pairs, FilePanel marks, bool background = false, bool removing = false)
    {
        var members = pairs.Select(p => (Member: Path.GetRelativePath(archive, p.Source).Replace(Path.DirectorySeparatorChar, '/'), p.Destination)).ToList();
        var directory = Path.GetDirectoryName(Paths.Standardize(pairs[0].Destination))!;
        var result = await Extract(archive, members, directory, marks, background);
        if (removing && result.Moved.Count > 0)
        {
            await EditArchive(archive, L("Spostamento in corso"), removing: result.Moved, marks: null, background: LastRunInBackground);
        }
    }

    /// <summary>What an extraction did: whether it went through, and the members that reached their place.</summary>
    private sealed record Extraction(bool Succeeded, IReadOnlyList<string> Moved);

    /// <summary>
    /// Takes files out of an archive in two steps: first into a staging
    /// folder next to the destination, then moved into place as any other
    /// files, with the usual questions when something is already there.
    /// <paramref name="members"/> null means the whole archive, into
    /// <paramref name="directory"/>. A protected archive asks for its password,
    /// again when it is wrong, and remembers it.
    /// </summary>
    private async Task<Extraction> Extract(string archive, IReadOnlyList<(string Member, string Destination)>? members, string directory, FilePanel? marks, bool background = false)
    {
        if (!background && OperationRunning)
        {
            _dialogs.Beep();
            return new Extraction(false, []);
        }
        var existing = directory;
        while (!Directory.Exists(existing) && Paths.Parent(existing) is { } parent)
        {
            existing = parent;
        }
        // On the same disk as the destination, so that the final move is a rename.
        var staging = Path.Combine(existing, $".trifora-{Guid.NewGuid():N}");
        try
        {
            var error = await RunArchiveTask(archive, L("Estrazione in corso"), password =>
            {
                Directory.CreateDirectory(staging);
                return ArchiveJob.Extract(archive, members?.Select(m => m.Member).ToList(), staging, password);
            }, () => FileOperation.DeleteItem(staging), marks, background);
            if (error is not null)
            {
                if (error.Kind != ArchiveException.Reason.Cancelled)
                {
                    await _dialogs.ShowError(error.Message);
                }
                return new Extraction(false, []);
            }
            // The second step goes on where the first one ended.
            background = LastRunInBackground;
            IReadOnlyList<TransferPair> pairs = members is not null
                ? members.Select(m => new TransferPair(Staged(staging, m.Member), m.Destination)).ToList()
                : Directory.EnumerateFileSystemEntries(staging).Select(p => new TransferPair(p, Path.Combine(directory, Path.GetFileName(p)))).ToList();
            if (pairs.Count == 0)
            {
                return new Extraction(true, []);
            }
            Directory.CreateDirectory(directory);
            var summary = await Run(FileOperation.Move(pairs), L("Estrazione in corso"), background ? null : marks, background);
            // A member is in its place when nothing of it is left behind: one
            // skipped, or that failed, is still in the staging folder.
            var moved = members?.Select(m => m.Member).Where(m => FileNode.Of(Staged(staging, m)) is null).ToList() ?? [];
            return new Extraction(summary is { Cancelled: false }, moved);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                try
                {
                    FileOperation.DeleteItem(staging);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
            Left.Refresh();
            Right.Refresh();
        }
    }

    private static string Staged(string staging, string member) => Path.Combine(staging, member.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Runs a task on an archive, asking for the password of a protected one
    /// when it is not known yet or was wrong, and remembering it;
    /// <paramref name="discard"/> clears what a failed attempt left. The error
    /// it ended with, if any (cancelled, when the password was not given).
    /// </summary>
    private async Task<ArchiveException?> RunArchiveTask(string archive, string title, Func<string?, IArchiveTask> make, Action? discard, FilePanel? marks, bool background)
    {
        var name = Path.GetFileName(archive);
        var asked = false;
        while (true)
        {
            _passwords.TryGetValue(archive, out var password);
            ArchiveException? error;
            try
            {
                error = await RunJob(make(password), title, marks, background);
            }
            catch (ArchiveException e)
            {
                error = e;
            }
            background = LastRunInBackground;
            if (error is null)
            {
                return null;
            }
            discard?.Invoke();
            if (error.Kind != ArchiveException.Reason.NeedsPassphrase)
            {
                return error;
            }
            var typed = await _dialogs.AskPassword(L("Archivio protetto"), password is null && !asked
                ? L("«%@» è protetto da una password. Scrivila per estrarre i file.", name)
                : L("La password di «%@» non è quella giusta. Riprova.", name));
            if (typed is null)
            {
                return new ArchiveException(ArchiveException.Reason.Cancelled);
            }
            asked = true;
            _passwords[archive] = typed;
        }
    }

    // Changing archives

    /// <summary>
    /// Whether Trifora can change what <paramref name="archive"/> holds: a
    /// format it can write, and not the copy of an archive found in another
    /// one (changing that copy would change nothing).
    /// </summary>
    public static bool CanEditArchive(string archive) => ArchiveEdit.CanEdit(archive) && !NestedArchives.IsCopy(archive);

    /// <summary>
    /// The archive the files of <paramref name="pairs"/> would go into; null
    /// when they go to folders on disk. Throws when they would go into an
    /// archive that cannot be changed, or into several places of which one is an archive.
    /// </summary>
    private static string? ArchiveReceiving(IReadOnlyList<TransferPair> pairs)
    {
        var archives = pairs.Select(p => Path.GetDirectoryName(Paths.Standardize(p.Destination)) is { } folder && !Directory.Exists(folder)
            ? Archive.Locate(folder)?.Archive : null).ToList();
        if (archives.Count == 0 || archives[0] is not { } first)
        {
            if (archives.Any(a => a is not null))
            {
                throw new ArchiveException(ArchiveException.Reason.ReadOnly);
            }
            return null;
        }
        if (archives.Any(a => !string.Equals(a, first, Paths.Comparison)) || !CanEditArchive(first))
        {
            throw new ArchiveException(ArchiveException.Reason.ReadOnly);
        }
        return first;
    }

    /// <summary>Copies (or moves) files from disk into an archive, asking first before members with the same names are replaced.</summary>
    private async Task TransferInto(string archive, IReadOnlyList<TransferPair> pairs, bool move, bool background, FilePanel? marks)
    {
        IReadOnlyList<ArchiveEdit.Addition> additions;
        try
        {
            var listing = Archive.List(archive, _passwords.GetValueOrDefault(archive));
            var present = listing.Entries.Select(e => e.Path).ToHashSet(StringComparer.Ordinal);
            additions = pairs.Select(pair =>
            {
                var member = Archive.Locate(pair.Destination)?.InnerPath ?? Path.GetFileName(pair.Destination);
                // A folder of the archive typed without the final "/".
                if (pairs.Count == 1 && member.Length > 0 && listing.ContainsDirectory(member))
                {
                    member += "/" + Paths.LastComponent(pair.Source);
                }
                return new ArchiveEdit.Addition(pair.Source, member);
            }).ToList();
            var replaced = additions.Select(a => a.Member).Where(present.Contains).ToList();
            if (replaced.Count > 0)
            {
                var names = replaced.Select(m => m[(m.LastIndexOf('/') + 1)..]).ToList();
                if (!await _dialogs.Confirm(
                    replaced.Count == 1 ? L("«%@» è già nell'archivio", names[0]) : L("%d elementi sono già nell'archivio", replaced.Count),
                    string.Join('\n', names.Take(10)) + "\n\n" + L("Quelli nuovi prendono il posto di quelli nell'archivio."),
                    L("Sostituisci")))
                {
                    return;
                }
            }
        }
        catch (ArchiveException e)
        {
            await _dialogs.ShowError(e.Message);
            return;
        }
        var sources = pairs.Select(p => p.Source).ToList();
        if ((await AskAboutSecrets(sources, L("metterli in un archivio"), offersExclude: false)).Choice == SecretsChoice.Cancel)
        {
            return;
        }
        if (await EditArchive(archive, move ? L("Spostamento in corso") : L("Copia in corso"), adding: additions, marks: marks, background: background) && move)
        {
            // Only now that they are in the archive.
            await Run(FileOperation.Remove(sources, toTrash: false), L("Spostamento in corso"), null, LastRunInBackground);
        }
    }

    /// <summary>F8 inside an archive: there is no Trash there, so the members are gone for good, and the question says so.</summary>
    private async Task RemoveFromArchive(FilePanel panel, IReadOnlyList<FileItem> targets)
    {
        var archive = panel.Archive!.Archive;
        if (!CanEditArchive(archive))
        {
            await _dialogs.ShowError(new ArchiveException(ArchiveException.Reason.ReadOnly).Message);
            return;
        }
        if (!await _dialogs.Confirm(L("Eliminare definitivamente %@ dall'archivio?", Describe(targets)),
            Listing(targets) + "\n\n" + L("Negli archivi non c'è il Cestino: l'operazione non può essere annullata."), L("Elimina"), destructive: true))
        {
            return;
        }
        await EditArchive(archive, L("Eliminazione in corso"), removing: targets.Select(t => Member(t, archive)).ToList(), marks: panel, background: false);
    }

    /// <summary>Changes what an archive holds, asking for its password when needed; whether it went through.</summary>
    private async Task<bool> EditArchive(string archive, string title, IReadOnlyList<string>? removing = null, IReadOnlyList<ArchiveEdit.Addition>? adding = null,
        FilePanel? marks = null, bool background = false)
    {
        if (!background && OperationRunning)
        {
            _dialogs.Beep();
            return false;
        }
        var error = await RunArchiveTask(archive, title, password => new ArchiveEdit(archive, removing, adding, password), null, marks, background);
        if (error is null)
        {
            if (!LastRunInBackground)
            {
                marks?.MarkAll(false);
            }
        }
        else if (error.Kind != ArchiveException.Reason.Cancelled)
        {
            await _dialogs.ShowError(error.Message);
        }
        Left.Refresh();
        Right.Refresh();
        return error is null;
    }

    /// <summary>
    /// Runs an archive job off the UI thread with a progress sheet (which can
    /// send it to the background), or in the background from the start; the
    /// error it ended with, if any.
    /// </summary>
    private async Task<ArchiveException?> RunJob(IArchiveTask job, string title, FilePanel? marks = null, bool background = false)
    {
        var tracker = new OperationTracker(this, title, job.Cancel, marks);
        tracker.Start(background);
        var last = 0L;
        job.OnItem = name =>
        {
            // Archives can hold many thousands of small files: a few updates a second.
            var now = Environment.TickCount64;
            if (now - last > 100)
            {
                last = now;
                _post(() => tracker.Update(new FileOperation.Progress(null, name)));
            }
        };
        try
        {
            await Task.Run(job.Run);
            return null;
        }
        catch (ArchiveException e)
        {
            return e;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new ArchiveException(ArchiveException.Reason.Failed, e.Message, e);
        }
        finally
        {
            tracker.End();
            LastRunInBackground = tracker.InBackground;
        }
    }

    /// <summary>Return on a file inside an archive: a temporary copy opens in its application; an archive in the archive is entered.</summary>
    private async Task OpenMember(FileItem item)
    {
        if (Active.Archive is not { } location)
        {
            return;
        }
        var nested = Archive.IsArchiveName(item.Name);
        var folder = Path.Combine(nested ? NestedArchives.Root : Path.Combine(Path.GetTempPath(), "Trifora"), Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var member = Member(item, location.Archive);
        var target = Path.Combine(folder, item.Name);
        if (!(await Extract(location.Archive, [(member, target)], folder, null)).Succeeded || !File.Exists(target))
        {
            return;
        }
        if (nested && Archive.CanBrowse(target))
        {
            // Leaving it goes back here, and the copy goes.
            var panel = Active;
            _nested.Add(folder, target, panel.Directory, item.Name);
            if (!panel.Navigate(target))
            {
                await _dialogs.ShowError(panel.Error ?? L("Non è possibile leggere l'archivio."));
            }
            return;
        }
        try
        {
            Platform.Open(target);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
        {
            await _dialogs.ShowError(e.Message);
        }
    }

    /// <summary>Alt+F5: packs what the command acts on into a new archive, proposed in the other panel; the extension chooses the format.</summary>
    private async Task Pack(bool withPassword)
    {
        var panel = Active;
        var sources = panel.Targets();
        if (sources.Count == 0)
        {
            _dialogs.Beep();
            return;
        }
        if ((await AskAboutSecrets(sources.Select(s => s.Path), L("metterli in un archivio"), offersExclude: false)).Choice == SecretsChoice.Cancel)
        {
            return;
        }
        var folderName = Paths.Parent(panel.Directory) is null ? L("Archivio") : Paths.LastComponent(panel.Directory);
        var defaultName = (sources.Count == 1 ? (sources[0].IsDirectory ? sources[0].Name : Path.GetFileNameWithoutExtension(sources[0].Name)) : folderName) + ".zip";
        var answer = await _dialogs.AskTextOrBackground(
            withPassword ? L("Comprimi con password") : L("Comprimi"),
            withPassword ? L("Comprimi %@ in un archivio .zip protetto da password:", Describe(sources))
                : L("Comprimi %@ nell'archivio (.zip, .tar.gz, .tar.zst…):", Describe(sources)),
            DefaultDestination + defaultName, L("Comprimi"));
        var typed = answer?.Text.Trim();
        var background = answer?.Background == true;
        if (string.IsNullOrEmpty(typed))
        {
            return;
        }
        var expanded = Paths.ExpandTilde(typed);
        var target = Paths.Standardize(Path.IsPathFullyQualified(expanded) ? expanded : Path.Combine(panel.Directory, expanded));
        if (typed.EndsWith('/') || typed.EndsWith(Path.DirectorySeparatorChar) || Directory.Exists(target))
        {
            target = Path.Combine(target, defaultName);
        }
        var name = Path.GetFileName(target);
        string? password = null;
        try
        {
            if (!Archive.CanCreate(name))
            {
                throw new ArchiveException(ArchiveException.Reason.UnsupportedFormat, name);
            }
            if (Archive.Locate(Path.GetDirectoryName(target)!) is not null && !Directory.Exists(Path.GetDirectoryName(target)))
            {
                throw new ArchiveException(ArchiveException.Reason.ReadOnly);
            }
            if (withPassword)
            {
                if (!Archive.CanEncrypt(name))
                {
                    throw new ArchiveException(ArchiveException.Reason.CannotEncrypt, name);
                }
                password = await _dialogs.AskPassword(L("Password dell'archivio"),
                    L("I file di «%@» sono cifrati con AES-256: senza questa password non si possono aprire, e Trifora non la conserva.", name), confirming: true);
                if (password is null)
                {
                    return;
                }
            }
        }
        catch (ArchiveException e)
        {
            await _dialogs.ShowError(e.Message);
            return;
        }
        if (File.Exists(target) && !await _dialogs.Confirm(L("«%@» esiste già", name), L("Il nuovo archivio prende il posto di quello esistente."), L("Sostituisci")))
        {
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var job = ArchiveJob.Create(target, panel.Directory, sources.Select(s => s.Name).ToList(), password);
        var error = await RunJob(job, L("Compressione in corso"), panel, background);
        if (error is null)
        {
            if (!LastRunInBackground)
            {
                panel.MarkAll(false);
            }
        }
        else if (error.Kind != ArchiveException.Reason.Cancelled)
        {
            await _dialogs.ShowError(error.Message);
        }
        Left.Refresh();
        Right.Refresh();
    }

    /// <summary>Alt+F9: unpacks the archives under the cursor or marked, each whole, into the folder chosen; in an archive, as F5.</summary>
    private async Task Unpack()
    {
        var panel = Active;
        if (panel.InArchive)
        {
            await Transfer(move: false);
            return;
        }
        var archives = panel.Targets();
        if (archives.Count == 0 || archives.Any(a => a.IsDirectory || !Archive.CanBrowse(a.Path)))
        {
            _dialogs.Beep();
            return;
        }
        var answer = await _dialogs.AskTextOrBackground(L("Estrai"), L("%1$@ %2$@ in:", L("Estrai"), Describe(archives)), DefaultDestination, L("Estrai"));
        var typed = answer?.Text.Trim();
        var background = answer?.Background == true;
        if (string.IsNullOrEmpty(typed))
        {
            return;
        }
        var expanded = Paths.ExpandTilde(typed);
        var directory = Paths.Standardize(Path.IsPathFullyQualified(expanded) ? expanded : Path.Combine(panel.Directory, expanded));
        if (!Directory.Exists(directory) && Archive.Locate(directory) is not null)
        {
            await _dialogs.ShowError(new ArchiveException(ArchiveException.Reason.ReadOnly).Message);
            return;
        }
        // One after the other, stopping at the first failure or cancellation.
        var first = true;
        foreach (var archive in archives)
        {
            if (!(await Extract(archive.Path, null, directory, first ? panel : null, background)).Succeeded)
            {
                break;
            }
            // Once one has gone to the background the next ones start there.
            background = LastRunInBackground;
            first = false;
        }
    }
}
