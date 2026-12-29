using System.Text;
using Trifora.TestSupport;
using static Trifora.Core.Texts;

namespace Trifora.Core.Tests;

/// <summary>Bifora's <c>ShellScriptTests</c>: the scripts a server with no SFTP is given.</summary>
public class ShellScriptTests
{
    [Fact]
    public void Quotes_for_sh()
    {
        Assert.Equal("'/a b/c'", ShellScript.Quote("/a b/c"));
        Assert.Equal(@"'it'\''s $HOME `x` *'", ShellScript.Quote("it's $HOME `x` *"));
        Assert.EndsWith("exec ls -lan -- '/srv/x y'\n", ShellScript.List("/srv/x y"), StringComparison.Ordinal);
        Assert.Contains("if [ -e '/b' ] || [ -h '/b' ]; then exit 3; fi", ShellScript.Rename("/a", "/b"), StringComparison.Ordinal);
        // The command the login shell reads has no name in it, and no
        // backslash or quote that fish or csh would read otherwise.
        Assert.DoesNotContain("'", ShellScript.UploadCommand[7..^1], StringComparison.Ordinal);
        Assert.DoesNotContain("\\", ShellScript.UploadCommand, StringComparison.Ordinal);
    }

    [Fact]
    public void Begins_an_upload()
    {
        var date = DateTimeOffset.FromUnixTimeSeconds(1_764_374_400 + 3_723).UtcDateTime; // 2025-11-29 01:02:03 UTC
        Assert.Equal("/srv/a b\n755\n202511290102.03\n", ShellScript.UploadHeader("/srv/a b", 0b1_000_000_111_101_101, date));
        Assert.Equal("/srv/a b\n755\n202511290102.03\n", ShellScript.UploadHeader("/srv/a b", 0b111_101_101, date.ToLocalTime()));
        Assert.Equal("/srv/x\n644\n\n", ShellScript.UploadHeader("/srv/x", 0b110_100_100, null));
        Assert.Null(ShellScript.UploadHeader("/srv/two\nlines", 0b110_100_100, null));
    }

    [Fact]
    public void Leaves_out_what_comes_before_the_marker()
    {
        Assert.Equal("/home/me\n", ShellScript.Answer("Welcome!\n" + ShellScript.Marker + "/home/me\n"));
        Assert.Equal("plain", ShellScript.Answer("plain"));

        // The marker split between chunks, noise before it, then the letter.
        var bytes = Encoding.UTF8.GetBytes("motd\n" + ShellScript.Marker + "xHELLO");
        var reader = new ShellScript.DownloadReader();
        var file = new List<byte>();
        for (var index = 0; index < bytes.Length; index += 3)
        {
            file.AddRange(reader.Take(bytes.AsSpan(index, Math.Min(3, bytes.Length - index))).ToArray());
        }
        Assert.True(reader.FoundMarker && reader.Executable);
        Assert.Equal("HELLO", Encoding.UTF8.GetString([.. file]));

        var plain = new ShellScript.DownloadReader();
        Assert.True(plain.Take(Encoding.UTF8.GetBytes(ShellScript.Marker + "-")).IsEmpty);
        Assert.False(plain.Executable);
        Assert.Equal("rest", Encoding.UTF8.GetString(plain.Take("rest"u8)));
    }
}

/// <summary>Bifora's <c>SSHShellServerTests</c>: a private sshd with and without its SFTP subsystem.</summary>
[Collection(nameof(SshServers))]
public class SshShellServerTests
{
    private static SftpConnection Connection(TestServer server) => new(server.Location(), server.Options(), new ScriptedPrompts());

    [Fact]
    public void Uses_SFTP_when_there_is_some()
    {
        using var server = TestServer.Start();
        using var connection = Connection(server);
        connection.Connect();
        Assert.Equal(SshTransport.Sftp, connection.Transport);
        Assert.Null(connection.Note);
    }

    [Fact]
    public void Works_through_the_shell_without_SFTP()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        using var server = TestServer.Start(sftp: false);
        using var connection = Connection(server);
        connection.Connect();
        Assert.Equal(SshTransport.Shell, connection.Transport);
        Assert.Equal(Texts.L("Senza SFTP, con la shell"), connection.Note);
        using (var sibling = (SftpConnection)connection.Sibling())
        {
            Assert.NotNull(sibling.Note);
        }
        Assert.StartsWith("/", connection.Home(), StringComparison.Ordinal);

        var remote = server.RemotePath("remote");
        const string odd = "it's $HOME [1] *.txt";
        server.File("remote/" + odd, "odd");
        server.File("remote/sub/deep.txt", "deep");
        // Three days ago: ls writes hour and minute only for recent dates.
        var now = DateTime.UtcNow;
        var old = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc).AddDays(-3);
        File.SetLastWriteTimeUtc(server.PathOf("remote/sub/deep.txt"), old);
        var entries = connection.List(remote + "/");
        Assert.Equal([odd, "sub"], entries.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal(3, entries.Single(e => e.Name == odd).Size);
        // The date of the listing is the file's, whatever the zone.
        var deep = connection.List(remote + "/sub").Single();
        Assert.True(Math.Abs((deep.Modified!.Value.ToUniversalTime() - old).TotalSeconds) < 60, $"{deep.Modified} against {old}");
        Assert.Throws<RemoteException>(() => connection.List(remote + "/missing"));

        // Down, files and folders, with the executable bit and the date.
        server.File("remote/run.sh", "#!/bin/sh\n");
        File.SetUnixFileMode(server.PathOf("remote/run.sh"), (UnixFileMode)0b111_101_101);
        server.Dir("local");
        connection.Download([remote + "/" + odd, remote + "/sub", remote + "/run.sh"], server.PathOf("local"), _ => { });
        Assert.Equal("odd", server.Read("local/" + odd));
        Assert.Equal("deep", server.Read("local/sub/deep.txt"));
        Assert.Equal((UnixFileMode)0b111_101_101, File.GetUnixFileMode(server.PathOf("local/run.sh")));
        Assert.True(Math.Abs((File.GetLastWriteTimeUtc(server.PathOf("local/sub/deep.txt")) - old).TotalSeconds) < 60);

        // Up, a large file too, keeping permissions and date.
        var large = string.Concat(Enumerable.Repeat("0123456789abcdef", 300_000));
        server.File("up/big file.bin", large);
        server.File("up/inner/x.sh", "x");
        File.SetUnixFileMode(server.PathOf("up/inner/x.sh"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.SetLastWriteTimeUtc(server.PathOf("up/inner/x.sh"), old);
        var fractions = new List<double>();
        connection.Perform(RemoteTransfer.UploadSteps([server.PathOf("up")], remote), (_, fraction) => fractions.Add(fraction));
        Assert.Equal(large, server.Read("remote/up/big file.bin"));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(server.PathOf("remote/up/inner/x.sh")));
        Assert.True(Math.Abs((File.GetLastWriteTimeUtc(server.PathOf("remote/up/inner/x.sh")) - old).TotalSeconds) < 2);
        // From the start, growing within the large file.
        Assert.Equal(0, fractions[0]);
        Assert.True(fractions.Count > 2, string.Join(", ", fractions));
        Assert.Equal(fractions.Order(), fractions);

        // A tree, and what is there already.
        var tree = connection.Tree(remote + "/up");
        Assert.Equal(["big file.bin", "inner", "inner/x.sh"], tree.Select(e => e.Relative).Order(StringComparer.Ordinal));
        var found = connection.Existing(remote, new HashSet<string>(["up"], StringComparer.Ordinal));
        Assert.False(found[remote + "/up/inner/x.sh"].IsDirectory);

        // Rename, new folder, delete; a name taken is not overwritten.
        connection.Rename([(remote + "/" + odd, remote + "/renamed.txt")]);
        Assert.Equal("odd", server.Read("remote/renamed.txt"));
        Assert.Throws<RemoteException>(() => connection.Rename([(remote + "/renamed.txt", remote + "/sub")]));
        Assert.True(server.Exists("remote/renamed.txt"));
        connection.MakeDirectory(remote + "/made");
        Assert.True(server.Exists("remote/made"));
        Assert.Equal(L("«%@» esiste già.", "made"), Assert.Throws<RemoteException>(() => connection.MakeDirectory(remote + "/made")).Message);
        connection.Remove([(remote + "/sub", true), (remote + "/renamed.txt", false)], _ => { });
        Assert.False(server.Exists("remote/sub") || server.Exists("remote/renamed.txt"));

        // After a move, the sources go: files, then the folders left empty.
        var moved = RemoteTransfer.DownloadSteps(
            [new RemoteTreeEntry(remote + "/up", "up", true, 0, null)],
            new Dictionary<string, IReadOnlyList<RemoteTreeEntry>>(StringComparer.Ordinal) { [remote + "/up"] = tree },
            server.PathOf("moved"));
        connection.Perform(moved, (_, _) => { });
        Assert.Equal("x", server.Read("moved/up/inner/x.sh"));
        connection.RemoveSources(moved);
        Assert.False(server.Exists("remote/up"));
    }

    [Fact]
    public void Refuses_a_name_with_a_line_break_without_SFTP()
    {
        using var server = TestServer.Start(sftp: false);
        using var connection = Connection(server);
        server.File("up/plain.txt", "x");
        var error = Assert.Throws<RemoteException>(() =>
            connection.Perform([new TransferStep(TransferStep.StepKind.Upload, server.PathOf("up/plain.txt"), server.RemotePath("two\nlines"), 1)], (_, _) => { }));
        Assert.Contains("two\nlines", error.Message, StringComparison.Ordinal);
    }
}

/// <summary>A password kept in the system's store: read only once the keys have failed, and before anything is asked.</summary>
[Collection(nameof(SshServers))]
public class SavedPasswordTests
{
    [Fact]
    public void Is_read_after_the_keys_and_before_asking()
    {
        using var server = TestServer.Start();
        var reads = 0;
        var prompts = new ScriptedPrompts();
        var byKey = new SshLogin { SavedPassword = () => { reads++; return "saved"; } };
        using (var connection = new SftpConnection(server.Location(), server.Options(), prompts, byKey))
        {
            connection.Connect();
        }
        Assert.Equal(0, reads);

        // A key the server refuses: the kept password is tried, once, and the server wants none.
        var refused = new SshLogin { SavedPassword = () => { reads++; return "saved"; } };
        using (var connection = new SftpConnection(server.Location(), server.Options("stranger"), prompts, refused))
        {
            Assert.Equal(RemoteException.Reason.AuthenticationFailed, Assert.Throws<RemoteException>(connection.Connect).Kind);
            Assert.Throws<RemoteException>(connection.Connect);
        }
        Assert.Equal(1, reads);
        Assert.DoesNotContain(prompts.Asked, a => a.StartsWith("password:", StringComparison.Ordinal));
    }
}

