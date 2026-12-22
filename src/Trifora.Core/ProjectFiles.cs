namespace Trifora.Core;

/// <summary>The files Go to File looks among: those git knows in a repository, else those under a folder.</summary>
/// <remarks>As Bifora's <c>QuickOpen.swift</c> reads them, with <c>git ls-files</c> or a walk of the folder.</remarks>
public static class ProjectFiles
{
    /// <summary>Outside a repository the walk stops after this many files.</summary>
    public const int FileLimit = 100_000;

    /// <summary>
    /// The files under <paramref name="root"/>, as paths from it, sorted: those
    /// git does not ignore when it is the top of a repository and git is
    /// installed, else all but hidden ones and the folders of dependencies, up
    /// to <paramref name="limit"/>.
    /// </summary>
    public static IReadOnlyList<string> List(string root, int limit = FileLimit, CancellationToken cancel = default)
    {
        var standard = Paths.Standardize(root);
        List<string>? found = null;
        if (ProjectCommands.RepositoryRoot(standard) is { } top && Paths.Same(top, standard))
        {
            found = GitFiles(standard, cancel);
        }
        found ??= Walk(standard, limit, cancel);
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    /// <summary>Through <see cref="Git.Run"/>, which refuses a repository that is not trusted; null when git cannot say.</summary>
    private static List<string>? GitFiles(string root, CancellationToken cancel)
    {
        var cancellation = new GitCancellation();
        using var registration = cancel.Register(cancellation.Cancel);
        try
        {
            var result = Git.Run(["ls-files", "-z", "--cached", "--others", "--exclude-standard"], root, timeout: TimeSpan.FromSeconds(15), cancellation: cancellation);
            if (result.Status != 0)
            {
                return null;
            }
            var separator = Path.DirectorySeparatorChar;
            return result.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => separator == '/' ? p : p.Replace('/', separator))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
        catch (GitException)
        {
            return null;
        }
    }

    private static List<string> Walk(string root, int limit, CancellationToken cancel)
    {
        var files = new List<string>();
        var folders = new Stack<string>([root]);
        while (folders.Count > 0)
        {
            var folder = folders.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(folder).EnumerateFileSystemInfos().ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var entry in entries)
            {
                if (files.Count >= limit || cancel.IsCancellationRequested)
                {
                    return files;
                }
                if (entry.Name.StartsWith('.') || entry.Attributes.HasFlag(FileAttributes.Hidden))
                {
                    continue;
                }
                if (entry is DirectoryInfo)
                {
                    // The packages of macOS (.app) are one item for the user, not a folder of files.
                    var package = Hosts.Current == HostSystem.MacOS && entry.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase);
                    if (!package && !Secrets.SkippedFolders.Contains(entry.Name) && entry.LinkTarget is null)
                    {
                        folders.Push(entry.FullName);
                    }
                }
                else if (entry.LinkTarget is null || File.Exists(entry.FullName))
                {
                    files.Add(Path.GetRelativePath(root, entry.FullName));
                }
            }
        }
        return files;
    }
}
