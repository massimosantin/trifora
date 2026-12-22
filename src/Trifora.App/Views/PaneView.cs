using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// One side of the window: the locations dropdown, the bookmarks star and the
/// tabs; the path; the quick filter; the list; the status line.
/// </summary>
/// <remarks>As Bifora's <c>PaneController.swift</c> and the header and footer of its panel.</remarks>
public sealed partial class PaneView : DockPanel
{
    private readonly Workspace _workspace;
    private readonly FilePanel _panel;
    private readonly Button _locations = new() { Padding = new Thickness(6, 2), VerticalAlignment = VerticalAlignment.Stretch };
    private readonly Button _star = new() { Padding = new Thickness(6, 2), Content = "☆", VerticalAlignment = VerticalAlignment.Stretch };
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly Border _insertion = new()
    {
        Width = 2, Background = Brushes.DodgerBlue, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left,
        IsHitTestVisible = false,
    };
    private Point? _dragStart;
    private int _dragIndex = -1;
    private bool _dragging;
    private readonly Border _header = new() { Padding = new Thickness(8, 3), Cursor = new Cursor(StandardCursorType.Hand) };
    private readonly TextBlock _path = new() { TextTrimming = TextTrimming.PrefixCharacterEllipsis, FontWeight = FontWeight.SemiBold };
    private readonly TextBox _filter = new() { PlaceholderText = L("Filtro rapido"), IsVisible = false, Margin = new Thickness(4, 2) };
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 3), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _statusHolder = new();

    public PaneView(Workspace workspace, Side side)
    {
        _workspace = workspace;
        _panel = workspace.Panel(side);
        Side = side;
        List = new FileListControl { Panel = _panel };
        InitializeGit();

        var tabsHolder = new Panel { Children = { _tabs, _insertion } };
        // Right after the last tab, as in Bifora: a new tab on the same folder.
        NewTabButton = new Button
        {
            Content = "+", Padding = new Thickness(6, 0), Margin = new Thickness(4, 0, 0, 0), Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Focusable = false, VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(NewTabButton, Commands.Info(CommandId.NewTab) is { Gesture: { } gesture } info
            ? info.Title + " (" + Commands.Describe(gesture) + ")" : L("Nuova scheda"));
        NewTabButton.Click += (_, _) =>
        {
            _workspace.SetActive(Side);
            _panel.NewTab();
            List.Focus();
        };
        var tabsScroller = new ScrollViewer
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { tabsHolder, NewTabButton } },
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var bar = new DockPanel { Margin = new Thickness(2, 2, 2, 0), Height = 28 };
        AddHeaderControls(bar);
        bar.Children.Add(tabsScroller);

        _header.Child = HeaderContent(_path);
        SetDock(bar, Dock.Top);
        SetDock(_header, Dock.Top);
        SetDock(_filter, Dock.Top);
        _statusHolder.Child = _status;
        // The status line on the grey of the window's controls, a line above it (MainWindow.Areas.cs).
        _statusHolder.BorderThickness = new Thickness(0, 1, 0, 0);
        _statusHolder.UseResource(Border.BorderBrushProperty, MainWindow.Divider);
        _statusHolder.UseResource(Border.BackgroundProperty, MainWindow.ChromeBackground);
        SetDock(_statusHolder, Dock.Bottom);
        Children.Add(bar);
        Children.Add(_header);
        Children.Add(_filter);
        Children.Add(_statusHolder);
        Children.Add(List);

        _locations.Click += (_, _) => ShowLocations();
        ToolTip.SetTip(_locations, L("Volumi, cloud, preferiti e rete"));
        // With Alt held, every bookmark of the menu offers to be renamed.
        _star.AddHandler(PointerPressedEvent, (_, e) => _starWithAlt = e.KeyModifiers.HasFlag(KeyModifiers.Alt), RoutingStrategies.Tunnel);
        _star.Click += (_, _) =>
        {
            ShowBookmarks(renaming: _starWithAlt);
            _starWithAlt = false;
        };
        ToolTip.SetTip(_star, L("Segnalibri"));
        _header.PointerPressed += (_, e) =>
        {
            _workspace.SetActive(Side);
            if (e.GetCurrentPoint(_header).Properties.IsRightButtonPressed)
            {
                ShowPathMenu(e.KeyModifiers.HasFlag(KeyModifiers.Alt));
            }
            List.Focus();
        };
        _filter.TextChanged += (_, _) =>
        {
            if (_panel.Tab.FilterOpen && (_filter.Text ?? "") != _panel.Tab.Filter)
            {
                _panel.SetFilter(_filter.Text ?? "");
            }
        };
        _filter.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                _panel.SetFilterOpen(false);
                List.Focus();
                e.Handled = true;
            }
            else if (e.Key is Key.Enter or Key.Down)
            {
                List.Focus();
                e.Handled = true;
            }
        };
        _panel.Changed += Refresh;
        _workspace.Changed += Refresh;
        ApplyColumns();
        _workspace.ColumnsChanged += side =>
        {
            if (side == Side)
            {
                ApplyColumns();
            }
        };
        List.LayoutChanged += layout => _workspace.SetColumns(Side, layout);
        // A long press on a row: its name in a field, renamed as Shift+F6 does.
        List.CanRenameInPlace = item => _workspace.Active == _panel && _workspace.CanRenameInPlace(item);
        List.RenameRequested += (item, typed) => _ = _workspace.RenameInPlace(_panel, item, typed);
        List.HeaderMenuRequested += (_, _) => ShowHeaderMenu();
        Refresh();
    }

    public Side Side { get; }
    public FileListControl List { get; }
    public Palette Palette { get; private set; } = Palette.Current(global::Trifora.Core.Theme.System);

    public void ApplyAppearance(Palette palette, string? font, double size)
    {
        Palette = palette;
        List.Palette = palette;
        List.SetFont(font, size);
        List.Formatter = _workspace.Formatter;
        Refresh();
    }

    /// <summary>Opens the settings at the columns of this side.</summary>
    public Action<Side>? ColumnSettings { get; set; }

    private void ApplyColumns()
    {
        List.Layout = _workspace.Columns(Side);
        List.PermissionsStyle = _workspace.Settings.PermissionsStyle;
        List.OwnerStyle = _workspace.Settings.OwnerStyle;
    }

    /// <summary>Right click on a column header: the columns to show, by group, and the layout's own commands.</summary>
    private void ShowHeaderMenu()
    {
        var layout = _workspace.Columns(Side);
        var items = new List<Control>();
        foreach (var group in SortKeys.Groups)
        {
            if (items.Count > 0)
            {
                items.Add(new Separator());
            }
            foreach (var key in group)
            {
                var item = Item(key.Title(), () =>
                {
                    var changed = _workspace.Columns(Side);
                    changed.Toggle(key);
                    _workspace.SetColumns(Side, changed);
                }, enabled: key != SortKey.Name, isChecked: layout.Contains(key));
                ToolTip.SetTip(item, key.Help());
                items.Add(item);
            }
        }
        items.Add(new Separator());
        var otherSide = Side == Side.Left ? Side.Right : Side.Left;
        items.Add(Item(L("Copia nell'altro pannello"), () => _workspace.SetColumns(otherSide, _workspace.Columns(Side))));
        items.Add(Item(L("Ripristina colonne predefinite"), () => _workspace.SetColumns(Side, ColumnLayout.Standard)));
        items.Add(Item(L("Impostazioni colonne…"), () => ColumnSettings?.Invoke(Side)));
        var menu = new ContextMenu { ItemsSource = items, Placement = PlacementMode.Pointer };
        menu.Open(List);
    }

    public void FocusFilter()
    {
        _filter.IsVisible = true;
        _filter.Focus();
        _filter.SelectAll();
    }

    /// <summary>Puts everything shown in line with the panel.</summary>
    public void Refresh()
    {
        var active = _workspace.ActiveSide == Side;
        if (_showsCloud != _workspace.Settings.ShowsCloudState)
        {
            _showsCloud = _workspace.Settings.ShowsCloudState;
            List.ForgetCloud();
        }
        List.IsActivePanel = active;
        List.Formatter = _workspace.Formatter;
        // A pod of a production context: the header is red, as in Bifora.
        var production = _workspace.ShowsProduction(_panel);
        var line = !production && Palette.HeaderIsLine;
        _header.Background = production ? new SolidColorBrush(Color.FromRgb(0xFF, 0x3B, 0x30), active ? 1 : 0.55)
            // Tabs joined to the bar need it to have a colour: that of the lists.
            : line ? (_workspace.Settings.HeaderStyle == HeaderStyle.Attached ? Palette.Brush(ThemeRole.PanelBackground) : Brushes.Transparent)
            : Palette.Brush(active ? ThemeRole.HeaderActive : ThemeRole.HeaderInactive);
        _header.BorderThickness = new Thickness(0, 0, 0, line ? 2 : 0);
        _header.BorderBrush = line && active ? Palette.Brush(ThemeRole.HeaderActive) : Brushes.Transparent;
        _path.Foreground = production ? Brushes.White
            : line ? Palette.Brush(active ? ThemeRole.Text : ThemeRole.Dimmed)
            : Palette.Brush(active ? ThemeRole.HeaderText : ThemeRole.Text);
        _path.Text = _workspace.GitHeaderPath(_panel) ?? (_panel.InResults ? L("%@ — risultati della ricerca", _panel.Directory) : _workspace.HeaderPath(_panel));
        ToolTip.SetTip(_header, _panel.Directory);
        if (_shownDirectory != _panel.Directory)
        {
            // Disks are asked about only when the folder changes: it is slow on some systems.
            _shownDirectory = _panel.Directory;
            _locations.Content = VolumeTitle() + " ▾";
            _freeSpace = FreeSpace();
        }
        _star.Content = _workspace.Bookmarks.IndexOf(_panel.Directory) is null ? "☆" : "★";
        if (_filter.IsVisible != _panel.Tab.FilterOpen)
        {
            _filter.IsVisible = _panel.Tab.FilterOpen;
        }
        if (_panel.Tab.FilterOpen && (_filter.Text ?? "") != _panel.Tab.Filter)
        {
            _filter.Text = _panel.Tab.Filter;
        }
        RebuildTabs();
        RefreshHeaderStyle(active, production);
        RefreshGit();
        _status.Text = StatusText();
        _status.Foreground = Palette.Brush(ThemeRole.Dimmed);
        // The status line belongs to the list: it takes its background.
        _statusHolder.Background = Palette.Brush(ThemeRole.PanelBackground);
    }

    private string? _shownDirectory;
    private long? _freeSpace;
    private string _tabsSignature = "";

    /// <summary>The + after the tabs.</summary>
    internal Button NewTabButton { get; }
    private bool _showsCloud = true;

    private long? FreeSpace()
    {
        if (RemoteLocation.IsAddress(_panel.Directory))
        {
            return null;
        }
        try
        {
            var drive = new DriveInfo(_panel.Directory);
            return drive.IsReady ? drive.AvailableFreeSpace : null;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string VolumeTitle()
    {
        if (RemoteLocation.Parse(_panel.Directory) is { } remote && RemoteLocation.IsAddress(_panel.Directory))
        {
            // On a server: that server.
            return remote.Title;
        }
        if (_workspace.PlaceOf(_panel.Directory) is { } place)
        {
            // A cloud drive or a share: it, not the disk it is on.
            return place.Title;
        }
        var volumes = _workspace.Platform.Volumes();
        var best = volumes.Where(v => Paths.IsInside(_panel.Directory, v.Path)).MaxBy(v => v.Path.Length);
        return best?.Title ?? "/";
    }

    private string StatusText()
    {
        if (_panel.Pending is { } pending)
        {
            return pending;
        }
        var formatter = _workspace.Formatter;
        // Counted by the panel once per change, not at every move of the cursor.
        var summary = _panel.Summary;
        string text;
        if (summary.Marked == 0)
        {
            text = L("%d file, %d cartelle — %@", summary.Files, summary.Folders, formatter.Size(summary.Size));
        }
        else
        {
            text = L("Selezionati %d di %d — %@ di %@", summary.Marked, summary.Files + summary.Folders, formatter.Size(summary.MarkedSize), formatter.Size(summary.Size));
        }
        if (_freeSpace is { } free)
        {
            text += "  ·  " + L("%@ liberi", formatter.Abbreviated(free));
        }
        // A server with no SFTP, worked with through its shell.
        if (_workspace.RemoteNote(_panel) is { } note)
        {
            text += "  ·  " + note;
        }
        if (_panel.Tab.Filter.Trim().Length > 0)
        {
            text = L("Filtro «%@»: %d nascosti", _panel.Tab.Filter, summary.Filtered) + "  ·  " + text;
        }
        text += GitStatusSuffix();
        return text;
    }

    // Tabs

    /// <summary>The tabs as the bar shows them, title and tooltip (tests).</summary>
    internal IReadOnlyList<(string Title, string? Tip)> TabLabels =>
        [.. _tabs.Children.OfType<ToggleButton>().Select(b => (((TextBlock)((StackPanel)b.Content!).Children[0]).Text ?? "", ToolTip.GetTip(b) as string))];

    private void RebuildTabs()
    {
        // Rebuilt only when the tabs change, not at every move of the cursor.
        var signature = _panel.SelectedIndex + "|" + _panel.ClosedTabs.Count + "|" + string.Join("|", _panel.Tabs.Select(t => t.Directory + "|" + _workspace.TabTitle(_panel, t)));
        if (signature == _tabsSignature)
        {
            return;
        }
        _tabsSignature = signature;
        _tabs.Children.Clear();
        for (var i = 0; i < _panel.Tabs.Count; i++)
        {
            var index = i;
            var tab = _panel.Tabs[i];
            var selected = i == _panel.SelectedIndex;
            var title = new TextBlock { Text = _workspace.TabTitle(_panel, tab), MaxWidth = _panel.Tabs.Count > 4 ? 90 : 160, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var close = new Button { Content = "×", Padding = new Thickness(3, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), IsVisible = _panel.Tabs.Count > 1, VerticalAlignment = VerticalAlignment.Center };
            close.Click += (_, e) =>
            {
                _panel.CloseTab(index);
                e.Handled = true;
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { title, close } };
            var button = new ToggleButton { Content = content, IsChecked = selected, Padding = new Thickness(8, 2, 4, 2), VerticalAlignment = VerticalAlignment.Stretch };
            ToolTip.SetTip(button, tab.Directory);
            button.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
                {
                    _dragStart = e.GetPosition(TopLevel.GetTopLevel(this));
                    _dragIndex = index;
                    _dragging = false;
                }
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            button.AddHandler(PointerMovedEvent, (_, e) =>
            {
                if (_dragStart is not { } start || _dragIndex != index)
                {
                    return;
                }
                var point = e.GetPosition(TopLevel.GetTopLevel(this));
                if (!_dragging && Math.Abs(point.X - start.X) + Math.Abs(point.Y - start.Y) > 8)
                {
                    _dragging = true;
                }
                if (_dragging)
                {
                    TabDragged?.Invoke(this, index, point, false, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
                }
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            button.AddHandler(PointerReleasedEvent, (_, e) =>
            {
                if (_dragging && _dragIndex == index)
                {
                    TabDragged?.Invoke(this, index, e.GetPosition(TopLevel.GetTopLevel(this)), true, e.KeyModifiers.HasFlag(KeyModifiers.Alt));
                    e.Handled = true;
                }
                _dragStart = null;
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            button.Click += (_, _) =>
            {
                if (_dragging)
                {
                    // The end of a drag is not a click.
                    _dragging = false;
                    button.IsChecked = index == _panel.SelectedIndex;
                    return;
                }
                _workspace.SetActive(Side);
                _panel.SelectTab(index);
                button.IsChecked = true;
                List.Focus();
            };
            button.PointerPressed += (_, e) =>
            {
                var point = e.GetCurrentPoint(button).Properties;
                if (point.IsMiddleButtonPressed)
                {
                    _panel.CloseTab(index);
                    e.Handled = true;
                }
            };
            button.ContextMenu = TabMenu(index);
            _tabs.Children.Add(button);
        }
    }

    /// <summary>
    /// A tab is being dragged (<c>dropped</c> false) or was let go: the pane it
    /// comes from, its index, where the pointer is in the window, whether Alt
    /// (Option) is held to copy it.
    /// </summary>
    public event Action<PaneView, int, Point, bool, bool>? TabDragged;

    /// <summary>Where a tab dropped at <paramref name="windowPoint"/> would go in this pane's bar, or null when not over it.</summary>
    public int? InsertionAt(Point windowPoint)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null || _tabs.TranslatePoint(new Point(0, 0), top) is not { } origin)
        {
            return null;
        }
        var bar = new Rect(origin.X - 60, origin.Y - 6, Math.Max(_tabs.Bounds.Width, Bounds.Width) + 60, _tabs.Bounds.Height + 12);
        if (!bar.Contains(windowPoint))
        {
            return null;
        }
        var x = windowPoint.X - origin.X;
        var index = 0;
        foreach (var child in _tabs.Children)
        {
            if (x > child.Bounds.X + child.Bounds.Width / 2)
            {
                index++;
            }
        }
        return index;
    }

    /// <summary>Shows the line where a dragged tab would go, or hides it.</summary>
    public void ShowInsertion(int? index)
    {
        if (index is not { } i || _tabs.Children.Count == 0)
        {
            _insertion.IsVisible = false;
            return;
        }
        var x = i < _tabs.Children.Count ? _tabs.Children[i].Bounds.X - 2 : _tabs.Children[^1].Bounds.Right;
        _insertion.Margin = new Thickness(Math.Max(0, x), 0, 0, 0);
        _insertion.IsVisible = true;
    }

    private ContextMenu TabMenu(int index)
    {
        var other = _workspace.Panel(Side == Side.Left ? Side.Right : Side.Left);
        var tab = _panel.Tabs[index];
        var items = new List<Control>
        {
            Item(L("Duplica"), () => _panel.InsertTab(tab.Duplicate(), index + 1)),
            Item(L("Apri nell'altro pannello"), () => other.InsertTab(tab.Duplicate(), other.SelectedIndex + 1)),
            Item(L("Sposta nell'altro pannello"), () =>
            {
                other.InsertTab(tab.Duplicate(), other.SelectedIndex + 1);
                _panel.CloseTab(index);
            }, _panel.Tabs.Count > 1),
            Item(L("Copia percorso"), () => _workspace.ClipboardText = tab.Directory),
            new Separator(),
            Item(L("Chiudi"), () => _panel.CloseTab(index), _panel.Tabs.Count > 1),
            Item(L("Chiudi le altre"), () => _panel.CloseOtherTabs(index), _panel.Tabs.Count > 1),
            Item(L("Chiudi le schede a destra"), () => _panel.CloseTabsToTheRight(index), index < _panel.Tabs.Count - 1),
            Item(L("Riapri la scheda chiusa"), () => _panel.ReopenClosedTab(), _panel.ClosedTabs.Count > 0),
        };
        return new ContextMenu { ItemsSource = items };
    }

    internal static MenuItem Item(string header, Action action, bool enabled = true, bool isChecked = false)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        if (isChecked)
        {
            item.Icon = new TextBlock { Text = "✓" };
        }
        item.Click += (_, _) => action();
        return item;
    }

    // Menus of the header

    /// <summary>Alt+F1 / Alt+F2, or the button: volumes with their free space, cloud drives, favourite folders, the network.</summary>
    public void ShowLocations() => Open(new ContextMenu { ItemsSource = LocationItems() }, _locations);

    /// <summary>What the locations dropdown lists: volumes, cloud drives, favourites, network, servers and containers.</summary>
    internal List<Control> LocationItems()
    {
        var items = new List<Control>();
        items.Add(new MenuItem { Header = L("Volumi"), IsEnabled = false });
        var current = _panel.Directory;
        var inPlace = _workspace.PlaceOf(current) is not null;
        foreach (var volume in _workspace.Platform.Volumes())
        {
            var free = volume.FreeBytes is { } bytes ? "  —  " + L("%@ liberi", _workspace.Formatter.Abbreviated(bytes)) : "";
            items.Add(Item(volume.Title + free, () => _ = Go(volume.Path), isChecked: !inPlace && Paths.IsInside(current, volume.Path) && volume.Path.Length > 1));
        }
        items.AddRange(PlacesMenus.Cloud(_workspace, Side, () => List.Focus()));
        items.Add(new Separator());
        items.Add(new MenuItem { Header = L("Preferiti"), IsEnabled = false });
        foreach (var place in _workspace.Platform.Favourites())
        {
            items.Add(Item(place.Title, () => _ = Go(place.Path), isChecked: Paths.Same(place.Path, current)));
        }
        items.AddRange(PlacesMenus.Network(_workspace, Side, () => List.Focus()));
        items.AddRange(RemoteMenus.Items(_workspace, Side, () => List.Focus()));
        return items;
    }

    /// <summary>What the locations button says: the volume, cloud drive or server the panel is on.</summary>
    internal string LocationsTitle => _locations.Content as string ?? "";

    private Task Go(string path)
    {
        _workspace.SetActive(Side);
        var task = _workspace.GoTo(path, Side);
        List.Focus();
        return task;
    }

    private bool _starWithAlt;

    /// <summary>
    /// Ctrl+D, or the star: the bookmarks, then add or remove the folder
    /// shown, rename its bookmark, and the list's settings. With
    /// <paramref name="renaming"/> (the star clicked with Alt held) each
    /// bookmark is an item that renames it, as Bifora's with Option held.
    /// </summary>
    public void ShowBookmarks(bool renaming = false) => Open(new ContextMenu { ItemsSource = BookmarkItems(renaming) }, _star);

    /// <summary>What the bookmarks menu lists; with <paramref name="renaming"/>, a Rename item for each bookmark.</summary>
    internal List<Control> BookmarkItems(bool renaming = false)
    {
        var items = new List<Control>();
        var current = _panel.Directory;
        foreach (var bookmark in _workspace.Bookmarks.Items)
        {
            if (renaming)
            {
                items.Add(Item(L("Rinomina «%@»…", bookmark.Title), () => _ = _workspace.RenameBookmark(bookmark)));
                continue;
            }
            items.Add(Item(bookmark.Title, () =>
            {
                if (!Directory.Exists(bookmark.Path))
                {
                    _ = _workspace.GoTo(bookmark.Path, Side);
                    return;
                }
                _ = Go(bookmark.Path);
            }, isChecked: Paths.Same(bookmark.Path, current)));
        }
        if (items.Count > 0)
        {
            items.Add(new Separator());
        }
        if (_workspace.Bookmarks.IndexOf(current) is { } index)
        {
            items.Add(Item(L("Rimuovi «%@» dai segnalibri", Paths.LastComponent(current)), () =>
            {
                _workspace.Bookmarks.RemoveAt(index);
                _workspace.Settings.Bookmarks = _workspace.Bookmarks.Encode().ToList();
                _workspace.NotifyChanged();
            }));
            var bookmark = _workspace.Bookmarks.Items[index];
            items.Add(Item(L("Rinomina «%@»…", bookmark.Title), () => _ = _workspace.RenameBookmark(bookmark)));
        }
        else
        {
            items.Add(Item(L("Aggiungi «%@» ai segnalibri", Paths.LastComponent(current)), () => _ = _workspace.Execute(CommandId.AddBookmark)));
        }
        items.Add(Item(L("Gestisci segnalibri…"), () => ManageBookmarks?.Invoke()));
        return items;
    }

    /// <summary>Opens the settings at the bookmarks.</summary>
    public Action? ManageBookmarks { get; set; }

    /// <summary>Alt+Down: the folders visited lately; with <paramref name="inOther"/>, they open in the other panel.</summary>
    public void ShowRecentFolders(bool inOther = false)
    {
        Open(new ContextMenu { ItemsSource = RecentItems(inOther) }, _header);
    }

    private List<Control> RecentItems(bool inOther)
    {
        var items = new List<Control>();
        var side = inOther ? (Side == Side.Left ? Side.Right : Side.Left) : Side;
        foreach (var entry in _workspace.Recent.Entries.Take(30))
        {
            // A folder of a server or a pod by its readable address.
            var title = RemoteLocation.IsAddress(entry) && RemoteLocation.Parse(entry) is { } remote ? remote.DisplayAddress : entry;
            items.Add(Item(title, () =>
            {
                _workspace.SetActive(side);
                _ = _workspace.GoTo(entry, side);
            }, isChecked: Paths.Same(entry, _panel.Directory)));
        }
        if (items.Count > 0)
        {
            items.Add(new Separator());
        }
        items.Add(Item(L("Cancella l'elenco"), () => _workspace.Recent.Clear()));
        return items;
    }

    /// <summary>Right click on the path: every folder up to the disk, then what can be done with the folder.</summary>
    private void ShowPathMenu(bool inOther)
    {
        var items = new List<Control>();
        var side = inOther ? (Side == Side.Left ? Side.Right : Side.Left) : Side;
        var suffix = inOther ? " " + L("(nell'altro pannello)") : "";
        var folders = new List<string>();
        for (string? folder = _panel.Directory; folder is not null; folder = Paths.Parent(folder))
        {
            folders.Add(folder);
        }
        foreach (var folder in folders)
        {
            var child = folders.IndexOf(folder) > 0 ? folders[folders.IndexOf(folder) - 1] : null;
            items.Add(Item(Paths.LastComponent(folder) + suffix, () =>
            {
                _workspace.SetActive(side);
                _workspace.Panel(side).Navigate(folder, child is null ? null : Paths.LastComponent(child));
            }, isChecked: folder == _panel.Directory));
        }
        items.Add(new Separator());
        items.Add(new MenuItem { Header = L("Cartelle recenti"), ItemsSource = RecentItems(inOther) });
        items.Add(new Separator());
        items.Add(Item(L("Copia percorso della cartella"), () => _workspace.ClipboardText = _panel.Directory));
        items.Add(Item(L("Apri nell'altro pannello"), () => _workspace.Panel(Side == Side.Left ? Side.Right : Side.Left).Navigate(_panel.Directory)));
        items.Add(Item(Commands.Info(CommandId.OpenTerminalHere).Title, () =>
        {
            // As the command does: the terminal and the shell of the settings, a server's own shell.
            _workspace.SetActive(Side);
            _ = _workspace.Execute(CommandId.OpenTerminalHere);
        }));
        items.Add(Item(L("Aggiungi ai segnalibri"), () => _ = _workspace.Execute(CommandId.AddBookmark)));
        Open(new ContextMenu { ItemsSource = items }, _header);
    }

    private static void Open(ContextMenu menu, Control anchor)
    {
        menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
        menu.PlacementTarget = anchor;
        menu.Open(anchor);
    }
}
