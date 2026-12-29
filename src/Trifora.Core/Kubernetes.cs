using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>
/// Where a container of a pod is: the context of <c>~/.kube/config</c> (empty
/// for the current one), the namespace and the container (empty for the
/// pod's default one).
/// </summary>
public sealed record KubeTarget(string Context, string Namespace, string Container = "");

/// <summary>A pod as <c>kubectl get pods</c> lists it.</summary>
/// <param name="Phase">Running, Pending, Succeeded, Failed…</param>
public sealed record KubePod(string Namespace, string Name, string Phase, IReadOnlyList<string> Containers)
{
    public bool IsRunning => Phase == "Running";

    /// <summary>Where a panel shows one of its containers.</summary>
    public RemoteLocation Location(string context, string container = "") =>
        new() { Scheme = RemoteLocation.KubernetesScheme, Host = Name, Kube = new KubeTarget(context, Namespace, container) };
}

/// <summary>
/// The variables of the user's login shell that an application opened from
/// the Finder or a desktop menu does not get: the PATH (where kubectl and the
/// plugins of the clouds are) and KUBECONFIG. Read once; nothing on Windows,
/// where programs get the user's own variables.
/// </summary>
/// <remarks>Ported from Bifora's <c>LoginShell</c>.</remarks>
public static class LoginShell
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Read =
        new(() => OperatingSystem.IsWindows() ? new Dictionary<string, string>() : Variables(["PATH", "KUBECONFIG"]));

    public static IReadOnlyDictionary<string, string> PathAndKubeconfig => Read.Value;

    internal static Dictionary<string, string> Variables(IReadOnlyList<string> names, string? shell = null)
    {
        shell ??= Environment.GetEnvironmentVariable("SHELL") is { Length: > 0 } own ? own : "/bin/sh";
        var script = string.Join("; ", names.Select(n => $"printf '\\n__TRIFORA_%s=%s\\n' '{n}' \"${n}\""));
        var start = new ProcessStartInfo(shell)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "-l", "-i", "-c", script })
        {
            start.ArgumentList.Add(argument);
        }
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return found;
            }
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromSeconds(8)))
            {
                process.Kill(entireProcessTree: true);
                return found;
            }
            foreach (var line in output.Result.Split('\n'))
            {
                if (!line.StartsWith("__TRIFORA_", StringComparison.Ordinal) || line.IndexOf('=', StringComparison.Ordinal) is not (> 10 and var equals))
                {
                    continue;
                }
                var name = line[10..equals];
                var value = line[(equals + 1)..].TrimEnd('\r');
                if (names.Contains(name) && value.Length > 0)
                {
                    found[name] = value;
                }
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
        }
        return found;
    }
}

/// <summary>The <c>kubectl</c> of this computer and the variables it runs with; <c>helm</c> is found the same way.</summary>
/// <remarks>Ported from Bifora's <c>KubeTool</c> and <c>HelmTool</c>.</remarks>
public static class KubeTool
{
    /// <summary>The folders of <c>PATH</c>, those of Docker's tools, then where package managers put kubectl and helm.</summary>
    public static IReadOnlyList<string> CandidateFolders(string? path, string home, bool windows)
    {
        var folders = DockerTool.CandidateFolders(path, home, windows).ToList();
        string[] more = windows
            ?
            [
                Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links"),
                Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData), "chocolatey", "bin"),
                Path.Combine(home, "scoop", "shims"),
            ]
            : ["/snap/bin", "/usr/local/sbin", home + "/.local/bin", home + "/bin"];
        foreach (var folder in more.Where(f => !folders.Contains(f)))
        {
            folders.Add(folder);
        }
        return folders;
    }

    /// <summary>The first <paramref name="name"/> found in <see cref="CandidateFolders"/>.</summary>
    public static string? Find(string? path, string home, Func<string, bool> isExecutable, bool windows = false, string name = "kubectl")
    {
        foreach (var folder in CandidateFolders(path, home, windows))
        {
            var candidate = windows ? Path.Combine(folder, name + ".exe") : folder.TrimEnd('/') + "/" + name;
            if (isExecutable(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Variables = new(() =>
    {
        var login = LoginShell.PathAndKubeconfig;
        var windows = OperatingSystem.IsWindows();
        var variables = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = string.Join(Path.PathSeparator, CandidateFolders(login.GetValueOrDefault("PATH") ?? System.Environment.GetEnvironmentVariable("PATH"), Paths.Home, windows)),
        };
        if (string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("KUBECONFIG")) && login.GetValueOrDefault("KUBECONFIG") is { } config)
        {
            variables["KUBECONFIG"] = config;
        }
        return variables;
    });

    /// <summary>What kubectl and helm get over Trifora's own environment: the PATH (and KUBECONFIG, when Trifora has none) of the login shell.</summary>
    public static IReadOnlyDictionary<string, string> Environment => Variables.Value;

    private static readonly Lazy<string?> FoundKubectl = new(() =>
        Find(Environment["PATH"], Paths.Home, DockerTool.IsExecutable, OperatingSystem.IsWindows()));

    private static readonly Lazy<string?> FoundHelm = new(() =>
        Find(Environment["PATH"], Paths.Home, DockerTool.IsExecutable, OperatingSystem.IsWindows(), "helm"));

    /// <summary>kubectl, looked for once (reading the login shell: never on the UI thread); null when there is none.</summary>
    public static string? Executable => FoundKubectl.Value;

    /// <summary>helm, looked for once; null when there is none.</summary>
    public static string? Helm => FoundHelm.Value;
}

/// <summary>What <c>kubectl</c> prints, read back.</summary>
/// <remarks>Ported from Bifora's <c>KubeListing</c>.</remarks>
public static class KubeListing
{
    /// <summary>The columns asked of <c>get pods</c>: namespace, name, phase, containers.</summary>
    public const string PodColumns =
        "custom-columns=NS:.metadata.namespace,NAME:.metadata.name,PHASE:.status.phase,CONTAINERS:.spec.containers[*].name";

    /// <summary>The rows of <c>get pods --no-headers -o PodColumns</c>, by namespace and name.</summary>
    public static IReadOnlyList<KubePod> Pods(string output)
    {
        var pods = new List<KubePod>();
        foreach (var line in output.Split('\n'))
        {
            var fields = line.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3)
            {
                continue;
            }
            var containers = fields.Length > 3 ? fields[3].Split(',').Where(c => c.Length > 0 && c != "<none>").ToList() : [];
            pods.Add(new KubePod(fields[0], fields[1], fields[2], containers));
        }
        return pods.OrderBy(p => p.Namespace, StringComparer.Ordinal).ThenBy(p => p.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>One name a line, as <c>config get-contexts -o name</c> writes them.</summary>
    public static IReadOnlyList<string> Names(string output) =>
        output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    /// <summary>Whether <paramref name="context"/> is one of <paramref name="patterns"/> (<c>*prod*;live-*</c>, case aside): those where writing asks first.</summary>
    public static bool Matches(string context, string patterns) =>
        patterns.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(p => Regex.IsMatch(context, "^" + Regex.Escape(p).Replace(@"\*", ".*", StringComparison.Ordinal).Replace(@"\?", ".", StringComparison.Ordinal) + "$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline));
}

/// <summary>
/// The files of a container of a pod, through <c>kubectl exec</c>: listings
/// with <c>ls</c>, copies with <c>cat</c> both ways (no <c>tar</c> needed in
/// the container), and <c>mkdir</c>, <c>mv</c>, <c>rm</c> for the rest. The
/// credentials are those kubectl has, from <c>~/.kube/config</c>.
/// </summary>
/// <remarks>Ported from Bifora's <c>KubernetesConnection</c>.</remarks>
public sealed class KubernetesConnection : IRemoteFileSystem, IRemoteCommands
{
    private readonly Lock _gate = new();
    private readonly Lazy<string?> _tool;
    private Process? _running;
    private volatile bool _cancelled;

    /// <param name="environment">Over Trifora's own environment; <see cref="KubeTool.Environment"/> unless given (the tests give their config).</param>
    public KubernetesConnection(RemoteLocation pod, string? tool, IReadOnlyDictionary<string, string>? environment = null)
        : this(pod, () => tool, environment)
    {
    }

    /// <param name="tool">Asked the first time kubectl is needed, off the UI thread: finding it may read the login shell.</param>
    public KubernetesConnection(RemoteLocation pod, Func<string?> tool, IReadOnlyDictionary<string, string>? environment = null)
    {
        Server = pod.Server;
        FindTool = tool;
        _tool = new Lazy<string?>(tool);
        Environment = environment;
    }

    public RemoteLocation Server { get; }
    public Func<string?> FindTool { get; }
    public string? Tool => _tool.Value;
    public IReadOnlyDictionary<string, string>? Environment { get; }

    /// <summary>How long a command may run.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(10);

    private KubeTarget Target => Server.Kube ?? new KubeTarget("", "");
    private string Pod => Server.Host;

    /// <summary>The context and namespace, as kubectl takes them.</summary>
    internal static List<string> Scope(string context, string @namespace = "") =>
        [.. context.Length == 0 ? [] : new[] { "--context", context }, .. @namespace.Length == 0 ? [] : new[] { "-n", @namespace }];

    /// <summary><c>kubectl exec</c> of <paramref name="command"/> in the container.</summary>
    public IReadOnlyList<string> ExecArguments(IReadOnlyList<string> command, bool input = false, bool terminal = false) =>
    [
        .. Scope(Target.Context, Target.Namespace), "exec", .. input ? new[] { "-i" } : [], .. terminal ? new[] { "-t" } : [], Pod,
        .. Target.Container.Length == 0 ? [] : new[] { "-c", Target.Container }, "--", .. command,
    ];

    /// <summary>What kubectl gets over Trifora's own environment.</summary>
    public IReadOnlyDictionary<string, string> Variables => Environment ?? KubeTool.Environment;

    private static string NoKubectl => L("Non trovo kubectl su questo computer.");

    /// <summary>
    /// Runs kubectl; fails with what it wrote when it fails, unless
    /// <paramref name="accepting"/> takes the status. What it writes goes to
    /// <paramref name="onData"/> when given, else comes back; it reads
    /// <paramref name="input"/> when given.
    /// </summary>
    public string Run(IReadOnlyList<string> arguments, Stream? input = null, Func<int, bool>? accepting = null, TimeSpan? timeout = null, RemoteBytes? onData = null)
    {
        if (Tool is null)
        {
            throw new RemoteException(RemoteException.Reason.NoTool, NoKubectl);
        }
        var start = new ProcessStartInfo(Tool)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        foreach (var (name, value) in Variables)
        {
            start.Environment[name] = value;
        }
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
        using (var watchdog = new Timer(_ => Kill(process), null, timeout ?? Timeout, System.Threading.Timeout.InfiniteTimeSpan))
        {
            var errors = process.StandardError.ReadToEndAsync();
            var feeding = Task.Run(() =>
            {
                try
                {
                    input?.CopyTo(process.StandardInput.BaseStream);
                    process.StandardInput.Close();
                }
                catch (IOException)
                {
                    // kubectl ended before reading it all: how it ended says why.
                }
            });
            var output = new MemoryStream();
            var buffer = new byte[65_536];
            var stream = process.StandardOutput.BaseStream;
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (onData is not null)
                {
                    onData(buffer.AsSpan(0, read));
                }
                else
                {
                    output.Write(buffer, 0, read);
                }
            }
            process.WaitForExit();
            feeding.Wait();
            lock (_gate)
            {
                _running = null;
            }
            if (_cancelled)
            {
                throw new RemoteException(RemoteException.Reason.Cancelled);
            }
            if (!(accepting ?? (s => s == 0))(process.ExitCode))
            {
                throw new RemoteException(RemoteException.Reason.Failed, DockerConnection.Reason(errors.Result));
            }
            return Encoding.UTF8.GetString(output.ToArray());
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Ended meanwhile.
        }
    }

    /// <summary>A command in the container, in English and in UTC (its dates are read back as such).</summary>
    private string Exec(IReadOnlyList<string> command, Func<int, bool>? accepting = null) =>
        Run(ExecArguments(["env", "LC_ALL=C", "TZ=UTC0", .. command]), accepting: accepting);

    // The cluster

    /// <summary>The contexts of <c>~/.kube/config</c>, and the current one.</summary>
    public static (IReadOnlyList<string> All, string? Current) Contexts(string? tool, IReadOnlyDictionary<string, string>? environment = null)
    {
        var connection = new KubernetesConnection(new RemoteLocation { Scheme = RemoteLocation.KubernetesScheme, Host = "-" }, tool, environment);
        var all = KubeListing.Names(connection.Run(["config", "get-contexts", "-o", "name"], timeout: TimeSpan.FromSeconds(15)));
        string? current;
        try
        {
            current = connection.Run(["config", "current-context"], timeout: TimeSpan.FromSeconds(15)).Trim();
        }
        catch (RemoteException e) when (!e.IsCancelled)
        {
            current = null;
        }
        return (all, string.IsNullOrEmpty(current) ? null : current);
    }

    /// <summary>The pods of every namespace of <paramref name="context"/> (empty: the current one).</summary>
    public static IReadOnlyList<KubePod> Pods(string context, string? tool, IReadOnlyDictionary<string, string>? environment = null)
    {
        var connection = new KubernetesConnection(new RemoteLocation { Scheme = RemoteLocation.KubernetesScheme, Host = "-" }, tool, environment);
        return KubeListing.Pods(connection.Run(
            [.. Scope(context), "get", "pods", "--all-namespaces", "--no-headers", "-o", KubeListing.PodColumns, "--request-timeout=15s"],
            timeout: TimeSpan.FromSeconds(20)));
    }

    // IRemoteFileSystem

    public void Connect()
    {
        var phase = Run([.. Scope(Target.Context, Target.Namespace), "get", "pod", Pod, "-o", "jsonpath={.status.phase}", "--request-timeout=20s"],
            timeout: TimeSpan.FromSeconds(30)).Trim();
        if (phase != "Running")
        {
            throw new RemoteException(RemoteException.Reason.NotRunning, L("Il pod «%@» non è in esecuzione (%@).", Pod, phase.Length == 0 ? "?" : phase));
        }
    }

    public IReadOnlyList<RemoteEntry> List(string path) => DockerListing.Parse(Exec(["ls", "-lan", "--", path]), zone: TimeZoneInfo.Utc);

    public string Home()
    {
        string folder;
        try
        {
            folder = Run(ExecArguments(["pwd"])).Trim();
        }
        catch (RemoteException e) when (!e.IsCancelled)
        {
            folder = "";
        }
        return folder.StartsWith('/') ? folder : "/";
    }

    /// <summary>Folders that cannot be read make ls end with 1: the rest is there.</summary>
    public IReadOnlyList<RemoteTreeEntry> Tree(string root) => DockerListing.Tree(Exec(["ls", "-lanR", "--", root], s => s <= 1), root, zone: TimeZoneInfo.Utc);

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
                DownloadFile(step.Source, step.Target, step.Modified);
            }
            else
            {
                UploadFile(step.Source, step.Target);
            }
        }
    }

    /// <summary>One file of the container here, with its date and, when it can be run there, the executable bit.</summary>
    internal void DownloadFile(string remote, string local, DateTime? modified)
    {
        if (Path.GetDirectoryName(local) is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
        }
        var reader = new ShellScript.DownloadReader();
        const string script = "printf '\\001TRIFORA-DATA\\001'; if [ -x \"$1\" ]; then printf x; else printf -; fi; exec cat -- \"$1\"";
        try
        {
            using (var file = new FileStream(local, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                Run(ExecArguments(["sh", "-c", script, "sh", remote]), onData: bytes => file.Write(reader.Take(bytes)));
            }
        }
        catch (Exception e) when (e is RemoteException or IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(local);
            }
            catch (Exception gone) when (gone is IOException or UnauthorizedAccessException)
            {
            }
            if (e is RemoteException)
            {
                throw;
            }
            throw new RemoteException(RemoteException.Reason.Failed, L("Impossibile scrivere «%@».", local), e);
        }
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode common = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
            const UnixFileMode execute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            File.SetUnixFileMode(local, reader.Executable ? common | execute : common);
        }
        if (modified is { } date)
        {
            File.SetLastWriteTime(local, date);
        }
    }

    /// <summary>One local file into the container, with its permissions and date.</summary>
    internal void UploadFile(string local, string remote)
    {
        var permissions = OperatingSystem.IsWindows() ? 0b110_100_100 : (int)File.GetUnixFileMode(local) & 0b111_111_111_111;
        var stamp = File.GetLastWriteTimeUtc(local).ToString("yyyyMMddHHmm.ss", CultureInfo.InvariantCulture);
        const string script = "cat > \"$1\" || exit 1; chmod \"$2\" \"$1\" 2>/dev/null; [ -n \"$3\" ] && TZ=UTC0 touch -t \"$3\" \"$1\" 2>/dev/null; exit 0";
        FileStream file;
        try
        {
            file = new FileStream(local, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new RemoteException(RemoteException.Reason.Failed, L("Impossibile leggere «%@».", local), e);
        }
        using (file)
        {
            Run(ExecArguments(["sh", "-c", script, "sh", remote, Convert.ToString(permissions, 8), stamp], input: true), input: file);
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
        // mv would put it inside a folder of that name.
        const string script = "if [ -e \"$2\" ] || [ -h \"$2\" ]; then exit 3; fi; exec mv -- \"$1\" \"$2\"";
        foreach (var (from, to) in moves)
        {
            var taken = false;
            Run(ExecArguments(["sh", "-c", script, "sh", from, to]), accepting: status =>
            {
                taken = status == 3;
                return status == 0 || taken;
            });
            if (taken)
            {
                throw new RemoteException(RemoteException.Reason.Failed, L("«%@» esiste già.", RemoteTransfer.LastName(to)));
            }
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
            var name = RemoteTransfer.LastName(path);
            onItem(name);
            var found = DockerListing.Parse(Exec(["ls", "-lndL", "--", path]), zone: TimeZoneInfo.Utc);
            if (found.Count == 0)
            {
                throw new RemoteException(RemoteException.Reason.Failed, L("«%@» non c'è più.", name));
            }
            var entry = found[0];
            var item = new RemoteTreeEntry(path, name, entry.IsDirectory, entry.Size, entry.Modified);
            var trees = new Dictionary<string, IReadOnlyList<RemoteTreeEntry>>(StringComparer.Ordinal);
            if (entry.IsDirectory)
            {
                trees[path] = Tree(path);
            }
            Perform(RemoteTransfer.DownloadSteps([item], trees, directory), (_, _) => { });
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

    public IRemoteFileSystem Sibling() => new KubernetesConnection(Server, FindTool, Environment) { Timeout = Timeout };

    public void Dispose()
    {
    }

    // IRemoteCommands

    /// <summary>Whether kubectl is there; null until it has been looked for.</summary>
    public bool? AcceptsCommands => _tool.IsValueCreated ? _tool.Value is not null : null;

    public bool CheckCommands() => Tool is not null;

    public int? RunScript(string script, RemoteBytes onOutput, RemoteBytes onErrors, CancellationToken cancel)
    {
        if (Tool is null)
        {
            throw new RemoteException(RemoteException.Reason.NoTool, NoKubectl);
        }
        var start = new ProcessStartInfo(Tool)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in ExecArguments(["sh", "-s"], input: true))
        {
            start.ArgumentList.Add(argument);
        }
        foreach (var (name, value) in Variables)
        {
            start.Environment[name] = value;
        }
        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new RemoteException(RemoteException.Reason.NoTool, e.Message, e);
        }
        using var stop = cancel.Register(() => Kill(process));
        var errors = Task.Run(() => Pump(process.StandardError.BaseStream, onErrors), CancellationToken.None);
        try
        {
            process.StandardInput.BaseStream.Write(Encoding.UTF8.GetBytes(script));
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // kubectl ended before reading it all: how it ended says why.
        }
        Pump(process.StandardOutput.BaseStream, onOutput);
        errors.Wait(CancellationToken.None);
        process.WaitForExit();
        return process.ExitCode;
    }

    private static void Pump(Stream stream, RemoteBytes onBytes)
    {
        var buffer = new byte[16_384];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            onBytes(buffer.AsSpan(0, read));
        }
    }

    /// <summary><c>kubectl exec -it</c> in the folder, with bash when the container has it.</summary>
    public RemoteLaunch TerminalLaunch(string folder, string command)
    {
        const string shell = "if command -v bash >/dev/null 2>&1; then exec bash; else exec sh; fi";
        var script = (folder.Length == 0 ? "" : "cd " + ShellScript.Quote(folder) + " 2>/dev/null; ") + (command.Length == 0 ? "" : command + "; ") + shell;
        return new RemoteLaunch(Tool ?? "kubectl", ExecArguments(["sh", "-c", script], input: true, terminal: true), Variables);
    }
}
