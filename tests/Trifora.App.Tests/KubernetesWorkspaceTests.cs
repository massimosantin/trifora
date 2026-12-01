using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;
using Trifora.TestSupport;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>
/// Section 12l5 of Bifora's test plan (K-01 – K-12) and A-10, on the
/// workspace, with a pod played by <see cref="FakeKubectl"/>: its files are
/// a folder of the test.
/// </summary>
public class KubernetesWorkspaceTests
{
    /// <summary>A bench whose kubectl is the fake one, with Kubernetes on, and a pod <c>shop/web</c> whose container <c>app</c> holds <c>pod/</c>.</summary>
    private sealed class PodBench : IDisposable
    {
        public PodBench()
        {
            Bench = new Bench(b =>
            {
                b.File("pod/a file [1].txt", "hello\n");
                b.File("pod/sub dir/b.txt", "deep\n");
            });
            Workspace.Remote.Kubectl = (Kubectl.Tool, Kubectl.Environment);
            Workspace.Remote.DockerTool = null;
            Workspace.Settings.ShowsKubernetes = true;
            Workspace.RemoteDialogs = Dialogs;
        }

        public Bench Bench { get; }
        public FakeKubectl Kubectl { get; } = new();
        public ScriptedRemoteDialogs Dialogs { get; } = new();
        public Workspace Workspace => Bench.Workspace;

        /// <summary>The folder of the pod, in <paramref name="context"/>.</summary>
        public RemoteLocation Pod(string context = "dev") =>
            new KubePod("shop", "web", "Running", ["app", "sidecar"]).Location(context, "app") with { Path = Bench.PathOf("pod") };

        public static async Task Open(FilePanel panel, RemoteLocation location)
        {
            panel.Navigate(location.Address);
            await RemoteBench.Settled(panel);
            Assert.Null(panel.Error);
        }

        public void Dispose()
        {
            Bench.Dispose();
            Kubectl.Dispose();
        }
    }

    [AvaloniaFact]
    public void Settings_decide_what_the_menus_show()
    {
        // K-01: Docker on, Kubernetes off, production *prod*.
        var settings = new AppSettings();
        Assert.True(settings.ShowsDocker);
        Assert.False(settings.ShowsKubernetes);
        Assert.Equal("*prod*", settings.ProductionContexts);
        static List<CommandId> Go(IReadOnlyList<MenuDefinition> menus) =>
            menus.Single(m => m.Title == L("Vai")).Items.OfType<CommandEntry>().Select(c => c.Id).ToList();
        static bool HasKubernetes(IReadOnlyList<MenuDefinition> menus) =>
            menus.Single(m => m.Title == L("Comandi")).Items.OfType<SubmenuEntry>().Any(s => s.Title == "Kubernetes");
        var plain = Commands.Menus();
        Assert.Contains(CommandId.OpenContainer, Go(plain));
        Assert.DoesNotContain(CommandId.OpenPod, Go(plain));
        Assert.False(HasKubernetes(plain));
        var all = Commands.Menus(docker: false, kubernetes: true);
        Assert.DoesNotContain(CommandId.OpenContainer, Go(all));
        Assert.Contains(CommandId.OpenPod, Go(all));
        Assert.True(HasKubernetes(all));
    }

    [AvaloniaFact]
    public async Task The_locations_dropdown_lists_the_pods_of_the_current_context()
    {
        Assert.SkipUnless(FakeKubectl.IsAvailable, "The fake kubectl is a shell script.");
        using var bench = new PodBench();
        var remote = bench.Workspace.Remote;
        remote.Options = new SshOptions { ConfigFile = bench.Bench.PathOf("no-config"), UseDefaultKeys = false };
        List<string?> Headers() => Views.RemoteMenus.Items(bench.Workspace, Side.Left, () => { })
            .OfType<Avalonia.Controls.MenuItem>().Select(m => m.Header as string).ToList();
        // K-02: read when the list opens, then one item for each container.
        Assert.Contains(L("Lettura del cluster…"), Headers());
        await Bench.WaitFor(() => remote.PodsRead && !remote.ReadingPods);
        var headers = Headers();
        Assert.Contains("Kubernetes — dev", headers);
        Assert.Contains("shop/web › app", headers);
        Assert.Contains("shop/web › sidecar", headers);
        // A pod that has ended is not offered.
        Assert.DoesNotContain(headers, h => h?.Contains("job-1", StringComparison.Ordinal) == true);
        Assert.Equal(L("Apri un pod…"), headers[^1]);
        Assert.Equal(["dev", "prod-eu"], remote.Contexts);

        // Off in Settings → Containers: no section.
        bench.Workspace.Settings.ShowsKubernetes = false;
        Assert.DoesNotContain("Kubernetes — dev", Headers());
    }

    [AvaloniaFact]
    public async Task Opens_a_pod_and_changes_its_files()
    {
        Assert.SkipUnless(FakeKubectl.IsAvailable, "The fake kubectl is a shell script.");
        using var bench = new PodBench();
        var workspace = bench.Workspace;
        var panel = bench.Bench.Left;
        // K-03, K-07: Go → Open a Kubernetes Pod, the pods of the current context offered.
        bench.Dialogs.Pod = bench.Pod();
        await workspace.Execute(CommandId.OpenPod);
        await RemoteBench.Settled(panel);
        var (contexts, current, pods) = Assert.Single(bench.Dialogs.PodsOffered);
        Assert.Equal(["dev", "prod-eu"], contexts);
        Assert.Equal("dev", current);
        Assert.Contains(pods, p => p.Name == "web");
        Assert.Equal(bench.Pod().Address, panel.Directory);
        Assert.Equal(["..", "sub dir", "a file [1].txt"], Bench.Names(panel));
        Assert.Equal("k8s://dev/shop/web/app:" + bench.Bench.PathOf("pod"), workspace.HeaderPath(panel));
        Assert.False(workspace.ShowsProduction(panel));
        Assert.True(panel.Items.Single(i => i.Name == "sub dir").IsDirectory);

        // K-06: F5 to this computer, F7, Shift+F6 and F8 in the pod; no question about production.
        panel.SetCursor("sub dir");
        bench.Bench.Dialogs.Confirmations.Enqueue(true);
        await workspace.Execute(CommandId.Copy);
        Assert.Equal("deep\n", File.ReadAllText(bench.Bench.PathOf("right/sub dir/b.txt")));
        bench.Bench.Dialogs.Texts.Enqueue("made");
        await workspace.Execute(CommandId.NewFolder);
        await RemoteBench.Settled(panel);
        Assert.True(Directory.Exists(bench.Bench.PathOf("pod/made")));
        panel.SetCursor("a file [1].txt");
        bench.Bench.Dialogs.Texts.Enqueue("renamed.txt");
        await workspace.Execute(CommandId.Rename);
        await RemoteBench.Settled(panel);
        panel.SetCursor("made");
        bench.Bench.Dialogs.Confirmations.Enqueue(true);
        await workspace.Execute(CommandId.Delete);
        await RemoteBench.Settled(panel);
        Assert.Equal(["..", "sub dir", "renamed.txt"], Bench.Names(panel));
        Assert.Contains(L("Eliminare definitivamente %@ dal contenitore?", "«made»"), bench.Bench.Dialogs.Asked);
        Assert.DoesNotContain(bench.Bench.Dialogs.Asked, a => a.Contains(L("«%@» è un contesto di produzione", "dev"), StringComparison.Ordinal));

        // F5 into the pod, with permissions and date (cat through kubectl exec).
        bench.Bench.File("right/up.txt", "up");
        workspace.SetActive(Side.Right);
        bench.Bench.Right.Navigate(bench.Bench.PathOf("right"), "up.txt");
        bench.Bench.Dialogs.Confirmations.Enqueue(true);
        await workspace.Execute(CommandId.Copy);
        Assert.Equal("up", File.ReadAllText(bench.Bench.PathOf("pod/up.txt")));
        Assert.Contains(bench.Kubectl.Calls, c => c.Contains("exec -i web -c app -- sh -c cat > ", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Writing_into_a_production_pod_asks_first()
    {
        Assert.SkipUnless(FakeKubectl.IsAvailable, "The fake kubectl is a shell script.");
        using var bench = new PodBench();
        var workspace = bench.Workspace;
        var panel = bench.Bench.Left;
        var asked = bench.Bench.Dialogs.Asked;
        // K-04: red, and F7 asks: No makes nothing, Yes makes the folder.
        await PodBench.Open(panel, bench.Pod("prod-eu"));
        Assert.True(workspace.ShowsProduction(panel));
        Assert.False(workspace.ShowsProduction(bench.Bench.Right));
        var question = L("«%@» è un contesto di produzione", "prod-eu");
        bench.Bench.Dialogs.Confirmations.Enqueue(false);
        await workspace.Execute(CommandId.NewFolder);
        Assert.Equal(question, asked[^1]);
        Assert.False(Directory.Exists(bench.Bench.PathOf("pod/made")));
        bench.Bench.Dialogs.Confirmations.Enqueue(true);
        bench.Bench.Dialogs.Texts.Enqueue("made");
        await workspace.Execute(CommandId.NewFolder);
        await RemoteBench.Settled(panel);
        Assert.True(Directory.Exists(bench.Bench.PathOf("pod/made")));

        // Delete asks about production, then as always.
        panel.SetCursor("made");
        asked.Clear();
        bench.Bench.Dialogs.Confirmations.Enqueue(true);
        bench.Bench.Dialogs.Confirmations.Enqueue(true);
        await workspace.Execute(CommandId.Delete);
        await RemoteBench.Settled(panel);
        Assert.Equal([question, L("Eliminare definitivamente %@ dal contenitore?", "«made»")], asked);
        Assert.False(Directory.Exists(bench.Bench.PathOf("pod/made")));

        // A move out asks twice: the copy, and taking it away from there.
        panel.SetCursor("a file [1].txt");
        asked.Clear();
        bench.Bench.Dialogs.Confirmations.Enqueue(true);
        bench.Bench.Dialogs.Confirmations.Enqueue(false);
        await workspace.Execute(CommandId.Move);
        Assert.Equal([L("Spostare %@?", "«a file [1].txt»"), question], asked);
        Assert.True(File.Exists(bench.Bench.PathOf("pod/a file [1].txt")));
        Assert.False(File.Exists(bench.Bench.PathOf("right/a file [1].txt")));

        // Another pattern: not production any more.
        workspace.Settings.ProductionContexts = "live-*";
        Assert.False(workspace.ShowsProduction(panel));
    }

    [AvaloniaFact]
    public async Task ConfigMaps_and_Secrets_open_as_read_only_folders()
    {
        Assert.SkipUnless(FakeKubectl.IsAvailable, "The fake kubectl is a shell script.");
        using var bench = new PodBench();
        File.WriteAllText(bench.Kubectl.Json, """
            {"items": [{"kind": "Secret", "metadata": {"name": "db-credentials"}, "data": {"password": "czNjcjN0"}}]}
            """);
        var workspace = bench.Workspace;
        var panel = bench.Bench.Left;
        // K-10: from a pod, the namespace of the pod.
        await PodBench.Open(panel, bench.Pod());
        await workspace.Execute(CommandId.ConfigMapsAndSecrets);
        await RemoteBench.Settled(panel);
        Assert.Equal(RemoteLocation.KubernetesConfig("dev", "shop").Address + "", RemoteLocation.Parse(panel.Directory)!.Server.Address);
        Assert.Equal(["configmaps", "secrets"], Bench.Names(panel));
        Assert.Equal(L("Sola lettura"), workspace.RemoteNote(panel));
        Assert.Equal(L("Qui non si eseguono comandi"), workspace.CommandLineUnavailable);
        // Run is dimmed where no command runs, whatever is typed (Bifora bc73d27).
        workspace.CommandText = "ls";
        Assert.False(workspace.CanExecute(CommandId.RunCommand));
        Assert.False(workspace.CanExecute(CommandId.RunInTerminal));
        workspace.CommandText = "";
        panel.Navigate(RemoteLocation.Parse(panel.Directory)!.Child("secrets").Child("db-credentials").Address);
        await RemoteBench.Settled(panel);
        Assert.Equal(["..", "password"], Bench.Names(panel));
        Assert.Equal("k8s://dev/shop (ConfigMap, Secret):/secrets/db-credentials", workspace.HeaderPath(panel));
        // F5 copies the decoded value; F7 is refused.
        panel.SetCursor("password");
        bench.Bench.Dialogs.Confirmations.Enqueue(true);
        await workspace.Execute(CommandId.Copy);
        Assert.Equal("s3cr3t", File.ReadAllText(bench.Bench.PathOf("right/password")));
        bench.Bench.Dialogs.Texts.Enqueue("x");
        await workspace.Execute(CommandId.NewFolder);
        Assert.Contains(KubeConfigDataConnection.ReadOnlyMessage, bench.Bench.Dialogs.Errors);

        // Away from a pod, a namespace chosen.
        bench.Dialogs.Choice = "default";
        await workspace.GoTo(bench.Bench.PathOf("left"), Side.Left);
        await workspace.Execute(CommandId.ConfigMapsAndSecrets);
        await RemoteBench.Settled(panel);
        Assert.Equal(["default", "shop"], bench.Dialogs.Lists[^1]);
        Assert.Equal("default", RemoteLocation.Parse(panel.Directory)?.Kube?.Namespace);
    }

    [AvaloniaFact]
    public async Task Logs_open_in_the_viewer_and_stop_with_it()
    {
        Assert.SkipUnless(FakeKubectl.IsAvailable, "The fake kubectl is a shell script.");
        using var bench = new PodBench();
        var workspace = bench.Workspace;
        var requests = new List<ViewRequest>();
        workspace.ViewRequested += requests.Add;
        // K-08: the log of the pod's container, followed.
        await PodBench.Open(bench.Bench.Left, bench.Pod());
        await workspace.Execute(CommandId.PodLog);
        var log = Assert.Single(requests);
        Assert.True(log.Follow);
        Assert.Equal("k8s://dev/shop/web/app (log)", log.DisplayPath);
        await Bench.WaitFor(() => File.ReadAllText(log.Path).Contains("second line", StringComparison.Ordinal));
        Assert.Contains("--context dev -n shop logs web -c app -f --tail=5000", bench.Kubectl.Calls);
        log.OnClose?.Invoke();

        // K-09: away from a pod, any container of the context; the previous log read whole.
        bench.Dialogs.Choice = "default/job-1 › run (Succeeded)";
        await workspace.GoTo(bench.Bench.PathOf("left"), Side.Left);
        await workspace.Execute(CommandId.PreviousPodLog);
        Assert.Equal(2, requests.Count);
        Assert.False(requests[1].Follow);
        Assert.Contains("first line", File.ReadAllText(requests[1].Path), StringComparison.Ordinal);
        Assert.Contains("--context dev -n default logs job-1 -c run --previous", bench.Kubectl.Calls);
    }

    [AvaloniaFact]
    public async Task Manifests_are_rendered_compared_and_applied()
    {
        Assert.SkipUnless(FakeKubectl.IsAvailable, "The fake kubectl is a shell script.");
        using var bench = new PodBench();
        bench.Bench.File("left/overlay/kustomization.yaml", "resources: []\n");
        var workspace = bench.Workspace;
        var requests = new List<ViewRequest>();
        workspace.ViewRequested += requests.Add;
        await workspace.GoTo(bench.Bench.PathOf("left"), Side.Left);
        bench.Bench.Left.SetCursor("overlay");
        var overlay = bench.Bench.PathOf("left/overlay");
        // K-11: rendered and compared in the viewer.
        await workspace.Execute(CommandId.RenderKustomize);
        Assert.Equal("kind: ConfigMap\n", File.ReadAllText(Assert.Single(requests).Path));
        Assert.Equal(L("%@ — Kustomize", "overlay"), requests[0].DisplayPath);
        await workspace.Execute(CommandId.DiffWithCluster);
        Assert.Equal("+  replicas: 3\n", File.ReadAllText(requests[1].Path));
        Assert.Contains("--context dev diff -k " + overlay, bench.Kubectl.Calls);
        // Applied after a question naming the context, in the output pane.
        bench.Bench.Dialogs.Confirmations.Enqueue(true);
        await workspace.Execute(CommandId.ApplyToCluster);
        Assert.Contains(L("Applicare %@ al cluster?", "overlay"), bench.Bench.Dialogs.Asked);
        await Bench.WaitFor(() => workspace.OutputText().Contains("configmap/web configured", StringComparison.Ordinal), 20);
        // Done: the folder it ended in is the panel's, and a cd would have moved it.
        await Bench.WaitFor(() => !workspace.CanExecute(CommandId.StopCommand), 20);
        // Not on a pod: the commands of manifests need files of this computer.
        await PodBench.Open(bench.Bench.Left, bench.Pod());
        Assert.False(workspace.CanExecute(CommandId.RenderKustomize));
        Assert.True(workspace.CanExecute(CommandId.PortForward));
    }

    [AvaloniaFact]
    public async Task Port_forwards_run_until_stopped()
    {
        Assert.SkipUnless(FakeKubectl.IsAvailable, "The fake kubectl is a shell script.");
        using var bench = new PodBench();
        var workspace = bench.Workspace;
        // K-12: on a pod; ports checked; listed until stopped.
        Assert.False(workspace.CanExecute(CommandId.PortForward));
        await PodBench.Open(bench.Bench.Left, bench.Pod());
        bench.Bench.Dialogs.Texts.Enqueue("0:80");
        await workspace.Execute(CommandId.PortForward);
        Assert.Contains(L("Porte non valide"), bench.Bench.Dialogs.Told);
        bench.Bench.Dialogs.Texts.Enqueue("18080:80");
        await workspace.Execute(CommandId.PortForward);
        var forward = Assert.Single(workspace.PortForwards);
        Assert.Equal("localhost:18080 → shop/web › app:80", forward.Title);
        Assert.Contains("--context dev -n shop port-forward pod/web 18080:80", bench.Kubectl.Calls);
        var items = workspace.MenuItems(DynamicMenu.PortForwards);
        Assert.Equal(L("Ferma il port-forward %@", forward.Title), Assert.Single(items).Title);
        await items[0].Run!();
        Assert.Empty(workspace.PortForwards);
        await Bench.WaitFor(() => forward.Process.HasExited);
        Assert.Equal(L("Nessun port-forward attivo"), Assert.Single(workspace.MenuItems(DynamicMenu.PortForwards)).Title);
    }

    /// <summary>A-10: Return on an archive of a server (here, of a pod) enters a copy; ".." goes back there, and the copy is deleted.</summary>
    [AvaloniaFact]
    public async Task An_archive_of_a_server_is_left_back_to_the_server()
    {
        Assert.SkipUnless(FakeKubectl.IsAvailable, "The fake kubectl is a shell script.");
        using var bench = new PodBench();
        bench.Bench.File("src/inner/x.txt", "x");
        ArchiveJob.Create(bench.Bench.PathOf("pod/box.zip"), bench.Bench.PathOf("src"), ["inner"]).Run();
        var workspace = bench.Workspace;
        var panel = bench.Bench.Left;
        var pod = bench.Pod();
        await PodBench.Open(panel, pod);
        // Open as Archive tries any file there, through a copy, and says so of one that is not an archive.
        File.Copy(bench.Bench.PathOf("pod/box.zip"), bench.Bench.PathOf("pod/game.pak"));
        bench.Bench.File("pod/notes.dat", "plain");
        panel.Refresh();
        await RemoteBench.Settled(panel);
        panel.SetCursor("notes.dat");
        await workspace.Execute(CommandId.EnterArchive);
        Assert.Contains(L("«%@» non si apre come archivio", "notes.dat"), bench.Bench.Dialogs.Told);
        Assert.Equal(pod.Address, panel.Directory);
        panel.SetCursor("game.pak");
        await workspace.Execute(CommandId.EnterArchive);
        await Bench.WaitFor(() => panel.InArchive);
        Assert.Equal(pod.Child("game.pak").DisplayAddress, workspace.HeaderPath(panel));
        await workspace.Execute(CommandId.Parent);
        await RemoteBench.Settled(panel);
        Assert.Equal(pod.Address, panel.Directory);
        panel.SetCursor("box.zip");
        await workspace.Execute(CommandId.Open);
        await Bench.WaitFor(() => panel.InArchive);
        var copy = panel.Archive!.Archive;
        Assert.True(NestedArchives.IsCopy(copy));
        Assert.Equal(pod.Child("box.zip").DisplayAddress, workspace.HeaderPath(panel));
        Assert.Equal(["..", "inner"], Bench.Names(panel));
        // The copy can only be read.
        Assert.False(workspace.CanExecute(CommandId.Delete));
        panel.SetCursor("inner");
        await workspace.Execute(CommandId.Open);
        Assert.Equal(pod.Child("box.zip").DisplayAddress + "/inner", workspace.HeaderPath(panel));
        await workspace.Execute(CommandId.Parent);
        await workspace.Execute(CommandId.Parent);
        await RemoteBench.Settled(panel);
        Assert.Equal(pod.Address, panel.Directory);
        Assert.Equal("box.zip", panel.CursorItem?.Name);
        Assert.False(File.Exists(copy));
    }
}
