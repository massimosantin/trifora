using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>A container running under Docker or Podman, as <c>ps</c> lists it.</summary>
public sealed record DockerContainer(string Name, string Image, string Status)
{
    /// <summary>Where a panel shows it: its working folder, found once connected.</summary>
    public RemoteLocation Location => RemoteLocation.Container(Name);
}

/// <summary>The command that talks to the containers: <c>docker</c>, else <c>podman</c>.</summary>
/// <remarks>Ported from Bifora's <c>DockerTool</c>.</remarks>
public static class DockerTool
{
    /// <summary>
    /// The folders of PATH, then where Docker Desktop, OrbStack, Rancher
    /// Desktop, Podman and Homebrew put them: an app opened from the Finder
    /// or the Start menu may have a short PATH.
    /// </summary>
    public static IReadOnlyList<string> CandidateFolders(string? path, string home, bool windows)
    {
        var fromPath = (path ?? "").Split(windows ? ';' : ':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string[] known = windows
            ?
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Docker", "Docker", "resources", "bin"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RedHat", "Podman"),
                Path.Combine(home, ".rd", "bin"),
            ]
            :
            [
                "/usr/local/bin", "/opt/homebrew/bin", "/opt/podman/bin", "/usr/bin",
                home + "/.orbstack/bin", home + "/.docker/bin", home + "/.rd/bin", "/Applications/Docker.app/Contents/Resources/bin",
            ];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return fromPath.Concat(known).Where(f => f.Length > 0 && seen.Add(f)).ToList();
    }

    /// <summary>The first <c>docker</c> that is there (a link left by an app since removed is not), else the first <c>podman</c>.</summary>
    public static string? Find(string? path, string home, Func<string, bool> isExecutable, bool windows = false)
    {
        var folders = CandidateFolders(path, home, windows);
        foreach (var name in new[] { "docker", "podman" })
        {
            foreach (var folder in folders)
            {
                var candidate = windows ? Path.Combine(folder, name + ".exe") : folder.TrimEnd('/') + "/" + name;
                if (isExecutable(candidate))
                {
                    return candidate;
                }
            }
        }
        return null;
    }

    internal static bool IsExecutable(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }
            if (OperatingSystem.IsWindows())
            {
                return true;
            }
            const UnixFileMode anyExecute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            return (File.GetUnixFileMode(path) & anyExecute) != 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static readonly Lazy<string?> Found = new(() =>
        Find(Environment.GetEnvironmentVariable("PATH"), Paths.Home, IsExecutable, OperatingSystem.IsWindows()));

    /// <summary>The tool of this computer, looked for once; null when there is neither.</summary>
    public static string? Executable => Found.Value;
}

/// <summary>What <c>ls</c> and <c>ps</c> print inside and about containers, read back.</summary>
/// <remarks>Ported from Bifora's <c>DockerListing</c>.</remarks>
public static partial class DockerListing
{
    [GeneratedRegex(@"^([cb]\S*\s+\S+\s+\S+\s+\S+\s+)\d+,\s*\d+", RegexOptions.CultureInvariant)]
    private static partial Regex Device();

    /// <summary>The rows of <c>ls -lan</c>, of GNU or of BusyBox: as those of sftp, once links lose their target and devices their numbers.</summary>
    public static IReadOnlyList<RemoteEntry> Parse(string output, DateTime? now = null, TimeZoneInfo? zone = null) =>
        LsListing.Parse(string.Join('\n', output.Split('\n').Select(Clean)), now, zone);

    internal static string Clean(string line)
    {
        var text = line.TrimEnd('\r');
        if (text.StartsWith('l') && text.IndexOf(" -> ", StringComparison.Ordinal) is var arrow and >= 0)
        {
            return text[..arrow];
        }
        if (text.StartsWith('c') || text.StartsWith('b'))
        {
            return Device().Replace(text, "${1}0");
        }
        return text;
    }

    /// <summary>Everything under <paramref name="root"/> from <c>ls -lanR</c>: a line <c>folder:</c> starts the rows of each folder.</summary>
    public static IReadOnlyList<RemoteTreeEntry> Tree(string output, string root, DateTime? now = null, TimeZoneInfo? zone = null)
    {
        var baseFolder = root.Length > 1 && root.EndsWith('/') ? root[..^1] : root;
        var prefix = baseFolder == "/" ? "/" : baseFolder + "/";
        var entries = new List<RemoteTreeEntry>();
        var folder = baseFolder;
        var rows = new List<string>();
        void Flush()
        {
            foreach (var entry in Parse(string.Join('\n', rows), now, zone))
            {
                var path = RemoteTransfer.Join(folder, entry.Name);
                if (path.StartsWith(prefix, StringComparison.Ordinal))
                {
                    entries.Add(new RemoteTreeEntry(path, path[prefix.Length..], entry.IsDirectory, entry.Size, entry.Modified));
                }
            }
            rows.Clear();
        }
        foreach (var raw in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.TrimEnd('\r');
            if (line.EndsWith(':') && line.StartsWith('/') && Parse(line).Count == 0)
            {
                Flush();
                folder = line[..^1];
                if (folder.Length > 1 && folder.EndsWith('/'))
                {
                    folder = folder[..^1];
                }
            }
            else
            {
                rows.Add(line);
            }
        }
        Flush();
        return entries;
    }

    /// <summary><c>ps --format '{{.Names}}\t{{.Image}}\t{{.Status}}'</c>, by name.</summary>
    public static IReadOnlyList<DockerContainer> Containers(string output)
    {
        var list = new List<DockerContainer>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.TrimEnd('\r').Split('\t').Select(f => f.Trim()).ToArray();
            if (fields.Length == 0 || fields[0].Length == 0)
            {
                continue;
            }
            // Podman may list several names, with commas.
            var name = fields[0].Split(',')[0];
            list.Add(new DockerContainer(name, fields.Length > 1 ? fields[1] : "", fields.Length > 2 ? fields[2] : ""));
        }
        list.Sort((a, b) => DirectoryListing.CompareNames(a.Name, b.Name));
        return list;
    }

    /// <summary>The time zone of this computer as <c>TZ</c> says it to a container that has no zone files: <c>LOC-1</c> is an hour east of Greenwich.</summary>
    public static string PosixTimeZone(TimeSpan offset)
    {
        var seconds = (int)offset.TotalSeconds;
        var hours = Math.Abs(seconds) / 3600;
        var minutes = Math.Abs(seconds) % 3600 / 60;
        return "LOC" + (seconds > 0 ? "-" : "+") + hours.ToString(CultureInfo.InvariantCulture)
            + (minutes > 0 ? ":" + minutes.ToString("00", CultureInfo.InvariantCulture) : "");
    }
}

/// <summary>
/// The files of a container, through <c>docker exec</c> and <c>docker cp</c>
/// (or those of <c>podman</c>): the container needs <c>ls</c>, <c>mkdir</c>,
/// <c>mv</c> and <c>rm</c>, which all but the smallest images have.
/// </summary>
/// <remarks>Ported from Bifora's <c>DockerConnection</c>.</remarks>
public sealed partial class DockerConnection(RemoteLocation container, string? tool) : IRemoteFileSystem
{
    private readonly Lock _gate = new();
    private Process? _running;
    private volatile bool _cancelled;

    public DockerConnection(RemoteLocation container)
        : this(container, DockerTool.Executable)
    {
    }

    public RemoteLocation Server { get; } = container.Server;
    public string? Tool { get; } = tool;

    /// <summary>How long a command may run.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

    private string Name => Server.Host;

    /// <summary>Runs the tool; fails with what it wrote when it fails, unless <paramref name="accepting"/> takes the status.</summary>
    public string Run(IReadOnlyList<string> arguments, Func<int, bool>? accepting = null, TimeSpan? timeout = null)
    {
        if (Tool is null)
        {
            throw new RemoteException(RemoteException.Reason.NoTool, L("Non trovo docker né podman su questo computer."));
        }
        var start = new ProcessStartInfo(Tool)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        start.Environment["PATH"] = string.Join(Path.PathSeparator,
            DockerTool.CandidateFolders(Environment.GetEnvironmentVariable("PATH"), Paths.Home, OperatingSystem.IsWindows()));
        var process = new Process { StartInfo = start };
        lock (_gate)
        {
            if (_cancelled)
            {
                throw new RemoteException(RemoteException.Reason.Cancelled);
            }
            try
            {
                process.Start();
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                throw new RemoteException(RemoteException.Reason.NoTool, e.Message, e);
            }
            _running = process;
        }
        using (process)
        {
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout ?? Timeout))
            {
                Kill(process);
                process.WaitForExit();
            }
            process.WaitForExit();
            lock (_gate)
            {
                _running = null;
            }
            if (_cancelled)
            {
                throw new RemoteException(RemoteException.Reason.Cancelled);
            }
            var status = process.ExitCode;
            if (!(accepting ?? (s => s == 0))(status))
            {
                throw new RemoteException(RemoteException.Reason.Failed, Reason(errors.Result));
            }
            return output.Result;
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Ended meanwhile.
        }
    }

    /// <summary>The useful line of what the tool wrote on failing.</summary>
    internal static string Reason(string errors) =>
        errors.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";

    /// <summary>A command inside the container, in English and in the time of this computer.</summary>
    private string Exec(IReadOnlyList<string> command, Func<int, bool>? accepting = null) =>
        Run(["exec", "-e", "LC_ALL=C", "-e", "TZ=" + DockerListing.PosixTimeZone(TimeZoneInfo.Local.GetUtcOffset(DateTime.Now)), Name, .. command], accepting);

    /// <summary>The running containers.</summary>
    public static IReadOnlyList<DockerContainer> Containers(string? tool)
    {
        var connection = new DockerConnection(RemoteLocation.Container("-"), tool);
        return DockerListing.Containers(connection.Run(["ps", "--format", "{{.Names}}\t{{.Image}}\t{{.Status}}"], timeout: TimeSpan.FromSeconds(15)));
    }

    public void Connect()
    {
        string state;
        try
        {
            state = Run(["inspect", "--format", "{{.State.Running}}", Name], timeout: TimeSpan.FromSeconds(30));
        }
        catch (RemoteException e) when (e.Kind == RemoteException.Reason.Failed)
        {
            throw new RemoteException(RemoteException.Reason.NotRunning, L("Il contenitore «%@» non è in esecuzione.", Name) + "\n\n" + e.Message, e);
        }
        if (state.Trim() != "true")
        {
            throw new RemoteException(RemoteException.Reason.NotRunning, L("Il contenitore «%@» non è in esecuzione.", Name));
        }
    }

    public IReadOnlyList<RemoteEntry> List(string path) => DockerListing.Parse(Exec(["ls", "-lan", "--", path]));

    public string Home()
    {
        string folder;
        try
        {
            folder = Exec(["pwd"]).Trim();
        }
        catch (RemoteException e) when (!e.IsCancelled)
        {
            folder = "";
        }
        return folder.StartsWith('/') ? folder : "/";
    }

    /// <summary>Folders that cannot be read make ls end with 1: the rest is there.</summary>
    public IReadOnlyList<RemoteTreeEntry> Tree(string root) => DockerListing.Tree(Exec(["ls", "-lanR", "--", root], s => s <= 1), root);

    public void Perform(IReadOnlyList<TransferStep> steps, Action<TransferStep, double> onProgress)
    {
        foreach (var step in steps.Where(s => s.Kind == TransferStep.StepKind.MakeLocalFolder))
        {
            Directory.CreateDirectory(step.Target);
        }
        var folders = steps.Where(s => s.Kind == TransferStep.StepKind.MakeRemoteFolder).Select(s => s.Target).ToList();
        foreach (var chunk in folders.Chunk(200))
        {
            Exec(["mkdir", "-p", "--", .. chunk]);
        }
        var (copies, before, total) = RemoteTransfer.Weights(steps);
        for (var i = 0; i < copies.Count; i++)
        {
            var step = copies[i];
            onProgress(step, before[i] / total);
            if (step.Kind == TransferStep.StepKind.Download)
            {
                if (Path.GetDirectoryName(step.Target) is { Length: > 0 } folder)
                {
                    Directory.CreateDirectory(folder);
                }
                Run(["cp", Name + ":" + step.Source, step.Target]);
            }
            else
            {
                Run(["cp", step.Source, Name + ":" + step.Target]);
            }
        }
    }

    public void RemoveSources(IReadOnlyList<TransferStep> steps)
    {
        var (files, folders) = RemoteTransfer.Removals(steps);
        foreach (var chunk in files.Chunk(200))
        {
            Exec(["rm", "-f", "--", .. chunk]);
        }
        // Deepest first; one that still holds something skipped stays.
        if (folders.Count > 0)
        {
            Exec(["rmdir", "--", .. folders], _ => true);
        }
    }

    public void MakeDirectory(string path)
    {
        this.RefuseTaken(path);
        Exec(["mkdir", "--", path]);
    }

    public void Rename(IReadOnlyList<(string From, string To)> moves)
    {
        foreach (var (from, to) in moves)
        {
            // mv would put it inside a folder of that name.
            if (Exec(["ls", "-d", "--", to], _ => true).Trim().Length > 0)
            {
                throw new RemoteException(RemoteException.Reason.Failed, L("«%@» esiste già.", RemoteTransfer.LastName(to)));
            }
            Exec(["mv", "--", from, to]);
        }
    }

    public void Remove(IReadOnlyList<(string Path, bool IsDirectory)> items, Action<string> onItem)
    {
        foreach (var (path, _) in items)
        {
            onItem(RemoteTransfer.LastName(path));
            Exec(["rm", "-rf", "--", path]);
        }
    }

    public void Download(IReadOnlyList<string> paths, string directory, Action<string> onItem)
    {
        foreach (var path in paths)
        {
            var local = Path.Combine(directory, RemoteTransfer.LastName(path));
            onItem(RemoteTransfer.LastName(path));
            Run(["cp", Name + ":" + path, local]);
        }
    }

    public void Cancel()
    {
        _cancelled = true;
        lock (_gate)
        {
            if (_running is { } process)
            {
                Kill(process);
            }
        }
    }

    public IRemoteFileSystem Sibling() => new DockerConnection(Server, Tool) { Timeout = Timeout };

    public void Dispose()
    {
    }
}
