using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Trifora.Core;

/// <summary>The socket of the app could not be reached, or its folder is not safe.</summary>
public sealed class McpSocketException : IOException
{
    public McpSocketException()
    {
    }

    public McpSocketException(string message) : base(message)
    {
    }

    public McpSocketException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// The way between <c>Trifora --mcp</c> (or the <c>trifora</c> command) and
/// the app the user sees: a Unix domain socket in a folder only this user can
/// open. A call is one line of JSON each way. Never TCP.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>MCPSocket</c>. .NET's Unix domain sockets work on
/// macOS, Linux and Windows 10 and later. On macOS and Linux the folder is
/// <c>/tmp/trifora-&lt;kind&gt;-&lt;uid&gt;</c>, mode 0700, and the peer's
/// user is checked; on Windows it is under <c>%LOCALAPPDATA%\Trifora</c>,
/// which only the user can open.
/// </remarks>
public static class McpSocket
{
    /// <summary>The folder of this user's sockets of one kind ("mcp", "ctl"): short enough for a socket path.</summary>
    public static string UserFolder(string kind)
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Trifora", kind);
        }
        return $"/tmp/trifora-{kind}-{UnixNative.GetUid()}";
    }

    /// <summary>Where the app listens for agents: <c>/tmp/trifora-mcp-&lt;uid&gt;/socket</c>.</summary>
    public static string DefaultPath => Path.Combine(UserFolder("mcp"), "socket");

    private const UnixFileMode UserOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Makes the folder of <paramref name="socketPath"/>, or checks one that is there: a folder, this user's, that nobody else can open.</summary>
    public static void PrepareFolder(string socketPath)
    {
        var folder = Path.GetDirectoryName(socketPath) ?? throw new McpSocketException("No folder for " + socketPath);
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
            return;
        }
        if (!Directory.Exists(folder) && FileNode.Of(folder) is null)
        {
            try
            {
                Directory.CreateDirectory(folder, UserOnly);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new McpSocketException(e.Message, e);
            }
        }
        if (UnixNative.LStat(folder) is not { IsDirectory: true } status || status.Owner != UnixNative.GetUid())
        {
            throw new McpSocketException($"The folder {folder} is not this user's alone.");
        }
        if ((status.Mode & 0x3F) != 0)
        {
            File.SetUnixFileMode(folder, UserOnly);
        }
    }

    /// <summary>Sends one call to the app and waits for its answer. Throws when nobody listens at <paramref name="path"/>.</summary>
    public static McpToolResult Call(string name, JsonObject arguments, string? path = null, TimeSpan? timeout = null)
    {
        path ??= DefaultPath;
        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        var limit = (int)(timeout ?? TimeSpan.FromSeconds(60)).TotalMilliseconds;
        socket.ReceiveTimeout = limit;
        socket.SendTimeout = limit;
        try
        {
            socket.Connect(new UnixDomainSocketEndPoint(path));
        }
        catch (Exception e) when (e is SocketException or ArgumentException or IOException)
        {
            throw new McpSocketException(e.Message, e);
        }
        var request = new JsonObject { ["name"] = name, ["arguments"] = arguments.DeepClone() }.ToJsonString(McpServer.Writing);
        try
        {
            if (WriteLine(socket, request) && ReadLine(socket) is { } line
                && JsonNode.Parse(line) is JsonObject reply && McpTools.TextOf(reply, "text") is { } text)
            {
                return new McpToolResult(text, reply["isError"] is JsonValue flag && flag.TryGetValue<bool>(out var isError) && isError);
            }
        }
        catch (Exception e) when (e is SocketException or JsonException or IOException)
        {
            throw new McpSocketException("Trifora did not answer.", e);
        }
        throw new McpSocketException("Trifora did not answer.");
    }

    /// <summary>Reads up to the first newline, or the end.</summary>
    internal static string? ReadLine(Socket socket, int limit = 16 << 20)
    {
        var data = new List<byte>();
        var buffer = new byte[65536];
        while (data.Count < limit)
        {
            var count = socket.Receive(buffer);
            if (count <= 0)
            {
                break;
            }
            var newline = Array.IndexOf(buffer, (byte)'\n', 0, count);
            data.AddRange(buffer.AsSpan(0, newline >= 0 ? newline : count));
            if (newline >= 0)
            {
                break;
            }
        }
        return data.Count == 0 ? null : Encoding.UTF8.GetString([.. data]);
    }

    internal static bool WriteLine(Socket socket, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text + "\n");
        var sent = 0;
        while (sent < bytes.Length)
        {
            var count = socket.Send(bytes, sent, bytes.Length - sent, SocketFlags.None);
            if (count <= 0)
            {
                return false;
            }
            sent += count;
        }
        return true;
    }

    /// <summary>Whether the other end of a connection is this user: the folder already says so, the peer confirms it.</summary>
    internal static bool PeerIsThisUser(Socket client)
    {
        if (OperatingSystem.IsWindows())
        {
            return true;
        }
        try
        {
            if (OperatingSystem.IsLinux())
            {
                // SOL_SOCKET, SO_PEERCRED: struct ucred { pid_t pid; uid_t uid; gid_t gid; }.
                Span<byte> credentials = stackalloc byte[12];
                return client.GetRawSocketOption(1, 17, credentials) >= 8
                    && BitConverter.ToUInt32(credentials[4..8]) == UnixNative.GetUid();
            }
            return PeerNative.PeerUid(client) == UnixNative.GetUid();
        }
        catch (Exception e) when (e is SocketException or EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
    }
}

/// <summary>The app's end of the socket: each connection is one call, answered by the handler on a thread of the pool.</summary>
public sealed class McpSocketListener(string path, Func<string, JsonObject, McpToolResult> handler) : IDisposable
{
    private readonly Lock _lock = new();
    private Socket? _socket;
    private CancellationTokenSource? _stopping;

    public string Path { get; } = path;

    public bool IsListening
    {
        get
        {
            lock (_lock)
            {
                return _socket is not null;
            }
        }
    }

    public void Start()
    {
        if (IsListening)
        {
            return;
        }
        McpSocket.PrepareFolder(Path);
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            // A socket left by a copy that ended without removing it.
            File.Delete(Path);
            socket.Bind(new UnixDomainSocketEndPoint(Path));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            socket.Listen(8);
        }
        catch (Exception e) when (e is SocketException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            socket.Dispose();
            throw new McpSocketException(e.Message, e);
        }
        var stopping = new CancellationTokenSource();
        lock (_lock)
        {
            _socket = socket;
            _stopping = stopping;
        }
        // Away from the caller's thread: an app's UI thread must never be needed to accept.
        _ = Task.Run(() => AcceptLoop(socket, stopping.Token));
    }

    public void Stop()
    {
        Socket? socket;
        CancellationTokenSource? stopping;
        lock (_lock)
        {
            socket = _socket;
            stopping = _stopping;
            _socket = null;
            _stopping = null;
        }
        if (socket is null)
        {
            return;
        }
        // A blocking accept would hold the socket open: the waiting is cancelled first.
        stopping?.Cancel();
        stopping?.Dispose();
        socket.Dispose();
        try
        {
            File.Delete(Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left behind: the next start removes it.
        }
    }

    private async Task AcceptLoop(Socket socket, CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            Socket client;
            try
            {
                client = await socket.AcceptAsync(stopping).ConfigureAwait(false);
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.Interrupted && !stopping.IsCancellationRequested)
            {
                continue;
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                return;
            }
            if (!McpSocket.PeerIsThisUser(client))
            {
                client.Dispose();
                continue;
            }
            ThreadPool.QueueUserWorkItem(_ => Serve(client));
        }
    }

    private void Serve(Socket client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 30_000;
                if (McpSocket.ReadLine(client) is not { } line || JsonNode.Parse(line) is not JsonObject request
                    || McpTools.TextOf(request, "name") is not { } name)
                {
                    return;
                }
                var arguments = request["arguments"] is JsonObject given ? (JsonObject)given.DeepClone() : [];
                McpToolResult result;
                try
                {
                    result = handler(name, arguments);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    result = McpToolResult.Failure(e.Message);
                }
                var reply = new JsonObject { ["text"] = result.Text, ["isError"] = result.IsError };
                McpSocket.WriteLine(client, reply.ToJsonString(McpServer.Writing));
            }
            catch (Exception e) when (e is SocketException or JsonException or IOException or ObjectDisposedException)
            {
                // The caller went away.
            }
        }
    }

    public void Dispose() => Stop();
}

/// <summary>The user of the other end of a Unix socket on macOS.</summary>
[UnsupportedOSPlatform("windows")]
internal static partial class PeerNative
{
    public static uint? PeerUid(Socket socket)
    {
        var descriptor = (int)socket.SafeHandle.DangerousGetHandle();
        return GetPeerEid(descriptor, out var uid, out _) == 0 ? uid : null;
    }

    [LibraryImport("libc", EntryPoint = "getpeereid")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int GetPeerEid(int socket, out uint uid, out uint gid);
}
