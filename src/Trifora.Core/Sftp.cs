using System.Net.Sockets;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>
/// What a connection asks the user, from the thread that connects: whether
/// to trust a server seen for the first time, the passphrase of a key, a
/// password. Null cancels.
/// </summary>
public interface ISshPrompts
{
    bool TrustNewHost(RemoteLocation server, string keyType, string fingerprint);

    /// <param name="again">The passphrase given before was not the right one.</param>
    string? Passphrase(RemoteLocation server, string keyFile, bool again);

    /// <param name="again">The password given before was refused.</param>
    string? Password(RemoteLocation server, bool again);
}

/// <summary>
/// What one server has accepted while Trifora runs, shared by the
/// connections to it so that a job of its own does not ask again: the
/// passphrases of keys, a password, a host key trusted for this session.
/// Kept in memory only, never written anywhere.
/// </summary>
public sealed class SshLogin
{
    internal readonly Lock Gate = new();
    internal readonly Dictionary<string, string> Passphrases = new(StringComparer.Ordinal);
    internal string? Password;
    internal byte[]? TrustedKey;
    private bool _savedRead;
    internal SshTransport? Transport;
    internal bool? AcceptsCommands;

    /// <summary>The password kept for the server in the system's store, read the first time it is needed (null: none).</summary>
    public Func<string?>? SavedPassword { get; set; }

    /// <summary>Called with a password the user typed once the server has accepted it: lets the window keep it if asked to.</summary>
    public Action<string>? PasswordAccepted { get; set; }

    /// <summary>The password typed this session, else the one kept, read once.</summary>
    internal string? KnownPassword()
    {
        lock (Gate)
        {
            if (Password is null && !_savedRead)
            {
                _savedRead = true;
                Password = SavedPassword?.Invoke();
            }
            return Password;
        }
    }

    /// <summary>Forgets what was typed (Disconnect).</summary>
    public void Forget()
    {
        lock (Gate)
        {
            Passphrases.Clear();
            Password = null;
            TrustedKey = null;
            _savedRead = false;
        }
    }
}

/// <summary>How the files of a server are reached once connected.</summary>
public enum SshTransport
{
    Sftp,

    /// <summary>The server has no SFTP: its shell, with <c>ls</c>, <c>cat</c> and the rest.</summary>
    Shell,
}

/// <summary>
/// The files of a server reached with SFTP, through SSH.NET: the same on
/// macOS, Windows and Linux. The server, user, port and keys come from
/// <c>~/.ssh/config</c> as ssh would take them; the server's key is checked
/// against <c>~/.ssh/known_hosts</c>; a passphrase or a password is asked
/// through <see cref="ISshPrompts"/>.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>SFTPConnection</c>, which drives the ssh and sftp
/// of macOS through a master connection. One connection runs one call at a
/// time; jobs take a <see cref="Sibling"/> of their own. A server that offers
/// no SFTP, only a shell, is worked with through the commands of its shell
/// instead (<c>SshShell.cs</c>); commands run on an SSH connection of their
/// own to the same server, opened the first time one is asked for.
/// </remarks>
public sealed partial class SftpConnection : IRemoteFileSystem
{
    private readonly SshOptions _options;
    private readonly ISshPrompts? _prompts;
    private readonly SshLogin _login;
    private readonly Lock _gate = new();
    private readonly Lock _sshGate = new();
    private readonly CancellationTokenSource _cancel = new();
    private SftpClient? _client;
    private SshClient? _ssh;
    private volatile bool _cancelled;
    private bool _refusedHost;
    private bool _changedHost;
    private bool _unknownHost;

    public SftpConnection(RemoteLocation server, SshOptions? options = null, ISshPrompts? prompts = null, SshLogin? login = null)
    {
        Server = server.Server;
        _options = options ?? new SshOptions();
        _prompts = prompts;
        _login = login ?? new SshLogin();
    }

    public RemoteLocation Server { get; }

    /// <summary>What has been accepted, shared with the siblings.</summary>
    public SshLogin Login => _login;

    /// <summary>The user the server was entered as, once connected.</summary>
    public string? User { get; private set; }

    public bool IsConnected => _client?.IsConnected == true || (Transport == SshTransport.Shell && _ssh?.IsConnected == true);

    /// <summary>SFTP or the shell; null until the server has been reached. Shared with the siblings.</summary>
    public SshTransport? Transport
    {
        get
        {
            lock (_login.Gate)
            {
                return _login.Transport;
            }
        }
        private set
        {
            lock (_login.Gate)
            {
                _login.Transport = value;
            }
        }
    }

    /// <summary>What the panel says about how the files are reached: that the server has no SFTP.</summary>
    public string? Note => Transport == SshTransport.Shell ? L("Senza SFTP, con la shell") : null;

    public void Connect()
    {
        lock (_gate)
        {
            Ready();
        }
    }

    /// <summary>Closes the connection; the next call opens it again.</summary>
    public void Disconnect()
    {
        lock (_gate)
        {
            _client?.Dispose();
            _client = null;
            lock (_sshGate)
            {
                _ssh?.Dispose();
                _ssh = null;
            }
        }
    }

    public void Cancel()
    {
        _cancelled = true;
        _cancel.Cancel();
        foreach (BaseClient? client in new BaseClient?[] { _client, _ssh })
        {
            try
            {
                client?.Disconnect();
            }
            catch (Exception e) when (e is SshException or ObjectDisposedException or InvalidOperationException or SocketException)
            {
                // Stopping, whatever state it was in.
            }
        }
    }

    public IRemoteFileSystem Sibling() => new SftpConnection(Server, _options, _prompts, _login);

    public void Dispose()
    {
        _client?.Dispose();
        _client = null;
        _ssh?.Dispose();
        _ssh = null;
        _cancel.Dispose();
    }

    // Connecting

    /// <summary>Connected the way the server allows: SFTP, else its shell. Called with the gate held.</summary>
    private void Ready()
    {
        if (_cancelled)
        {
            throw new RemoteException(RemoteException.Reason.Cancelled);
        }
        if (Transport == SshTransport.Shell)
        {
            ShellClient();
            return;
        }
        if (_client is { IsConnected: true })
        {
            return;
        }
        _client?.Dispose();
        _client = null;
        BaseClient opened;
        try
        {
            opened = Open(shell: false);
        }
        catch (Exception e) when (e is not RemoteException)
        {
            throw Translate(e, null);
        }
        if (opened is SftpClient sftp)
        {
            _client = sftp;
            Transport = SshTransport.Sftp;
            return;
        }
        lock (_sshGate)
        {
            _ssh?.Dispose();
            _ssh = (SshClient)opened;
        }
        lock (_login.Gate)
        {
            // Through the shell: sh answers, so commands run there too.
            _login.Transport = SshTransport.Shell;
            _login.AcceptsCommands = true;
        }
    }

    /// <summary>The SFTP session; on a server with no SFTP every SFTP call is refused.</summary>
    private SftpClient Client()
    {
        Ready();
        return _client ?? throw new RemoteException(RemoteException.Reason.Failed, L("Il server non offre SFTP."));
    }

    /// <summary>Connected, and through the shell.</summary>
    private bool UsesShell()
    {
        lock (_gate)
        {
            Ready();
        }
        return Transport == SshTransport.Shell;
    }

    /// <summary>Who answers the questions of a connection being opened: nobody while it must not ask (<see cref="ShellClient"/> with quiet).</summary>
    private ISshPrompts? Asker => _quiet ? null : _prompts;

    private bool _quiet;

    /// <summary>The SSH connection that runs commands (and the files of a server with no SFTP), opened the first time.</summary>
    /// <param name="quiet">Opened only if nothing must be asked: else it is cancelled.</param>
    private SshClient ShellClient(bool quiet = false)
    {
        lock (_sshGate)
        {
            _quiet = quiet;
            try
            {
                return OpenShellClient();
            }
            finally
            {
                _quiet = false;
            }
        }
    }

    private SshClient OpenShellClient()
    {
        {
            if (_cancelled)
            {
                throw new RemoteException(RemoteException.Reason.Cancelled);
            }
            if (_ssh is { IsConnected: true } ssh)
            {
                return ssh;
            }
            _ssh?.Dispose();
            _ssh = null;
            try
            {
                _ssh = (SshClient)Open(shell: true);
            }
            catch (Exception e) when (e is not RemoteException)
            {
                throw Translate(e, null);
            }
            return _ssh;
        }
    }

    /// <summary>
    /// Opens the connection, trying in turn what needs no question (keys
    /// without a passphrase, what was typed already this session), then each
    /// key with a passphrase, asking for it, then a password.
    /// </summary>
    /// <param name="shell">An SSH connection for commands, rather than an SFTP one (which, refused by the server, becomes one).</param>
    private BaseClient Open(bool shell)
    {
        var settings = SshConfig.Load(_options.ConfigFile).Resolve(Server, _options);
        if (settings.ProxyJump is { Length: > 0 } jump && !jump.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            throw new RemoteException(RemoteException.Reason.Failed,
                L("Per arrivare a %@ si passa da un altro server (ProxyJump in ~/.ssh/config): Trifora non lo sa fare.", Server.Title));
        }
        var plain = new List<IPrivateKeySource>();
        var locked = new List<string>();
        foreach (var file in settings.IdentityFiles.Where(File.Exists))
        {
            try
            {
                plain.Add(new PrivateKeyFile(file));
            }
            catch (SshPassPhraseNullOrEmptyException)
            {
                locked.Add(file);
            }
            catch (Exception e) when (e is SshException or IOException or UnauthorizedAccessException or ArgumentException or FormatException or NotSupportedException or System.Security.Cryptography.CryptographicException)
            {
                // A key Trifora cannot read is left out, as ssh leaves out one it cannot use.
            }
        }
        string? refusal = null;
        BaseClient? Try(params AuthenticationMethod[] methods) => TryAgain(null, methods);
        BaseClient? TryAgain(Func<AuthenticationMethod[]>? again, params AuthenticationMethod[] methods)
        {
            try
            {
                return Attempt(settings, methods, again, shell);
            }
            catch (SshAuthenticationException e)
            {
                refusal = e.Message;
                return null;
            }
        }
        var user = settings.User;
        // Keys without a passphrase first; with none, a first try that only checks the server
        // and learns how it lets in, before anything is asked.
        if (Try(new PrivateKeyAuthenticationMethod(user, [.. plain])) is { } byKey)
        {
            return byKey;
        }
        // What was typed already for this server, before asking anything.
        Dictionary<string, string> passphrases;
        string? password;
        lock (_login.Gate)
        {
            passphrases = new Dictionary<string, string>(_login.Passphrases, StringComparer.Ordinal);
        }
        password = _login.KnownPassword();
        foreach (var file in locked.Where(passphrases.ContainsKey))
        {
            if (Unlock(file, passphrases[file]) is { } key && Try(new PrivateKeyAuthenticationMethod(user, key)) is { } byRemembered)
            {
                return byRemembered;
            }
        }
        if (password is not null && Try(PasswordMethods(user, password)) is { } byRememberedPassword)
        {
            return byRememberedPassword;
        }
        foreach (var file in locked.Where(f => !passphrases.ContainsKey(f)))
        {
            if (refusal is not null && !Offers(refusal, "publickey"))
            {
                break;
            }
            for (var round = 0; round < 3; round++)
            {
                var again = round > 0;
                var typed = Ask(() => Asker?.Passphrase(Server, file, again));
                if (Unlock(file, typed) is not { } key)
                {
                    continue;
                }
                if (Try(new PrivateKeyAuthenticationMethod(user, key)) is { } byLocked)
                {
                    lock (_login.Gate)
                    {
                        _login.Passphrases[file] = typed;
                    }
                    return byLocked;
                }
                break;
            }
        }
        if (refusal is null || Offers(refusal, "keyboard-interactive"))
        {
            // The password is asked only when the server asks for it: one it
            // cannot reach, or that wants keys only, is said without asking.
            var asked = 0;
            var cancelled = false;
            string? given = null;
            var interactive = new KeyboardInteractiveAuthenticationMethod(user);
            interactive.AuthenticationPrompt += (_, e) =>
            {
                foreach (var prompt in e.Prompts)
                {
                    var answer = cancelled ? null : Asker?.Password(Server, asked++ > 0);
                    cancelled |= answer is null;
                    given = answer ?? given;
                    prompt.Response = answer ?? "";
                }
            };
            // A second connection (a server with no SFTP) gives again what was typed, without asking.
            var byInteractive = TryAgain(() => given is null ? [interactive] : PasswordMethods(user, given), interactive);
            if (cancelled)
            {
                byInteractive?.Dispose();
                throw new RemoteException(RemoteException.Reason.Cancelled);
            }
            if (byInteractive is not null)
            {
                if (given is not null)
                {
                    lock (_login.Gate)
                    {
                        _login.Password = given;
                    }
                    _login.PasswordAccepted?.Invoke(given);
                }
                return byInteractive;
            }
        }
        if (Asker is { } asker && refusal is not null && Offers(refusal, "password"))
        {
            for (var round = 0; round < 3; round++)
            {
                var typed = Ask(() => asker.Password(Server, round > 0));
                if (Try(new PasswordAuthenticationMethod(user, typed)) is { } byPassword)
                {
                    lock (_login.Gate)
                    {
                        _login.Password = typed;
                    }
                    _login.PasswordAccepted?.Invoke(typed);
                    return byPassword;
                }
            }
        }
        throw new RemoteException(RemoteException.Reason.AuthenticationFailed,
            L("%@ non ha accettato né le chiavi né la password.", Server.Title) + (refusal is null ? "" : "\n\n" + refusal));
    }

    /// <summary>An answer of the user; none cancels.</summary>
    private static string Ask(Func<string?> question) =>
        question() ?? throw new RemoteException(RemoteException.Reason.Cancelled);

    /// <summary>Whether a refusal ("Permission denied (publickey,password).") lists a method.</summary>
    private static bool Offers(string refusal, string method) => refusal.Contains(method, StringComparison.OrdinalIgnoreCase);

    private static PrivateKeyFile? Unlock(string file, string passphrase)
    {
        try
        {
            return new PrivateKeyFile(file, passphrase);
        }
        catch (Exception e) when (e is SshException or ArgumentException or FormatException or System.Security.Cryptography.CryptographicException or InvalidOperationException)
        {
            // Not the right passphrase.
            return null;
        }
    }

    private static AuthenticationMethod[] PasswordMethods(string user, string password)
    {
        var interactive = new KeyboardInteractiveAuthenticationMethod(user);
        interactive.AuthenticationPrompt += (_, e) =>
        {
            foreach (var prompt in e.Prompts)
            {
                prompt.Response = password;
            }
        };
        return [new PasswordAuthenticationMethod(user, password), interactive];
    }

    /// <param name="again">The methods for a second connection when the server refuses SFTP: what was typed, not asked again.</param>
    private BaseClient Attempt(SshHostSettings settings, AuthenticationMethod[] methods, Func<AuthenticationMethod[]>? again, bool shell)
    {
        var info = new ConnectionInfo(settings.HostName, settings.Port, settings.User, methods) { Timeout = _options.ConnectTimeout };
        var knownHosts = settings.KnownHostsFile ?? _options.KnownHostsFile;
        var entry = KnownHosts.EntryName(settings.HostKeyAlias ?? settings.HostName, settings.Port);
        PreferKnownKeyTypes(info, KnownHosts.KeyTypes(knownHosts, entry));
        BaseClient client = shell
            ? new SshClient(info)
            : new SftpClient(info) { OperationTimeout = TimeSpan.FromMinutes(10) };
        client.KeepAliveInterval = TimeSpan.FromSeconds(30);
        client.HostKeyReceived += (_, e) => e.CanTrust = Trust(e.HostKey, knownHosts, entry, settings.StrictHostKeyChecking);
        _refusedHost = _changedHost = _unknownHost = false;
        try
        {
            client.Connect();
        }
        catch (SshException e) when (!shell && !_refusedHost && !_changedHost && !_unknownHost && IsSubsystemRefusal(e))
        {
            // In, but no SFTP: the same server through its shell, with the same keys or password.
            client.Dispose();
            return Attempt(settings, again?.Invoke() ?? methods, null, shell: true);
        }
        catch (Exception) when (_refusedHost)
        {
            client.Dispose();
            throw new RemoteException(RemoteException.Reason.Cancelled);
        }
        catch (Exception) when (_changedHost)
        {
            client.Dispose();
            throw new RemoteException(RemoteException.Reason.HostKeyChanged,
                L("La chiave del server %1$@ non è quella che conosci: qualcuno potrebbe fingersi lui. Se è cambiata davvero, togli la vecchia da %2$@.", Server.Title, knownHosts));
        }
        catch (Exception) when (_unknownHost)
        {
            client.Dispose();
            throw new RemoteException(RemoteException.Reason.HostKeyChanged, L("%@ non è tra i server conosciuti, e ~/.ssh/config vuole che lo sia.", Server.Title));
        }
        catch
        {
            client.Dispose();
            throw;
        }
        User = settings.User;
        return client;
    }

    /// <summary>What SSH.NET says when the server lets in but refuses the SFTP subsystem.</summary>
    private static bool IsSubsystemRefusal(SshException e) =>
        e is not SshAuthenticationException && e.Message.StartsWith("Subsystem ", StringComparison.Ordinal);

    /// <summary>The types of key known for the server are asked for first, as ssh does: another one would look new.</summary>
    private static void PreferKnownKeyTypes(ConnectionInfo info, IReadOnlyList<string> known)
    {
        if (known.Count == 0)
        {
            return;
        }
        static string TypeOf(string algorithm) =>
            algorithm.StartsWith("rsa-sha2-", StringComparison.Ordinal) ? "ssh-rsa" : algorithm.Replace("-cert-v01@openssh.com", "", StringComparison.Ordinal);
        var all = info.HostKeyAlgorithms.ToList();
        var first = all.Where(a => known.Contains(TypeOf(a.Key))).ToList();
        info.HostKeyAlgorithms.Clear();
        foreach (var algorithm in first.Concat(all.Except(first)))
        {
            info.HostKeyAlgorithms.Add(algorithm.Key, algorithm.Value);
        }
    }

    /// <summary>The server's key: known, trusted this session, or new and accepted by the user (then remembered as ssh does).</summary>
    private bool Trust(byte[] key, string knownHosts, string entry, string? strict)
    {
        lock (_login.Gate)
        {
            if (_login.TrustedKey is { } trusted && trusted.AsSpan().SequenceEqual(key))
            {
                return true;
            }
        }
        var type = KnownHosts.KeyType(key);
        switch (KnownHosts.Check(knownHosts, entry, type, key))
        {
            case KnownHosts.Verdict.Known:
                return true;
            case KnownHosts.Verdict.Changed:
                _changedHost = true;
                return false;
        }
        if (strict == "yes")
        {
            _unknownHost = true;
            return false;
        }
        if (strict is not ("no" or "off" or "accept-new") && Asker?.TrustNewHost(Server, type, KnownHosts.Fingerprint(key)) != true)
        {
            _refusedHost = true;
            return false;
        }
        lock (_login.Gate)
        {
            _login.TrustedKey = key;
        }
        try
        {
            KnownHosts.Add(knownHosts, entry, type, key);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Not remembered for the next time: still trusted until Trifora quits.
        }
        return true;
    }

    /// <summary>What went wrong, said for the user.</summary>
    private RemoteException Translate(Exception e, string? path)
    {
        if (_cancelled || e is OperationCanceledException)
        {
            return new RemoteException(RemoteException.Reason.Cancelled);
        }
        var name = path is null ? "" : RemoteTransfer.LastName(path);
        return e switch
        {
            RemoteException remote => remote,
            SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } =>
                new RemoteException(RemoteException.Reason.HostUnknown, L("Non trovo il server «%@»: controlla il nome.", Server.Host), e),
            SocketException { SocketErrorCode: SocketError.ConnectionRefused } =>
                new RemoteException(RemoteException.Reason.Refused, L("%@ rifiuta la connessione: sulla porta %d non risponde nessun server SSH.", Server.Host, Server.Port ?? 22), e),
            SocketException { SocketErrorCode: SocketError.TimedOut } or SshOperationTimeoutException or TimeoutException =>
                new RemoteException(RemoteException.Reason.Timeout, L("%@ non ha risposto in tempo.", Server.Title), e),
            SocketException socket => new RemoteException(RemoteException.Reason.Failed, L("Connessione a %@ non riuscita: %@", Server.Title, socket.Message), e),
            SshAuthenticationException => new RemoteException(RemoteException.Reason.AuthenticationFailed, L("%@ non ha accettato né le chiavi né la password.", Server.Title), e),
            SftpPathNotFoundException => new RemoteException(RemoteException.Reason.Failed, L("«%@» non c'è più sul server.", name), e),
            SftpPermissionDeniedException => new RemoteException(RemoteException.Reason.Failed, L("Non hai il permesso di accedere a «%@» sul server.", name), e),
            SshConnectionException or ObjectDisposedException => new RemoteException(RemoteException.Reason.Failed, L("La connessione con %@ si è interrotta.", Server.Title), e),
            ProxyException or SshException => new RemoteException(RemoteException.Reason.Failed, path is null ? e.Message : name + ": " + e.Message, e),
            IOException or UnauthorizedAccessException => new RemoteException(RemoteException.Reason.Failed, e.Message, e),
            _ => new RemoteException(RemoteException.Reason.Failed, e.Message, e),
        };
    }

    /// <summary>Runs a call on the connection, opening it if needed; failures said for the user.</summary>
    private T Run<T>(string? path, Func<SftpClient, T> call)
    {
        lock (_gate)
        {
            var client = Client();
            try
            {
                return call(client);
            }
            catch (Exception e) when (e is not RemoteException)
            {
                throw Translate(e, path);
            }
        }
    }

    private void Run(string? path, Action<SftpClient> call) => Run<bool>(path, client =>
    {
        call(client);
        return true;
    });

    // Reading

    public string Home() => UsesShell() ? ShellHome() : Run(null, client => client.WorkingDirectory is { Length: > 0 } home ? home : "/");

    public IReadOnlyList<RemoteEntry> List(string path) => UsesShell() ? ShellList(path) : Run(path, client => ListWith(client, path));

    private static List<RemoteEntry> ListWith(SftpClient client, string path)
    {
        var entries = new List<RemoteEntry>();
        foreach (var file in client.ListDirectory(path))
        {
            if (file.Name is "." or "..")
            {
                continue;
            }
            var isDirectory = file.IsDirectory || (file.IsSymbolicLink && LeadsToFolder(client, file.FullName));
            entries.Add(new RemoteEntry(file.Name, isDirectory, file.IsSymbolicLink, isDirectory ? 0 : file.Length, file.LastWriteTime, Permissions(file.Attributes)));
        }
        return entries;
    }

    /// <summary>Whether a link leads to a folder: its path with "/." names the folder only then.</summary>
    private static bool LeadsToFolder(SftpClient client, string link)
    {
        try
        {
            return client.GetAttributes(RemoteTransfer.Join(link, ".")).IsDirectory;
        }
        catch (Exception e) when (e is SshException or SftpPathNotFoundException or SftpPermissionDeniedException)
        {
            return false;
        }
    }

    /// <summary><c>rwxr-xr-x</c>, as <c>ls -l</c> writes them.</summary>
    private static string Permissions(SftpFileAttributes a) => string.Concat(
        a.OwnerCanRead ? "r" : "-", a.OwnerCanWrite ? "w" : "-", a.OwnerCanExecute ? "x" : "-",
        a.GroupCanRead ? "r" : "-", a.GroupCanWrite ? "w" : "-", a.GroupCanExecute ? "x" : "-",
        a.OthersCanRead ? "r" : "-", a.OthersCanWrite ? "w" : "-", a.OthersCanExecute ? "x" : "-");

    /// <summary>Everything under the folder <paramref name="root"/>, a level at a time. Folders that cannot be read are left out, and links to folders.</summary>
    public IReadOnlyList<RemoteTreeEntry> Tree(string root) => UsesShell() ? ShellTree(root) : Run(root, client =>
    {
        var entries = new List<RemoteTreeEntry>();
        var level = new List<(string Path, string Relative)> { (root, "") };
        while (level.Count > 0)
        {
            var next = new List<(string Path, string Relative)>();
            foreach (var (folder, relative) in level)
            {
                List<RemoteEntry> listed;
                try
                {
                    listed = ListWith(client, folder);
                }
                catch (Exception e) when (e is SftpPermissionDeniedException or SftpPathNotFoundException)
                {
                    continue;
                }
                foreach (var entry in listed)
                {
                    if (entry.IsSymlink && entry.IsDirectory)
                    {
                        continue;
                    }
                    var path = RemoteTransfer.Join(folder, entry.Name);
                    var inner = relative.Length == 0 ? entry.Name : relative + "/" + entry.Name;
                    entries.Add(new RemoteTreeEntry(path, inner, entry.IsDirectory, entry.Size, entry.Modified));
                    if (entry.IsDirectory)
                    {
                        next.Add((path, inner));
                    }
                }
            }
            level = next;
        }
        return entries;
    });

    // Copying

    public void Perform(IReadOnlyList<TransferStep> steps, Action<TransferStep, double> onProgress)
    {
        if (UsesShell())
        {
            ShellPerform(steps, onProgress);
            return;
        }
        foreach (var step in steps.Where(s => s.Kind == TransferStep.StepKind.MakeLocalFolder))
        {
            Directory.CreateDirectory(step.Target);
        }
        foreach (var step in steps.Where(s => s.Kind == TransferStep.StepKind.MakeRemoteFolder))
        {
            Run(step.Target, client => MakeFolderIfMissing(client, step.Target));
        }
        var (copies, before, total) = RemoteTransfer.Weights(steps);
        var lastReport = 0L;
        for (var i = 0; i < copies.Count; i++)
        {
            var step = copies[i];
            var start = before[i];
            onProgress(step, start / total);
            lastReport = Environment.TickCount64;
            void Moved(ulong bytes)
            {
                // Within a file, a few times a second.
                var now = Environment.TickCount64;
                if (now - lastReport >= 150)
                {
                    lastReport = now;
                    onProgress(step, (start + Math.Min((long)bytes, Math.Max(step.Size, 1))) / total);
                }
            }
            if (step.Kind == TransferStep.StepKind.Download)
            {
                Run(step.Source, client => DownloadFile(client, step.Source, step.Target, Moved));
            }
            else
            {
                Run(step.Target, client => UploadFile(client, step.Source, step.Target, Moved));
            }
        }
    }

    private void DownloadFile(SftpClient client, string source, string target, Action<ulong> moved)
    {
        var attributes = client.GetAttributes(source);
        if (System.IO.Path.GetDirectoryName(target) is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
        }
        using (var stream = new CancellableStream(File.Create(target), () => _cancelled))
        {
            client.DownloadFile(source, stream, moved);
        }
        File.SetLastWriteTimeUtc(target, attributes.LastWriteTimeUtc);
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                File.SetUnixFileMode(target, LocalMode(attributes));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static UnixFileMode LocalMode(SftpFileAttributes a)
    {
        var mode = UnixFileMode.None;
        void Bit(bool on, UnixFileMode bit)
        {
            if (on)
            {
                mode |= bit;
            }
        }
        Bit(a.OwnerCanRead, UnixFileMode.UserRead);
        Bit(a.OwnerCanWrite, UnixFileMode.UserWrite);
        Bit(a.OwnerCanExecute, UnixFileMode.UserExecute);
        Bit(a.GroupCanRead, UnixFileMode.GroupRead);
        Bit(a.GroupCanWrite, UnixFileMode.GroupWrite);
        Bit(a.GroupCanExecute, UnixFileMode.GroupExecute);
        Bit(a.OthersCanRead, UnixFileMode.OtherRead);
        Bit(a.OthersCanWrite, UnixFileMode.OtherWrite);
        Bit(a.OthersCanExecute, UnixFileMode.OtherExecute);
        // A copy the owner could not read back would be of no use.
        return mode | UnixFileMode.UserRead;
    }

    private void UploadFile(SftpClient client, string source, string target, Action<ulong> moved)
    {
        using (var stream = new CancellableStream(File.OpenRead(source), () => _cancelled))
        {
            client.UploadFile(stream, target, true, moved);
        }
        client.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source));
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(source);
            short Digit(UnixFileMode r, UnixFileMode w, UnixFileMode x) =>
                (short)((mode.HasFlag(r) ? 4 : 0) + (mode.HasFlag(w) ? 2 : 0) + (mode.HasFlag(x) ? 1 : 0));
            client.ChangePermissions(target, (short)(
                100 * Digit(UnixFileMode.UserRead, UnixFileMode.UserWrite, UnixFileMode.UserExecute)
                + 10 * Digit(UnixFileMode.GroupRead, UnixFileMode.GroupWrite, UnixFileMode.GroupExecute)
                + Digit(UnixFileMode.OtherRead, UnixFileMode.OtherWrite, UnixFileMode.OtherExecute)));
        }
    }

    /// <summary>A folder that is there already is no error.</summary>
    private static void MakeFolderIfMissing(SftpClient client, string path)
    {
        try
        {
            client.CreateDirectory(path);
        }
        catch (SshException) when (Exists(client, path) is true)
        {
        }
    }

    /// <summary>True for a folder, false for a file, null when nothing is there.</summary>
    private static bool? Exists(SftpClient client, string path)
    {
        try
        {
            return client.GetAttributes(path).IsDirectory;
        }
        catch (SftpPathNotFoundException)
        {
            return null;
        }
    }

    public void RemoveSources(IReadOnlyList<TransferStep> steps)
    {
        if (UsesShell())
        {
            ShellRemoveSources(steps);
            return;
        }
        var (files, folders) = RemoteTransfer.Removals(steps);
        foreach (var file in files)
        {
            Run(file, client =>
            {
                try
                {
                    client.DeleteFile(file);
                }
                catch (SftpPathNotFoundException)
                {
                }
            });
        }
        foreach (var folder in folders)
        {
            Run(folder, client =>
            {
                try
                {
                    client.DeleteDirectory(folder);
                }
                catch (SshException)
                {
                    // Something skipped is still in it: it stays.
                }
            });
        }
    }

    public void MakeDirectory(string path)
    {
        this.RefuseTaken(path);
        if (UsesShell())
        {
            RunShell(ShellScript.MakeDirectory(path));
            return;
        }
        Run(path, client => client.CreateDirectory(path));
    }

    public void Rename(IReadOnlyList<(string From, string To)> moves)
    {
        if (UsesShell())
        {
            ShellRename(moves);
            return;
        }
        foreach (var (from, to) in moves)
        {
            Run(from, client =>
            {
                if (Exists(client, to) is not null)
                {
                    throw new RemoteException(RemoteException.Reason.Failed, L("«%@» esiste già.", RemoteTransfer.LastName(to)));
                }
                client.RenameFile(from, to);
            });
        }
    }

    public void Remove(IReadOnlyList<(string Path, bool IsDirectory)> items, Action<string> onItem)
    {
        if (UsesShell())
        {
            ShellRemove(items, onItem);
            return;
        }
        foreach (var (path, isDirectory) in items)
        {
            onItem(RemoteTransfer.LastName(path));
            Run(path, client => Delete(client, path, isDirectory));
        }
    }

    private void Delete(SftpClient client, string path, bool isDirectory)
    {
        if (_cancelled)
        {
            throw new RemoteException(RemoteException.Reason.Cancelled);
        }
        if (!isDirectory || client.GetAttributes(path).IsSymbolicLink)
        {
            client.DeleteFile(path);
            return;
        }
        foreach (var file in client.ListDirectory(path).Where(f => f.Name is not ("." or "..")))
        {
            Delete(client, file.FullName, file.IsDirectory);
        }
        client.DeleteDirectory(path);
    }

    public void Download(IReadOnlyList<string> paths, string directory, Action<string> onItem)
    {
        if (UsesShell())
        {
            ShellDownload(paths, directory, onItem);
            return;
        }
        foreach (var path in paths)
        {
            var name = RemoteTransfer.LastName(path);
            onItem(name);
            var attributes = Run(path, client => client.GetAttributes(path));
            var item = new RemoteTreeEntry(path, name, attributes.IsDirectory, attributes.Size, attributes.LastWriteTime);
            var trees = new Dictionary<string, IReadOnlyList<RemoteTreeEntry>>(StringComparer.Ordinal);
            if (item.IsDirectory)
            {
                trees[path] = Tree(path);
            }
            Perform(RemoteTransfer.DownloadSteps([item], trees, directory), (_, _) => { });
        }
    }
}

/// <summary>A stream that stops at the next read or write once its job is cancelled: SSH.NET's copies have no other way to stop.</summary>
internal sealed class CancellableStream(Stream inner, Func<bool> cancelled) : Stream
{
    private void Check()
    {
        if (cancelled())
        {
            throw new OperationCanceledException();
        }
    }

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => inner.Length;

    public override long Position
    {
        get => inner.Position;
        set => inner.Position = value;
    }

    public override void Flush() => inner.Flush();

    public override int Read(byte[] buffer, int offset, int count)
    {
        Check();
        return inner.Read(buffer, offset, count);
    }

    public override int Read(Span<byte> buffer)
    {
        Check();
        return inner.Read(buffer);
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Check();
        return inner.ReadAsync(buffer, cancellationToken);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        Check();
        return inner.ReadAsync(buffer, offset, count, cancellationToken);
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        Check();
        inner.Write(buffer, offset, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        Check();
        inner.Write(buffer);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Check();
        return inner.WriteAsync(buffer, cancellationToken);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        Check();
        return inner.WriteAsync(buffer, offset, count, cancellationToken);
    }

    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

    public override void SetLength(long value) => inner.SetLength(value);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }
        base.Dispose(disposing);
    }
}
