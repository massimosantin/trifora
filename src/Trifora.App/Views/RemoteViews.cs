using Avalonia.Controls;
using Avalonia.Layout;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>The dialogs of the remote panels: the container to open, the SFTP Servers window, a password that can be kept.</summary>
/// <remarks>As the alert of Bifora's <c>openContainer</c>: a list of the running containers and a folder.</remarks>
public sealed class RemoteDialogs(Window owner) : IRemoteDialogs, IServerDialogs
{
    private ServersWindow? _servers;

    /// <summary>One window at a time: a second Connect to SFTP Server brings it back with what is new.</summary>
    public void ShowServers(ServersSession session)
    {
        _servers?.Close();
        var window = new ServersWindow(session);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_servers, window))
            {
                _servers = null;
            }
        };
        _servers = window;
        window.Show(owner);
    }

    /// <summary>As Bifora's password alert: the field, and Remember in the system's store when there is one.</summary>
    public async Task<(string Password, bool Remember)?> AskServerPassword(string title, string message, string? rememberTitle)
    {
        var field = new TextBox { PasswordChar = '•', MinWidth = 320, PlaceholderText = L("Password") };
        var remember = new CheckBox { Content = rememberTitle, IsVisible = rememberTitle is not null };
        var content = new StackPanel { Spacing = 8, Children = { field, remember } };
        var dialog = new DialogWindow(title, message, content, [(L("Connetti"), "ok", true, false), (L("Annulla"), "cancel", false, true)]);
        dialog.Opened += (_, _) => field.Focus();
        await dialog.ShowDialog(owner);
        if (dialog.Result != "ok")
        {
            return null;
        }
        return (field.Text ?? "", remember.IsChecked == true && rememberTitle is not null);
    }

    public async Task<(string Container, string Folder)?> AskContainer(IReadOnlyList<DockerContainer> containers)
    {
        var list = new ComboBox { MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = 0 };
        foreach (var container in containers)
        {
            var item = new ComboBoxItem { Content = container.Name };
            ToolTip.SetTip(item, container.Image + " — " + container.Status);
            list.Items.Add(item);
        }
        var folder = new TextBox { MinWidth = 320, PlaceholderText = L("Cartella (vuoto: quella di lavoro)") };
        var content = new StackPanel { Spacing = 8, Children = { list, folder } };
        var dialog = new DialogWindow(L("Apri un contenitore"), L("I file del contenitore si sfogliano, si copiano e si modificano come quelli di un server SFTP."), content,
            [(L("Apri"), "ok", true, false), (L("Annulla"), "cancel", false, true)]);
        dialog.Opened += (_, _) => list.Focus();
        await dialog.ShowDialog(owner);
        if (dialog.Result != "ok" || list.SelectedIndex < 0)
        {
            return null;
        }
        return (containers[list.SelectedIndex].Name, folder.Text?.Trim() ?? "");
    }

    /// <summary>As Bifora's <c>PodChooser</c>: context, pod, container and folder; the pods are read again when the context changes.</summary>
    public async Task<RemoteLocation?> AskPod(IReadOnlyList<string> contexts, string? current, IReadOnlyList<KubePod> pods,
        Func<string, Task<IReadOnlyList<KubePod>>> podsOf)
    {
        var contextBox = new ComboBox { MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = contexts };
        var podBox = new ComboBox { MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Stretch };
        var containerBox = new ComboBox { MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Stretch };
        var folder = new TextBox { MinWidth = 320, PlaceholderText = L("la cartella di lavoro del contenitore") };
        var status = new TextBlock { FontSize = 12, Opacity = 0.7, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 420 };
        var running = new List<KubePod>();
        var reading = 0;
        void Show(IReadOnlyList<KubePod> list)
        {
            running = list.Where(p => p.IsRunning).ToList();
            podBox.ItemsSource = running.Select(p => p.Namespace + "/" + p.Name).ToList();
            podBox.SelectedIndex = running.Count > 0 ? 0 : -1;
            status.Text = running.Count == 0 ? L("Nessun pod in esecuzione") : L("Pod in esecuzione: %d", running.Count);
        }
        podBox.SelectionChanged += (_, _) =>
        {
            var index = podBox.SelectedIndex;
            containerBox.ItemsSource = index >= 0 && index < running.Count ? running[index].Containers : [];
            containerBox.SelectedIndex = index >= 0 && index < running.Count && running[index].Containers.Count > 0 ? 0 : -1;
        };
        async Task Read(string context)
        {
            var token = ++reading;
            status.Text = L("Lettura dei pod…");
            podBox.ItemsSource = null;
            try
            {
                var list = await podsOf(context);
                if (token == reading)
                {
                    Show(list);
                }
            }
            catch (RemoteException e)
            {
                if (token == reading)
                {
                    Show([]);
                    status.Text = e.Message;
                }
            }
        }
        Grid Row(string label, Control field)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*") };
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 0, 8, 0) };
            grid.Children.Add(text);
            Grid.SetColumn(field, 1);
            grid.Children.Add(field);
            return grid;
        }
        var content = new StackPanel
        {
            Spacing = 8,
            Children = { Row(L("Contesto:"), contextBox), Row(L("Pod:"), podBox), Row(L("Contenitore:"), containerBox), Row(L("Cartella:"), folder), status },
        };
        // The pods of the current context are known: shown at once; another context's are read.
        var initial = current is null ? -1 : contexts.ToList().IndexOf(current);
        if (initial >= 0 || contexts.Count == 0)
        {
            contextBox.SelectedIndex = initial;
            Show(pods);
        }
        else
        {
            contextBox.SelectedIndex = 0;
            _ = Read(contexts[0]);
        }
        contextBox.SelectionChanged += (_, _) =>
        {
            if (contextBox.SelectedItem is string context)
            {
                _ = Read(context);
            }
        };
        var dialog = new DialogWindow(L("Apri un pod Kubernetes"), "", content, [(L("Apri"), "ok", true, false), (L("Annulla"), "cancel", false, true)]);
        dialog.Opened += (_, _) => podBox.Focus();
        await dialog.ShowDialog(owner);
        var chosen = podBox.SelectedIndex;
        if (dialog.Result != "ok" || chosen < 0 || chosen >= running.Count)
        {
            return null;
        }
        var location = running[chosen].Location(contextBox.SelectedItem as string ?? "", containerBox.SelectedItem as string ?? "");
        var typed = folder.Text?.Trim() ?? "";
        return typed.StartsWith('/') ? location with { Path = typed } : location;
    }

    public async Task<int> AskFromList(string title, string message, IReadOnlyList<string> items)
    {
        var list = new ComboBox { MinWidth = 340, HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = items, SelectedIndex = items.Count > 0 ? 0 : -1 };
        var dialog = new DialogWindow(title, message, list, [(L("Apri"), "ok", true, false), (L("Annulla"), "cancel", false, true)]);
        dialog.Opened += (_, _) => list.Focus();
        await dialog.ShowDialog(owner);
        return dialog.Result == "ok" ? list.SelectedIndex : -1;
    }
}

/// <summary>The SFTP, Containers and Kubernetes sections of the locations dropdown.</summary>
/// <remarks>As the remote part of Bifora's <c>PaneController.swift</c> menu.</remarks>
internal static class RemoteMenus
{
    public static IEnumerable<Control> Items(Workspace workspace, Side side, Action done)
    {
        var panel = workspace.Panel(side);
        var here = RemoteLocation.Parse(panel.Directory)?.Server;
        void Go(string address)
        {
            workspace.SetActive(side);
            _ = workspace.GoTo(address, side);
            done();
        }
        void Run(CommandId id)
        {
            workspace.SetActive(side);
            _ = workspace.Execute(id);
        }
        yield return new Separator();
        yield return new MenuItem { Header = "SFTP", IsEnabled = false };
        // The servers kept, by name (with their group), then the others.
        foreach (var (group, kept) in ServerLibrary.Grouped(workspace.Remote.Saved.List))
        {
            foreach (var saved in kept)
            {
                var item = PaneView.Item(group.Length == 0 ? saved.Title : saved.Title + "  —  " + group, () => Go(saved.Location.Address),
                    isChecked: here is not null && saved.Matches(here));
                ToolTip.SetTip(item, saved.Address + (saved.Notes.Length == 0 ? "" : "\n" + saved.Notes));
                yield return item;
            }
        }
        foreach (var server in workspace.Remote.Servers())
        {
            yield return PaneView.Item(server.Title, () => Go(server.Address), isChecked: here == server.Server);
        }
        yield return PaneView.Item(Commands.Info(CommandId.ConnectSftp).Title, () => Run(CommandId.ConnectSftp));
        var remote = workspace.Remote;
        foreach (var item in Containers(workspace, here, Go, Run))
        {
            yield return item;
        }
        foreach (var item in Pods(workspace, here, Go, Run))
        {
            yield return item;
        }
    }

    /// <summary>The running containers, where docker or podman is there and Settings → Containers shows them.</summary>
    private static IEnumerable<Control> Containers(Workspace workspace, RemoteLocation? here, Action<string> Go, Action<CommandId> Run)
    {
        var remote = workspace.Remote;
        if (!remote.HasDocker || !workspace.Settings.ShowsDocker)
        {
            yield break;
        }
        // Read again each time the menu opens: what was read last is shown meanwhile.
        _ = remote.RefreshContainers();
        yield return new Separator();
        yield return new MenuItem { Header = L("Contenitori"), IsEnabled = false };
        foreach (var container in remote.Containers)
        {
            var item = PaneView.Item(container.Name + (container.Image.Length > 0 ? "  —  " + container.Image : ""), () => Go(container.Location.Address),
                isChecked: here == container.Location.Server);
            ToolTip.SetTip(item, container.Image + " — " + container.Status);
            yield return item;
        }
        if (remote.Containers.Count == 0)
        {
            var note = new MenuItem
            {
                // What was read last, while it is read again.
                Header = !remote.ContainersRead ? L("Ricerca dei contenitori…")
                    : remote.ContainersProblem is not null ? L("Docker non risponde") : L("Nessun contenitore in esecuzione"),
                IsEnabled = false,
            };
            if (remote.ContainersProblem is { } problem)
            {
                ToolTip.SetTip(note, problem);
            }
            yield return note;
        }
        yield return PaneView.Item(L("Apri un contenitore…"), () => Run(CommandId.OpenContainer));
    }

    /// <summary>
    /// The running pods of kubectl's current context, when Settings →
    /// Containers shows them: one item for each container of a pod with more
    /// than one, then Open a Pod….
    /// </summary>
    private static IEnumerable<Control> Pods(Workspace workspace, RemoteLocation? here, Action<string> Go, Action<CommandId> Run)
    {
        if (!workspace.Settings.ShowsKubernetes)
        {
            yield break;
        }
        var remote = workspace.Remote;
        // Read again each time the menu opens: what was read last is shown meanwhile.
        _ = remote.RefreshPods();
        yield return new Separator();
        yield return new MenuItem { Header = "Kubernetes" + (remote.CurrentContext is { } current ? " — " + current : ""), IsEnabled = false };
        var running = remote.Pods.Where(p => p.IsRunning).ToList();
        foreach (var pod in running.Take(40))
        {
            foreach (var container in pod.Containers.Count > 1 ? pod.Containers : [""])
            {
                var location = pod.Location(remote.CurrentContext ?? "", container);
                var item = PaneView.Item(pod.Namespace + "/" + pod.Name + (container.Length == 0 ? "" : " › " + container), () => Go(location.Address),
                    isChecked: here == location.Server);
                ToolTip.SetTip(item, string.Join(", ", pod.Containers));
                yield return item;
            }
        }
        if (running.Count == 0)
        {
            var note = new MenuItem
            {
                // What was read last, while it is read again.
                Header = !remote.PodsRead ? L("Lettura del cluster…")
                    : remote.PodsProblem is not null ? L("Il cluster non risponde") : L("Nessun pod in esecuzione"),
                IsEnabled = false,
            };
            if (remote.PodsProblem is { } problem)
            {
                ToolTip.SetTip(note, problem);
            }
            yield return note;
        }
        yield return PaneView.Item(L("Apri un pod…"), () => Run(CommandId.OpenPod));
    }
}
