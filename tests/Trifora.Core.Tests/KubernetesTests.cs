using System.Text;
using Trifora.TestSupport;
using static Trifora.Core.Texts;

namespace Trifora.Core.Tests;

/// <summary>Bifora's <c>KubernetesTests</c> and <c>KubernetesToolsTests</c>, and a pod played by <see cref="FakeKubectl"/>.</summary>
public class KubernetesTests
{
    [Fact]
    public void Keeps_the_address_of_a_pod()
    {
        var pod = new KubePod("shop", "web-7d9f", "Running", ["app", "sidecar"]);
        var location = pod.Location("arn:aws:eks:eu-west-1:123:cluster/prod", "app") with { Path = "/srv/a b" };
        Assert.Equal("k8s://web-7d9f/srv/a b?context=arn%3Aaws%3Aeks%3Aeu-west-1%3A123%3Acluster%2Fprod&namespace=shop&container=app", location.Address);
        var back = RemoteLocation.Parse(location.Address)!;
        Assert.Equal(location, back);
        Assert.Equal(location, RemoteLocation.FromUri(location.Uri));
        Assert.Equal("arn:aws:eks:eu-west-1:123:cluster/prod", back.Kube?.Context);
        Assert.True(back.IsKubernetes && back.IsContainer && !back.IsKubernetesConfig);
        Assert.Equal("shop/web-7d9f › app", back.Title);
        Assert.Equal("k8s://arn:aws:eks:eu-west-1:123:cluster/prod/shop/web-7d9f/app:/srv/a b", back.DisplayAddress);
        // Children, parents and the server keep the pod.
        Assert.Equal(back.Kube, back.Child("x.txt").Kube);
        Assert.Equal(back.Kube, back.Parent?.Kube);
        Assert.Equal(back.Kube, back.Server.Kube);
        Assert.Equal("", back.Server.Path);
        Assert.Equal("k8s://web-7d9f?context=arn%3Aaws%3Aeks%3Aeu-west-1%3A123%3Acluster%2Fprod&namespace=shop&container=app", back.ServerAddress);
        // A file whose name has a question mark is still read right.
        var odd = back.Child("why?.txt");
        Assert.Equal(odd, RemoteLocation.Parse(odd.Address));
        Assert.Equal("why?.txt", RemoteLocation.Parse(odd.Address)?.Name);
        // No folder: the working folder of the container.
        Assert.Equal("", RemoteLocation.Parse(pod.Location("kind").Address)?.Path);
        Assert.Equal("", RemoteLocation.FromUri(pod.Location("kind").Uri)?.Path);
        Assert.True(RemoteLocation.IsAddress("k8s://web?namespace=shop"));
        Assert.Equal("shop", RemoteLocation.Parse("k8s://web?namespace=shop")?.Kube?.Namespace);
        // Docker and SFTP addresses are as they were.
        Assert.Null(RemoteLocation.Parse("docker://db/var")?.Kube);
        Assert.Equal("", RemoteLocation.Parse("sftp://me@h")?.Path);
        Assert.Equal("/a?b", RemoteLocation.Parse("sftp://me@h/a?b")?.Path);
        // Another context or container is another place.
        Assert.NotEqual(location.Server, pod.Location("other", "app").Server);
        Assert.NotEqual(location.Server, pod.Location(location.Kube!.Context, "sidecar").Server);
    }

    [Fact]
    public void Reads_what_kubectl_prints()
    {
        const string output = """
            shop       web-7d9f     Running   app,sidecar
            default    job-1        Succeeded  run
            kube-system coredns-1   Running   coredns
            default    empty        Pending   <none>
            """;
        var pods = KubeListing.Pods(output);
        Assert.Equal(["empty", "job-1", "coredns-1", "web-7d9f"], pods.Select(p => p.Name));
        Assert.Equal(["app", "sidecar"], pods[^1].Containers);
        Assert.True(pods[^1].IsRunning);
        Assert.Empty(pods[0].Containers);
        Assert.False(pods[1].IsRunning);
        Assert.Equal(["kind-dev", "prod-eu"], KubeListing.Names("kind-dev\n  prod-eu \n\n"));
    }

    [Fact]
    public void Knows_the_contexts_of_production()
    {
        Assert.True(KubeListing.Matches("gke_shop_eu_PROD", "*prod*"));
        Assert.True(KubeListing.Matches("live-eu", "*prod*; live-*"));
        Assert.False(KubeListing.Matches("kind-dev", "*prod*; live-*"));
        Assert.False(KubeListing.Matches("prod", ""));
        Assert.True(KubeListing.Matches("staging-1", "staging-?"));
        Assert.False(KubeListing.Matches("staging-12", "staging-?"));
        Assert.True(KubeListing.Matches("a.b(c)", "a.b(c)"));
    }

    [Fact]
    public void Runs_kubectl_in_the_container()
    {
        var location = new KubePod("shop", "web", "Running", ["app"]).Location("prod", "app") with { Path = "/srv" };
        var connection = new KubernetesConnection(location, "/opt/homebrew/bin/kubectl", new Dictionary<string, string>());
        Assert.Equal(["--context", "prod", "-n", "shop", "exec", "web", "-c", "app", "--", "ls"], connection.ExecArguments(["ls"]));
        Assert.Contains("-i", connection.ExecArguments(["cat"], input: true));
        var terminal = connection.TerminalLaunch("/srv/it's", "");
        Assert.Equal(["--context", "prod", "-n", "shop", "exec", "-i", "-t"], terminal.Arguments.Take(7));
        Assert.StartsWith("cd '/srv/it'\\''s' 2>/dev/null; if command -v bash", terminal.Arguments[^1], StringComparison.Ordinal);
        // The current context and the pod's own container: none named.
        var plain = new KubernetesConnection(new KubePod("", "p", "Running", []).Location(""), (string?)null, new Dictionary<string, string>());
        Assert.Equal(["exec", "p", "--", "pwd"], plain.ExecArguments(["pwd"]));
        Assert.Null(plain.AcceptsCommands);
        Assert.False(plain.CheckCommands());
        Assert.False(plain.AcceptsCommands);
        Assert.Equal(RemoteException.Reason.NoTool, Assert.Throws<RemoteException>(() => plain.List("/")).Kind);
    }

    [Fact]
    public void Builds_the_commands_of_the_tools()
    {
        var target = new KubeTarget("dev", "shop", "app");
        Assert.Equal(["--context", "dev", "-n", "shop", "logs", "web", "-c", "app", "-f", "--tail=100"], KubeCommands.Logs(target, "web", previous: false, tail: 100));
        Assert.Equal(["-n", "shop", "logs", "web", "--previous"], KubeCommands.Logs(new KubeTarget("", "shop"), "web", previous: true));
        Assert.Equal(["--context", "dev", "-n", "shop", "port-forward", "pod/web", "8080:80"], KubeCommands.PortForward(target, "web", 8080, 80));
        Assert.Equal(["template", "web", "/src/charts/web"], KubeCommands.HelmTemplate("/src/charts/web"));
        Assert.Equal(["--context", "dev", "-n", "shop", "get", "configmaps,secrets"], KubeCommands.ConfigData("dev", "shop").Take(6));

        // A kustomization folder is -k; files are -f each.
        using var box = new Sandbox();
        box.File("overlay/kustomization.yaml", "resources: []\n");
        box.File("chart/Chart.yaml", "name: web\n");
        var overlay = box.PathOf("overlay");
        Assert.True(KubeCommands.IsKustomization(overlay));
        Assert.False(KubeCommands.IsKustomization(box.Root));
        Assert.True(KubeCommands.IsChart(box.PathOf("chart")));
        Assert.Equal(["-k", overlay], KubeCommands.Sources([overlay], KubeCommands.IsKustomization));
        Assert.Equal(["-f", "/a.yaml", "-f", "/b.yaml"], KubeCommands.Sources(["/a.yaml", "/b.yaml"], _ => false));
        Assert.Equal(["--context", "prod", "apply", "-f", "/a.yaml"], KubeCommands.Apply("prod", ["-f", "/a.yaml"]));
        Assert.Equal(["diff", "-k", "/o"], KubeCommands.Diff("", ["-k", "/o"]));
    }

    [Fact]
    public void Reads_ports()
    {
        Assert.Equal((8080, 80), KubeCommands.Ports("8080:80"));
        Assert.Equal((5432, 5432), KubeCommands.Ports(" 5432 "));
        Assert.Null(KubeCommands.Ports("0:80"));
        Assert.Null(KubeCommands.Ports("8080:"));
        Assert.Null(KubeCommands.Ports("a:b"));
        Assert.Null(KubeCommands.Ports("1:2:3"));
        Assert.Null(KubeCommands.Ports("70000"));
    }

    private const string ConfigJson = """
        {"items": [
          {"kind": "Secret", "metadata": {"name": "db", "creationTimestamp": "2026-11-30T10:00:00Z"},
           "data": {"password": "czNjcjN0"}},
          {"kind": "ConfigMap", "metadata": {"name": "web"},
           "data": {"app.conf": "port=80\n"}, "binaryData": {"logo.bin": "AAEC"}},
          {"kind": "Pod", "metadata": {"name": "ignored"}}
        ]}
        """;

    [Fact]
    public void Reads_ConfigMaps_and_Secrets()
    {
        var objects = KubeConfigData.Parse(ConfigJson);
        Assert.Equal(["web", "db"], objects.Select(o => o.Name));
        Assert.Equal(KubeConfigData.ObjectKind.ConfigMap, objects[0].Kind);
        Assert.Equal("port=80\n", Encoding.UTF8.GetString(objects[0].Values["app.conf"]));
        Assert.Equal([0, 1, 2], objects[0].Values["logo.bin"]);
        Assert.Equal(KubeConfigData.ObjectKind.Secret, objects[1].Kind);
        Assert.Equal("s3cr3t", Encoding.UTF8.GetString(objects[1].Values["password"]));
        Assert.Equal(new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc).ToLocalTime(), objects[1].Created);
        Assert.Empty(KubeConfigData.Parse("nonsense"));

        var location = RemoteLocation.KubernetesConfig("dev", "shop");
        Assert.True(location.IsKubernetesConfig && location.IsKubernetes && location.IsContainer);
        Assert.Equal(location, RemoteLocation.Parse(location.Address));
        Assert.Equal("shop — ConfigMap, Secret", location.Title);
        Assert.Equal("k8s://dev/shop (ConfigMap, Secret):/secrets", location.Child("secrets").DisplayAddress);
        var connection = new KubeConfigDataConnection(location, (string?)null);
        Assert.False(connection.AcceptsCommands);
        Assert.Throws<RemoteException>(() => connection.MakeDirectory("/x"));
        Assert.Throws<RemoteException>(() => connection.Remove([("/secrets/db", true)], _ => { }));
    }

    [Fact]
    public void Shows_ConfigMaps_and_Secrets_as_folders()
    {
        Assert.SkipUnless(FakeKubectl.IsAvailable, "The fake kubectl is a shell script.");
        using var kubectl = new FakeKubectl();
        File.WriteAllText(kubectl.Json, ConfigJson);
        using var box = new Sandbox();
        var connection = new KubeConfigDataConnection(RemoteLocation.KubernetesConfig("dev", "shop"), kubectl.Tool, kubectl.Environment);
        connection.Connect();
        Assert.Equal(["configmaps", "secrets"], connection.List("/").Select(e => e.Name));
        Assert.All(connection.List("/"), e => Assert.True(e.IsDirectory));
        Assert.Equal(["db"], connection.List("/secrets").Select(e => e.Name));
        var password = Assert.Single(connection.List("/secrets/db"));
        Assert.Equal(("password", 6L, "r--------"), (password.Name, password.Size, password.Permissions));
        Assert.Equal(["configmaps/web", "configmaps/web/app.conf", "configmaps/web/logo.bin"],
            connection.Tree("/configmaps").Select(e => e.Relative).Select(r => "configmaps/" + r));
        Assert.Contains("--context dev -n shop get configmaps,secrets -o json --request-timeout=20s", kubectl.Calls);

        connection.Download(["/secrets/db/password", "/configmaps/web"], box.Root, _ => { });
        Assert.Equal("s3cr3t", box.Read("password"));
        Assert.Equal("port=80\n", box.Read("web/app.conf"));
        Assert.Equal(3, new FileInfo(box.PathOf("web/logo.bin")).Length);
        var refused = Assert.Throws<RemoteException>(() => connection.Upload([box.PathOf("password")], "/secrets/db"));
        Assert.Equal(KubeConfigDataConnection.ReadOnlyMessage, refused.Message);
        Assert.Throws<RemoteException>(() => connection.List("/secrets/missing"));
    }

    /// <summary>A pod played by the fake kubectl: its files are those of the sandbox, reached with ls, cat, mkdir, mv and rm.</summary>
    [Fact]
    public void Browses_and_changes_a_pod()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("The fake kubectl is a shell script.");
            return;
        }
        using var kubectl = new FakeKubectl();
        using var box = new Sandbox();
        box.File("srv/a file [1].txt", "hello\n");
        box.File("srv/sub dir/b.txt", "deep\n");
        box.Dir("local");
        var srv = box.PathOf("srv");

        var contexts = KubernetesConnection.Contexts(kubectl.Tool, kubectl.Environment);
        Assert.Equal(["dev", "prod-eu"], contexts.All);
        Assert.Equal("dev", contexts.Current);
        var pod = Assert.Single(KubernetesConnection.Pods("dev", kubectl.Tool, kubectl.Environment), p => p.Name == "web");
        Assert.Equal(["app", "sidecar"], pod.Containers);

        var connection = new KubernetesConnection(pod.Location("dev", "app"), kubectl.Tool, kubectl.Environment);
        connection.Connect();
        Assert.Contains("--context dev -n shop get pod web -o jsonpath={.status.phase} --request-timeout=20s", kubectl.Calls);
        var sleepy = new KubernetesConnection(new KubePod("shop", "sleepy", "Pending", []).Location("dev"), kubectl.Tool, kubectl.Environment);
        Assert.Equal(L("Il pod «%@» non è in esecuzione (%@).", "sleepy", "Pending"), Assert.Throws<RemoteException>(sleepy.Connect).Message);

        var listed = connection.List(srv);
        Assert.Equal(["a file [1].txt", "sub dir"], listed.Select(e => e.Name).Order(StringComparer.Ordinal));
        // Dates in UTC, read back in local time: the minute of the file.
        var file = listed.Single(e => e.Name == "a file [1].txt");
        Assert.True(Math.Abs((file.Modified!.Value - File.GetLastWriteTime(box.PathOf("srv/a file [1].txt"))).TotalMinutes) < 1.5);
        Assert.Equal(["a file [1].txt", "sub dir", "sub dir/b.txt"], connection.Tree(srv).Select(e => e.Relative).Order(StringComparer.Ordinal));

        connection.Download([srv + "/a file [1].txt", srv + "/sub dir"], box.PathOf("local"), _ => { });
        Assert.Equal("hello\n", box.Read("local/a file [1].txt"));
        Assert.Equal("deep\n", box.Read("local/sub dir/b.txt"));

        box.File("up/it's.sh", "#!/bin/sh\n");
        File.SetUnixFileMode(box.PathOf("up/it's.sh"), (UnixFileMode)0b111_101_101);
        // Within six months: ls gives the minute (an older date only its day).
        var now = DateTime.Now.AddDays(-2);
        var old = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Local);
        File.SetLastWriteTime(box.PathOf("up/it's.sh"), old);
        connection.MakeDirectory(srv + "/made");
        Assert.Equal(L("«%@» esiste già.", "made"), Assert.Throws<RemoteException>(() => connection.MakeDirectory(srv + "/made")).Message);
        connection.Upload([box.PathOf("up")], srv + "/made");
        var uploaded = connection.List(srv + "/made/up").Single(e => e.Name == "it's.sh");
        Assert.Equal(("rwxr-xr-x", 10L), (uploaded.Permissions, uploaded.Size));
        Assert.Equal(old, File.GetLastWriteTime(box.PathOf("srv/made/up/it's.sh")));
        // Back with the executable bit and the date.
        connection.Download([srv + "/made/up/it's.sh"], box.PathOf("local"), _ => { });
        Assert.Equal(UnixFileMode.UserExecute, File.GetUnixFileMode(box.PathOf("local/it's.sh")) & UnixFileMode.UserExecute);
        Assert.Equal(old, File.GetLastWriteTime(box.PathOf("local/it's.sh")));

        connection.Rename([(srv + "/made/up/it's.sh", srv + "/made/up/run.sh")]);
        Assert.True(box.Exists("srv/made/up/run.sh"));
        var taken = Assert.Throws<RemoteException>(() => connection.Rename([(srv + "/made/up/run.sh", srv + "/made/up")]));
        Assert.Equal(L("«%@» esiste già.", "up"), taken.Message);
        connection.Remove([(srv + "/made", true)], _ => { });
        Assert.Equal(["a file [1].txt", "sub dir"], connection.List(srv).Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Throws<RemoteException>(() => connection.List(srv + "/missing"));

        // A command line, as the command line runs it.
        var output = new StringBuilder();
        var status = connection.RunScript("cd " + ShellScript.Quote(srv) + " && ls\n", bytes => output.Append(Encoding.UTF8.GetString(bytes)), _ => { }, CancellationToken.None);
        Assert.Equal(0, status);
        Assert.Contains("sub dir", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("--context dev -n shop exec -i web -c app -- sh -s", kubectl.Calls);
    }

}
