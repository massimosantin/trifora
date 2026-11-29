using System.Text;
using Trifora.TestSupport;

namespace Trifora.Core.Tests;

/// <summary>Bifora's <c>RemoteCommandFilterTests</c>: what a line of the command line on a server shows.</summary>
public class RemoteCommandFilterTests
{
    [Fact]
    public void Shows_only_what_the_command_wrote()
    {
        var filter = new RemoteCommandScript.Filter();
        var output = "Welcome to the server\n" + RemoteCommandScript.Start + "one\ntwo\n" + "\u0001TRIFORA-PWD:/srv/app\u0001";
        var shown = new StringBuilder();
        // In pieces of three, marks cut anywhere.
        for (var index = 0; index < output.Length; index += 3)
        {
            shown.Append(filter.Take(output.Substring(index, Math.Min(3, output.Length - index))));
        }
        var (rest, folder) = filter.Finish();
        Assert.Equal("one\ntwo\n", shown + rest);
        Assert.Equal("/srv/app", folder);
    }

    [Fact]
    public void Says_why_when_it_never_started()
    {
        var filter = new RemoteCommandScript.Filter();
        Assert.Equal("", filter.Take("ssh: connect to host x port 22: Connection refused\n"));
        var (rest, folder) = filter.Finish();
        Assert.Contains("Connection refused", rest, StringComparison.Ordinal);
        Assert.Null(folder);

        // An exit inside the command: no folder, the output all there.
        var ended = new RemoteCommandScript.Filter();
        var shown = ended.Take(RemoteCommandScript.Start + "bye\n");
        var end = ended.Finish();
        Assert.Equal("bye\n", shown + end.Text);
        Assert.Null(end.Folder);
    }

    [Fact]
    public void Writes_the_script()
    {
        var script = RemoteCommandScript.Make("ls | wc -l", "/srv/it's");
        Assert.Contains("cd '/srv/it'\\''s' || exit 1\n{ ls | wc -l\n} </dev/null 2>&1\n", script, StringComparison.Ordinal);
        Assert.Contains("cd '.' || exit 1", RemoteCommandScript.Make("pwd", ""), StringComparison.Ordinal);
        Assert.EndsWith("\n", script, StringComparison.Ordinal);
    }
}

/// <summary>Bifora's <c>RemoteCommandServerTests</c> and <c>RemoteTerminalTests</c>, on the private sshd: with SFTP, without, and with only SFTP.</summary>
[Collection(nameof(SshServers))]
public class RemoteCommandServerTests
{
    private static SftpConnection Connection(TestServer server) => new(server.Location(), server.Options(), new ScriptedPrompts());

    /// <summary>Runs <paramref name="command"/> in <paramref name="folder"/> through <paramref name="connection"/>, waiting for its end.</summary>
    private static (string Output, ShellCommand.Result? Result) Run(string command, string folder, SftpConnection connection, Action<RemoteCommand>? started = null)
    {
        var remote = new RemoteCommand(command, folder, () =>
        {
            connection.Connect();
            return connection;
        });
        var output = new StringBuilder();
        ShellCommand.Result? result = null;
        using var done = new ManualResetEventSlim();
        remote.OnOutput = text =>
        {
            lock (output)
            {
                output.Append(text);
            }
        };
        remote.OnExit = value =>
        {
            result = value;
            done.Set();
        };
        remote.Start();
        started?.Invoke(remote);
        Assert.True(done.Wait(TimeSpan.FromSeconds(30)));
        lock (output)
        {
            return (output.ToString(), result);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Runs_commands_on_the_server(bool sftp)
    {
        using var server = TestServer.Start(sftp: sftp);
        using var connection = Connection(server);
        connection.Connect();
        Assert.True(connection.CheckCommands());
        Assert.True(connection.AcceptsCommands);
        using (var sibling = (SftpConnection)connection.Sibling())
        {
            Assert.True(sibling.AcceptsCommands);
        }
        server.File("remote/sub dir/a.txt", "a");
        var folder = server.RemotePath("remote");

        var (output, result) = Run("echo hello; cd 'sub dir' && ls; echo oops >&2", folder, connection);
        Assert.Equal("hello\na.txt\noops\n", output);
        Assert.Equal(0, result?.ExitCode);
        // The folder the cd left it in, as the server writes it.
        Assert.EndsWith("/remote/sub dir", result?.Directory, StringComparison.Ordinal);

        var failed = Run("exit 3", folder, connection);
        Assert.Equal(3, failed.Result?.ExitCode);
        Assert.Null(failed.Result?.Directory);
        var missing = Run("ls", folder + "/missing", connection);
        Assert.Equal(1, missing.Result?.ExitCode);
        Assert.NotEmpty(missing.Output);

        // Many lines, in order, to the last.
        var counted = Run("seq 1 200 2>/dev/null || awk 'BEGIN { for (i = 1; i <= 200; i++) print i }'", folder, connection);
        Assert.EndsWith("199\n200\n", counted.Output, StringComparison.Ordinal);

        // Stopped while it runs.
        var stopped = Run("sleep 20", folder, connection, command =>
        {
            Thread.Sleep(500);
            command.Terminate();
        });
        Assert.True(stopped.Result?.WasTerminated);

        // In a terminal: ssh with a terminal, into the folder.
        var terminal = connection.TerminalLaunch(folder, "make").CommandLine(ShellFamily.Posix);
        Assert.StartsWith(File.Exists("/usr/bin/ssh") ? "/usr/bin/ssh -t " : "ssh -t ", terminal, StringComparison.Ordinal);
        Assert.Contains("&& make; exec \"$SHELL\" -l", terminal, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuses_commands_where_there_is_only_SFTP()
    {
        using var server = TestServer.Start(onlySftp: true);
        using var connection = Connection(server);
        connection.Connect();
        Assert.Equal(SshTransport.Sftp, connection.Transport);
        Assert.Null(connection.AcceptsCommands);
        Assert.False(connection.CheckCommands());
        Assert.False(connection.AcceptsCommands);
        using (var sibling = (SftpConnection)connection.Sibling())
        {
            Assert.False(sibling.AcceptsCommands);
        }
        var (output, result) = Run("ls", "/", connection);
        Assert.Equal(255, result?.ExitCode);
        Assert.Contains(Texts.L("Questo server offre solo SFTP: niente comandi"), output, StringComparison.Ordinal);
        // Its files are there all the same.
        server.File("remote/a.txt");
        Assert.Contains(connection.List(server.RemotePath("remote")), e => e.Name == "a.txt");
    }

    [Fact]
    public void Opens_an_interactive_shell_with_a_terminal_in_the_folder()
    {
        using var server = TestServer.Start();
        using var connection = Connection(server);
        server.Dir("remote/sub dir");
        using var shell = connection.OpenShell(server.RemotePath("remote/sub dir"), 100, 30);
        shell.Resize(120, 40);
        var writer = Encoding.UTF8.GetBytes("echo TRIFORA-$((40 + 2)) $PWD; stty size; exit\n");
        shell.Stream.Write(writer);
        shell.Stream.Flush();
        var seen = new StringBuilder();
        var buffer = new byte[4096];
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline && !(seen.ToString().Contains("TRIFORA-42", StringComparison.Ordinal) && seen.ToString().Contains("40 120", StringComparison.Ordinal)))
        {
            var read = shell.Stream.Read(buffer, 0, buffer.Length);
            if (read == 0)
            {
                break;
            }
            seen.Append(Encoding.UTF8.GetString(buffer, 0, read));
        }
        var text = seen.ToString();
        Assert.Contains("TRIFORA-42 " + server.RemotePath("remote/sub dir"), text, StringComparison.Ordinal);
        Assert.Contains("40 120", text, StringComparison.Ordinal);
    }
}

/// <summary>What the terminal needs of a server or a container that is not reached: the ssh or docker exec that opens a shell there.</summary>
public class RemoteTerminalTests
{
    [Fact]
    public void Opens_a_shell_with_a_terminal()
    {
        using var connection = new SftpConnection(new RemoteLocation { User = "me", Host = "nas", Port = 2222 });
        var launch = connection.TerminalLaunch("/srv/it's", "");
        Assert.Equal("-t", launch.Arguments[0]);
        Assert.Contains("-p", launch.Arguments);
        Assert.Contains("2222", launch.Arguments);
        Assert.Equal(["--", "me@nas", @"cd '/srv/it'\''s' && exec ""$SHELL"" -l"], launch.Arguments.TakeLast(3));
        var line = connection.TerminalLaunch("", "make").CommandLine(ShellFamily.Posix);
        Assert.EndsWith(@"me@nas 'make; exec ""$SHELL"" -l'", line, StringComparison.Ordinal);

        var container = new DockerConnection(RemoteLocation.Container("web"), "/usr/local/bin/docker");
        Assert.True(container.AcceptsCommands);
        var exec = container.TerminalLaunch("/app", "");
        Assert.Equal("/usr/local/bin/docker", exec.Executable);
        Assert.Equal(["exec", "-it", "-w", "/app", "web"], exec.Arguments.Take(5));
        Assert.False(new DockerConnection(RemoteLocation.Container("web"), null).AcceptsCommands);
    }
}
