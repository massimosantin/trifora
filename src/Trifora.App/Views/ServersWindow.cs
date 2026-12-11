using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Trifora.App.Model;
using Trifora.Core;
using Trifora.Platform;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// Go → Connect to SFTP Server (⌃⌘K, Ctrl+N): the servers kept, by group,
/// those used lately and the hosts of <c>~/.ssh/config</c>; an address can
/// be typed too. New, Edit (Save on a recent one), Duplicate and Delete.
/// </summary>
/// <remarks>As Bifora's <c>ServersWindowController</c> in <c>ServersWindow.swift</c>.</remarks>
public sealed class ServersWindow : Window
{
    private readonly ServersSession _session;
    private readonly TextBox _address = new()
    {
        PlaceholderText = L("utente@server:/cartella, sftp://utente@server:2222/cartella o un host di ~/.ssh/config"),
        HorizontalAlignment = HorizontalAlignment.Stretch,
    };
    private readonly ListBox _list = new();
    private readonly Button _new;
    private readonly Button _edit;
    private readonly Button _duplicate;
    private readonly Button _delete;
    private readonly Button _other;
    private readonly Button _connect;
    private bool _updating;

    public ServersWindow(ServersSession session)
    {
        _session = session;
        Title = L("Server SFTP");
        Width = 700;
        Height = 460;
        MinWidth = 560;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var addressRow = new DockPanel { Margin = new Thickness(14, 14, 14, 10) };
        var label = ToolViews.Label(L("Indirizzo:"));
        DockPanel.SetDock(label, Dock.Left);
        addressRow.Children.Add(label);
        addressRow.Children.Add(_address);
        _address.TextChanged += (_, _) =>
        {
            if (!_updating)
            {
                _session.Typed = _address.Text ?? "";
            }
        };
        _address.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && _session.Rows.Count > 0)
            {
                _list.Focus();
                e.Handled = true;
            }
        };

        _list.SelectionChanged += (_, _) =>
        {
            if (!_updating)
            {
                _session.Selected = _list.SelectedIndex;
            }
        };
        // Delete, or Backspace, when the list has the keyboard.
        _list.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Delete or Key.Back && e.KeyModifiers == KeyModifiers.None && _session.CanDelete)
            {
                _ = _session.Delete();
                e.Handled = true;
            }
        };
        _list.DoubleTapped += (_, e) =>
        {
            // A double click on nothing, or on the name of a group, does nothing.
            if (_session.SelectedRow is not null)
            {
                _ = Connect(other: false);
                e.Handled = true;
            }
        };

        _new = ToolViews.Button(L("Nuovo…"), () => _ = New());
        _edit = ToolViews.Button(L("Modifica…"), () => _ = Edit());
        _duplicate = ToolViews.Button(L("Duplica"), _session.Duplicate);
        _delete = ToolViews.Button(L("Elimina"), () => _ = _session.Delete());
        var cancel = ToolViews.Button(L("Annulla"), Close);
        cancel.IsCancel = true;
        _other = ToolViews.Button(L("Nell'altro pannello"), () => _ = Connect(other: true));
        _connect = ToolViews.Button(L("Connetti"), () => _ = Connect(other: false));
        _connect.IsDefault = true;
        _connect.Classes.Add("accent");
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _new, _edit, _duplicate, _delete } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, _other, _connect } };
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(12, 0) };
        buttons.Children.Add(left);
        Grid.SetColumn(right, 1);
        buttons.Children.Add(right);

        var top = new StackPanel { Children = { addressRow, ToolViews.Header("2*,3*,2*", L("Nome"), L("Indirizzo"), L("Note")) } };
        Content = ToolViews.Layout(top, _list, buttons);

        session.Changed += ShowRows;
        Closed += (_, _) => session.Changed -= ShowRows;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Editor is null)
            {
                Close();
                e.Handled = true;
            }
        };
        Opened += (_, _) =>
        {
            if (_session.Selected >= 0)
            {
                _list.Focus();
            }
            else
            {
                _address.Focus();
            }
        };
        ShowRows();
    }

    public ServersSession Session => _session;

    /// <summary>The editor of a server, while it is open.</summary>
    internal ServerEditorWindow? Editor { get; private set; }

    /// <summary>The rows as they read, one a line: <c># group</c>, <c>name — address</c>; for the tests.</summary>
    internal string RowsText => string.Join('\n', _session.Rows.Select(r => r is ServersSession.Row.Header h ? "# " + h.Title : r.Columns.Name + " — " + r.Columns.Address));

    internal Button EditButton => _edit;

    private void ShowRows()
    {
        _updating = true;
        var items = new List<Control>();
        foreach (var row in _session.Rows)
        {
            if (row is ServersSession.Row.Header header)
            {
                items.Add(new ListBoxItem
                {
                    IsEnabled = false,
                    Content = new TextBlock { Text = header.Title, FontWeight = FontWeight.SemiBold, FontSize = 11, Foreground = ToolViews.Dimmed, Margin = new Thickness(0, 4, 0, 0) },
                });
                continue;
            }
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*,2*") };
            var (name, address, notes) = row.Columns;
            ToolViews.Cell(grid, 0, name);
            ToolViews.Cell(grid, 1, address);
            var note = ToolViews.Cell(grid, 2, notes);
            if (row is ServersSession.Row.Saved { Server.Notes.Length: > 0 } saved)
            {
                ToolTip.SetTip(note, saved.Server.Notes);
            }
            items.Add(new ListBoxItem { Content = grid });
        }
        if (!ReferenceEquals(_list.Tag, _session.Rows))
        {
            _list.ItemsSource = items;
            _list.Tag = _session.Rows;
        }
        _list.SelectedIndex = _session.Selected;
        if (_session.Selected >= 0)
        {
            _list.ScrollIntoView(_session.Selected);
        }
        if ((_address.Text ?? "") != _session.Typed)
        {
            _address.Text = _session.Typed;
        }
        _edit.Content = _session.EditTitle;
        _edit.IsEnabled = _session.CanEdit;
        _duplicate.IsEnabled = _session.CanDuplicate;
        _delete.IsEnabled = _session.CanDelete;
        _connect.IsEnabled = _other.IsEnabled = _session.CanConnect;
        _updating = false;
    }

    /// <summary>Connects to the address typed, else to the row chosen, and closes.</summary>
    internal async Task Connect(bool other)
    {
        if (await _session.Connect(other))
        {
            Close();
        }
    }

    internal Task New() => EditServer(_session.NewServer());

    internal Task Edit() => _session.ServerToEdit() is { } server ? EditServer(server) : Task.CompletedTask;

    private async Task EditServer(SavedServer server)
    {
        if (Editor is not null)
        {
            return;
        }
        Editor = new ServerEditorWindow(_session, server);
        try
        {
            await Editor.ShowDialog(this);
        }
        finally
        {
            Editor = null;
        }
    }
}

/// <summary>The sheet that changes one server: where it is, its key, its password in the system's store, its group and notes.</summary>
/// <remarks>As Bifora's <c>ServerEditor</c>.</remarks>
public sealed class ServerEditorWindow : Window
{
    private readonly ServersSession _session;
    private readonly SavedServer _server;
    private readonly TextBox _name = new() { PlaceholderText = L("Come lo vuoi chiamare") };
    private readonly AutoCompleteBox _group = new() { PlaceholderText = L("Nessuno"), FilterMode = AutoCompleteFilterMode.StartsWith, MinimumPrefixLength = 0 };
    private readonly TextBox _host = new() { PlaceholderText = L("nome, indirizzo o host di ~/.ssh/config") };
    private readonly TextBox _user = new() { PlaceholderText = OperatingSystem.IsMacOS() ? L("quello del Mac o di ~/.ssh/config") : L("quello del computer o di ~/.ssh/config") };
    private readonly TextBox _port = new() { PlaceholderText = "22", Width = 90, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _folder = new() { PlaceholderText = L("la cartella Inizio") };
    private readonly TextBox _key = new() { PlaceholderText = L("quelle che ssh trova da sé") };
    private readonly TextBlock _passwordState = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _forget;
    private readonly TextBox _password = new() { PasswordChar = '•' };
    private readonly TextBox _notes = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 76 };
    private readonly TextBlock _problem = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, IsVisible = false, MaxWidth = 440 };

    public ServerEditorWindow(ServersSession session, SavedServer server)
    {
        _session = session;
        _server = server;
        Title = session.IsNew(server) ? L("Nuovo server") : L("Modifica server");
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _name.Text = server.Name;
        _group.ItemsSource = session.Groups;
        _group.Text = server.Group;
        _host.Text = server.Host;
        _user.Text = server.User;
        _port.Text = server.Port?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        _folder.Text = server.Folder;
        _key.Text = server.KeyFile;
        _notes.Text = server.Notes;
        var store = session.Secrets;
        _password.PlaceholderText = SecretTexts.NewPassword(store.Kind);
        _password.IsEnabled = store.IsAvailable;

        var choose = ToolViews.Button(L("Scegli…"), () => _ = ChooseKey());
        var keyRow = new DockPanel();
        DockPanel.SetDock(choose, Dock.Right);
        choose.Margin = new Thickness(6, 0, 0, 0);
        keyRow.Children.Add(choose);
        keyRow.Children.Add(_key);
        _forget = ToolViews.Button(L("Dimentica"), Forget);
        var passwordRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _passwordState, _forget } };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,330"), RowSpacing = 8, ColumnSpacing = 8 };
        void Row(string? title, Control field)
        {
            var index = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            if (title is not null)
            {
                var label = new TextBlock { Text = title, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = field == _notes ? VerticalAlignment.Top : VerticalAlignment.Center };
                Grid.SetRow(label, index);
                grid.Children.Add(label);
            }
            Grid.SetRow(field, index);
            Grid.SetColumn(field, 1);
            grid.Children.Add(field);
        }
        Row(L("Nome:"), _name);
        Row(L("Gruppo:"), _group);
        Row(L("Server:"), _host);
        Row(L("Utente:"), _user);
        Row(L("Porta:"), _port);
        Row(L("Cartella iniziale:"), _folder);
        Row(L("Chiave SSH:"), keyRow);
        Row(L("Password:"), passwordRow);
        Row(null, _password);
        Row(L("Note:"), _notes);

        var cancel = ToolViews.Button(L("Annulla"), Close);
        cancel.IsCancel = true;
        var save = ToolViews.Button(L("Salva"), Save);
        save.IsDefault = true;
        save.Classes.Add("accent");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, save } };
        Content = new StackPanel { Margin = new Thickness(18, 18, 18, 16), Spacing = 12, Children = { grid, _problem, buttons } };

        foreach (var field in new[] { _host, _user, _port })
        {
            field.TextChanged += (_, _) => ShowPasswordState();
        }
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
        Opened += (_, _) => (_name.Text is { Length: > 0 } || _host.Text is { Length: > 0 } ? _name : _host).Focus();
        ShowPasswordState();
    }

    /// <summary>The server as the fields say.</summary>
    internal SavedServer Edited
    {
        get
        {
            static string Text(TextBox box) => (box.Text ?? "").Trim();
            var port = Text(_port);
            return _server with
            {
                Name = Text(_name),
                Group = (_group.Text ?? "").Trim(),
                Host = Text(_host),
                User = Text(_user),
                Port = port.Length == 0 ? null : int.TryParse(port, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : -1,
                Folder = Text(_folder),
                KeyFile = Text(_key),
                Notes = (_notes.Text ?? "").Trim(),
            };
        }
    }

    /// <summary>What is wrong, in red; null while it is not shown.</summary>
    internal string? Problem => _problem.IsVisible ? _problem.Text : null;

    internal string PasswordState => _passwordState.Text ?? "";

    /// <summary>Sets a field: name, group, host, user, port, folder, key, password, notes; for the tests.</summary>
    internal void Set(string field, string value)
    {
        switch (field)
        {
            case "name": _name.Text = value; break;
            case "group": _group.Text = value; break;
            case "host": _host.Text = value; break;
            case "user": _user.Text = value; break;
            case "port": _port.Text = value; break;
            case "folder": _folder.Text = value; break;
            case "key": _key.Text = value; break;
            case "password": _password.Text = value; break;
            case "notes": _notes.Text = value; break;
            default: throw new ArgumentException(field, nameof(field));
        }
        ShowPasswordState();
    }

    /// <summary>Dimentica: the password kept for the server goes.</summary>
    internal void Forget()
    {
        _session.ForgetPassword(Edited);
        ShowPasswordState();
    }

    /// <summary>Kept, or the problem said in red and the sheet left open.</summary>
    internal void Save()
    {
        if (_session.Save(Edited, _password.Text) is { } problem)
        {
            _problem.Text = problem;
            _problem.IsVisible = true;
            return;
        }
        Close();
    }

    private void ShowPasswordState()
    {
        var kept = _session.PasswordKept(Edited);
        _passwordState.Text = SecretTexts.State(_session.Secrets.IsAvailable ? _session.Secrets.Kind : SecretStoreKind.None, kept);
        _forget.IsEnabled = kept;
    }

    private async Task ChooseKey()
    {
        var folder = await StorageProvider.TryGetFolderFromPathAsync(SshOptions.SshFolder);
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L("La chiave privata per questo server"),
            AllowMultiple = false,
            SuggestedStartLocation = folder,
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } chosen)
        {
            _key.Text = chosen.StartsWith(Paths.Home + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? "~/" + chosen[(Paths.Home.Length + 1)..].Replace('\\', '/') : chosen;
        }
    }
}
