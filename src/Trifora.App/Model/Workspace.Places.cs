using Trifora.Core;
using Trifora.Platform;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// The places of the locations dropdown beyond the disks: the cloud drives,
/// the servers of the network, Connect to Server.
/// </summary>
/// <remarks>As the Cloud and Network parts of Bifora's <c>PaneController.swift</c> (rebuildVolumes, askServerAddress, connect).</remarks>
public sealed partial class Workspace
{
    private IReadOnlyList<Place>? _cloudDrives;
    private IReadOnlyList<Place> _mountedShares = [];
    private DateTime _cloudRead;
    private Task? _serverSearch;

    /// <summary>The cloud drives, read again when asked or when what was read is a few seconds old.</summary>
    public IReadOnlyList<Place> CloudDrives(bool fresh = false)
    {
        if (fresh || _cloudDrives is null || DateTime.UtcNow - _cloudRead > TimeSpan.FromSeconds(10))
        {
            _cloudDrives = Platform.CloudDrives();
            _mountedShares = Platform.MountedShares();
            _cloudRead = DateTime.UtcNow;
        }
        return _cloudDrives;
    }

    /// <summary>The shares mounted where the volumes do not list them (gvfs on Linux).</summary>
    public IReadOnlyList<Place> MountedShares()
    {
        CloudDrives();
        return _mountedShares;
    }

    /// <summary>The cloud drive or the mounted share a folder is in: the dropdown shows it rather than the disk.</summary>
    public Place? PlaceOf(string directory) =>
        Trifora.Platform.CloudDrives.Containing(directory, CloudDrives().Concat(MountedShares()));

    /// <summary>The servers found on the network the last time it was looked at, and the shares of the folders visited lately.</summary>
    public IReadOnlyList<NetworkServer> NetworkServers
    {
        get
        {
            var recent = Recent.Entries.Select(NetworkTexts.ShareOf).OfType<string>()
                .Select(share => new NetworkServer(NetworkTexts.ShareTitle(share), share));
            return [.. FoundServers.Concat(recent).DistinctBy(s => s.Address, StringComparer.OrdinalIgnoreCase)];
        }
    }

    private IReadOnlyList<NetworkServer> FoundServers { get; set; } = [];

    /// <summary>Whether the network was looked at once: until then the dropdown says it is looking.</summary>
    public bool ServersSearched { get; private set; }

    /// <summary>Looks for servers in the background, unless it is looking already; the dropdown shows them the next time.</summary>
    public Task SearchServers()
    {
        if (_serverSearch is { IsCompleted: false } running)
        {
            return running;
        }
        return _serverSearch = Search();

        async Task Search()
        {
            IReadOnlyList<NetworkServer> found;
            try
            {
                found = await Task.Run(() => Platform.FindServers(CancellationToken.None));
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                found = [];
            }
            FoundServers = found;
            ServersSearched = true;
        }
    }

    /// <summary>
    /// The locations dropdown's Connect to Server…: an address typed, as
    /// <c>smb://server/share</c>, <c>server/share</c> or <c>\\server\share</c>;
    /// an <c>sftp://</c> address goes to the server; nonsense is refused with a beep.
    /// </summary>
    public async Task ConnectToServer(Side side, string? initial = null)
    {
        var typed = (await _dialogs.AskText(L("Connetti al server"), L("Indirizzo del server, per esempio smb://server/condivisione:"),
            initial ?? Settings.LastServerAddress ?? "smb://", L("Connetti")))?.Trim();
        if (string.IsNullOrEmpty(typed))
        {
            return;
        }
        if (RemoteLocation.IsAddress(typed) && RemoteLocation.Parse(typed) is { } location)
        {
            SetActive(side);
            await GoTo(location.Address, side);
            return;
        }
        if (ServerAddress.Parse(typed) is not { } address)
        {
            _dialogs.Beep();
            return;
        }
        Settings.LastServerAddress = typed;
        SaveSettings();
        await Connect(address, side);
    }

    /// <summary>
    /// A server of the Network section: connected to, or, when the system
    /// cannot choose the share itself as macOS does, asked for it.
    /// </summary>
    public async Task ConnectToServer(NetworkServer server, Side side)
    {
        if (ServerAddress.Parse(server.Address) is not { } address)
        {
            _dialogs.Beep();
            return;
        }
        if (address.Share.Length == 0 && Platform.Kind != PlatformKind.MacOS)
        {
            await ConnectToServer(side, address.Url + "/");
            return;
        }
        await Connect(address, side);
    }

    /// <summary>Hands the address to the system, which asks for the password and mounts the share; then the panel shows it.</summary>
    private async Task Connect(ServerAddress address, Side side)
    {
        ShowNotice(L("Connessione a %@…", address.Title));
        string? folder;
        try
        {
            folder = await Platform.ConnectToServer(address, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            await _dialogs.ShowError(L("Connessione a %@ non riuscita: %@", address.Title, e.Message));
            return;
        }
        if (folder is null)
        {
            // Cancelled in the system's window, or never mounted.
            return;
        }
        // The new share is among the places from now on.
        _cloudDrives = null;
        SetActive(side);
        await GoTo(folder, side);
    }
}
