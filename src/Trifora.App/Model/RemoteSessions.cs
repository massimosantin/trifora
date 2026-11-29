using Trifora.Core;

namespace Trifora.App.Model;

/// <summary>The questions of the remote panels that <see cref="IDialogs"/> has no form for.</summary>
public interface IRemoteDialogs
{
    /// <summary>One of the running containers and a folder in it (empty: its working folder); null when cancelled.</summary>
    Task<(string Container, string Folder)?> AskContainer(IReadOnlyList<DockerContainer> containers);
}

/// <summary>
/// The servers and containers Trifora talks to: one connection each, for
/// the listings of the panels (jobs take one of their own), the servers
/// used lately, the hosts of <c>~/.ssh/config</c>, the running containers.
/// </summary>
/// <remarks>As Bifora's <c>RemoteSessions.swift</c>, without the Keychain: what is typed is kept in memory until Trifora quits.</remarks>
public sealed class RemoteSessions(AppSettings settings, ISshPrompts prompts) : IDisposable
{
    private const int RecentCount = 8;
    private readonly Dictionary<string, IRemoteFileSystem> _connections = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    /// <summary>Where ssh's files are: the user's own; the tests give theirs.</summary>
    public SshOptions Options { get; set; } = new();

    /// <summary>docker or podman, looked for once; null where there is neither (the tests may set it).</summary>
    public string? DockerTool { get; set; } = Trifora.Core.DockerTool.Executable;

    public bool HasDocker => DockerTool is not null;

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
            IRemoteFileSystem made = location.IsContainer
                ? new DockerConnection(location.Server, DockerTool)
                : new SftpConnection(location.Server, Options, prompts);
            _connections[key] = made;
            return made;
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

    /// <summary>The servers of the locations dropdown: those used lately, then the hosts of <c>~/.ssh/config</c> not among them.</summary>
    public IReadOnlyList<RemoteLocation> Servers()
    {
        var servers = Recent.ToList();
        foreach (var host in SshConfig.Load(Options.ConfigFile).Hosts)
        {
            if (!servers.Any(s => string.Equals(s.Host, host, StringComparison.OrdinalIgnoreCase) && s.User is null && s.Port is null))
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
