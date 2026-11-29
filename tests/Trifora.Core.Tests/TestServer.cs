using System.Diagnostics;
using System.Net.Sockets;
using Trifora.Core;

namespace Trifora.TestSupport;

/// <summary>
/// A private ssh server on localhost, as the user, with keys made for the
/// test: the connection, listings and every operation on a real server.
/// Where sshd or ssh-keygen are not there (Windows, a CI runner without
/// them) or cannot start, the tests that need it are skipped.
/// </summary>
/// <remarks>As Bifora's <c>TestServer</c> in <c>SFTPTests.swift</c>: the tests give their own keys, known hosts and configuration, never the user's.</remarks>
internal sealed class TestServer : IDisposable
{
    private const string Keygen = "/usr/bin/ssh-keygen";
    private const string Daemon = "/usr/sbin/sshd";
    public const string Passphrase = "secret-phrase";

    private readonly string _pidFile;

    private TestServer(string root, int port)
    {
        Root = root;
        Port = port;
        _pidFile = Path.Combine(root, "sshd.pid");
    }

    /// <summary>The folder of the test: keys, configuration, and the files the server shows.</summary>
    public string Root { get; }

    public int Port { get; }

    public string User { get; } = Environment.UserName;

    public string PathOf(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>A path of the test folder as the server writes it.</summary>
    public string RemotePath(string relative) => (Root + "/" + relative).Replace('\\', '/');

    public string File(string relative, string content = "x")
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    public string Dir(string relative) => Directory.CreateDirectory(PathOf(relative)).FullName;

    public string? Read(string relative) => System.IO.File.Exists(PathOf(relative)) ? System.IO.File.ReadAllText(PathOf(relative)) : null;

    public bool Exists(string relative) => System.IO.File.Exists(PathOf(relative)) || Directory.Exists(PathOf(relative));

    public RemoteLocation Location(string path = "") => new() { User = User, Host = "127.0.0.1", Port = Port, Path = path };

    /// <summary>What a connection to this server reads: the test's own files, never <c>~/.ssh</c>.</summary>
    public SshOptions Options(string key = "client") => new()
    {
        ConfigFile = PathOf("ssh_config"),
        KnownHostsFile = PathOf("known_hosts"),
        IdentityFiles = [PathOf(key)],
        UseDefaultKeys = false,
        DefaultUser = User,
        ConnectTimeout = TimeSpan.FromSeconds(10),
    };

    /// <summary>A server ready to take connections, or the test skipped.</summary>
    /// <param name="sftp">False: a server that offers only its shell, with no <c>Subsystem sftp</c> line.</param>
    /// <param name="onlySftp">A server that offers nothing else (<c>ForceCommand internal-sftp</c>): no commands.</param>
    public static TestServer Start(bool sftp = true, bool onlySftp = false)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The test server is OpenSSH's sshd of macOS and Linux.");
        Assert.SkipUnless(System.IO.File.Exists(Keygen) && System.IO.File.Exists(Daemon), "No sshd or ssh-keygen here.");
        var root = Path.GetFullPath(Directory.CreateTempSubdirectory("TriforaSsh-").FullName);
        TestServer? server = null;
        try
        {
            foreach (var (name, phrase) in new[] { ("hostkey", ""), ("client", ""), ("locked", Passphrase), ("stranger", "") })
            {
                Assert.SkipUnless(Run(Keygen, "-q", "-t", "ed25519", "-N", phrase, "-C", "trifora-test", "-f", Path.Combine(root, name)) == 0, "ssh-keygen failed.");
            }
            System.IO.File.WriteAllText(Path.Combine(root, "authorized_keys"),
                System.IO.File.ReadAllText(Path.Combine(root, "client.pub")) + System.IO.File.ReadAllText(Path.Combine(root, "locked.pub")));
            for (var attempt = 0; attempt < 3 && server is null; attempt++)
            {
                var port = Random.Shared.Next(20_000, 30_000);
                var candidate = new TestServer(root, port);
                System.IO.File.WriteAllText(Path.Combine(root, "sshd_config"), $"""
                    Port {port}
                    ListenAddress 127.0.0.1
                    HostKey {Path.Combine(root, "hostkey")}
                    PidFile {candidate._pidFile}
                    AuthorizedKeysFile {Path.Combine(root, "authorized_keys")}
                    PasswordAuthentication no
                    KbdInteractiveAuthentication no
                    UsePAM no
                    StrictModes no
                    {(sftp ? "Subsystem sftp internal-sftp" : "")}
                    {(onlySftp ? "ForceCommand internal-sftp" : "")}

                    """);
                if (Run(Daemon, "-f", Path.Combine(root, "sshd_config")) == 0 && candidate.WaitUntilListening())
                {
                    server = candidate;
                }
                else
                {
                    candidate.Stop();
                }
            }
            Assert.SkipWhen(server is null, "sshd did not start here.");
            return server!;
        }
        finally
        {
            if (server is null)
            {
                Remove(root);
            }
        }
    }

    private bool WaitUntilListening()
    {
        for (var i = 0; i < 50; i++)
        {
            if (System.IO.File.Exists(_pidFile))
            {
                try
                {
                    using var socket = new TcpClient();
                    socket.Connect("127.0.0.1", Port);
                    return true;
                }
                catch (SocketException)
                {
                }
            }
            Thread.Sleep(100);
        }
        return false;
    }

    /// <summary>The line known_hosts has for this server, as ssh writes it.</summary>
    public string KnownHostsLine()
    {
        var words = System.IO.File.ReadAllText(PathOf("hostkey.pub")).Split(' ');
        return $"[127.0.0.1]:{Port} {words[0]} {words[1]}";
    }

    private static int Run(string tool, params string[] arguments)
    {
        var start = new ProcessStartInfo(tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        try
        {
            using var process = Process.Start(start)!;
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return -1;
        }
    }

    private void Stop()
    {
        try
        {
            if (System.IO.File.Exists(_pidFile) && int.TryParse(System.IO.File.ReadAllText(_pidFile).Trim(), out var pid))
            {
                using var process = Process.GetProcessById(pid);
                process.Kill();
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            // Gone already.
        }
    }

    private static void Remove(string root)
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        Stop();
        Remove(Root);
    }
}

/// <summary>Answers what a connection asks as a test says, and remembers the questions.</summary>
internal sealed class ScriptedPrompts : ISshPrompts
{
    public bool TrustHosts { get; set; } = true;
    public Queue<string?> Passphrases { get; } = [];
    public Queue<string?> Passwords { get; } = [];
    public List<string> Asked { get; } = [];

    public bool TrustNewHost(RemoteLocation server, string keyType, string fingerprint)
    {
        Asked.Add($"host:{keyType}:{fingerprint}");
        return TrustHosts;
    }

    public string? Passphrase(RemoteLocation server, string keyFile, bool again)
    {
        Asked.Add($"passphrase:{Path.GetFileName(keyFile)}:{again}");
        return Passphrases.Count > 0 ? Passphrases.Dequeue() : null;
    }

    public string? Password(RemoteLocation server, bool again)
    {
        Asked.Add($"password:{again}");
        return Passwords.Count > 0 ? Passwords.Dequeue() : null;
    }
}
