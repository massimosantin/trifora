using System.Globalization;
using System.Text.RegularExpressions;

namespace Trifora.Core;

/// <summary>
/// The files of somewhere that is not this computer, as a panel uses them:
/// an SFTP server or a container. What copies, renames and deletes there.
/// </summary>
/// <remarks>Ported from Bifora's <c>RemoteFileSystem.swift</c>. Every call may block: they run off the UI thread.</remarks>
public interface IRemoteFileSystem : IDisposable
{
    /// <summary>The server or container, with no folder.</summary>
    RemoteLocation Server { get; }

    /// <summary>Ready to use: connected (asking for what it needs), or the container found running.</summary>
    void Connect();

    IReadOnlyList<RemoteEntry> List(string path);

    /// <summary>The folder shown first: the home folder, the working one of a container.</summary>
    string Home();

    /// <summary>Everything under a folder, folders that cannot be read left out.</summary>
    IReadOnlyList<RemoteTreeEntry> Tree(string root);

    /// <summary>Runs the steps that copy (local folders first), telling which one has started and how far the whole has got.</summary>
    void Perform(IReadOnlyList<TransferStep> steps, Action<TransferStep, double> onProgress);

    /// <summary>After a move: deletes there the sources of the steps copied, files first, then the folders left empty.</summary>
    void RemoveSources(IReadOnlyList<TransferStep> steps);

    void MakeDirectory(string path);

    /// <summary>Renames; a name that is taken is refused, not moved inside the folder of that name.</summary>
    void Rename(IReadOnlyList<(string From, string To)> moves);

    /// <summary>Deletes files, and folders with everything inside them.</summary>
    void Remove(IReadOnlyList<(string Path, bool IsDirectory)> items, Action<string> onItem);

    /// <summary>Copies files and folders into a local folder, each under its name.</summary>
    void Download(IReadOnlyList<string> paths, string directory, Action<string> onItem);

    /// <summary>Stops what is running; the connection is not used again.</summary>
    void Cancel();

    /// <summary>A new connection like this one, for a job of its own.</summary>
    IRemoteFileSystem Sibling();
}

public static class RemoteFileSystemExtensions
{
    /// <summary>
    /// What is in <paramref name="folder"/> under each of <paramref name="names"/>,
    /// and under those that are folders all they hold, by path: the places a
    /// copy into <paramref name="folder"/> may find taken.
    /// </summary>
    public static Dictionary<string, FileFacts> Existing(this IRemoteFileSystem system, string folder, IReadOnlySet<string> names)
    {
        var found = new Dictionary<string, FileFacts>(StringComparer.Ordinal);
        foreach (var entry in system.List(folder).Where(e => names.Contains(e.Name)))
        {
            var path = RemoteTransfer.Join(folder, entry.Name);
            found[path] = new FileFacts(entry.IsDirectory, entry.Size, entry.Modified);
            if (!entry.IsDirectory)
            {
                continue;
            }
            foreach (var inner in system.Tree(path))
            {
                found[inner.Path] = new FileFacts(inner.IsDirectory, inner.Size, inner.Modified);
            }
        }
        return found;
    }

    /// <summary>Throws when something is already at <paramref name="path"/>: a server says only "Failure", and mkdir its own words.</summary>
    internal static void RefuseTaken(this IRemoteFileSystem system, string path)
    {
        var name = RemoteTransfer.LastName(path);
        if (system.List(path[..Math.Max(1, path.LastIndexOf('/'))]).Any(e => e.Name == name))
        {
            throw new RemoteException(RemoteException.Reason.Failed, Texts.L("«%@» esiste già.", name));
        }
    }

    /// <summary>Copies local files and folders into a folder of the server, keeping their dates.</summary>
    public static void Upload(this IRemoteFileSystem system, IReadOnlyList<string> paths, string directory, Action<string>? onItem = null)
    {
        system.Perform(RemoteTransfer.UploadSteps(paths, directory), (step, _) => onItem?.Invoke(step.Name));
    }
}

/// <summary>
/// One step of a copy between this computer and a server: a folder to make
/// or a file to copy, with its size for the progress.
/// </summary>
/// <param name="Source">Remote for a download, local for an upload; for a folder, the folder it mirrors (empty when there is none).</param>
/// <param name="Target">Local path for a download, remote for an upload.</param>
public sealed record TransferStep(TransferStep.StepKind Kind, string Source, string Target, long Size = 0, DateTime? Modified = null)
{
    public enum StepKind { MakeLocalFolder, MakeRemoteFolder, Download, Upload }

    public string Name => RemoteTransfer.LastName(Target);
    public bool CopiesFile => Kind is StepKind.Download or StepKind.Upload;
    public FileFacts Facts => new(!CopiesFile, Size, Modified);
}

/// <summary>Copies planned file by file, so that each conflict can be decided and the progress shown.</summary>
/// <remarks>Ported from Bifora's <c>SFTPTransfer</c>.</remarks>
public static class RemoteTransfer
{
    /// <summary>A name under a remote folder (always with <c>/</c>).</summary>
    public static string Join(string folder, string name) => folder.EndsWith('/') ? folder + name : folder + "/" + name;

    /// <summary>A name under a local folder, with the separator of this system.</summary>
    private static string JoinLocal(string folder, string relative) =>
        System.IO.Path.Combine(folder, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>The last name of a remote or local path.</summary>
    public static string LastName(string path)
    {
        var trimmed = path.TrimEnd('/', System.IO.Path.DirectorySeparatorChar);
        var cut = trimmed.LastIndexOfAny(['/', System.IO.Path.DirectorySeparatorChar]);
        return cut < 0 ? trimmed : trimmed[(cut + 1)..];
    }

    /// <summary>The folder of a remote path.</summary>
    public static string RemoteParent(string path)
    {
        var cut = path.TrimEnd('/').LastIndexOf('/');
        return cut <= 0 ? "/" : path[..cut];
    }

    /// <summary>Files and folders of a server (<paramref name="trees"/> holds what is under each folder, by its path) into a local folder.</summary>
    public static IReadOnlyList<TransferStep> DownloadSteps(IReadOnlyList<RemoteTreeEntry> items, IReadOnlyDictionary<string, IReadOnlyList<RemoteTreeEntry>> trees, string folder)
    {
        var steps = new List<TransferStep>();
        foreach (var item in items)
        {
            var target = JoinLocal(folder, LastName(item.Path));
            if (!item.IsDirectory)
            {
                steps.Add(new TransferStep(TransferStep.StepKind.Download, item.Path, target, item.Size, item.Modified));
                continue;
            }
            steps.Add(new TransferStep(TransferStep.StepKind.MakeLocalFolder, item.Path, target));
            foreach (var entry in trees.GetValueOrDefault(item.Path) ?? [])
            {
                var place = JoinLocal(target, entry.Relative);
                steps.Add(entry.IsDirectory
                    ? new TransferStep(TransferStep.StepKind.MakeLocalFolder, entry.Path, place)
                    : new TransferStep(TransferStep.StepKind.Download, entry.Path, place, entry.Size, entry.Modified));
            }
        }
        return steps;
    }

    /// <summary>Local files and folders into a folder of a server. Links inside folders are left out, as Bifora does.</summary>
    public static IReadOnlyList<TransferStep> UploadSteps(IReadOnlyList<string> paths, string folder)
    {
        var steps = new List<TransferStep>();
        foreach (var path in paths)
        {
            var target = Join(folder, LastName(path));
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                steps.Add(new TransferStep(TransferStep.StepKind.Upload, path, target, info.Length, info.LastWriteTime));
                continue;
            }
            if (!Directory.Exists(path))
            {
                continue;
            }
            steps.Add(new TransferStep(TransferStep.StepKind.MakeRemoteFolder, path, target));
            Walk(new DirectoryInfo(path), target, steps);
        }
        return steps;
    }

    private static void Walk(DirectoryInfo directory, string target, List<TransferStep> steps)
    {
        FileSystemInfo[] entries;
        try
        {
            entries = directory.GetFileSystemInfos();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        foreach (var entry in entries.OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            if (entry.LinkTarget is not null)
            {
                continue;
            }
            var place = Join(target, entry.Name);
            if (entry is DirectoryInfo inner)
            {
                steps.Add(new TransferStep(TransferStep.StepKind.MakeRemoteFolder, inner.FullName, place));
                Walk(inner, place, steps);
            }
            else if (entry is FileInfo file)
            {
                steps.Add(new TransferStep(TransferStep.StepKind.Upload, file.FullName, place, file.Length, file.LastWriteTime));
            }
        }
    }

    /// <summary>From one server to another through a local folder: what the download into <paramref name="staging"/> puts there is then uploaded into <paramref name="folder"/>.</summary>
    public static IReadOnlyList<TransferStep> UploadSteps(IReadOnlyList<TransferStep> downloads, string staging, string folder) =>
        downloads.Select(step =>
        {
            var relative = System.IO.Path.GetRelativePath(staging, step.Target).Replace(System.IO.Path.DirectorySeparatorChar, '/');
            return new TransferStep(step.CopiesFile ? TransferStep.StepKind.Upload : TransferStep.StepKind.MakeRemoteFolder,
                step.Target, Join(folder, relative), step.Size, step.Modified);
        }).ToList();

    /// <summary>
    /// The steps left once the places that are taken have been decided:
    /// <paramref name="decide"/> says whether a file that is there already is
    /// replaced (it may throw to stop everything). A folder that exists is
    /// merged with; a file where a folder goes, or a folder where a file goes,
    /// cannot be replaced: that step (for a folder, with all it holds) is left
    /// out and its place listed in Blocked.
    /// </summary>
    public static (IReadOnlyList<TransferStep> Steps, IReadOnlyList<string> Blocked) Resolve(
        IReadOnlyList<TransferStep> steps, Func<string, FileFacts?> existing, Func<TransferStep, FileFacts, bool> decide)
    {
        var kept = new List<TransferStep>();
        var blocked = new List<string>();
        var blockedFolders = new List<string>();
        foreach (var step in steps)
        {
            if (blockedFolders.Any(f => step.Target.StartsWith(f + "/", StringComparison.Ordinal)
                                        || step.Target.StartsWith(f + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            {
                continue;
            }
            if (existing(step.Target) is not { } found)
            {
                kept.Add(step);
                continue;
            }
            if (step.CopiesFile == found.IsDirectory)
            {
                blocked.Add(step.Target);
                if (!step.CopiesFile)
                {
                    blockedFolders.Add(step.Target);
                }
            }
            else if (!step.CopiesFile || decide(step, found))
            {
                kept.Add(step);
            }
        }
        return (kept, blocked);
    }

    /// <summary>What a move deletes once copied, in order: the files, then the folders deepest first (left where something skipped is still in them).</summary>
    public static (IReadOnlyList<string> Files, IReadOnlyList<string> Folders) Removals(IReadOnlyList<TransferStep> steps) =>
        (steps.Where(s => s.CopiesFile).Select(s => s.Source).ToList(),
         steps.Where(s => !s.CopiesFile && s.Source.Length > 0).Select(s => s.Source)
             .OrderByDescending(s => s.Split('/', System.IO.Path.DirectorySeparatorChar).Length).ToList());

    /// <summary>The share of a copy each step starts at, by size (a step counts at least a byte).</summary>
    internal static (IReadOnlyList<TransferStep> Copies, long[] Before, double Total) Weights(IReadOnlyList<TransferStep> steps)
    {
        var copies = steps.Where(s => s.CopiesFile).ToList();
        var before = new long[copies.Count];
        long sum = 0;
        for (var i = 0; i < copies.Count; i++)
        {
            before[i] = sum;
            sum += Math.Max(copies[i].Size, 1);
        }
        return (copies, before, Math.Max(1, sum));
    }
}

/// <summary>
/// The rows of <c>ls -lan</c>, as sftp, GNU and BusyBox write them, read back.
/// </summary>
/// <remarks>Ported from Bifora's <c>SFTPListing</c>: Trifora reads SFTP folders through SSH.NET, containers through <c>ls</c>.</remarks>
public static partial class LsListing
{
    [GeneratedRegex(@"^([-dlbcps])([-rwxsStT]{9})\S*\s+\S+\s+\S+\s+\S+\s+(\d+)\s+([A-Z][a-z]{2})\s+(\d{1,2})\s+(\d{1,2}:\d{2}|\d{4})\s(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    /// <summary>The rows of a listing; dates are in <paramref name="zone"/> (this computer's by default) and returned in local time.</summary>
    public static IReadOnlyList<RemoteEntry> Parse(string output, DateTime? now = null, TimeZoneInfo? zone = null)
    {
        var entries = new List<RemoteEntry>();
        foreach (var raw in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var text = raw.TrimEnd('\r');
            if (text.StartsWith("sftp>", StringComparison.Ordinal) || Line().Match(text) is not { Success: true } match)
            {
                continue;
            }
            var full = match.Groups[7].Value;
            var name = full.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? full;
            if (name is "." or "..")
            {
                continue;
            }
            var kind = match.Groups[1].Value;
            entries.Add(new RemoteEntry(
                name, kind == "d", kind == "l",
                long.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size : 0,
                Date(match.Groups[4].Value, match.Groups[5].Value, match.Groups[6].Value, now ?? DateTime.Now, zone ?? TimeZoneInfo.Local),
                match.Groups[2].Value));
        }
        return entries;
    }

    internal static DateTime? Date(string month, string day, string timeOrYear, DateTime now, TimeZoneInfo zone)
    {
        var monthIndex = Array.IndexOf(Months, month);
        if (monthIndex < 0 || !int.TryParse(day, NumberStyles.None, CultureInfo.InvariantCulture, out var dayNumber))
        {
            return null;
        }
        var there = TimeZoneInfo.ConvertTime(now, zone);
        try
        {
            DateTime moment;
            if (timeOrYear.Contains(':', StringComparison.Ordinal))
            {
                var time = timeOrYear.Split(':');
                var hour = int.Parse(time[0], CultureInfo.InvariantCulture);
                var minute = int.Parse(time[1], CultureInfo.InvariantCulture);
                moment = new DateTime(there.Year, monthIndex + 1, dayNumber, hour, minute, 0, DateTimeKind.Unspecified);
                // A recent date written without its year: last year when this year it would still have to come.
                if (moment > there.AddDays(1))
                {
                    moment = moment.AddYears(-1);
                }
            }
            else
            {
                moment = new DateTime(int.Parse(timeOrYear, CultureInfo.InvariantCulture), monthIndex + 1, dayNumber, 0, 0, 0, DateTimeKind.Unspecified);
            }
            return TimeZoneInfo.ConvertTimeToUtc(moment, zone).ToLocalTime();
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
