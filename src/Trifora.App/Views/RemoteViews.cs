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
}

/// <summary>The SFTP and Containers sections of the locations dropdown.</summary>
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
        if (!remote.HasDocker)
        {
            // Containers only where docker or podman is there.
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
}
