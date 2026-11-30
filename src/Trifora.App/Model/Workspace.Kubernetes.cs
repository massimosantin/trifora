using System.Diagnostics;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>A <c>kubectl port-forward</c> started from Trifora, running until stopped or until Trifora quits.</summary>
public sealed record PortForward(Guid Id, RemoteLocation Pod, int Local, int Remote, Process Process)
{
    public string Title => "localhost:" + Local + " → " + Pod.Title + ":" + Remote;
}

/// <summary>
/// Kubernetes beyond the files of a pod: Settings → Containers, Go → Open a
/// Kubernetes Pod, the production contexts where writing asks first, and
/// Commands → Kubernetes: logs, ConfigMaps and Secrets, manifests and
/// port-forwards.
/// </summary>
/// <remarks>
/// As Bifora's <c>Kubernetes.swift</c> and <c>MainWindowController+Kubernetes.swift</c>.
/// The Dock menu that lists the port-forwards in Bifora has no counterpart:
/// Commands → Kubernetes → Running Port-forwards lists them.
/// </remarks>
public sealed partial class Workspace
{
    private readonly List<PortForward> _portForwards = [];
    private readonly List<Process> _logs = [];

    /// <summary>The port-forwards running.</summary>
    public IReadOnlyList<PortForward> PortForwards => _portForwards;

    /// <summary>Settings → Containers changed: the menus follow, and the pods are read when turned on.</summary>
    public void ContainersSettingsChanged()
    {
        SaveSettings();
        CommandKeysChanged?.Invoke();
        if (Settings.ShowsKubernetes)
        {
            _ = Remote.RefreshPods();
        }
        Changed?.Invoke();
    }

    // Production

    /// <summary>The context of a pod: its own, or kubectl's current one.</summary>
    private string ContextOf(KubeTarget kube) => kube.Context.Length > 0 ? kube.Context : Remote.CurrentContext ?? "";

    /// <summary>Whether <paramref name="location"/> is a pod of a production context (Settings → Containers): its header is red and writing asks first.</summary>
    public bool IsProduction(RemoteLocation? location) =>
        location is { IsKubernetes: true, Kube: { } kube } && KubeListing.Matches(ContextOf(kube), Settings.ProductionContexts);

    /// <summary>True when <paramref name="location"/> is not in production, or the user agrees to <paramref name="action"/> there.</summary>
    private async Task<bool> ConfirmProduction(string action, RemoteLocation? location)
    {
        if (!IsProduction(location) || location?.Kube is not { } kube)
        {
            return true;
        }
        var context = ContextOf(kube);
        return await _dialogs.Confirm(L("«%@» è un contesto di produzione", context.Length == 0 ? "?" : context),
            L("Stai per %@ in %@. Continuare?", action, location.Title), L("Continua"));
    }

    // Go → Open a Kubernetes Pod

    /// <summary>A context, a pod, a container and a folder; where there is no dialog for it (the tests), an address typed.</summary>
    private async Task OpenPod()
    {
        var panel = Active;
        if ((RemoteDialogs ?? _dialogs as IRemoteDialogs) is not { } dialogs)
        {
            var typed = (await _dialogs.AskText(L("Apri un pod Kubernetes"), "k8s://pod/cartella?context=…&namespace=…&container=…", "", L("Apri")))?.Trim();
            if (RemoteLocation.Parse(typed) is { IsKubernetes: true } location)
            {
                panel.Navigate(location.Address);
            }
            return;
        }
        if (!Remote.PodsRead)
        {
            await Remote.RefreshPods();
        }
        if (Remote.HasKubectl == false)
        {
            await _dialogs.Inform(L("kubectl non trovato"), KubectlMissing);
            return;
        }
        var chosen = await dialogs.AskPod(Remote.Contexts, Remote.CurrentContext, Remote.Pods, Remote.PodsOf);
        if (chosen is not null)
        {
            panel.Navigate(chosen.Address);
        }
    }

    private static string KubectlMissing => OperatingSystem.IsMacOS()
        ? L("Su questo Mac kubectl non c'è: si installa con Homebrew (brew install kubectl) o con Docker Desktop.")
        : L("Su questo computer kubectl non c'è: si installa con Docker Desktop, il gestore di pacchetti del sistema o dal sito di Kubernetes.");

    // Commands → Kubernetes

    /// <summary>The pod of the active panel, if it is in one.</summary>
    private RemoteLocation? ActivePod => RemotePlace(Active) is { Scheme: RemoteLocation.KubernetesScheme } pod ? pod : null;

    private static bool IsKubernetesCommand(CommandId id) => id is CommandId.OpenPod or CommandId.PodLog or CommandId.PreviousPodLog
        or CommandId.ConfigMapsAndSecrets or CommandId.RenderKustomize or CommandId.RenderHelm or CommandId.DiffWithCluster
        or CommandId.ApplyToCluster or CommandId.PortForward;

    private bool CanExecuteKubernetes(CommandId id) => id switch
    {
        CommandId.PortForward => ActivePod is not null,
        CommandId.RenderKustomize or CommandId.RenderHelm or CommandId.DiffWithCluster or CommandId.ApplyToCluster =>
            !Active.IsRemote && !RemoteLocation.IsAddress(Active.Directory) && !Active.InArchive && !Active.InResults,
        _ => true,
    };

    /// <summary>The Kubernetes commands; false for the others.</summary>
    private async Task<bool> ExecuteKubernetes(CommandId id)
    {
        switch (id)
        {
            case CommandId.OpenPod:
                await OpenPod();
                break;
            case CommandId.PodLog or CommandId.PreviousPodLog:
                await ShowLog(id == CommandId.PreviousPodLog);
                break;
            case CommandId.ConfigMapsAndSecrets:
                await OpenConfigData();
                break;
            case CommandId.RenderKustomize:
                await RenderKustomize();
                break;
            case CommandId.RenderHelm:
                await RenderHelm();
                break;
            case CommandId.DiffWithCluster:
                await DiffWithCluster();
                break;
            case CommandId.ApplyToCluster:
                await ApplyToCluster();
                break;
            case CommandId.PortForward:
                await StartPortForward();
                break;
            default:
                return false;
        }
        return true;
    }

    /// <summary>Where the outputs of kubectl and helm shown in the viewer are written.</summary>
    private static string KubernetesFolder(string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), "Trifora", name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string SafeName(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' or ':' ? '_' : c));

    // Logs

    /// <summary>
    /// The log of the container of the active panel in the viewer, written to
    /// a file as kubectl gives it and followed; closing the viewer stops
    /// kubectl. The previous container's log is read whole.
    /// </summary>
    private async Task ShowLog(bool previous)
    {
        if ((ActivePod ?? await ChooseContainer(previous)) is not { Kube: { } kube } pod)
        {
            return;
        }
        var environment = Remote.KubectlVariables;
        if (await Task.Run(() => Remote.KubectlTool) is not { } tool)
        {
            await _dialogs.Inform(L("kubectl non trovato"), KubectlMissing);
            return;
        }
        var name = string.Join('_', new[] { kube.Namespace, pod.Host, kube.Container }.Where(p => p.Length > 0)) + (previous ? "-previous" : "") + ".log";
        var file = Path.Combine(KubernetesFolder("k8s-logs"), SafeName(name));
        var shown = pod.Server.DisplayAddress;
        shown = shown[..shown.LastIndexOf(':')] + (previous ? L(" (log precedente)") : " (log)");
        var start = new ProcessStartInfo(tool)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in KubeCommands.Logs(kube, pod.Host, previous))
        {
            start.ArgumentList.Add(argument);
        }
        foreach (var (key, value) in environment)
        {
            start.Environment[key] = value;
        }
        var output = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            await output.DisposeAsync();
            await _dialogs.ShowError(e.Message);
            return;
        }
        process.StandardInput.Close();
        // Output and errors into the file, as they come.
        var gate = new Lock();
        async Task Pump(Stream from)
        {
            var buffer = new byte[16_384];
            int read;
            while ((read = await from.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                lock (gate)
                {
                    output.Write(buffer, 0, read);
                    output.Flush();
                }
            }
        }
        var pumping = Task.WhenAll(Pump(process.StandardOutput.BaseStream), Pump(process.StandardError.BaseStream));
        _ = pumping.ContinueWith(_ => output.Dispose(), TaskScheduler.Default);
        if (previous)
        {
            await pumping;
            await process.WaitForExitAsync();
        }
        else
        {
            _logs.Add(process);
        }
        ViewRequested?.Invoke(new ViewRequest(file, shown, Follow: !previous, OnClose: () => StopLog(process)));
    }

    private void StopLog(Process process)
    {
        _logs.Remove(process);
        Kill(process);
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    /// <summary>Any container of any pod of the current context, running or not (a pod that keeps crashing is the one whose log is wanted).</summary>
    private async Task<RemoteLocation?> ChooseContainer(bool previous)
    {
        await Remote.RefreshPods();
        var context = Remote.CurrentContext ?? "";
        var choices = Remote.Pods.SelectMany(pod => (pod.Containers.Count == 0 ? [""] : pod.Containers).Select(container => (Pod: pod, Container: container))).ToList();
        if ((RemoteDialogs ?? _dialogs as IRemoteDialogs) is not { } dialogs)
        {
            // namespace/pod/container, typed.
            var typed = (await _dialogs.AskText(previous ? L("Log del contenitore precedente") : L("Log del contenitore"), L("Il contenitore, nel contesto %@:", context), "", L("Apri")))?.Trim();
            var parts = (typed ?? "").Split('/');
            return parts.Length >= 2 ? new KubePod(parts[0], parts[1], "", []).Location(context, parts.Length > 2 ? parts[2] : "") : null;
        }
        if (choices.Count == 0)
        {
            await _dialogs.Inform(L("Nessun pod"), Remote.PodsProblem ?? L("Nel contesto %@ non ci sono pod.", context));
            return null;
        }
        var titles = choices.Select(c => c.Pod.Namespace + "/" + c.Pod.Name + (c.Container.Length == 0 ? "" : " › " + c.Container)
            + (c.Pod.IsRunning ? "" : " (" + c.Pod.Phase + ")")).ToList();
        var index = await dialogs.AskFromList(previous ? L("Log del contenitore precedente") : L("Log del contenitore"), L("Il contenitore, nel contesto %@:", context), titles);
        return index >= 0 && index < choices.Count ? choices[index].Pod.Location(context, choices[index].Container) : null;
    }

    // ConfigMaps and Secrets

    /// <summary>The ConfigMaps and Secrets of the namespace of the active pod, or of one chosen, in the active panel.</summary>
    private async Task OpenConfigData()
    {
        var panel = Active;
        if (ActivePod?.Kube is { } kube)
        {
            panel.Navigate(RemoteLocation.KubernetesConfig(kube.Context, kube.Namespace).Address);
            return;
        }
        await Remote.RefreshPods();
        var context = Remote.CurrentContext ?? "";
        var namespaces = Remote.Pods.Select(p => p.Namespace).Append("default").Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        string? chosen;
        if ((RemoteDialogs ?? _dialogs as IRemoteDialogs) is { } dialogs)
        {
            var index = await dialogs.AskFromList(L("ConfigMap e Secret"), L("Il namespace, nel contesto %@:", context.Length == 0 ? "?" : context), namespaces);
            chosen = index >= 0 && index < namespaces.Count ? namespaces[index] : null;
        }
        else
        {
            chosen = (await _dialogs.AskText(L("ConfigMap e Secret"), L("Il namespace, nel contesto %@:", context.Length == 0 ? "?" : context), "default", L("Apri")))?.Trim();
        }
        if (!string.IsNullOrEmpty(chosen))
        {
            panel.Navigate(RemoteLocation.KubernetesConfig(context, chosen).Address);
        }
    }

    // Manifests

    /// <summary>
    /// The files marked in the active panel (or the one under the cursor), as
    /// kubectl takes them: a folder with a kustomization, or YAML files; on
    /// "..", the folder shown when it is a kustomization.
    /// </summary>
    private (IReadOnlyList<string> Paths, string Folder)? ManifestSources()
    {
        var panel = Active;
        if (panel.IsRemote || RemoteLocation.IsAddress(panel.Directory) || panel.InArchive || panel.InResults)
        {
            return null;
        }
        var paths = panel.Targets().Select(i => i.Path).ToList();
        if (paths.Count == 0 || panel.CursorItem is { IsParentEntry: true } && panel.Marked.Count == 0)
        {
            if (!KubeCommands.IsKustomization(panel.Directory))
            {
                return null;
            }
            paths = [panel.Directory];
        }
        return (paths, panel.Directory);
    }

    /// <summary>
    /// Runs <paramref name="arguments"/> of <paramref name="tool"/> off the UI
    /// thread, its output into a file shown in the viewer as <paramref name="title"/>;
    /// what it wrote on failing, unless <paramref name="accepting"/> takes the status.
    /// </summary>
    private async Task ShowToolOutput(string tool, IReadOnlyList<string> arguments, string name, string title, Func<int, bool>? accepting = null, string? empty = null)
    {
        var environment = Remote.KubectlVariables;
        var (ok, text, problems) = await Task.Run(() =>
        {
            var start = new ProcessStartInfo(tool)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
            foreach (var (key, value) in environment)
            {
                start.Environment[key] = value;
            }
            try
            {
                using var process = Process.Start(start) ?? throw new InvalidOperationException();
                process.StandardInput.Close();
                var errors = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return ((accepting ?? (s => s == 0))(process.ExitCode), output, errors.Result);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                return (false, "", e.Message);
            }
        });
        if (!ok)
        {
            await _dialogs.Inform(title, DockerReason(problems));
            return;
        }
        if (text.Length == 0 && empty is not null)
        {
            await _dialogs.Inform(title, empty);
            return;
        }
        var file = Path.Combine(KubernetesFolder("k8s"), SafeName(name));
        await File.WriteAllTextAsync(file, text);
        ViewRequested?.Invoke(new ViewRequest(file, title));
    }

    /// <summary>The useful line of what a tool wrote on failing.</summary>
    private static string DockerReason(string errors) =>
        errors.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? "";

    private async Task<string?> Kubectl()
    {
        if (await Task.Run(() => Remote.KubectlTool) is { } tool)
        {
            return tool;
        }
        await _dialogs.Inform(L("kubectl non trovato"), KubectlMissing);
        return null;
    }

    /// <summary>Render with Kustomize: the manifests of the kustomization, as kubectl builds them, in the viewer.</summary>
    private async Task RenderKustomize()
    {
        if (ManifestSources() is not { Paths: [var folder] } || !KubeCommands.IsKustomization(folder) || await Kubectl() is not { } tool)
        {
            _dialogs.Beep();
            return;
        }
        var name = Path.GetFileName(folder);
        await ShowToolOutput(tool, KubeCommands.Kustomize(folder), name + "-kustomize.yaml", L("%@ — Kustomize", name));
    }

    /// <summary>Render with Helm: <c>helm template</c> of the chart.</summary>
    private async Task RenderHelm()
    {
        if (ManifestSources() is not { Paths: [var chart] } || !KubeCommands.IsChart(chart))
        {
            _dialogs.Beep();
            return;
        }
        if (await Task.Run(() => KubeTool.Helm) is not { } helm)
        {
            await _dialogs.Inform(L("helm non trovato"), OperatingSystem.IsMacOS()
                ? L("Il render di un chart usa helm: si installa con Homebrew (brew install helm).")
                : L("Il render di un chart usa helm: si installa con il gestore di pacchetti del sistema o dal sito di Helm."));
            return;
        }
        var name = Path.GetFileName(chart);
        await ShowToolOutput(helm, KubeCommands.HelmTemplate(chart), name + "-helm.yaml", L("%@ — Helm", name));
    }

    /// <summary>Compare with the Cluster: <c>kubectl diff</c> of the manifests against the current context, in the viewer.</summary>
    private async Task DiffWithCluster()
    {
        if (ManifestSources() is not { } sources || await Kubectl() is not { } tool)
        {
            _dialogs.Beep();
            return;
        }
        await Remote.RefreshPods();
        var context = Remote.CurrentContext ?? "";
        var name = Path.GetFileName(sources.Paths[0]);
        // kubectl diff ends with 1 when there are differences.
        await ShowToolOutput(tool, KubeCommands.Diff(context, KubeCommands.Sources(sources.Paths, KubeCommands.IsKustomization)), name + ".diff",
            L("%@ rispetto a %@", name, context), s => s <= 1, L("Nessuna differenza con il cluster %@.", context));
    }

    /// <summary>
    /// Apply to the Cluster: after a question that names the context (and
    /// asks again in production), <c>kubectl apply</c> in the output pane,
    /// with its exit code.
    /// </summary>
    private async Task ApplyToCluster()
    {
        if (ManifestSources() is not { } sources || await Kubectl() is not { } tool)
        {
            _dialogs.Beep();
            return;
        }
        await Remote.RefreshPods();
        var context = Remote.CurrentContext ?? "";
        var names = string.Join(", ", sources.Paths.Select(Path.GetFileName));
        if (!await _dialogs.Confirm(L("Applicare %@ al cluster?", names),
                L("Nel contesto %@. Prima di applicare, Confronta col cluster mostra cosa cambierebbe.", context), L("Applica")))
        {
            return;
        }
        if (KubeListing.Matches(context, Settings.ProductionContexts)
            && !await _dialogs.Confirm(L("«%@» è un contesto di produzione", context), L("Stai per %@ in %@. Continuare?", L("applicare %@", names), context), L("Continua")))
        {
            return;
        }
        var arguments = KubeCommands.Apply(context, KubeCommands.Sources(sources.Paths, KubeCommands.IsKustomization));
        var command = new RemoteLaunch(tool, arguments, new Dictionary<string, string>()).CommandLine(Shell.Family);
        RunInConsole(command, sources.Folder, Active);
    }

    // Port-forwards

    /// <summary>A port of this computer to one of the pod of the active panel, until stopped (Commands → Kubernetes → Running Port-forwards).</summary>
    private async Task StartPortForward()
    {
        if (ActivePod is not { Kube: { } kube } pod)
        {
            _dialogs.Beep();
            return;
        }
        var typed = await _dialogs.AskText(L("Port-forward"), L("Porta di questo computer e porta del pod, per esempio 8080:80:"), "8080:80", L("Avvia"));
        if (typed is null)
        {
            return;
        }
        if (KubeCommands.Ports(typed) is not { } ports)
        {
            await _dialogs.Inform(L("Porte non valide"), L("Scrivi due porte da 1 a 65535, come 8080:80, o una sola."));
            return;
        }
        if (await Kubectl() is not { } tool)
        {
            return;
        }
        var environment = Remote.KubectlVariables;
        var (process, problem) = await Task.Run(() => StartForward(tool, environment, KubeCommands.PortForward(kube, pod.Host, ports.Local, ports.Remote)));
        if (process is null)
        {
            await _dialogs.Inform(L("Port-forward non avviato"), problem.Length == 0 ? L("kubectl port-forward si è fermato.") : problem);
            return;
        }
        var forward = new PortForward(Guid.NewGuid(), pod.Server, ports.Local, ports.Remote, process);
        _portForwards.Add(forward);
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => _post(() => ForgetPortForward(forward.Id));
        if (process.HasExited)
        {
            ForgetPortForward(forward.Id);
        }
        Changed?.Invoke();
    }

    /// <summary>Starts kubectl port-forward and waits until it listens ("Forwarding from…") or fails; what it said when it failed.</summary>
    private static (Process? Process, string Problem) StartForward(string tool, IReadOnlyDictionary<string, string> environment, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(tool)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        foreach (var (key, value) in environment)
        {
            start.Environment[key] = value;
        }
        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (null, e.Message);
        }
        process.StandardInput.Close();
        var said = new System.Text.StringBuilder();
        var listening = new TaskCompletionSource();
        void Read(StreamReader reader) => _ = Task.Run(async () =>
        {
            // Read to the end, or a full pipe would stop it.
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                lock (said)
                {
                    said.AppendLine(line);
                }
                if (line.Contains("Forwarding from", StringComparison.Ordinal))
                {
                    listening.TrySetResult();
                }
            }
            listening.TrySetResult();
        });
        Read(process.StandardOutput);
        Read(process.StandardError);
        listening.Task.Wait(TimeSpan.FromSeconds(10));
        if (process.HasExited)
        {
            lock (said)
            {
                return (null, DockerReason(said.ToString()));
            }
        }
        return (process, "");
    }

    public void StopPortForward(Guid id)
    {
        if (_portForwards.FirstOrDefault(f => f.Id == id) is { } forward)
        {
            Kill(forward.Process);
        }
        ForgetPortForward(id);
    }

    private void ForgetPortForward(Guid id)
    {
        if (_portForwards.RemoveAll(f => f.Id == id) > 0)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Commands → Kubernetes → Running Port-forwards: one item each, stopping it.</summary>
    private List<MenuAction> PortForwardItems()
    {
        if (_portForwards.Count == 0)
        {
            return [new MenuAction(L("Nessun port-forward attivo"), Enabled: false)];
        }
        return _portForwards.Select(f => new MenuAction(L("Ferma il port-forward %@", f.Title), () =>
        {
            StopPortForward(f.Id);
            return Task.CompletedTask;
        })).ToList();
    }

    /// <summary>Trifora is closing: kubectl's port-forwards and logs stop with it.</summary>
    private void StopKubernetes()
    {
        foreach (var forward in _portForwards.ToList())
        {
            Kill(forward.Process);
        }
        _portForwards.Clear();
        foreach (var log in _logs.ToList())
        {
            Kill(log);
        }
        _logs.Clear();
    }
}
