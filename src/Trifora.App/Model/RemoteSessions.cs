using Trifora.Core;
using Trifora.Platform;

namespace Trifora.App.Model;

/// <summary>The questions of the remote panels that <see cref="IDialogs"/> has no form for.</summary>
public interface IRemoteDialogs
{
    /// <summary>One of the running containers and a folder in it (empty: its working folder); null when cancelled.</summary>
    Task<(string Container, string Folder)?> AskContainer(IReadOnlyList<DockerContainer> containers);

    /// <summary>
    /// Go → Open a Kubernetes Pod: a context (<paramref name="current"/> first
    /// chosen, whose pods are <paramref name="pods"/>), one of its running pods,
    /// a container and a folder; <paramref name="podsOf"/> reads the pods of
    /// another context. Where to go; null when cancelled.
    /// </summary>
    Task<RemoteLocation?> AskPod(IReadOnlyList<string> contexts, string? current, IReadOnlyList<KubePod> pods,
        Func<string, Task<IReadOnlyList<KubePod>>> podsOf) => Task.FromResult<RemoteLocation?>(null);

    /// <summary>One of <paramref name="items"/>, from a list: its index, -1 when cancelled.</summary>
    Task<int> AskFromList(string title, string message, IReadOnlyList<string> items) => Task.FromResult(-1);
}

/// <summary>Prompts that can offer to keep a password: whether the user asked to keep the one just accepted.</summary>
public interface IRememberingPrompts
{
    /// <summary>True once (then forgotten) when the user ticked Remember as they typed <paramref name="password"/> for <paramref name="server"/>.</summary>
    bool TakeRemember(RemoteLocation server, string password);
}

/// <summary>
/// The servers and containers Trifora talks to: one connection each, for
/// the listings of the panels (jobs take one of their own), the servers
/// used lately, the hosts of <c>~/.ssh/config</c>, the running containers.
/// </summary>
/// <remarks>
/// As Bifora's <c>RemoteSessions.swift</c>: what is typed is kept in memory
/// until Trifora quits or Disconnect; a password is kept in the system's
/// store only when the user asks (Remember), and tried before asking.
/// </remarks>
public sealed class RemoteSessions(AppSettings settings, ISshPrompts prompts) : IDisposable
{
    private const int RecentCount = 8;
    private readonly Dictionary<string, IRemoteFileSystem> _connections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SshLogin> _logins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _keys = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private ServerStore? _saved;

    /// <summary>The servers kept by name, in <c>servers.json</c> of the settings folder; the tests may give their own.</summary>
    public ServerStore Saved
    {
        get => _saved ?? Watch(new ServerStore(Path.Combine(AppSettings.Folder, ServerStore.FileName)));
        set => Watch(value);
    }

    private ServerStore Watch(ServerStore store)
    {
        _saved = store;
        store.Changed += SavedChanged;
        return store;
    }

    /// <summary>Where passwords are kept when the user asks: the system's own store (the tests give one in memory).</summary>
    public ISecretStore Secrets { get; set; } = SecretStores.ForThisSystem();

    /// <summary>What the system's store shows for a password of Trifora's.</summary>
    public static string SecretLabel(RemoteLocation server) => "Trifora SFTP: " + server.Title;

    /// <summary>What connections ask the user.</summary>
    internal ISshPrompts Prompts => prompts;

    /// <summary>Where ssh's files are: the user's own; the tests give theirs.</summary>
    public SshOptions Options { get; set; } = new();

    /// <summary>docker or podman, looked for once; null where there is neither (the tests may set it).</summary>
    public string? DockerTool { get; set; } = Trifora.Core.DockerTool.Executable;

    public bool HasDocker => DockerTool is not null;

    /// <summary>kubectl and what it runs with (null: found once in the background, with the login shell's PATH); the tests give their own.</summary>
    public (string? Tool, IReadOnlyDictionary<string, string>? Environment)? Kubectl { get; set; }

    /// <summary>kubectl, looking for it the first time (it reads the login shell: not on the UI thread).</summary>
    public string? KubectlTool => Kubectl is { } given ? given.Tool : KubeTool.Executable;

    private IReadOnlyDictionary<string, string>? KubectlEnvironment => Kubectl?.Environment;

    /// <summary>What a kubectl or helm started by Trifora gets over its own environment.</summary>
    public IReadOnlyDictionary<string, string> KubectlVariables => KubectlEnvironment ?? KubeTool.Environment;

    /// <summary>The connection to the server (or container) of <paramref name="location"/>, made the first time.</summary>
    public IRemoteFileSystem Connection(RemoteLocation location)
    {
        var key = location.ServerAddress;
        lock (_gate)
        {
            if (_connections.TryGetValue(key, out var known))
            {
                return known;
            }
            if (location.IsKubernetesConfig)
            {
                return _connections[key] = new KubeConfigDataConnection(location.Server, () => KubectlTool, KubectlEnvironment);
            }
            if (location.IsKubernetes)
            {
                return _connections[key] = new KubernetesConnection(location.Server, () => KubectlTool, KubectlEnvironment);
            }
            if (location.IsContainer)
            {
                return _connections[key] = new DockerConnection(location.Server, DockerTool);
            }
            // A server kept with a key of its own: that key first.
            var identity = Saved.Server(location)?.IdentityFile;
            var options = identity is null ? Options : Options with { IdentityFiles = [identity, .. Options.IdentityFiles] };
            _keys[key] = identity;
            return _connections[key] = new SftpConnection(location.Server, options, prompts, Login(location.Server));
        }
    }

    /// <summary>What a server has accepted this session, shared by its connections; its kept password read when first needed.</summary>
    private SshLogin Login(RemoteLocation server)
    {
        if (_logins.TryGetValue(server.ServerAddress, out var known))
        {
            return known;
        }
        var secret = SecretKey.For(server);
        var login = new SshLogin
        {
            SavedPassword = () => Secrets.Read(secret),
            PasswordAccepted = password =>
            {
                if (prompts is IRememberingPrompts remembering && remembering.TakeRemember(server, password))
                {
                    Secrets.Save(secret, password, SecretLabel(server));
                }
            },
        };
        _logins[server.ServerAddress] = login;
        return login;
    }

    /// <summary>A server kept with another key: its next connection uses it (what was typed for it stays).</summary>
    private void SavedChanged()
    {
        List<IRemoteFileSystem> stale = [];
        lock (_gate)
        {
            foreach (var (key, connection) in _connections.ToList())
            {
                if (connection is SftpConnection sftp && _keys.GetValueOrDefault(key) != Saved.Server(sftp.Server)?.IdentityFile)
                {
                    _connections.Remove(key);
                    stale.Add(connection);
                }
            }
        }
        foreach (var connection in stale)
        {
            connection.Dispose();
        }
    }

    /// <summary>Whether a connection to the server has been made.</summary>
    public bool IsOpen(RemoteLocation location)
    {
        lock (_gate)
        {
            return _connections.ContainsKey(location.ServerAddress);
        }
    }

    /// <summary>Closes the connection to a server and forgets what was typed for it.</summary>
    public void Disconnect(RemoteLocation location)
    {
        IRemoteFileSystem? connection;
        lock (_gate)
        {
            _connections.Remove(location.ServerAddress, out connection);
            _logins.Remove(location.ServerAddress, out var login);
            login?.Forget();
        }
        if (connection is SftpConnection sftp)
        {
            sftp.Login.Forget();
        }
        connection?.Dispose();
    }

    // Servers known

    /// <summary>The servers connected to lately, the last one first.</summary>
    public IReadOnlyList<RemoteLocation> Recent =>
        settings.SftpServers.Select(RemoteLocation.Parse).OfType<RemoteLocation>().Where(l => !l.IsContainer).ToList();

    public void Remember(RemoteLocation location)
    {
        if (location.IsContainer)
        {
            return;
        }
        var server = location.ServerAddress;
        settings.SftpServers.RemoveAll(s => s == server);
        settings.SftpServers.Insert(0, server);
        if (settings.SftpServers.Count > RecentCount)
        {
            settings.SftpServers.RemoveRange(RecentCount, settings.SftpServers.Count - RecentCount);
        }
    }

    /// <summary>Takes a server off the list of those used lately.</summary>
    public void Forget(RemoteLocation location) => settings.SftpServers.RemoveAll(s => s == location.ServerAddress);

    /// <summary>The servers used lately that are not kept by name.</summary>
    public IReadOnlyList<RemoteLocation> RecentNotSaved()
    {
        var saved = Saved.List;
        return Recent.Where(l => !saved.Any(s => s.Matches(l))).ToList();
    }

    /// <summary>The hosts named in <c>~/.ssh/config</c>, patterns aside.</summary>
    public IReadOnlyList<string> ConfiguredHosts => SshConfig.Load(Options.ConfigFile).Hosts;

    /// <summary>The hosts of <c>~/.ssh/config</c> to list: all but those taken off the list.</summary>
    public IReadOnlyList<string> ListedHosts => [.. ConfiguredHosts.Where(h => !settings.HiddenSshHosts.Contains(h))];

    /// <summary>Takes a host of <c>~/.ssh/config</c> off the lists; the file is not touched, and the host still opens by its name.</summary>
    public void Hide(string host)
    {
        settings.HiddenSshHosts.Remove(host);
        settings.HiddenSshHosts.Add(host);
    }

    /// <summary>
    /// The servers of the locations dropdown after those kept by name: the
    /// ones used lately, then the hosts of <c>~/.ssh/config</c> not among them.
    /// </summary>
    public IReadOnlyList<RemoteLocation> Servers()
    {
        var saved = Saved.List;
        var servers = RecentNotSaved().ToList();
        foreach (var host in ListedHosts)
        {
            if (!servers.Any(s => string.Equals(s.Host, host, StringComparison.OrdinalIgnoreCase) && s.User is null && s.Port is null)
                && !saved.Any(s => string.Equals(s.Host, host, StringComparison.OrdinalIgnoreCase) && s.User.Length == 0))
            {
                servers.Add(new RemoteLocation { Host = host });
            }
        }
        return servers;
    }

    // Containers

    /// <summary>The running containers, as last read.</summary>
    public IReadOnlyList<DockerContainer> Containers { get; private set; } = [];

    public bool ReadingContainers { get; private set; }

    /// <summary>Whether the tool has answered once.</summary>
    public bool ContainersRead { get; private set; }

    /// <summary>Why the last reading failed (Docker not started, say).</summary>
    public string? ContainersProblem { get; private set; }

    public event Action? ContainersChanged;

    /// <summary>Reads the running containers again, in the background; called from the UI thread.</summary>
    public async Task RefreshContainers()
    {
        if (DockerTool is not { } tool || ReadingContainers)
        {
            return;
        }
        ReadingContainers = true;
        try
        {
            Containers = await Task.Run(() => DockerConnection.Containers(tool));
            ContainersProblem = null;
        }
        catch (RemoteException e)
        {
            Containers = [];
            ContainersProblem = e.Message;
        }
        finally
        {
            ReadingContainers = false;
            ContainersRead = true;
        }
        ContainersChanged?.Invoke();
    }

    // Kubernetes

    /// <summary>The contexts of <c>~/.kube/config</c>, as last read.</summary>
    public IReadOnlyList<string> Contexts { get; private set; } = [];

    /// <summary>kubectl's current context, as last read.</summary>
    public string? CurrentContext { get; private set; }

    /// <summary>The pods of every namespace of the current context, as last read.</summary>
    public IReadOnlyList<KubePod> Pods { get; private set; } = [];

    public bool ReadingPods { get; private set; }

    /// <summary>Whether the cluster has answered once (or kubectl was found missing).</summary>
    public bool PodsRead { get; private set; }

    /// <summary>Why the last reading failed (no config, the cluster down, no kubectl).</summary>
    public string? PodsProblem { get; private set; }

    /// <summary>Whether kubectl is there; null until looked for.</summary>
    public bool? HasKubectl { get; private set; }

    public event Action? PodsChanged;

    /// <summary>Reads the contexts and the pods of the current one again, in the background; called from the UI thread.</summary>
    public async Task RefreshPods()
    {
        if (ReadingPods)
        {
            return;
        }
        ReadingPods = true;
        var environment = KubectlEnvironment;
        try
        {
            // Finding kubectl reads the login shell: never on the UI thread.
            var tool = await Task.Run(() => KubectlTool);
            HasKubectl = tool is not null;
            if (tool is null)
            {
                Contexts = [];
                CurrentContext = null;
                Pods = [];
                PodsProblem = Texts.L("Non trovo kubectl su questo computer.");
                return;
            }
            try
            {
                var (all, current) = await Task.Run(() => KubernetesConnection.Contexts(tool, environment));
                Contexts = all;
                CurrentContext = current;
            }
            catch (RemoteException)
            {
                Contexts = [];
                CurrentContext = null;
            }
            try
            {
                Pods = await Task.Run(() => KubernetesConnection.Pods(CurrentContext ?? "", tool, environment));
                PodsProblem = null;
            }
            catch (RemoteException e)
            {
                Pods = [];
                PodsProblem = e.Message;
            }
        }
        finally
        {
            ReadingPods = false;
            PodsRead = true;
            PodsChanged?.Invoke();
        }
    }

    /// <summary>The pods of a context, for Open a Kubernetes Pod.</summary>
    public Task<IReadOnlyList<KubePod>> PodsOf(string context)
    {
        var environment = KubectlEnvironment;
        return Task.Run(() => KubernetesConnection.Pods(context, KubectlTool, environment));
    }

    public void Dispose()
    {
        List<IRemoteFileSystem> all;
        lock (_gate)
        {
            all = [.. _connections.Values];
            _connections.Clear();
        }
        foreach (var connection in all)
        {
            connection.Dispose();
        }
    }
}
