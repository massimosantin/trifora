using Avalonia.Controls;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>The Cloud and Network sections of the locations dropdown.</summary>
/// <remarks>As the Cloud and Network parts of the menu of Bifora's <c>PaneController.swift</c>.</remarks>
internal static class PlacesMenus
{
    /// <summary>The cloud drives, after the volumes; nothing when there are none.</summary>
    public static IEnumerable<Control> Cloud(Workspace workspace, Side side, Action done)
    {
        var drives = workspace.CloudDrives(fresh: true);
        if (drives.Count == 0)
        {
            yield break;
        }
        var here = workspace.PlaceOf(workspace.Panel(side).Directory);
        yield return new Separator();
        yield return new MenuItem { Header = "Cloud", IsEnabled = false };
        foreach (var drive in drives)
        {
            var item = PaneView.Item(drive.Title, () => Go(workspace, side, drive.Path, done), isChecked: here == drive);
            ToolTip.SetTip(item, Workspace.Abbreviate(drive.Path));
            yield return item;
        }
    }

    /// <summary>The network, after the favourites: the shares mounted, the servers found, Connect to Server….</summary>
    public static IEnumerable<Control> Network(Workspace workspace, Side side, Action done)
    {
        // Looked for each time the list opens: what was found last is shown meanwhile.
        _ = workspace.SearchServers();
        var here = workspace.PlaceOf(workspace.Panel(side).Directory);
        yield return new Separator();
        yield return new MenuItem { Header = L("Rete"), IsEnabled = false };
        foreach (var share in workspace.MountedShares())
        {
            var item = PaneView.Item(share.Title, () => Go(workspace, side, share.Path, done), isChecked: here == share);
            ToolTip.SetTip(item, share.Path);
            yield return item;
        }
        var servers = workspace.NetworkServers;
        foreach (var server in servers)
        {
            var item = PaneView.Item(server.Title, () =>
            {
                _ = workspace.ConnectToServer(server, side);
                done();
            });
            ToolTip.SetTip(item, server.Address);
            yield return item;
        }
        if (servers.Count == 0)
        {
            yield return new MenuItem { Header = workspace.ServersSearched ? L("Nessun server trovato") : L("Ricerca dei server…"), IsEnabled = false };
        }
        yield return PaneView.Item(L("Connetti al server…"), () => _ = workspace.ConnectToServer(side));
    }

    private static void Go(Workspace workspace, Side side, string path, Action done)
    {
        workspace.SetActive(side);
        _ = workspace.GoTo(path, side);
        done();
    }
}
