using Avalonia.Controls;
using Avalonia.Layout;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>The dialogs of the remote panels: the container to open.</summary>
/// <remarks>As the alert of Bifora's <c>openContainer</c>: a list of the running containers and a folder.</remarks>
public sealed class RemoteDialogs(Window owner) : IRemoteDialogs
{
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
