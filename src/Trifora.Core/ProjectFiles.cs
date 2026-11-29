using System.Diagnostics;
using System.Text;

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

    /// <summary>The git of this computer; on macOS not the stand-in of /usr/bin, which offers to install the developer tools.</summary>
    public static string? GitExecutable()
    {
        var locator = ProgramLocator.ForThisComputer();
        if (Hosts.Current != HostSystem.MacOS)
        {
            return locator.OnPath("git");
        }
        foreach (var candidate in new[] { "/opt/homebrew/bin/git", "/usr/local/bin/git" })
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return File.Exists("/Library/Developer/CommandLineTools/usr/bin/git") || Directory.Exists("/Applications/Xcode.app") ? "/usr/bin/git" : null;
    }

    private static List<string>? GitFiles(string root, CancellationToken cancel)
    {
        if (GitExecutable() is not { } git)
        {
            return null;
        }
        try
        {
            var info = new ProcessStartInfo(git)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var argument in new[] { "-C", root, "ls-files", "-z", "--cached", "--others", "--exclude-standard" })
            {
                info.ArgumentList.Add(argument);
            }
            using var process = Process.Start(info);
            if (process is null)
            {
                return null;
            }
            process.StandardInput.Close();
            _ = process.StandardError.ReadToEndAsync(cancel);
            var output = process.StandardOutput.ReadToEndAsync(cancel);
            if (!process.WaitForExit(15_000) || cancel.IsCancellationRequested)
            {
                process.Kill(entireProcessTree: true);
                return null;
            }
            if (process.ExitCode != 0)
            {
                return null;
            }
            var separator = Path.DirectorySeparatorChar;
            return output.Result.Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(p => separator == '/' ? p : p.Replace('/', separator))
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or OperationCanceledException)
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
