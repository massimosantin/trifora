using static Trifora.Core.Texts;

namespace Trifora.Core.Tests;

/// <summary>Bifora's <c>DockerTests</c>.</summary>
public class DockerTests
{
    private static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");
    private static readonly DateTime Now = DateTimeOffset.FromUnixTimeSeconds(1_796_000_000).LocalDateTime; // November 2026

    private static DateTime InRome(int year, int month, int day, int hour, int minute) =>
        TimeZoneInfo.ConvertTimeToUtc(new DateTime(year, month, day, hour, minute, 0), Rome).ToLocalTime();

    [Fact]
    public void Reads_the_address_of_a_container()
    {
        var location = RemoteLocation.Parse("docker://web_1/usr/share")!;
        Assert.True(location.IsContainer);
        Assert.Equal(("web_1", "/usr/share"), (location.Host, location.Path));
        Assert.Equal("docker://web_1/usr/share", location.Uri.AbsoluteUri);
        Assert.Equal(location, RemoteLocation.FromUri(location.Uri));
        Assert.Equal(RemoteLocation.Container("web_1"), location.Server);
        Assert.NotEqual(new RemoteLocation { Host = "web_1" }, location.Server);
        Assert.Equal("/var/lib/my data", RemoteLocation.Parse("docker://db/var/lib/my data")?.Path);
        Assert.True(RemoteLocation.IsAddress("DOCKER://x") && RemoteLocation.IsAddress("sftp://h") && !RemoteLocation.IsAddress("/tmp"));
        Assert.Equal("", RemoteLocation.FromUri(new Uri("docker://db"))?.Path);
        // A container has no user nor port.
        Assert.Equal(RemoteLocation.Container("db", "/x"), RemoteLocation.Parse("docker://me@db:80/x"));
    }

    [Fact]
    public void Reads_listings()
    {
        const string gnu = """
            total 16
            drwxr-xr-x 1 0 0 4096 Nov 29 10:00 .
            drwxr-xr-x 1 0 0 4096 Nov 29 10:00 ..
            lrwxrwxrwx 1 0 0    7 Jan  1  2024 bin -> usr/bin
            crw-rw-rw- 1 0 0 1, 3 Nov 29 10:00 null
            -rw-r--r-- 1 1000 1000 12 Nov 28 09:15 my file.txt
            drwxr-xr-x 2 0 0 4096 Mar  3  2025 etc
            drwxr-xr-x    1 0        0             4096 Nov 29 10:00 app
            """;
        var entries = DockerListing.Parse(gnu, Now, Rome);
        Assert.Equal(["bin", "null", "my file.txt", "etc", "app"], entries.Select(e => e.Name));
        Assert.True(entries[0].IsSymlink && !entries[0].IsDirectory);
        Assert.True(entries[2].Size == 12 && entries[3].IsDirectory);
        Assert.Equal(InRome(2026, 11, 28, 9, 15), entries[2].Modified);
    }

    [Fact]
    public void Reads_a_tree()
    {
        const string output = """
            /app/:
            total 8
            drwxr-xr-x 2 0 0 4096 Nov 29 10:00 sub
            -rw-r--r-- 1 0 0 3 Nov 29 10:00 a.txt

            /app/sub:
            total 4
            -rw-r--r-- 1 0 0 5 Nov 29 10:00 b: c.txt
            -rw-r--r-- 1 0 0 5 Nov 29 10:00 odd:
            """;
        var tree = DockerListing.Tree(output, "/app/", Now, Rome);
        Assert.Equal(["sub", "a.txt", "sub/b: c.txt", "sub/odd:"], tree.Select(e => e.Relative));
        Assert.Equal(["/app/sub", "/app/a.txt", "/app/sub/b: c.txt", "/app/sub/odd:"], tree.Select(e => e.Path));
        Assert.True(tree[0].IsDirectory && tree[2].Size == 5);
    }

    [Fact]
    public void Lists_containers_and_finds_the_tool()
    {
        const string output = "web\tnginx:1.27\tUp 2 hours\napi,alias\tnode:22\tUp 5 minutes\n";
        Assert.Equal(
            [new DockerContainer("api", "node:22", "Up 5 minutes"), new DockerContainer("web", "nginx:1.27", "Up 2 hours")],
            DockerListing.Containers(output));
        Assert.Equal("LOC-1", DockerListing.PosixTimeZone(TimeSpan.FromHours(1)));
        Assert.Equal("LOC+4:30", DockerListing.PosixTimeZone(TimeSpan.FromSeconds(-16200)));
        Assert.Equal("LOC+0", DockerListing.PosixTimeZone(TimeSpan.Zero));
        const string home = "/Users/me";
        // docker first wherever it is; a podman alone is taken too.
        Assert.Equal("/Users/me/.orbstack/bin/docker",
            DockerTool.Find("/bin:/opt/podman/bin", home, p => p is "/opt/podman/bin/podman" or "/Users/me/.orbstack/bin/docker"));
        Assert.Equal("/opt/podman/bin/podman", DockerTool.Find(null, home, p => p == "/opt/podman/bin/podman"));
        Assert.Null(DockerTool.Find("", home, _ => false));
        // Windows: PATH with semicolons, programs with .exe.
        Assert.Equal(Path.Combine(@"C:\Tools", "podman.exe"), DockerTool.Find(@"C:\Tools;C:\Other", @"C:\Users\me", p => p.EndsWith("podman.exe", StringComparison.Ordinal), windows: true));
    }
}

/// <summary>
/// A throwaway container, as Bifora's test plan (12l2) sets one up: only
/// where docker or podman runs and the image is there already (nothing is downloaded).
/// </summary>
[Collection(nameof(Containers))]
public class DockerContainerTests
{
    [Fact]
    public void Browses_and_changes_a_real_container()
    {
        var tool = DockerTool.Executable;
        Assert.SkipWhen(tool is null, "Neither docker nor podman is here.");
        var image = Environment.GetEnvironmentVariable("TRIFORA_TEST_IMAGE") is { Length: > 0 } chosen ? chosen : "docker.io/library/redis:6";
        var runner = new DockerConnection(RemoteLocation.Container("-"), tool);
        try
        {
            runner.Run(["image", "inspect", image], timeout: TimeSpan.FromSeconds(30));
        }
        catch (RemoteException e)
        {
            Assert.Skip($"The image {image} is not here, or the tool does not answer: {e.Message}");
        }
        var name = "trifora-test-" + Guid.NewGuid().ToString("N")[..8];
        runner.Run(["run", "-d", "--rm", "--pull=never", "--name", name, "--entrypoint", "sleep", image, "infinity"], timeout: TimeSpan.FromMinutes(2));
        using var box = new Sandbox();
        try
        {
            var container = new DockerConnection(RemoteLocation.Container(name), tool);
            runner.Run(["exec", name, "sh", "-c", "mkdir -p '/srv/app/sub dir' && printf hello > '/srv/app/a file.txt' && printf b > '/srv/app/sub dir/b.txt' && ln -s 'sub dir' /srv/app/link"]);
            container.Connect();
            Assert.Contains(container.Server.Host, DockerConnection.Containers(tool).Select(c => c.Name));
            Assert.StartsWith("/", container.Home(), StringComparison.Ordinal);
            var listed = container.List("/srv/app/").ToDictionary(e => e.Name);
            Assert.Equal(["a file.txt", "link", "sub dir"], listed.Keys.Order(StringComparer.Ordinal));
            Assert.True(listed["sub dir"].IsDirectory && listed["link"].IsSymlink && listed["a file.txt"].Size == 5);
            Assert.Equal(["a file.txt", "link", "sub dir", "sub dir/b.txt"], container.Tree("/srv/app").Select(e => e.Relative).Order(StringComparer.Ordinal));

            // Out of the container, and in.
            container.Download(["/srv/app/sub dir", "/srv/app/a file.txt"], box.Root, _ => { });
            Assert.Equal("b", box.Read("sub dir/b.txt"));
            Assert.Equal("hello", box.Read("a file.txt"));
            box.File("up.txt", "up");
            box.File("upfolder/x.txt", "x");
            container.Perform(RemoteTransfer.UploadSteps([box.PathOf("up.txt"), box.PathOf("upfolder")], "/srv/app"), (_, _) => { });
            Assert.Contains("x.txt", container.List("/srv/app/upfolder").Select(e => e.Name));

            // Rename, refused onto a name taken; new folder; delete.
            container.Rename([("/srv/app/up.txt", "/srv/app/renamed.txt")]);
            Assert.Throws<RemoteException>(() => container.Rename([("/srv/app/renamed.txt", "/srv/app/upfolder")]));
            container.MakeDirectory("/srv/app/made");
            Assert.Equal(L("«%@» esiste già.", "made"), Assert.Throws<RemoteException>(() => container.MakeDirectory("/srv/app/made")).Message);
            container.Remove([("/srv/app/upfolder", true)], _ => { });
            Assert.Equal(["a file.txt", "link", "made", "renamed.txt", "sub dir"], container.List("/srv/app").Select(e => e.Name).Order(StringComparer.Ordinal));

            // The command line in the container: sh there, in the folder, and the folder a cd left it in.
            var output = new System.Text.StringBuilder();
            ShellCommand.Result? result = null;
            using (var done = new ManualResetEventSlim())
            {
                var command = new RemoteCommand("cd 'sub dir' && ls; echo oops >&2", "/srv/app", () => container)
                {
                    OnOutput = text => output.Append(text),
                };
                command.OnExit = value =>
                {
                    result = value;
                    done.Set();
                };
                command.Start();
                Assert.True(done.Wait(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
            }
            Assert.Equal("b.txt\noops\n", output.ToString());
            Assert.Equal(0, result?.ExitCode);
            Assert.Equal("/srv/app/sub dir", result?.Directory);

            // A container that is not running.
            var missing = Assert.Throws<RemoteException>(() => new DockerConnection(RemoteLocation.Container(name + "-gone"), tool).Connect());
            Assert.Equal(RemoteException.Reason.NotRunning, missing.Kind);
        }
        finally
        {
            try
            {
                runner.Run(["rm", "-f", name], timeout: TimeSpan.FromSeconds(60));
            }
            catch (RemoteException)
            {
            }
        }
    }
}

[CollectionDefinition(nameof(Containers), DisableParallelization = true)]
public class Containers;
