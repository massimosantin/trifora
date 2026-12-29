using System.Net;
using System.Net.Sockets;
using Trifora.TestSupport;
using static Trifora.Core.Texts;

namespace Trifora.Core.Tests;

/// <summary>Bifora's <c>SFTPParsingTests</c>, and the addresses as panels keep them.</summary>
public class RemoteLocationTests
{
    [Fact]
    public void Reads_addresses()
    {
        Assert.Equal(new RemoteLocation { User = "me", Host = "example.com", Port = 2222, Path = "/var/www" }, RemoteLocation.Parse("sftp://me@example.com:2222/var/www"));
        Assert.Equal(new RemoteLocation { User = "me", Host = "example.com", Path = "/srv/data" }, RemoteLocation.Parse("me@example.com:/srv/data"));
        Assert.Equal(new RemoteLocation { Host = "example.com", Port = 2200 }, RemoteLocation.Parse("example.com:2200"));
        Assert.Equal(new RemoteLocation { Host = "myserver" }, RemoteLocation.Parse("myserver"));
        Assert.Null(RemoteLocation.Parse("host:relative"));
        Assert.Null(RemoteLocation.Parse(""));
        Assert.Null(RemoteLocation.Parse("two words"));

        var location = new RemoteLocation { User = "me", Host = "example.com", Port = 2222, Path = "/a dir/b" };
        Assert.Equal("sftp://me@example.com:2222/a%20dir/b", location.Uri.AbsoluteUri);
        Assert.Equal(location, RemoteLocation.FromUri(location.Uri));
        Assert.Equal("", RemoteLocation.FromUri(new Uri("sftp://example.com"))?.Path);
        Assert.Equal("me@example.com:2222", location.Title);
        Assert.Equal("b", location.Name);
        Assert.Equal("/a dir/b/c.txt", location.Child("c.txt").Path);
        Assert.Equal("/a dir", location.Parent?.Path);
        Assert.Equal("/", new RemoteLocation { Host = "h", Path = "/x" }.Parent?.Path);
        Assert.Null(new RemoteLocation { Host = "h", Path = "/" }.Parent);
        Assert.Null(RemoteLocation.FromUri(new Uri("file:///tmp")));
    }

    [Fact]
    public void Keeps_the_address_as_it_reads()
    {
        var location = RemoteLocation.Parse("sftp://me@example.com:2222/a dir/[1]*.txt")!;
        Assert.Equal("/a dir/[1]*.txt", location.Path);
        Assert.Equal("sftp://me@example.com:2222/a dir/[1]*.txt", location.Address);
        Assert.Equal(location, RemoteLocation.Parse(location.Address));
        Assert.Equal("sftp://example.com", RemoteLocation.Parse("example.com")!.Address);
        Assert.Equal("/a/c", RemoteLocation.Parse("sftp://h//a/./b/../c/")!.Path);
        Assert.Equal("::1", RemoteLocation.Parse("sftp://me@[::1]:22/x")!.Host);
        Assert.Equal("sftp://me@[::1]:22/x", RemoteLocation.Parse("sftp://me@[::1]:22/x")!.Address);
        Assert.Null(RemoteLocation.Parse("sftp://host:99999/x"));
        Assert.True(new RemoteLocation { Host = "h", Path = "/a/b" }.IsInside(new RemoteLocation { Host = "h", Path = "/a" }));
        Assert.False(new RemoteLocation { Host = "h", Path = "/ab" }.IsInside(new RemoteLocation { Host = "h", Path = "/a" }));
    }

    [Fact]
    public void Paths_take_addresses_too()
    {
        const string address = "sftp://me@host:2222/srv/www";
        Assert.Equal(address, Paths.Standardize(address + "/"));
        Assert.Equal("sftp://me@host:2222/srv", Paths.Parent(address));
        Assert.Equal("sftp://me@host:2222/", Paths.Parent("sftp://me@host:2222/srv"));
        Assert.Null(Paths.Parent("sftp://me@host:2222/"));
        Assert.Equal("www", Paths.LastComponent(address));
        Assert.Equal("me@host:2222", Paths.LastComponent("sftp://me@host:2222/"));
        Assert.True(Paths.IsInside(address + "/a", address));
        Assert.False(Paths.IsInside("/srv/www/a", address));
        Assert.True(Paths.Same(address, address + "/"));
        Assert.False(Paths.Same("docker://web/srv/www", address));
    }

    [Fact]
    public void Reads_listings()
    {
        var now = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Local);
        const string output = """
            sftp> ls -an /home/me
            drwxr-xr-x    ? 501      20            256 Nov 28 20:59 /home/me/.
            drwxr-xr-x    ? 0        0             448 Nov 20 09:00 /home/me/..
            drwxr-xr-x    ? 501      20             96 Nov 28 20:59 /home/me/dir one
            -rw-r--r--    ? 501      20           1234 Jan  1  2023 /home/me/hello.txt
            lrwxr-xr-x    ? 501      20              9 Dec 31 23:59 /home/me/link
            -rw-------    ? 501      20              2 Mar  4 10:05 /home/me/.secret
            garbage
            """;
        var entries = LsListing.Parse(output, now);
        Assert.Equal(["dir one", "hello.txt", "link", ".secret"], entries.Select(e => e.Name));
        Assert.Equal([true, false, false, false], entries.Select(e => e.IsDirectory));
        Assert.True(entries[2].IsSymlink);
        Assert.Equal(1234, entries[1].Size);
        Assert.Equal("rw-r--r--", entries[1].Permissions);
        Assert.Equal(2023, entries[1].Modified!.Value.Year);
        // December 31 with an hour, seen in November: last year.
        Assert.Equal(2025, entries[2].Modified!.Value.Year);
        Assert.Equal(2026, entries[3].Modified!.Value.Year);
        Assert.Equal(new DateTime(2026, 3, 4, 10, 5, 0), entries[3].Modified!.Value);
    }
}

/// <summary>Bifora's <c>SFTPTransferTests</c>: copies planned file by file.</summary>
public class RemoteTransferTests
{
    [Fact]
    public void Plans_downloads_and_uploads()
    {
        var tree = new List<RemoteTreeEntry>
        {
            new("/srv/site/css", "css", true, 0, null),
            new("/srv/site/css/a b.css", "css/a b.css", false, 10, null),
            new("/srv/site/index.html", "index.html", false, 20, null),
        };
        var local = Path.Combine(Path.GetTempPath(), "local");
        var steps = RemoteTransfer.DownloadSteps(
            [new("/srv/site", "site", true, 0, null), new("/srv/notes.txt", "notes.txt", false, 5, null)],
            new Dictionary<string, IReadOnlyList<RemoteTreeEntry>> { ["/srv/site"] = tree }, local);
        Assert.Equal([TransferStep.StepKind.MakeLocalFolder, TransferStep.StepKind.MakeLocalFolder, TransferStep.StepKind.Download, TransferStep.StepKind.Download, TransferStep.StepKind.Download],
            steps.Select(s => s.Kind));
        Assert.Equal([Path.Combine(local, "site"), Path.Combine(local, "site", "css"), Path.Combine(local, "site", "css", "a b.css"), Path.Combine(local, "site", "index.html"), Path.Combine(local, "notes.txt")],
            steps.Select(s => s.Target));
        Assert.Equal(35, steps.Where(s => s.CopiesFile).Sum(s => s.Size));

        using var box = new Sandbox();
        box.File("up/one.txt", "1");
        box.File("up/deep/two.txt", "22");
        box.File("single.txt", "333");
        var up = RemoteTransfer.UploadSteps([box.PathOf("up"), box.PathOf("single.txt")], "/srv");
        Assert.Equal(new HashSet<string> { "/srv/up", "/srv/up/one.txt", "/srv/up/deep", "/srv/up/deep/two.txt", "/srv/single.txt" }, up.Select(s => s.Target).ToHashSet());
        Assert.Equal(TransferStep.StepKind.MakeRemoteFolder, up[0].Kind);
        Assert.Equal(6, up.Where(s => s.CopiesFile).Sum(s => s.Size));

        // Moving removes the copied files, then the folders deepest first.
        var (files, folders) = RemoteTransfer.Removals(steps);
        Assert.Equal(["/srv/site/css/a b.css", "/srv/site/index.html", "/srv/notes.txt"], files);
        Assert.Equal(["/srv/site/css", "/srv/site"], folders);

        // From one server to another: what lands in the staging folder goes on.
        var stage = Path.Combine(Path.GetTempPath(), "stage");
        var staged = RemoteTransfer.DownloadSteps([tree[1]], new Dictionary<string, IReadOnlyList<RemoteTreeEntry>>(), stage);
        var mirrored = RemoteTransfer.UploadSteps(staged, stage, "/dst");
        Assert.Equal(new TransferStep(TransferStep.StepKind.Upload, Path.Combine(stage, "a b.css"), "/dst/a b.css", 10), mirrored[^1]);
    }

    [Fact]
    public void Decides_what_is_there_already()
    {
        TransferStep Folder(string target) => new(TransferStep.StepKind.MakeRemoteFolder, "", target);
        TransferStep Up(string source, string target, long size) => new(TransferStep.StepKind.Upload, source, target, size);
        var steps = new List<TransferStep>
        {
            Folder("/d/new"), Up("/l/new/a", "/d/new/a", 1),
            Folder("/d/old"), Up("/l/old/b", "/d/old/b", 2), Up("/l/old/c", "/d/old/c", 3),
            Folder("/d/file"), Up("/l/file/x", "/d/file/x", 4),
            Up("/l/dir", "/d/dir", 5),
        };
        var there = new Dictionary<string, FileFacts>
        {
            ["/d/old"] = new(true), ["/d/old/b"] = new(false, 9), ["/d/old/c"] = new(false),
            ["/d/file"] = new(false), ["/d/dir"] = new(true),
        };
        var asked = new List<string>();
        var (kept, blocked) = RemoteTransfer.Resolve(steps, p => there.GetValueOrDefault(p), (step, _) =>
        {
            asked.Add(step.Name);
            return step.Name == "b";
        });
        Assert.Equal(["b", "c"], asked);
        Assert.Equal(["/d/new", "/d/new/a", "/d/old", "/d/old/b"], kept.Select(s => s.Target));
        Assert.Equal(["/d/file", "/d/dir"], blocked);
        // Cancelling stops at once.
        Assert.Throws<OperationCanceledException>(() => RemoteTransfer.Resolve(steps, p => there.GetValueOrDefault(p), (_, _) => throw new OperationCanceledException()));
    }
}

/// <summary>What Trifora reads of ssh's own files: the configuration and the known hosts.</summary>
public class SshFilesTests
{
    [Fact]
    public void Reads_the_configuration_as_ssh_does()
    {
        using var box = new Sandbox();
        box.File("extra.conf", "Host extra\n  HostName extra.example.com\n");
        var config = SshConfig.Load(box.File("config", $"""
            # A comment
            Host web web2
              HostName 192.0.2.10
              User deploy
              Port 2200
              IdentityFile ~/.ssh/web_key

            Host *.internal !secret.internal
              User ops

            Match host something
              User nobody

            Include {box.PathOf("extra.conf")}

            Host *
              User everyone
              IdentityFile=%d/.ssh/shared
              Port 2201
            """));
        var options = new SshOptions { DefaultUser = "me", UseDefaultKeys = false };
        var web = config.Resolve(new RemoteLocation { Host = "web" }, options);
        Assert.Equal(("192.0.2.10", "deploy", 2200), (web.HostName, web.User, web.Port));
        Assert.Equal([Path.Combine(Paths.Home, ".ssh", "web_key"), Path.Combine(Paths.Home, ".ssh", "shared")], web.IdentityFiles);
        // The address wins over the configuration.
        var typed = config.Resolve(new RemoteLocation { Host = "web", User = "root", Port = 22 }, options);
        Assert.Equal(("root", 22), (typed.User, typed.Port));
        Assert.Equal("ops", config.Resolve(new RemoteLocation { Host = "db.internal" }, options).User);
        Assert.Equal("everyone", config.Resolve(new RemoteLocation { Host = "secret.internal" }, options).User);
        Assert.Equal("extra.example.com", config.Resolve(new RemoteLocation { Host = "extra" }, options).HostName);
        var other = config.Resolve(new RemoteLocation { Host = "elsewhere" }, options);
        Assert.Equal(("elsewhere", 2201), (other.HostName, other.Port));
        Assert.Equal(["web", "web2", "extra"], config.Hosts);

        // No file, no key named: ssh's defaults.
        var none = SshConfig.Load(box.PathOf("missing")).Resolve(new RemoteLocation { Host = "h" }, new SshOptions { DefaultUser = "me" });
        Assert.Equal(("h", "me", 22), (none.HostName, none.User, none.Port));
        Assert.Equal(Path.Combine(Paths.Home, ".ssh", "id_ed25519"), none.IdentityFiles[0]);
    }

    [Fact]
    public void Checks_and_remembers_known_hosts()
    {
        using var box = new Sandbox();
        byte[] Key(string type, byte fill)
        {
            var name = System.Text.Encoding.ASCII.GetBytes(type);
            return [0, 0, 0, (byte)name.Length, .. name, fill, fill, fill];
        }
        var mine = Key("ssh-ed25519", 1);
        var other = Key("ssh-ed25519", 2);
        var rsa = Key("ssh-rsa", 3);
        Assert.Equal("ssh-ed25519", KnownHosts.KeyType(mine));
        var salt = new byte[20];
#pragma warning disable CA5350 // known_hosts hashes names with HMAC-SHA1.
        var hashed = "|1|" + Convert.ToBase64String(salt) + "|"
            + Convert.ToBase64String(System.Security.Cryptography.HMACSHA1.HashData(salt, "hidden.example.com"u8.ToArray()));
#pragma warning restore CA5350
        var file = box.File("known_hosts", $"""
            plain.example.com,192.0.2.1 ssh-ed25519 {Convert.ToBase64String(mine)}
            [ported.example.com]:2222 ssh-ed25519 {Convert.ToBase64String(mine)}
            {hashed} ssh-rsa {Convert.ToBase64String(rsa)}
            *.wild.example.com ssh-ed25519 {Convert.ToBase64String(mine)}
            @revoked bad.example.com ssh-ed25519 {Convert.ToBase64String(other)}
            @cert-authority *.example.com ssh-ed25519 {Convert.ToBase64String(other)}
            broken line
            """);
        Assert.Equal(KnownHosts.Verdict.Known, KnownHosts.Check(file, "plain.example.com", "ssh-ed25519", mine));
        Assert.Equal(KnownHosts.Verdict.Known, KnownHosts.Check(file, "192.0.2.1", "ssh-ed25519", mine));
        Assert.Equal(KnownHosts.Verdict.Changed, KnownHosts.Check(file, "plain.example.com", "ssh-ed25519", other));
        // Another type of key is new, not changed: ssh asks for the known type first.
        Assert.Equal(KnownHosts.Verdict.Unknown, KnownHosts.Check(file, "plain.example.com", "ssh-rsa", rsa));
        Assert.Equal(KnownHosts.Verdict.Unknown, KnownHosts.Check(file, "ported.example.com", "ssh-ed25519", mine));
        Assert.Equal("[ported.example.com]:2222", KnownHosts.EntryName("ported.example.com", 2222));
        Assert.Equal(KnownHosts.Verdict.Known, KnownHosts.Check(file, KnownHosts.EntryName("ported.example.com", 2222), "ssh-ed25519", mine));
        Assert.Equal(KnownHosts.Verdict.Known, KnownHosts.Check(file, "hidden.example.com", "ssh-rsa", rsa));
        Assert.Equal(["ssh-rsa"], KnownHosts.KeyTypes(file, "hidden.example.com"));
        Assert.Equal(KnownHosts.Verdict.Known, KnownHosts.Check(file, "a.wild.example.com", "ssh-ed25519", mine));
        Assert.Equal(KnownHosts.Verdict.Changed, KnownHosts.Check(file, "bad.example.com", "ssh-ed25519", other));
        Assert.Equal(KnownHosts.Verdict.Unknown, KnownHosts.Check(file, "new.example.com", "ssh-ed25519", mine));

        KnownHosts.Add(file, "new.example.com", "ssh-ed25519", mine);
        Assert.Equal(KnownHosts.Verdict.Known, KnownHosts.Check(file, "new.example.com", "ssh-ed25519", mine));
        var fresh = box.PathOf("folder/known_hosts");
        KnownHosts.Add(fresh, "x", "ssh-ed25519", mine);
        Assert.Equal($"x ssh-ed25519 {Convert.ToBase64String(mine)}\n", File.ReadAllText(fresh));
        Assert.StartsWith("SHA256:", KnownHosts.Fingerprint(mine), StringComparison.Ordinal);
        Assert.DoesNotContain("=", KnownHosts.Fingerprint(mine), StringComparison.Ordinal);
    }
}

/// <summary>Bifora's <c>SFTPServerTests</c>, on a private sshd with the test's own keys.</summary>
[Collection(nameof(SshServers))]
public class SftpServerTests
{
    private static SftpConnection Connection(TestServer server, string key = "client", ScriptedPrompts? prompts = null, SshLogin? login = null) =>
        new(server.Location(), server.Options(key), prompts ?? new ScriptedPrompts(), login);

    [Fact]
    public void Browses_and_changes_a_real_server()
    {
        using var server = TestServer.Start();
        using var connection = Connection(server);
        connection.Connect();
        Assert.True(connection.IsConnected);
        Assert.NotEmpty(connection.Home());

        var remote = server.RemotePath("remote");
        server.File("remote/a file [1].txt", "one");
        server.File("remote/sub/deep.txt", "deep");
        File.SetLastWriteTimeUtc(server.PathOf("remote/a file [1].txt"), new DateTime(2020, 5, 6, 7, 8, 9, DateTimeKind.Utc));
        Assert.Equal(["a file [1].txt", "sub"], connection.List(remote).Select(e => e.Name).Order(StringComparer.Ordinal));
        var listed = connection.List(remote).Single(e => e.Name == "a file [1].txt");
        Assert.Equal(3, listed.Size);
        Assert.Equal(new DateTime(2020, 5, 6, 7, 8, 9, DateTimeKind.Utc), listed.Modified!.Value.ToUniversalTime());

        // Down, up, rename, new folder, delete.
        server.Dir("local");
        connection.Download([remote + "/a file [1].txt", remote + "/sub"], server.PathOf("local"), _ => { });
        Assert.Equal("one", server.Read("local/a file [1].txt"));
        Assert.Equal("deep", server.Read("local/sub/deep.txt"));
        // Dates come along.
        Assert.Equal(new DateTime(2020, 5, 6, 7, 8, 9, DateTimeKind.Utc), File.GetLastWriteTimeUtc(server.PathOf("local/a file [1].txt")));
        server.File("up/new *.txt", "new");
        connection.Upload([server.PathOf("up/new *.txt"), server.PathOf("up")], remote);
        Assert.Equal("new", server.Read("remote/new *.txt"));
        Assert.Equal("new", server.Read("remote/up/new *.txt"));
        connection.Rename([(remote + "/new *.txt", remote + "/renamed.txt")]);
        connection.MakeDirectory(remote + "/made");
        Assert.True(server.Exists("remote/renamed.txt"));
        Assert.True(server.Exists("remote/made"));
        // A name taken is refused, not moved inside the folder.
        Assert.Throws<RemoteException>(() => connection.Rename([(remote + "/renamed.txt", remote + "/made")]));
        Assert.True(server.Exists("remote/renamed.txt"));
        // Nor does it replace a file, which stays as it was; and a new folder says so in the same words.
        server.File("remote/kept.txt", "kept");
        var taken = L("«%@» esiste già.", "kept.txt");
        Assert.Equal(taken, Assert.Throws<RemoteException>(() => connection.Rename([(remote + "/renamed.txt", remote + "/kept.txt")])).Message);
        Assert.Equal("kept", server.Read("remote/kept.txt"));
        Assert.Equal("new", server.Read("remote/renamed.txt"));
        Assert.Equal(taken, Assert.Throws<RemoteException>(() => connection.MakeDirectory(remote + "/kept.txt")).Message);
        Assert.Equal(L("«%@» esiste già.", "made"), Assert.Throws<RemoteException>(() => connection.MakeDirectory(remote + "/made")).Message);
        connection.Remove([(remote + "/sub", true), (remote + "/renamed.txt", false)], _ => { });
        Assert.False(server.Exists("remote/sub"));
        Assert.False(server.Exists("remote/renamed.txt"));

        // Failures say why.
        Assert.Throws<RemoteException>(() => connection.List(remote + "/missing"));

        // A tree read a level at a time.
        server.File("remote/t/u/v.txt", "v");
        var tree = connection.Tree(remote + "/t");
        Assert.Equal(["u", "u/v.txt"], tree.Select(e => e.Relative).Order(StringComparer.Ordinal));

        // A folder copied file by file, the taken places found first.
        var found = connection.Existing(remote, new HashSet<string> { "t", "nothing" });
        Assert.True(found[remote + "/t"].IsDirectory);
        Assert.Equal(1, found[remote + "/t/u/v.txt"].Size);
        var entries = connection.List(remote).Where(e => e.Name == "t").Select(e => new RemoteTreeEntry(remote + "/t", "t", e.IsDirectory, e.Size, e.Modified)).ToList();
        var plan = RemoteTransfer.DownloadSteps(entries, new Dictionary<string, IReadOnlyList<RemoteTreeEntry>> { [remote + "/t"] = tree }, server.PathOf("local3"));
        var fractions = new List<double>();
        connection.Perform(plan, (_, fraction) => fractions.Add(fraction));
        Assert.Equal(0, fractions[0]);
        Assert.Equal("v", server.Read("local3/t/u/v.txt"));
        var back = RemoteTransfer.UploadSteps([server.PathOf("local3/t")], remote + "/made");
        connection.Perform(back, (_, _) => { });
        Assert.Equal("v", server.Read("remote/made/t/u/v.txt"));
        connection.RemoveSources(back.Select(s => s with { Source = s.Target, Target = s.Source }).ToList());
        Assert.False(server.Exists("remote/made/t"));
    }

    [Fact]
    public void Tells_links_to_folders()
    {
        using var server = TestServer.Start();
        server.File("remote/folder/inside.txt");
        server.File("remote/file.txt");
        try
        {
            Directory.CreateSymbolicLink(server.PathOf("remote/to folder"), server.PathOf("remote/folder"));
            File.CreateSymbolicLink(server.PathOf("remote/to file"), server.PathOf("remote/file.txt"));
        }
        catch (IOException e)
        {
            Assert.Skip("No symbolic links here: " + e.Message);
        }
        using var connection = Connection(server);
        var entries = connection.List(server.RemotePath("remote")).ToDictionary(e => e.Name);
        Assert.True(entries["to folder"].IsDirectory && entries["to folder"].IsSymlink);
        Assert.True(!entries["to file"].IsDirectory && entries["to file"].IsSymlink);
        Assert.Equal(["inside.txt"], connection.List(server.RemotePath("remote/to folder")).Select(e => e.Name));
        // A tree does not follow links to folders.
        Assert.DoesNotContain(connection.Tree(server.RemotePath("remote")), e => e.Relative.StartsWith("to folder/", StringComparison.Ordinal));
    }

    [Fact]
    public void Asks_to_trust_a_server_seen_for_the_first_time()
    {
        using var server = TestServer.Start();
        var refusing = new ScriptedPrompts { TrustHosts = false };
        var refused = Assert.Throws<RemoteException>(() => Connection(server, prompts: refusing).Connect());
        Assert.True(refused.IsCancelled);
        Assert.False(File.Exists(server.PathOf("known_hosts")));

        var prompts = new ScriptedPrompts();
        using (var connection = Connection(server, prompts: prompts))
        {
            connection.Connect();
        }
        var question = Assert.Single(prompts.Asked);
        Assert.StartsWith("host:ssh-ed25519:SHA256:", question, StringComparison.Ordinal);
        Assert.Equal(server.KnownHostsLine(), File.ReadAllText(server.PathOf("known_hosts")).Trim());

        // Known now: not asked again, even by a connection of its own.
        var again = new ScriptedPrompts();
        using (var connection = Connection(server, prompts: again))
        {
            connection.Connect();
        }
        Assert.Empty(again.Asked);

        // A key that changed is refused, as ssh does.
        File.WriteAllText(server.PathOf("known_hosts"), server.KnownHostsLine().Replace("AAAA", "BBBB", StringComparison.Ordinal) + "\n");
        var changed = Assert.Throws<RemoteException>(() => Connection(server, prompts: new ScriptedPrompts()).Connect());
        Assert.Equal(RemoteException.Reason.HostKeyChanged, changed.Kind);
    }

    [Fact]
    public void Asks_for_the_passphrase_and_remembers_it_while_running()
    {
        using var server = TestServer.Start();
        File.WriteAllText(server.PathOf("known_hosts"), server.KnownHostsLine() + "\n");
        var prompts = new ScriptedPrompts();
        prompts.Passphrases.Enqueue("wrong");
        prompts.Passphrases.Enqueue(TestServer.Passphrase);
        var login = new SshLogin();
        using (var connection = Connection(server, "locked", prompts, login))
        {
            connection.Connect();
            Assert.True(connection.IsConnected);
            // A job of its own does not ask again.
            using var sibling = connection.Sibling();
            sibling.Connect();
        }
        Assert.Equal(["passphrase:locked:False", "passphrase:locked:True"], prompts.Asked);

        // Cancelling leaves things as they were.
        var cancelling = new ScriptedPrompts();
        var cancelled = Assert.Throws<RemoteException>(() => Connection(server, "locked", cancelling).Connect());
        Assert.True(cancelled.IsCancelled);
    }

    [Fact]
    public void Fails_without_the_right_key()
    {
        using var server = TestServer.Start();
        File.WriteAllText(server.PathOf("known_hosts"), server.KnownHostsLine() + "\n");
        var prompts = new ScriptedPrompts();
        var failed = Assert.Throws<RemoteException>(() => Connection(server, "stranger", prompts).Connect());
        Assert.Equal(RemoteException.Reason.AuthenticationFailed, failed.Kind);
        // The server takes keys only: no password is asked.
        Assert.Empty(prompts.Asked);
    }
}

/// <summary>Errors said well where there is no server to reach.</summary>
public class SftpErrorTests
{
    private static SftpConnection To(string host, int port, double seconds = 5) =>
        new(new RemoteLocation { User = "me", Host = host, Port = port }, new SshOptions
        {
            ConfigFile = Path.Combine(Path.GetTempPath(), "trifora-no-config"),
            KnownHostsFile = Path.Combine(Path.GetTempPath(), "trifora-no-known-hosts"),
            UseDefaultKeys = false,
            ConnectTimeout = TimeSpan.FromSeconds(seconds),
        }, new ScriptedPrompts());

    [Fact]
    public void A_port_nobody_listens_on_is_refused()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var error = Assert.Throws<RemoteException>(() => To("127.0.0.1", port).Connect());
        Assert.Equal(RemoteException.Reason.Refused, error.Kind);
    }

    [Fact]
    public async Task A_server_that_never_answers_times_out()
    {
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        var accepted = silent.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
        var started = DateTime.UtcNow;
        var error = Assert.Throws<RemoteException>(() => To("127.0.0.1", port, 1).Connect());
        Assert.Equal(RemoteException.Reason.Timeout, error.Kind);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15));
        (await accepted).Dispose();
    }

    [Fact]
    public void A_name_that_does_not_exist_is_said()
    {
        var error = Assert.Throws<RemoteException>(() => To("no-such-host.invalid", 22).Connect());
        Assert.Equal(RemoteException.Reason.HostUnknown, error.Kind);
        Assert.Contains("no-such-host.invalid", error.Message, StringComparison.Ordinal);
    }
}

[CollectionDefinition(nameof(SshServers), DisableParallelization = true)]
public class SshServers;
