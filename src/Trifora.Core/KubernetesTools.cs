using System.Globalization;
using System.Text;
using System.Text.Json;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>The commands of kubectl (and helm) Trifora runs for a cluster, as arguments.</summary>
/// <remarks>Ported from Bifora's <c>KubeCommands</c>.</remarks>
public static class KubeCommands
{
    /// <summary>The log of a container: the last lines, then what comes while it runs; with <paramref name="previous"/>, the container before the last restart.</summary>
    public static IReadOnlyList<string> Logs(KubeTarget target, string pod, bool previous, int tail = 5000) =>
    [
        .. KubernetesConnection.Scope(target.Context, target.Namespace), "logs", pod,
        .. target.Container.Length == 0 ? [] : new[] { "-c", target.Container },
        .. previous ? new[] { "--previous" } : ["-f", "--tail=" + tail.ToString(CultureInfo.InvariantCulture)],
    ];

    /// <summary>What kubectl takes for manifests: a folder with a kustomization is <c>-k</c>, files are <c>-f</c> each.</summary>
    public static IReadOnlyList<string> Sources(IReadOnlyList<string> paths, Func<string, bool> isKustomization) =>
        paths.Count == 1 && isKustomization(paths[0]) ? ["-k", paths[0]] : paths.SelectMany(p => new[] { "-f", p }).ToList();

    private static readonly string[] KustomizationNames = ["kustomization.yaml", "kustomization.yml", "Kustomization"];

    /// <summary>Whether a folder holds a kustomization.</summary>
    public static bool IsKustomization(string folder) => KustomizationNames.Any(name => File.Exists(Path.Combine(folder, name)));

    /// <summary>Whether a folder is a Helm chart.</summary>
    public static bool IsChart(string folder) => File.Exists(Path.Combine(folder, "Chart.yaml"));

    public static IReadOnlyList<string> Diff(string context, IReadOnlyList<string> sources) => [.. KubernetesConnection.Scope(context), "diff", .. sources];

    public static IReadOnlyList<string> Apply(string context, IReadOnlyList<string> sources) => [.. KubernetesConnection.Scope(context), "apply", .. sources];

    public static IReadOnlyList<string> Kustomize(string folder) => ["kustomize", folder];

    /// <summary><c>helm template</c> of a chart, named after its folder.</summary>
    public static IReadOnlyList<string> HelmTemplate(string chart) => ["template", RemoteTransfer.LastName(chart), chart];

    /// <summary>A port of this computer to one of the pod: <c>8080:80</c>, or one number for both. Null for what is not that.</summary>
    public static (int Local, int Remote)? Ports(string typed)
    {
        var parts = typed.Trim().Split(':');
        if (parts.Length is < 1 or > 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var local)
            || !int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var remote)
            || local is < 1 or > 65535 || remote is < 1 or > 65535)
        {
            return null;
        }
        return (local, remote);
    }

    public static IReadOnlyList<string> PortForward(KubeTarget target, string pod, int local, int remote) =>
    [
        .. KubernetesConnection.Scope(target.Context, target.Namespace), "port-forward", "pod/" + pod,
        local.ToString(CultureInfo.InvariantCulture) + ":" + remote.ToString(CultureInfo.InvariantCulture),
    ];

    /// <summary>The ConfigMaps and Secrets of a namespace, in one go.</summary>
    public static IReadOnlyList<string> ConfigData(string context, string @namespace) =>
        [.. KubernetesConnection.Scope(context, @namespace), "get", "configmaps,secrets", "-o", "json", "--request-timeout=20s"];
}

/// <summary>A ConfigMap or a Secret: its keys and their values, decoded.</summary>
/// <remarks>Ported from Bifora's <c>KubeConfigData</c>.</remarks>
public sealed record KubeConfigData(KubeConfigData.ObjectKind Kind, string Name, DateTime? Created, IReadOnlyDictionary<string, byte[]> Values)
{
    public enum ObjectKind { ConfigMap, Secret }

    /// <summary>The objects of <c>get configmaps,secrets -o json</c>, by kind and name; other kinds are left out.</summary>
    public static IReadOnlyList<KubeConfigData> Parse(string json)
    {
        var objects = new List<KubeConfigData>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            {
                return [];
            }
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("kind", out var kindValue) || kindValue.GetString() is not ("ConfigMap" or "Secret")
                    || !item.TryGetProperty("metadata", out var metadata) || metadata.ValueKind != JsonValueKind.Object
                    || !metadata.TryGetProperty("name", out var nameValue) || nameValue.GetString() is not { } name)
                {
                    continue;
                }
                var kind = kindValue.GetString() == "Secret" ? ObjectKind.Secret : ObjectKind.ConfigMap;
                var values = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                // Secrets keep their values in base64, ConfigMaps as text.
                foreach (var (key, value) in Strings(item, "data"))
                {
                    values[key] = kind == ObjectKind.Secret ? Decode(value) : Encoding.UTF8.GetBytes(value);
                }
                foreach (var (key, value) in Strings(item, "binaryData"))
                {
                    values[key] = Decode(value);
                }
                DateTime? created = metadata.TryGetProperty("creationTimestamp", out var stamp)
                    && DateTime.TryParse(stamp.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date)
                    ? DateTime.SpecifyKind(date, DateTimeKind.Utc).ToLocalTime()
                    : null;
                objects.Add(new KubeConfigData(kind, name, created, values));
            }
        }
        catch (JsonException)
        {
            return [];
        }
        return objects.OrderBy(o => o.Kind.ToString(), StringComparer.Ordinal).ThenBy(o => o.Name, StringComparer.Ordinal).ToList();
    }

    private static IEnumerable<(string Key, string Value)> Strings(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var data) || data.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }
        foreach (var pair in data.EnumerateObject())
        {
            if (pair.Value.ValueKind == JsonValueKind.String)
            {
                yield return (pair.Name, pair.Value.GetString() ?? "");
            }
        }
    }

    private static byte[] Decode(string base64)
    {
        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return [];
        }
    }
}

/// <summary>
/// The ConfigMaps and Secrets of a namespace as folders, read only:
/// <c>/configmaps/&lt;name&gt;/&lt;key&gt;</c> and <c>/secrets/&lt;name&gt;/&lt;key&gt;</c>, each key a file
/// holding its value (a Secret's decoded). Read again at each listing of the top.
/// </summary>
/// <remarks>Ported from Bifora's <c>KubeConfigDataConnection</c>.</remarks>
public sealed class KubeConfigDataConnection(RemoteLocation location, Func<string?> tool, IReadOnlyDictionary<string, string>? environment = null)
    : IRemoteFileSystem, IRemoteCommands
{
    public KubeConfigDataConnection(RemoteLocation location, string? tool, IReadOnlyDictionary<string, string>? environment = null)
        : this(location, () => tool, environment)
    {
    }

    private readonly Lock _gate = new();
    private IReadOnlyList<KubeConfigData>? _objects;
    private KubernetesConnection? _running;

    public static IReadOnlyDictionary<string, KubeConfigData.ObjectKind> Folders { get; } = new Dictionary<string, KubeConfigData.ObjectKind>(StringComparer.Ordinal)
    {
        ["configmaps"] = KubeConfigData.ObjectKind.ConfigMap,
        ["secrets"] = KubeConfigData.ObjectKind.Secret,
    };

    public RemoteLocation Server { get; } = location.Server;

    private KubeTarget Target => Server.Kube ?? new KubeTarget("", Server.Host);

    /// <summary>Why nothing is written here.</summary>
    public static string ReadOnlyMessage => L("ConfigMap e Secret qui si possono solo leggere.");

    private static RemoteException ReadOnly() => new(RemoteException.Reason.Failed, ReadOnlyMessage);

    /// <summary>Reads them all again.</summary>
    private IReadOnlyList<KubeConfigData> Read()
    {
        var connection = new KubernetesConnection(Server, tool, environment);
        lock (_gate)
        {
            _running = connection;
        }
        try
        {
            var parsed = KubeConfigData.Parse(connection.Run(KubeCommands.ConfigData(Target.Context, Target.Namespace), timeout: TimeSpan.FromSeconds(30)));
            lock (_gate)
            {
                _objects = parsed;
            }
            return parsed;
        }
        finally
        {
            lock (_gate)
            {
                _running = null;
            }
        }
    }

    private IReadOnlyList<KubeConfigData> All()
    {
        lock (_gate)
        {
            if (_objects is { } known)
            {
                return known;
            }
        }
        return Read();
    }

    private static string[] Parts(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static KubeConfigData? Find(string[] parts, IReadOnlyList<KubeConfigData> objects) =>
        parts.Length >= 2 && Folders.TryGetValue(parts[0], out var kind) ? objects.FirstOrDefault(o => o.Kind == kind && o.Name == parts[1]) : null;

    private static RemoteException Gone(string name) => new(RemoteException.Reason.Failed, L("«%@» non c'è più.", name));

    public void Connect() => Read();

    public IReadOnlyList<RemoteEntry> List(string path)
    {
        var parts = Parts(path);
        // The top is read again: the place to see what changed.
        var objects = parts.Length == 0 ? Read() : All();
        static RemoteEntry Folder(string name, DateTime? date) => new(name, true, false, 0, date, "r-xr-xr-x");
        switch (parts.Length)
        {
            case 0:
                return Folders.Keys.Order(StringComparer.Ordinal).Select(name => Folder(name, null)).ToList();
            case 1:
                if (!Folders.TryGetValue(parts[0], out var kind))
                {
                    throw Gone(parts[0]);
                }
                return objects.Where(o => o.Kind == kind).Select(o => Folder(o.Name, o.Created)).ToList();
            case 2:
                if (Find(parts, objects) is not { } found)
                {
                    throw Gone(parts[1]);
                }
                return found.Values.Keys.Order(StringComparer.Ordinal)
                    .Select(key => new RemoteEntry(key, false, false, found.Values[key].Length, found.Created,
                        found.Kind == KubeConfigData.ObjectKind.Secret ? "r--------" : "r--r--r--"))
                    .ToList();
            default:
                throw Gone(RemoteTransfer.LastName(path));
        }
    }

    public string Home() => "/";

    public IReadOnlyList<RemoteTreeEntry> Tree(string root)
    {
        var entries = new List<RemoteTreeEntry>();
        void Walk(string folder, string relative)
        {
            foreach (var entry in List(folder))
            {
                var path = RemoteTransfer.Join(folder, entry.Name);
                var inner = relative.Length == 0 ? entry.Name : relative + "/" + entry.Name;
                entries.Add(new RemoteTreeEntry(path, inner, entry.IsDirectory, entry.Size, entry.Modified));
                if (entry.IsDirectory)
                {
                    Walk(path, inner);
                }
            }
        }
        Walk(root, "");
        return entries;
    }

    public void Perform(IReadOnlyList<TransferStep> steps, Action<TransferStep, double> onProgress)
    {
        if (steps.Any(s => s.Kind is TransferStep.StepKind.Upload or TransferStep.StepKind.MakeRemoteFolder))
        {
            throw ReadOnly();
        }
        var objects = All();
        foreach (var step in steps.Where(s => s.Kind == TransferStep.StepKind.MakeLocalFolder))
        {
            Directory.CreateDirectory(step.Target);
        }
        var copies = steps.Where(s => s.CopiesFile).ToList();
        for (var i = 0; i < copies.Count; i++)
        {
            var step = copies[i];
            onProgress(step, (double)i / Math.Max(1, copies.Count));
            var parts = Parts(step.Source);
            if (parts.Length != 3 || Find(parts, objects)?.Values.GetValueOrDefault(parts[2]) is not { } value)
            {
                throw Gone(step.Name);
            }
            if (Path.GetDirectoryName(step.Target) is { Length: > 0 } folder)
            {
                Directory.CreateDirectory(folder);
            }
            File.WriteAllBytes(step.Target, value);
            if (step.Modified is { } date)
            {
                File.SetLastWriteTime(step.Target, date);
            }
        }
    }

    public void RemoveSources(IReadOnlyList<TransferStep> steps) => throw ReadOnly();
    public void MakeDirectory(string path) => throw ReadOnly();
    public void Rename(IReadOnlyList<(string From, string To)> moves) => throw ReadOnly();
    public void Remove(IReadOnlyList<(string Path, bool IsDirectory)> items, Action<string> onItem) => throw ReadOnly();

    public void Download(IReadOnlyList<string> paths, string directory, Action<string> onItem)
    {
        foreach (var path in paths)
        {
            var name = RemoteTransfer.LastName(path);
            onItem(name);
            var isFolder = Parts(path).Length < 3;
            var item = new RemoteTreeEntry(path, name, isFolder, 0, null);
            var trees = new Dictionary<string, IReadOnlyList<RemoteTreeEntry>>(StringComparer.Ordinal);
            if (isFolder)
            {
                trees[path] = Tree(path);
            }
            Perform(RemoteTransfer.DownloadSteps([item], trees, directory), (_, _) => { });
        }
    }

    public void Cancel()
    {
        KubernetesConnection? running;
        lock (_gate)
        {
            running = _running;
        }
        running?.Cancel();
    }

    public IRemoteFileSystem Sibling() => new KubeConfigDataConnection(Server, tool, environment);

    public void Dispose()
    {
    }

    // No commands run here.

    public bool? AcceptsCommands => false;

    public bool CheckCommands() => false;

    public int? RunScript(string script, RemoteBytes onOutput, RemoteBytes onErrors, CancellationToken cancel) => throw ReadOnly();

    public RemoteLaunch TerminalLaunch(string folder, string command) => throw ReadOnly();
}
