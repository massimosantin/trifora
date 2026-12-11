using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using Trifora.Platform;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>The system as it is, but with the cloud drives and the servers of the test, and connecting to nothing.</summary>
internal sealed class PlacesPlatform : IPlatform
{
    private readonly IPlatform _real = CurrentPlatform.Instance;

    public List<Place> Cloud { get; } = [];
    public List<NetworkServer> Servers { get; } = [];
    public List<ServerAddress> Connected { get; } = [];

    /// <summary>The folder a connection shows; null as when the password is cancelled.</summary>
    public string? ConnectsTo { get; set; }

    public PlatformKind Kind { get; set; } = CurrentPlatform.Instance.Kind;
    public ShellInfo Shell => _real.Shell;
    public string FileManagerName => _real.FileManagerName;
    public void MoveToTrash(string path) => FileOperation.DeleteItem(path);
    public void Open(string path)
    {
    }

    public void Edit(string path)
    {
    }

    public void Reveal(string path)
    {
    }

    public void OpenTerminal(string folder, string? command)
    {
    }

    public IReadOnlyList<Place> Volumes() => _real.Volumes();
    public IReadOnlyList<Place> Favourites() => _real.Favourites();
    public void Beep()
    {
    }

    public IReadOnlyList<Place> CloudDrives() => Cloud;

    /// <summary>The folders of the cloud, and the state of some files by name; others are on this computer.</summary>
    public HashSet<string> CloudFolders { get; } = [];

    public Dictionary<string, CloudState?> CloudStates { get; } = [];

    public bool IsCloudFolder(string folder) => CloudFolders.Contains(folder);

    public CloudState? CloudStateOf(string path, bool inCloudFolder) =>
        !inCloudFolder ? null : CloudStates.TryGetValue(Path.GetFileName(path), out var state) ? state : CloudState.Local;

    /// <summary>Set, the search ends only when the test lets it.</summary>
    public TaskCompletionSource? Gate { get; set; }

    public async Task<IReadOnlyList<NetworkServer>> FindServers(CancellationToken cancel)
    {
        if (Gate is { } gate)
        {
            await gate.Task;
        }
        return [.. Servers];
    }

    /// <summary>The shares each server tells, by host; a server not here wants a login.</summary>
    public Dictionary<string, List<string>> Shares { get; } = [];

    public int SharesAsked { get; private set; }

    public Task<IReadOnlyList<string>?> ServerShares(ServerAddress server, CancellationToken cancel)
    {
        SharesAsked++;
        return Task.FromResult<IReadOnlyList<string>?>(Shares.TryGetValue(server.Host, out var shares) ? shares : null);
    }

    public Task<string?> ConnectToServer(ServerAddress address, CancellationToken cancel)
    {
        Connected.Add(address);
        return Task.FromResult(ConnectsTo);
    }
}

/// <summary>Bifora's 7 (locations dropdown): D-01, D-04, D-06, D-08, with cloud drives and servers of the test's own.</summary>
public class PlacesTests
{
    private static string Header(Control item) => item is MenuItem { Header: string header } ? header : "";

    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    [AvaloniaFact]
    public async Task D01_D04_a_cloud_drive_is_listed_shown_and_named_rather_than_the_disk()
    {
        var platform = new PlacesPlatform();
        using var bench = new Bench(b => b.Dir("cloud/iCloud/Notes"), platform);
        platform.Cloud.Add(new Place("iCloud Drive", bench.PathOf("cloud/iCloud")));
        var window = new MainWindow(bench.Workspace);
        window.Show();
        var pane = window.LeftPane;

        var items = pane.LocationItems();
        var headers = items.OfType<MenuItem>().Where(i => !i.IsEnabled).Select(Header).ToList();
        Assert.Equal([L("Volumi"), "Cloud", L("Preferiti"), L("Rete")], headers.Take(4));
        Assert.Contains("SFTP", headers);
        var cloud = items.OfType<MenuItem>().Single(i => Header(i) == "iCloud Drive");
        Click(cloud);
        await Wave3.Settle(() => bench.Left.Directory == bench.PathOf("cloud/iCloud"));
        await Wave3.Settle();
        Assert.Equal("iCloud Drive ▾", pane.LocationsTitle);

        // Deeper in, still the cloud drive; it is ticked, the disk is not.
        bench.Left.Navigate(bench.PathOf("cloud/iCloud/Notes"));
        await Wave3.Settle();
        Assert.Equal("iCloud Drive ▾", pane.LocationsTitle);
        var ticked = pane.LocationItems().OfType<MenuItem>().Where(i => i.Icon is not null).Select(Header).ToList();
        Assert.Equal(["iCloud Drive"], ticked);

        bench.Left.Navigate(bench.PathOf("left"));
        await Wave3.Settle();
        Assert.NotEqual("iCloud Drive ▾", pane.LocationsTitle);
        window.Close();
    }

    [AvaloniaFact]
    public async Task D06_the_servers_found_appear_the_next_time_the_list_opens()
    {
        var platform = new PlacesPlatform { Kind = PlatformKind.Linux };
        using var bench = new Bench(b => b.Dir("share"), platform);
        platform.Servers.Add(new NetworkServer("NAS di casa", "smb://nas.local/"));
        var window = new MainWindow(bench.Workspace);
        window.Show();

        platform.Gate = new TaskCompletionSource();
        var first = window.LeftPane.LocationItems().OfType<MenuItem>().Select(Header).ToList();
        Assert.Contains(L("Ricerca dei server…"), first);
        Assert.Contains(L("Connetti al server…"), first);
        platform.Gate.SetResult();
        platform.Gate = null;
        await Wave3.Settle(() => bench.Workspace.ServersSearched);
        var server = window.LeftPane.LocationItems().OfType<MenuItem>().Single(i => Header(i) == "NAS di casa");

        // An SMB server opens on its shares, read when it is pointed at.
        Assert.Equal([L("Lettura delle condivisioni…"), "", L("Connetti…")], server.Items.OfType<Control>().Select(Header));
        platform.Shares["nas.local"] = ["photos", "music"];
        server.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
        await Wave3.Settle(() => server.Items.Count == 4);
        Assert.Equal(["photos", "music", "", L("Connetti…")], server.Items.OfType<Control>().Select(Header));
        // Asked again only after a minute.
        server.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent));
        Assert.Equal(1, platform.SharesAsked);
        platform.ConnectsTo = bench.PathOf("share");
        Click(server.Items.OfType<MenuItem>().First());
        await Wave3.Settle(() => platform.Connected.Count == 1);
        Assert.Equal(new ServerAddress("smb", "nas.local", "photos"), platform.Connected[0]);
        platform.Connected.Clear();
        // A server that wants a login says so.
        platform.Servers.Add(new NetworkServer("Chiuso", "smb://locked.local/"));
        await bench.Workspace.SearchServers();
        var locked = window.LeftPane.LocationItems().OfType<MenuItem>().Single(i => Header(i) == "Chiuso");
        await bench.Workspace.ReadShares(platform.Servers[^1]);
        locked = window.LeftPane.LocationItems().OfType<MenuItem>().Single(i => Header(i) == "Chiuso");
        Assert.Equal([L("Serve l'accesso per vedere le condivisioni"), "", L("Connetti…")], locked.Items.OfType<Control>().Select(Header));

        // Connect…: without a share, Windows and Linux ask for it, the server written already.
        bench.Dialogs.Texts.Enqueue("smb://nas.local/photos");
        Click(server.Items.OfType<MenuItem>().Last());
        await Wave3.Settle(() => platform.Connected.Count == 1);
        Assert.Contains(bench.Dialogs.Asked, a => a.EndsWith("|smb://nas.local/", StringComparison.Ordinal));
        Assert.Equal(new ServerAddress("smb", "nas.local", "photos"), platform.Connected[0]);
        await Wave3.Settle(() => bench.Left.Directory == bench.PathOf("share"));

        // Nothing found: said so.
        platform.Servers.Clear();
        await bench.Workspace.SearchServers();
        Assert.Contains(L("Nessun server trovato"), window.LeftPane.LocationItems().OfType<MenuItem>().Select(Header));
        window.Close();
    }

    [AvaloniaFact]
    public async Task D08_connect_to_server_takes_the_three_forms_and_beeps_at_nonsense()
    {
        var platform = new PlacesPlatform();
        using var bench = new Bench(b => b.Dir("share"), platform);
        platform.ConnectsTo = bench.PathOf("share");
        foreach (var typed in new[] { "smb://server/share", "server/share", @"\\server\share" })
        {
            bench.Dialogs.Texts.Enqueue(typed);
            await bench.Workspace.ConnectToServer(Side.Right);
        }
        Assert.Equal(3, platform.Connected.Count);
        Assert.All(platform.Connected, a => Assert.Equal(new ServerAddress("smb", "server", "share"), a));
        Assert.Equal(bench.PathOf("share"), bench.Right.Directory);
        Assert.Equal(Side.Right, bench.Workspace.ActiveSide);
        // Each time the address typed last is offered, with the others typed before.
        var asked = L("Connetti al server") + "|" + L("Indirizzo del server, per esempio smb://server/condivisione, oppure https://server/cartella per WebDAV e SharePoint:") + "|";
        Assert.Equal([asked + "smb://", asked + "smb://server/share", asked + "server/share"], bench.Dialogs.Asked);
        Assert.Equal([@"\\server\share", "server/share", "smb://server/share"], bench.Workspace.Settings.ServerAddresses);

        bench.Dialogs.Texts.Enqueue("not a server!");
        await bench.Workspace.ConnectToServer(Side.Left);
        Assert.Equal(1, bench.Dialogs.Beeps);
        Assert.Equal(3, platform.Connected.Count);

        // Cancelled in the system's window: the panel stays where it is.
        platform.ConnectsTo = null;
        bench.Dialogs.Texts.Enqueue("smb://other/x");
        await bench.Workspace.ConnectToServer(Side.Left);
        Assert.Equal(4, platform.Connected.Count);
        Assert.Equal(bench.PathOf("left"), bench.Left.Directory);
        Assert.Empty(bench.Dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task PAN52_the_last_ten_addresses_each_once_the_latest_first_and_Remove_from_List()
    {
        var platform = new PlacesPlatform();
        using var bench = new Bench(b => b.Dir("share"), platform);
        // From before the list: the one address kept.
        bench.Workspace.Settings.LastServerAddress = "smb://old/share";
        Assert.Equal(["smb://old/share"], bench.Workspace.ServerAddresses);
        for (var i = 0; i < 11; i++)
        {
            bench.Dialogs.Texts.Enqueue($"smb://nas{i}/share");
            await bench.Workspace.ConnectToServer(Side.Left);
        }
        bench.Dialogs.Texts.Enqueue("smb://nas5/share");
        await bench.Workspace.ConnectToServer(Side.Left);
        Assert.Equal(["smb://nas5/share", "smb://nas10/share", "smb://nas9/share", "smb://nas8/share", "smb://nas7/share",
            "smb://nas6/share", "smb://nas4/share", "smb://nas3/share", "smb://nas2/share", "smb://nas1/share"], bench.Workspace.ServerAddresses);
        Assert.EndsWith("|smb://nas10/share", bench.Dialogs.Asked[^1], StringComparison.Ordinal);
        Assert.Equal(10, bench.Dialogs.LastList.History!.Count);

        // Remove from List takes the one shown off, for good.
        bench.Dialogs.LastList.Forget!("smb://nas9/share");
        Assert.DoesNotContain("smb://nas9/share", bench.Workspace.ServerAddresses);
        Assert.Equal(9, bench.Workspace.Settings.ServerAddresses!.Count);
    }

    [AvaloniaFact]
    public async Task PAN52_a_failed_mount_of_SharePoint_Online_points_to_OneDrive()
    {
        var platform = new FailingPlacesPlatform();
        using var bench = new Bench(b => b.Dir("share"), platform);
        bench.Dialogs.Texts.Enqueue("https://contoso.sharepoint.com/sites/Team/Shared%20Documents/Forms/AllItems.aspx");
        await bench.Workspace.ConnectToServer(Side.Left);
        Assert.Equal(new ServerAddress("https", "contoso.sharepoint.com", "sites/Team/Shared Documents"), platform.Asked);
        var error = Assert.Single(bench.Dialogs.Errors);
        Assert.Contains("OneDrive", error, StringComparison.Ordinal);
    }
}

/// <summary>The prompt that keeps its answers, as Bifora's <c>HistoryField</c>.</summary>
public class HistoryPromptTests
{
    [AvaloniaFact]
    public async Task Remove_from_List_takes_the_address_shown_off_and_empties_the_field()
    {
        var owner = new Window();
        owner.Show();
        var forgotten = new List<string>();
        var asking = new Dialogs(owner).AskText("Connetti al server", "Indirizzo:", "smb://a/x", "Connetti",
            history: ["smb://a/x", "smb://b/y"], forget: forgotten.Add);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var dialog = owner.OwnedWindows.OfType<DialogWindow>().Single();
        var box = dialog.GetLogicalDescendants().OfType<AutoCompleteBox>().Single();
        var remove = dialog.GetLogicalDescendants().OfType<Button>().Single(b => (string?)b.Content == L("Togli dall'elenco"));
        Assert.True(remove.IsEnabled);
        remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(["smb://a/x"], forgotten);
        Assert.Equal(["smb://b/y"], box.ItemsSource!.Cast<string>());
        Assert.Equal("", box.Text);
        Assert.False(remove.IsEnabled);
        box.Text = "smb://c/z";
        Assert.False(remove.IsEnabled);
        dialog.Choose("ok");
        Assert.Equal("smb://c/z", await asking);
        owner.Close();
    }
}

/// <summary>A system whose mounts all fail, as SharePoint Online does with WebDAV.</summary>
internal sealed class FailingPlacesPlatform : IPlatform
{
    private readonly IPlatform _real = CurrentPlatform.Instance;

    public ServerAddress? Asked { get; private set; }

    public PlatformKind Kind => _real.Kind;
    public ShellInfo Shell => _real.Shell;
    public string FileManagerName => _real.FileManagerName;
    public void MoveToTrash(string path) => FileOperation.DeleteItem(path);
    public void Open(string path)
    {
    }

    public void Edit(string path)
    {
    }

    public void Reveal(string path)
    {
    }

    public void OpenTerminal(string folder, string? command)
    {
    }

    public IReadOnlyList<Place> Volumes() => _real.Volumes();
    public IReadOnlyList<Place> Favourites() => _real.Favourites();
    public void Beep()
    {
    }

    public Task<string?> ConnectToServer(ServerAddress address, CancellationToken cancel)
    {
        Asked = address;
        throw new IOException("401 Unauthorized");
    }
}
