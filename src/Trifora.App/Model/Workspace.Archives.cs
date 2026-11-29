using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>Archives: entering them, extracting, packing, passwords.</summary>
/// <remarks>As in Bifora's <c>MainWindowController.swift</c> (pack, unpack, extract).</remarks>
public sealed partial class Workspace
{
    /// <summary>The passwords typed for protected archives, kept until Trifora quits.</summary>
    private readonly Dictionary<string, string> _passwords = new(Paths.Comparer);

    /// <summary>Ctrl+Page Down: a folder opens; a file is entered as an archive if it is one (a .docx, an .epub), else a beep.</summary>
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
        if (item.InArchive || !Archive.CanBrowse(item.Path))
        {
            _dialogs.Beep();
            return;
        }
        if (!Active.Navigate(item.Path))
        {
            await _dialogs.ShowError(Active.Error ?? L("Non è possibile leggere l'archivio."));
        }
    }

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

    /// <summary>F5 in an archive: the members, extracted, then moved where they go with the usual questions.</summary>
    private async Task ExtractMembers(string archive, IReadOnlyList<TransferPair> pairs, FilePanel marks, bool background = false)
    {
        var members = pairs.Select(p => (Member: Path.GetRelativePath(archive, p.Source).Replace(Path.DirectorySeparatorChar, '/'), p.Destination)).ToList();
        var directory = Path.GetDirectoryName(Paths.Standardize(pairs[0].Destination))!;
        await Extract(archive, members, directory, marks, background);
    }

    /// <summary>
    /// Takes files out of an archive in two steps: first into a staging
    /// folder next to the destination, then moved into place as any other
    /// files, with the usual questions when something is already there.
    /// <paramref name="members"/> null means the whole archive, into
    /// <paramref name="directory"/>. A protected archive asks for its password,
    /// again when it is wrong, and remembers it.
    /// </summary>
    private async Task<bool> Extract(string archive, IReadOnlyList<(string Member, string Destination)>? members, string directory, FilePanel? marks, bool background = false)
    {
        if (!background && OperationRunning)
        {
            _dialogs.Beep();
            return false;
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
            var name = Path.GetFileName(archive);
            var asked = false;
            while (true)
            {
                Directory.CreateDirectory(staging);
                _passwords.TryGetValue(archive, out var password);
                var job = ArchiveJob.Extract(archive, members?.Select(m => m.Member).ToList(), staging, password);
                var error = await RunJob(job, L("Estrazione in corso"), marks, background);
                // The second step goes on where the first one ended.
                background = LastRunInBackground;
                if (error is null)
                {
                    break;
                }
                FileOperation.DeleteItem(staging);
                if (error.Kind == ArchiveException.Reason.Cancelled)
                {
                    return false;
                }
                if (error.Kind != ArchiveException.Reason.NeedsPassphrase)
                {
                    await _dialogs.ShowError(error.Message);
                    return false;
                }
                var typed = await _dialogs.AskPassword(L("Archivio protetto"), password is null && !asked
                    ? L("«%@» è protetto da una password. Scrivila per estrarre i file.", name)
                    : L("La password di «%@» non è quella giusta. Riprova.", name));
                if (typed is null)
                {
                    return false;
                }
                asked = true;
                _passwords[archive] = typed;
            }
            IReadOnlyList<TransferPair> pairs = members is not null
                ? members.Select(m => new TransferPair(Path.Combine(staging, m.Member.Replace('/', Path.DirectorySeparatorChar)), m.Destination)).ToList()
                : Directory.EnumerateFileSystemEntries(staging).Select(p => new TransferPair(p, Path.Combine(directory, Path.GetFileName(p)))).ToList();
            if (pairs.Count == 0)
            {
                return true;
            }
            Directory.CreateDirectory(directory);
            var summary = await Run(FileOperation.Move(pairs), L("Estrazione in corso"), background ? null : marks, background);
            return summary is { Cancelled: false };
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

    /// <summary>
    /// Runs an archive job off the UI thread with a progress sheet (which can
    /// send it to the background), or in the background from the start; the
    /// error it ended with, if any.
    /// </summary>
    private async Task<ArchiveException?> RunJob(ArchiveJob job, string title, FilePanel? marks = null, bool background = false)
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
        var folder = Path.Combine(Path.GetTempPath(), "Trifora", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var member = Member(item, location.Archive);
        var target = Path.Combine(folder, item.Name);
        if (!await Extract(location.Archive, [(member, target)], folder, null) || !File.Exists(target))
        {
            return;
        }
        if (Archive.IsArchiveName(item.Name) && Archive.CanBrowse(target))
        {
            Active.Navigate(target);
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
            if (!await Extract(archive.Path, null, directory, first ? panel : null, background))
            {
                break;
            }
            // Once one has gone to the background the next ones start there.
            background = LastRunInBackground;
            first = false;
        }
    }
}
