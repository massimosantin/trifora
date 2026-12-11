using Trifora.Core;
using Trifora.Platform;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>The windows of the saved servers; the window shows them, the tests drive the session without them.</summary>
public interface IServerDialogs
{
    /// <summary>Shows the SFTP Servers window (Connect to SFTP Server) for <paramref name="session"/>.</summary>
    void ShowServers(ServersSession session);

    /// <summary>A password for a server, and whether to keep it in the system's store; <paramref name="rememberTitle"/> null offers no such choice. Null when cancelled.</summary>
    Task<(string Password, bool Remember)?> AskServerPassword(string title, string message, string? rememberTitle);
}

/// <summary>What the texts about kept passwords say, by the store of the system.</summary>
public static class SecretTexts
{
    /// <summary>The state in the editor: a password kept, or none.</summary>
    public static string State(SecretStoreKind kind, bool kept) => kind switch
    {
        SecretStoreKind.None => L("Nessun portachiavi: la password non si può salvare"),
        _ when !kept => L("Nessuna salvata"),
        SecretStoreKind.CredentialManager => L("Salvata in Gestione credenziali"),
        SecretStoreKind.SecretService => L("Salvata nel portachiavi"),
        _ => L("Salvata nel Portachiavi"),
    };

    /// <summary>The placeholder of the field for a new password.</summary>
    public static string NewPassword(SecretStoreKind kind) => kind switch
    {
        SecretStoreKind.CredentialManager => L("Nuova password, da salvare in Gestione credenziali"),
        SecretStoreKind.SecretService => L("Nuova password, da salvare nel portachiavi"),
        _ => L("Nuova password, da salvare nel Portachiavi"),
    };

    /// <summary>The box of the password prompt; null where nothing can be kept.</summary>
    public static string? Remember(SecretStoreKind kind) => kind switch
    {
        SecretStoreKind.None => null,
        SecretStoreKind.CredentialManager => L("Ricorda in Gestione credenziali"),
        SecretStoreKind.SecretService => L("Ricorda nel portachiavi"),
        _ => L("Ricorda nel Portachiavi"),
    };

    /// <summary>What deleting a saved server leaves.</summary>
    public static string DeleteNote(SecretStoreKind kind) => kind switch
    {
        SecretStoreKind.None => L("Il server resta raggiungibile con il suo indirizzo."),
        SecretStoreKind.CredentialManager => L("Il server resta raggiungibile con il suo indirizzo. Una password in Gestione credenziali resta anch'essa: Modifica → Dimentica la toglie."),
        SecretStoreKind.SecretService => L("Il server resta raggiungibile con il suo indirizzo. Una password nel portachiavi resta anch'essa: Modifica → Dimentica la toglie."),
        _ => L("Il server resta raggiungibile con il suo indirizzo. Una password nel Portachiavi resta anch'essa: Modifica → Dimentica la toglie."),
    };
}

/// <summary>
/// Go → Connect to SFTP Server: the servers kept, by group, those used
/// lately and the hosts of <c>~/.ssh/config</c>; an address can be typed
/// too. Servers are added, changed, duplicated and deleted here.
/// </summary>
/// <remarks>The model of Bifora's <c>ServersWindowController</c> and <c>ServerEditor</c>; everything runs on the UI thread.</remarks>
public sealed class ServersSession
{
    private readonly Workspace _workspace;
    private string _typed = "";
    private int _selected = -1;

    public ServersSession(Workspace workspace)
    {
        _workspace = workspace;
        Reload();
        // The first server kept, ready for Return; else the address.
        _selected = Rows.ToList().FindIndex(r => r is Row.Saved);
    }

    /// <summary>A line of the list: the name of a group, or a server to connect to.</summary>
    public abstract record Row
    {
        public sealed record Header(string Title) : Row;

        public sealed record Saved(SavedServer Server) : Row;

        public sealed record Recent(RemoteLocation Server) : Row;

        public sealed record Configured(string Host) : Row;

        /// <summary>Where it goes; null for a header.</summary>
        public RemoteLocation? Location => this switch
        {
            Saved saved => saved.Server.Location,
            Recent recent => recent.Server,
            Configured configured => new RemoteLocation { Host = configured.Host },
            _ => null,
        };

        /// <summary>The columns: name, address, notes.</summary>
        public (string Name, string Address, string Notes) Columns => this switch
        {
            Header header => (header.Title, "", ""),
            Saved saved => (saved.Server.Title, saved.Server.Address, saved.Server.Notes.Replace('\n', ' ')),
            Recent recent => (recent.Server.Title, recent.Server.Title + (recent.Server.Path.Length == 0 ? "" : ":" + recent.Server.Path), ""),
            Configured configured => (configured.Host, configured.Host, ""),
            _ => ("", "", ""),
        };
    }

    public IReadOnlyList<Row> Rows { get; private set; } = [];

    /// <summary>Raised when the rows, the selection or the buttons change.</summary>
    public event Action? Changed;

    public ServerStore Store => _workspace.Remote.Saved;

    public ISecretStore Secrets => _workspace.Remote.Secrets;

    /// <summary>The row chosen; -1 for none (a header cannot be).</summary>
    public int Selected
    {
        get => _selected;
        set
        {
            var index = value >= 0 && value < Rows.Count && Rows[value] is not Row.Header ? value : -1;
            if (index == _selected)
            {
                return;
            }
            _selected = index;
            if (index >= 0)
            {
                _typed = "";
            }
            Changed?.Invoke();
        }
    }

    /// <summary>An address typed above the list: typing leaves the row chosen.</summary>
    public string Typed
    {
        get => _typed;
        set
        {
            _typed = value;
            if (value.Length > 0)
            {
                _selected = -1;
            }
            Changed?.Invoke();
        }
    }

    public Row? SelectedRow => _selected >= 0 && _selected < Rows.Count ? Rows[_selected] : null;

    public SavedServer? SelectedServer => (SelectedRow as Row.Saved)?.Server;

    public bool HasTyped => _typed.Trim().Length > 0;

    /// <summary>Edit… on a saved server; Save… on one used lately or of <c>~/.ssh/config</c>.</summary>
    public string EditTitle => SelectedServer is not null || SelectedRow is null ? L("Modifica…") : L("Salva…");

    public bool CanEdit => SelectedRow is not null;

    public bool CanDuplicate => SelectedServer is not null;

    public bool CanDelete => SelectedRow is Row.Saved or Row.Recent or Row.Configured;

    public bool CanConnect => HasTyped || SelectedRow is not null;

    /// <summary>Reads the rows again, keeping the server chosen (or choosing <paramref name="selecting"/>).</summary>
    public void Reload(string? selecting = null)
    {
        var previous = selecting ?? SelectedServer?.Id;
        var remote = _workspace.Remote;
        var saved = Store.List;
        var rows = new List<Row>();
        foreach (var (group, servers) in ServerLibrary.Grouped(saved))
        {
            rows.Add(new Row.Header(group.Length == 0 ? L("Salvati") : group));
            rows.AddRange(servers.Select(s => new Row.Saved(s)));
        }
        var recent = remote.RecentNotSaved();
        if (recent.Count > 0)
        {
            rows.Add(new Row.Header(L("Recenti")));
            rows.AddRange(recent.Select(l => new Row.Recent(l)));
        }
        var configured = remote.ListedHosts.Where(host =>
            !saved.Any(s => s.Host == host && s.User.Length == 0) && !recent.Any(l => l.Host == host && l.User is null)).ToList();
        if (configured.Count > 0)
        {
            rows.Add(new Row.Header("~/.ssh/config"));
            rows.AddRange(configured.Select(h => new Row.Configured(h)));
        }
        Rows = rows;
        _selected = previous is null ? -1 : rows.FindIndex(r => r is Row.Saved s && s.Server.Id == previous);
        Changed?.Invoke();
    }

    // Connecting

    /// <summary>
    /// Opens the address typed, else the row chosen, in the active panel or
    /// in the other one; false when there is nothing to open (an address that
    /// is not one is said).
    /// </summary>
    public async Task<bool> Connect(bool otherPanel)
    {
        RemoteLocation? location;
        if (HasTyped)
        {
            location = RemoteLocation.Parse(_typed.Trim());
            if (location is null)
            {
                await _workspace.Dialogs.Inform(L("Indirizzo non valido"), L("Scrivi utente@server, utente@server:/cartella o sftp://utente@server/cartella."));
                return false;
            }
        }
        else
        {
            location = SelectedRow?.Location;
        }
        if (location is null)
        {
            return false;
        }
        (otherPanel ? _workspace.Other : _workspace.Active).Navigate(location.Address);
        return true;
    }

    // Keeping servers

    /// <summary>A new server to edit: what is typed, as a start.</summary>
    public SavedServer NewServer() => RemoteLocation.Parse(_typed) is { IsContainer: false } typed ? SavedServer.From(typed) : new SavedServer();

    /// <summary>The server the row chosen gives to edit: the one kept, or a new one from a recent server or a host.</summary>
    public SavedServer? ServerToEdit() => SelectedRow switch
    {
        Row.Saved saved => saved.Server,
        Row.Recent recent => SavedServer.From(recent.Server),
        Row.Configured configured => new SavedServer { Name = configured.Host, Host = configured.Host },
        _ => null,
    };

    /// <summary>Whether <paramref name="server"/> is not kept yet (New, or Save on a recent one).</summary>
    public bool IsNew(SavedServer server) => Store.List.All(s => s.Id != server.Id);

    /// <summary>The groups in use, offered by the editor.</summary>
    public IReadOnlyList<string> Groups => ServerLibrary.Groups(Store.List);

    /// <summary>
    /// Keeps a server from the editor, with a name made from its address when
    /// it has none, and its new password in the system's store if one was
    /// typed; the problem of the server when it cannot be kept, and then nothing changes.
    /// </summary>
    public string? Save(SavedServer edited, string? newPassword)
    {
        if (edited.Problem is { } problem)
        {
            return problem;
        }
        var kept = edited with
        {
            Name = edited.Name.Trim().Length == 0 ? ServerLibrary.UniqueName(edited.Location.Title, Store.List.Where(s => s.Id != edited.Id)) : edited.Name.Trim(),
        };
        if (!string.IsNullOrEmpty(newPassword) && Secrets.IsAvailable
            && !Secrets.Save(SecretKey.For(kept.Location.Server), newPassword, RemoteSessions.SecretLabel(kept.Location.Server)))
        {
            _workspace.Notice(L("La password non è stata salvata: il portachiavi del sistema non risponde."));
        }
        Store.Save(kept);
        Reload(kept.Id);
        return null;
    }

    /// <summary>Whether a password is kept for the server, without reading it.</summary>
    public bool PasswordKept(SavedServer server) =>
        server.Problem is null && Secrets.IsAvailable && Secrets.Contains(SecretKey.For(server.Location.Server));

    /// <summary>Dimentica: the password kept for the server goes.</summary>
    public void ForgetPassword(SavedServer server)
    {
        if (server.Problem is null)
        {
            Secrets.Delete(SecretKey.For(server.Location.Server));
        }
    }

    /// <summary>A copy of the server chosen, as "name (copy)", chosen in its turn.</summary>
    public void Duplicate()
    {
        if (SelectedServer is not { } server)
        {
            return;
        }
        var copy = server with { Id = SavedServer.NewId(), Name = ServerLibrary.UniqueName(L("%@ (copia)", server.Title), Store.List) };
        Store.Save(copy);
        Reload(copy.Id);
    }

    /// <summary>A saved server goes once confirmed (its password stays, as said); a recent one, or a host of <c>~/.ssh/config</c>, leaves the list.</summary>
    public async Task Delete()
    {
        switch (SelectedRow)
        {
            case Row.Recent recent:
                _workspace.Remote.Forget(recent.Server);
                _workspace.SaveSettings();
                Reload();
                break;
            case Row.Configured configured:
                _workspace.Remote.Hide(configured.Host);
                _workspace.SaveSettings();
                Reload();
                break;
            case Row.Saved saved:
                if (await _workspace.Dialogs.Confirm(L("Eliminare «%@» dai server salvati?", saved.Server.Title), SecretTexts.DeleteNote(Secrets.Kind), L("Elimina"), destructive: true))
                {
                    Store.Delete(saved.Server.Id);
                    Reload();
                }
                break;
        }
    }
}
