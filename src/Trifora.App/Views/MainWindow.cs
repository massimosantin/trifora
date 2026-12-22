using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// The window: menus, toolbar, the two panels, the output of the commands,
/// the command line and the function keys. Keys are looked up here among the
/// shortcuts of <see cref="Commands"/> once the focused control has passed on them.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly Workspace _workspace;
    private readonly PaneView _left;
    private readonly PaneView _right;
    private readonly OutputView _output;
    private readonly TerminalPane _terminal;
    private readonly Grid _bottom;
    private GridSplitter? _outputSplitter;
    private readonly CommandLineView _commandLine;
    private readonly FunctionKeyBar _keys;
    private readonly ToolbarView _toolbar;
    private readonly Grid _panes;
    private readonly Grid _center;
    private readonly Dialogs _dialogs;
    private NativeMenu? _nativeMenu;
    private Menu? _menu;

    public MainWindow(Workspace? workspace = null, AppSettings? settings = null)
    {
        Title = "Trifora";
        MinWidth = 600;
        MinHeight = 400;
        _dialogs = new Dialogs(this);
        settings ??= AppSettings.Load();
        _workspace = workspace ?? new Workspace(settings, _dialogs, Trifora.Platform.CurrentPlatform.Instance, action => Dispatcher.UIThread.Post(action));
        settings = _workspace.Settings;

        _left = new PaneView(_workspace, Side.Left) { ManageBookmarks = () => ShowSettings("bookmarks"), ColumnSettings = side => ShowSettings("columns", side) };
        _right = new PaneView(_workspace, Side.Right) { ManageBookmarks = () => ShowSettings("bookmarks"), ColumnSettings = side => ShowSettings("columns", side) };
        _output = new OutputView(_workspace) { IsVisible = false };
        _terminal = new TerminalPane(_workspace) { IsVisible = false };
        // The pane under the panels: the terminal or the output, one at a time.
        _bottom = new Grid { IsVisible = false, Children = { _output, _terminal } };
        _commandLine = new CommandLineView(_workspace);
        _keys = new FunctionKeyBar(_workspace);
        _toolbar = new ToolbarView(_workspace, Run);
        _toolbar.CustomizeRequested += ShowCustomizeToolbar;

        _panes = new Grid { ColumnDefinitions = new ColumnDefinitions($"{settings.DividerRatio.ToString(System.Globalization.CultureInfo.InvariantCulture)}*,4,{(1 - settings.DividerRatio).ToString(System.Globalization.CultureInfo.InvariantCulture)}*") };
        Grid.SetColumn(_left, 0);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(_right, 2);
        _panes.Children.Add(_left);
        _panes.Children.Add(splitter);
        _panes.Children.Add(_right);

        _center = new Grid { RowDefinitions = new RowDefinitions("*,Auto,Auto") };
        Grid.SetRow(_panes, 0);
        var outputSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Height = 4, Background = Brushes.Transparent };
        Grid.SetRow(outputSplitter, 1);
        Grid.SetRow(_bottom, 2);
        _center.Children.Add(_panes);
        _center.Children.Add(outputSplitter);
        _center.Children.Add(_bottom);
        _outputSplitter = outputSplitter;
        outputSplitter.IsVisible = false;
        // Dragged down to its header, the output closes: only the command line is left, one line.
        outputSplitter.DragCompleted += (_, _) => CollapseOutputIfSmall();

        var root = new DockPanel();
        if (!OperatingSystem.IsMacOS())
        {
            _menu = new Menu();
            DockPanel.SetDock(_menu, Dock.Top);
            root.Children.Add(_menu);
        }
        DockPanel.SetDock(_toolbar, Dock.Top);
        DockPanel.SetDock(_keys, Dock.Bottom);
        DockPanel.SetDock(_commandLine, Dock.Bottom);
        root.Children.Add(_toolbar);
        root.Children.Add(_keys);
        root.Children.Add(_commandLine);
        root.Children.Add(_center);
        Content = root;
        SetAreasApart(root, splitter);
        BuildMenus();

        foreach (var pane in new[] { _left, _right })
        {
            var list = pane.List;
            var side = pane.Side;
            list.OpenRequested += item => _ = _workspace.Open(item);
            list.SwitchRequested += () => _ = Run(CommandId.SwitchPanel);
            list.TextTyped += text =>
            {
                if (_workspace.Settings.TypeIntoCommandLine)
                {
                    _workspace.TypeIntoCommandLine(text);
                }
                else
                {
                    list.JumpTo(text);
                }
            };
            list.CommandLineWantsKey = _commandLine.WantsKey;
            list.CommandRequested += id => _ = Run(id);
            list.FilesDropped += (paths, directory, move) =>
            {
                _workspace.SetActive(side);
                _ = _workspace.DropFiles(paths, directory, move);
            };
            list.DragStartRequested += (items, press) => _ = DragOut(items, press);
            list.UnhandledKey += e => OnPanelKey(e);
            list.RowContextRequested += (item, point) => ShowContextMenu(pane, item, point);
            list.Activated += () => _workspace.SetActive(side);
            // The keyboard belongs to the active panel. Focus may land on the
            // other list by itself (Windows does so when the window opens):
            // it goes back, and the active panel stays the one it was.
            list.GotFocus += (_, _) =>
            {
                if (_workspace.ActiveSide != side)
                {
                    Dispatcher.UIThread.Post(FocusActivePanel, DispatcherPriority.Input);
                }
            };
        }
        _commandLine.ReturnToPanel += FocusActivePanel;
        _left.TabDragged += OnTabDragged;
        _right.TabDragged += OnTabDragged;

        _workspace.Requested += OnRequest;
        _workspace.HasTerminalScreen = true;
        _workspace.TerminalSize = () =>
        {
            UpdateLayout();
            return _terminal.ScreenSize();
        };
        _workspace.TerminalChanged += UpdateBottom;
        _workspace.TerminalFocusRequested += terminal => Dispatcher.UIThread.Post(() =>
        {
            if (terminal)
            {
                _terminal.FocusTerminal();
            }
            else
            {
                FocusActivePanel();
            }
        });
        _workspace.TerminalDetached += Detach;
        _workspace.CommandKeysChanged += () =>
        {
            BuildMenus();
            _toolbar.Rebuild();
            UpdateCommandStates();
        };
        _workspace.Changed += UpdateCommandStates;
        FollowPanelsForCommandStates();
        _workspace.Changed += () =>
        {
            // The active side changed while the other list had the keyboard.
            if (FocusManager?.GetFocusedElement() is FileListControl focused && focused != ActivePane.List)
            {
                FocusActivePanel();
            }
        };
        _workspace.ClipboardRequested += content => _ = PutOnClipboard(content);
        _workspace.ViewRequested += request => ViewerWindow.Show(_workspace, this, request);
        _workspace.CompareRequested += request => CompareWindow.Show(_workspace, this, request);
        SearchInFilesWindow.Viewer = (owner, path, line) => ViewerWindow.Show(_workspace, owner, new ViewRequest(path, path, line));
        _workspace.NoticeShown += text => ToolViews.ShowNotice(this, text);
        _workspace.ForwardRequested += () => AgentsHost.BringForward(this);
        _workspace.ReadClipboardFiles = ReadClipboardFiles;
        _workspace.RemoteDialogs = new RemoteDialogs(this);

        AddHandler(KeyDownEvent, (_, e) => _keys.Update(FunctionKeyBar.ModifiersAfter(e.Key, e.KeyModifiers, pressed: true)),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, (_, e) => _keys.Update(FunctionKeyBar.ModifiersAfter(e.Key, e.KeyModifiers, pressed: false)),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        KeyDown += OnWindowKey;
        Deactivated += (_, _) => _keys.Update(KeyModifiers.None);

        RestoreWindow(settings);
        Opened += (_, _) =>
        {
            _workspace.Start();
            ApplyAppearance();
            FocusActivePanel();
            // Again once the system has done its own focusing of the new window.
            Dispatcher.UIThread.Post(FocusActivePanel, DispatcherPriority.Background);
        };
        Closing += OnClosing;
        ConnectUpdates();
        ActualThemeVariantChanged += (_, _) => ApplyAppearance();
        // Linux tells the system's accent only after the window is open, and it can change at any time.
        ResourcesChanged += (_, _) =>
        {
            if (_accent is not null && _accent != SystemAccent())
            {
                ApplyAppearance();
            }
        };
    }

    public Workspace Workspace => _workspace;
    public PaneView LeftPane => _left;
    public PaneView RightPane => _right;
    public CommandLineView CommandLine => _commandLine;
    public FunctionKeyBar FunctionKeys => _keys;

    private PaneView ActivePane => _workspace.ActiveSide == Side.Left ? _left : _right;

    public void FocusActivePanel() => ActivePane.List.Focus();

    // Appearance

    /// <summary>The accent the panels wear; null until they are first dressed.</summary>
    private Color? _accent;

    private Color SystemAccent() =>
        Application.Current?.TryGetResource("SystemAccentColor", ActualThemeVariant, out var value) == true && value is Color c ? c : Colors.DodgerBlue;

    public void ApplyAppearance()
    {
        var settings = _workspace.Settings;
        RequestedThemeVariant = settings.Appearance switch
        {
            "light" => Avalonia.Styling.ThemeVariant.Light,
            "dark" => Avalonia.Styling.ThemeVariant.Dark,
            _ => Avalonia.Styling.ThemeVariant.Default,
        };
        var theme = settings.UserThemes.FirstOrDefault(t => t.Id == settings.ThemeId) ?? global::Trifora.Core.Theme.BuiltInWithId(settings.ThemeId) ?? global::Trifora.Core.Theme.System;
        var dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        var accent = SystemAccent();
        _accent = accent;
        var palette = new Palette(theme, dark, accent) { MarksSecrets = settings.ProtectsSecrets };
        SourceStyle.Palette = palette;
        // A saved font that cannot be drawn (gone since, or one Skia cannot read) gives way to the default.
        SourceStyle.Family = FontCheck.Usable(settings.ViewerFont);
        SourceStyle.NotifyChanged();
        _left.ApplyAppearance(palette, FontCheck.Usable(settings.PanelFont), settings.PanelFontSize);
        _right.ApplyAppearance(palette, FontCheck.Usable(settings.PanelFont), settings.PanelFontSize);
        var mono = new FontFamily(FontCheck.Usable(settings.CommandFont) ?? DefaultMonospace());
        _output.ApplyAppearance(palette, mono, settings.CommandFontSize);
        _terminal.ApplyAppearance(palette, mono, settings.CommandFontSize);
        _commandLine.ApplyAppearance(palette, mono, settings.CommandFontSize);
        UpdateCommandStates();
    }

    public static string DefaultMonospace() =>
        OperatingSystem.IsMacOS() ? "Menlo" : OperatingSystem.IsWindows() ? "Cascadia Mono, Consolas" : "DejaVu Sans Mono, Monospace";

    // Window frame

    private void RestoreWindow(AppSettings settings)
    {
        Width = Math.Max(MinWidth, settings.WindowWidth);
        Height = Math.Max(MinHeight, settings.WindowHeight);
        if (settings.WindowX is { } x && settings.WindowY is { } y)
        {
            Position = new PixelPoint((int)x, (int)y);
            WindowStartupLocation = WindowStartupLocation.Manual;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }
        if (settings.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }
        _toolbar.IsVisible = settings.ToolbarVisible;
    }

    private void SaveWindow()
    {
        var settings = _workspace.Settings;
        settings.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            settings.WindowWidth = Width;
            settings.WindowHeight = Height;
            settings.WindowX = Position.X;
            settings.WindowY = Position.Y;
        }
        var left = _panes.ColumnDefinitions[0].ActualWidth;
        var right = _panes.ColumnDefinitions[2].ActualWidth;
        if (left + right > 0)
        {
            settings.DividerRatio = Math.Clamp(left / (left + right), 0.1, 0.9);
        }
        // A command still running is stopped, with what it started; the shells of the terminal end.
        _workspace.StopRunningCommand();
        foreach (var detached in DetachedTerminalWindow.All.ToList())
        {
            detached.Close();
        }
        _terminal.DetachAll();
        _workspace.TerminateTerminals();
        _workspace.SaveSettings();
    }

    // Keys

    /// <summary>Keys nobody else took: the shortcuts of the commands.</summary>
    private void OnWindowKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }
        // In a text field, plain keys are for the text; function keys and shortcuts still work.
        if (FocusManager?.GetFocusedElement() is TextBox && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift
            && e.Key is not (>= Key.F1 and <= Key.F24))
        {
            return;
        }
        if (Commands.ForGesture(e.Key, e.KeyModifiers, _workspace.Settings.ShowsGit) is { } id)
        {
            e.Handled = true;
            _ = Run(id);
        }
    }

    /// <summary>
    /// After the divider above the output is let go: an output dragged down to
    /// little more than its header is hidden, and opens again at the height it
    /// had before (Ctrl+O, or the next command).
    /// </summary>
    internal OutputView OutputPane => _output;
    internal TerminalPane TerminalPane => _terminal;
    internal CommandLineView CommandLinePane => _commandLine;
    internal RowDefinition OutputRow => _center.RowDefinitions[2];
    internal Grid Panes => _panes;

    internal void CollapseOutputIfSmall()
    {
        var height = _center.RowDefinitions[2].ActualHeight;
        if (_bottom.IsVisible && !_workspace.TerminalFullWindow && height < OutputView.HeaderHeight + 24)
        {
            _center.RowDefinitions[2].Height = new GridLength(Math.Max(80, _workspace.Settings.OutputHeight));
            _workspace.HideBottom();
        }
    }

    /// <summary>
    /// The pane under the panels as the workspace has it: the terminal or the
    /// output, at the height it had, or nothing; the terminal over the whole
    /// window with the panels hidden.
    /// </summary>
    private void UpdateBottom()
    {
        var wasVisible = _bottom.IsVisible;
        var row = _center.RowDefinitions[2];
        if (wasVisible && !_workspace.BottomVisible && _panes.IsVisible && _bottom.Bounds.Height >= OutputView.HeaderHeight + 24)
        {
            _workspace.Settings.OutputHeight = _bottom.Bounds.Height;
        }
        _terminal.IsVisible = _workspace.TerminalVisible;
        _output.IsVisible = _workspace.OutputVisible && !_workspace.TerminalVisible;
        _bottom.IsVisible = _terminal.IsVisible || _output.IsVisible;
        _terminal.Update();
        var full = _workspace.TerminalFullWindow && _terminal.IsVisible;
        _panes.IsVisible = !full;
        _center.RowDefinitions[0].Height = full ? new GridLength(0) : GridLength.Star;
        if (_outputSplitter is { } splitter)
        {
            splitter.IsVisible = _bottom.IsVisible && !full;
        }
        if (full)
        {
            row.Height = GridLength.Star;
            row.MinHeight = OutputView.HeaderHeight;
        }
        else if (_bottom.IsVisible)
        {
            if (!wasVisible || row.Height.IsStar)
            {
                row.Height = new GridLength(Math.Max(80, _workspace.Settings.OutputHeight));
            }
            row.MinHeight = OutputView.HeaderHeight;
        }
        else
        {
            row.Height = GridLength.Auto;
            row.MinHeight = 0;
        }
        if (_output.IsVisible && !wasVisible)
        {
            _output.Rebuild();
        }
        UpdateCommandStates();
    }

    /// <summary>The shell shown goes to a window of its own; another one starts here.</summary>
    private void Detach(TerminalSession session)
    {
        var size = _terminal.CurrentView?.Bounds.Size ?? new Size(800, 400);
        if (_terminal.TakeOut(session) is not { } view)
        {
            return;
        }
        var window = new DetachedTerminalWindow(view, size);
        window.Show();
    }

    /// <summary>A key the list passed on: the command line's when it has text, then Escape.</summary>
    private void OnPanelKey(KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.None && _commandLine.WantsKey(e.Key))
        {
            _commandLine.HandleKeyFromPanel(e.Key);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            if (_workspace.CommandText.Length > 0)
            {
                _workspace.CommandText = "";
                _workspace.TypeIntoCommandLine("");
            }
            else if (ActivePane.List.Panel?.Tab.FilterOpen == true)
            {
                ActivePane.List.Panel.SetFilterOpen(false);
            }
            else
            {
                _workspace.HideBottom();
            }
            e.Handled = true;
        }
    }

    /// <summary>
    /// Runs a command. Copy, paste and select all act on the text when a text
    /// field has the keyboard, on the files otherwise.
    /// </summary>
    public async Task Run(CommandId id)
    {
        // In the terminal, copy, paste and select all act on its text.
        if (FocusManager?.GetFocusedElement() is TriforaTerminalView screen)
        {
            switch (id)
            {
                case CommandId.CopyFiles:
                    await screen.CopyAsync();
                    return;
                case CommandId.PasteFiles:
                    await screen.PasteAsync();
                    return;
                case CommandId.MarkAll:
                    await screen.SelectInputAsync();
                    return;
            }
        }
        if (FocusManager?.GetFocusedElement() is TextBox box)
        {
            switch (id)
            {
                case CommandId.CopyFiles:
                    box.Copy();
                    return;
                case CommandId.PasteFiles:
                    box.Paste();
                    return;
                case CommandId.MarkAll:
                    box.SelectAll();
                    return;
            }
        }
        if (id == CommandId.CustomizeToolbar)
        {
            ShowCustomizeToolbar();
            return;
        }
        await _workspace.Execute(id);
        if (id is CommandId.SwitchPanel or CommandId.NextTab or CommandId.PreviousTab or CommandId.NewTab or CommandId.CloseTab
            or CommandId.SwapPanels or CommandId.Back or CommandId.Forward or CommandId.Parent)
        {
            FocusActivePanel();
        }
    }

    private void OnRequest(UiRequest request)
    {
        switch (request)
        {
            case UiRequest.FocusCommandLine:
                _commandLine.Box.Focus();
                _commandLine.Box.CaretIndex = _commandLine.Box.Text?.Length ?? 0;
                break;
            case UiRequest.FocusPanel:
                FocusActivePanel();
                break;
            case UiRequest.ShowQuickFilter:
                ActivePane.FocusFilter();
                break;
            case UiRequest.LeftVolumes:
                _workspace.SetActive(Side.Left);
                _left.ShowLocations();
                break;
            case UiRequest.RightVolumes:
                _workspace.SetActive(Side.Right);
                _right.ShowLocations();
                break;
            case UiRequest.RecentFolders:
                ActivePane.ShowRecentFolders();
                break;
            case UiRequest.Bookmarks:
                ActivePane.ShowBookmarks();
                break;
            case UiRequest.Settings:
                ShowSettings(null);
                break;
            case UiRequest.ManageBookmarks:
                ShowSettings("bookmarks");
                break;
            case UiRequest.Quit:
                Close();
                break;
            case UiRequest.About:
                _ = _dialogs.Inform("Trifora " + Version, L("Il file manager ortodosso di Bifora, per macOS, Windows e Linux.") + "\n\n© 2026 Massimo A. Santin — MIT");
                break;
            case UiRequest.FindFiles:
                new FindFilesWindow(_workspace).Show(this);
                break;
            case UiRequest.Operations:
                ShowOperations();
                break;
            case UiRequest.BackgroundChanged:
                // The panel appears with the first operation sent there and goes away with the last.
                if (_workspace.Background.Count > 0)
                {
                    ShowOperations();
                }
                else
                {
                    _operationsWindow?.Close();
                }
                break;
            case UiRequest.SynchronizeFolders:
                new SyncWindow(_workspace).Show(this);
                break;
            case UiRequest.SearchInFiles:
                new SearchInFilesWindow(_workspace).Show(this);
                break;
            case UiRequest.MultiRename when _workspace.MultiRenameSession is { } rename:
                _ = new MultiRenameWindow(rename).ShowDialog(this);
                break;
            case UiRequest.Checksums when _workspace.ChecksumSession is { } checksums:
                new ChecksumWindow(checksums).Show(this);
                break;
            case UiRequest.DiskUsage when _workspace.DiskUsageSession is { } usage:
                new DiskUsageWindow(_workspace, usage).Show(this);
                break;
            case UiRequest.CleanUpBuildFolders when _workspace.CleanupSession is { } cleanup:
                new CleanupWindow(_workspace, cleanup).Show(this);
                break;
            case UiRequest.ChangeAttributes when _workspace.AttributesSession is { } attributes:
                _ = new AttributesWindow(attributes).ShowDialog(this);
                break;
            case UiRequest.Shortcuts:
                new ShortcutsWindow(_workspace.Settings.ShowsGit).Show(this);
                break;
            case UiRequest.GoToFile:
                ShowGoToFile();
                break;
            case UiRequest.EditUserCommands:
                ShowSettings("commands");
                break;
            case UiRequest.GitCommit or UiRequest.GitDiff or UiRequest.GitBlame or UiRequest.GitStatus or UiRequest.GitHistory or UiRequest.GitMerge:
                ShowGitWindow(request);
                break;
            case UiRequest.ToggleToolbar:
                _toolbar.IsVisible = _workspace.Settings.ToolbarVisible;
                break;
            case UiRequest.OutputChanged:
                UpdateBottom();
                break;
            case UiRequest.SettingsChanged:
                ApplyAppearance();
                break;
        }
        UpdateCommandStates();
    }

    private OperationsWindow? _operationsWindow;

    private void ShowOperations()
    {
        if (_operationsWindow is { } open)
        {
            open.Activate();
            return;
        }
        _operationsWindow = new OperationsWindow(_workspace);
        _operationsWindow.Closed += (_, _) => _operationsWindow = null;
        _operationsWindow.Show(this);
    }

    private bool _quitting;

    /// <summary>Quitting with operations in the background asks first; stopping them, it waits for them to end.</summary>
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_quitting || _workspace.Background.Count == 0)
        {
            SaveWindow();
            return;
        }
        e.Cancel = true;
        if (!await _dialogs.Confirm(L("Ci sono operazioni in corso"), L("Uscendo vengono interrotte; quello che hanno già fatto resta."), L("Interrompi ed esci")))
        {
            return;
        }
        _workspace.CancelBackground();
        for (var i = 0; i < 100 && _workspace.Background.Count > 0; i++)
        {
            await Task.Delay(100);
        }
        _quitting = true;
        Close();
    }

    public static string Version => typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    private SettingsWindow? _settingsWindow;

    private void ShowSettings(string? page, Side? side = null)
    {
        if (_settingsWindow is { } open)
        {
            open.ShowPage(page, side);
            open.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(_workspace, ApplyAppearance);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.ShowPage(page, side);
        _settingsWindow.Show(this);
    }

    /// <summary>Files dragged out of a panel, to the other one or to another app.</summary>
    private async Task DragOut(IReadOnlyList<FileItem> items, PointerPressedEventArgs press)
    {
        var transfer = new DataTransfer();
        // Files of a server are not on this computer: nothing to drag.
        foreach (var item in items.Where(i => !RemoteLocation.IsAddress(i.Path)))
        {
            IStorageItem? storage = item.IsDirectory
                ? await StorageProvider.TryGetFolderFromPathAsync(item.Path)
                : await StorageProvider.TryGetFileFromPathAsync(item.Path);
            if (storage is not null)
            {
                transfer.Add(DataTransferItem.CreateFile(storage));
            }
        }
        if (transfer.Items.Count > 0)
        {
            await DragDrop.DoDragDropAsync(press, transfer, DragDropEffects.Copy | DragDropEffects.Move);
        }
    }

    // Clipboard

    private async Task PutOnClipboard(Workspace.ClipboardContent? content)
    {
        if (Clipboard is not { } clipboard || content is null)
        {
            return;
        }
        if (content.Text is { } text)
        {
            await clipboard.SetTextAsync(text);
            return;
        }
        if (content.Files is { } files)
        {
            var items = new List<IStorageItem>();
            foreach (var path in files)
            {
                IStorageItem? item = Directory.Exists(path)
                    ? await StorageProvider.TryGetFolderFromPathAsync(path)
                    : await StorageProvider.TryGetFileFromPathAsync(path);
                if (item is not null)
                {
                    items.Add(item);
                }
            }
            await clipboard.SetFilesAsync(items);
        }
    }

    private async Task<IReadOnlyList<string>> ReadClipboardFiles()
    {
        if (Clipboard is not { } clipboard)
        {
            return [];
        }
        var items = await clipboard.TryGetFilesAsync();
        return items?.Select(i => i.TryGetLocalPath()).OfType<string>().ToList() ?? [];
    }

    // Menus and toolbar

    private void BuildMenus()
    {
        // Made again when the keys change (the place of the command line): the items of before are let go.
        _menuItems.Clear();
        var menus = Commands.Menus(_workspace.Settings.ShowsDocker, _workspace.Settings.ShowsKubernetes, _workspace.Settings.ShowsGit);
        if (OperatingSystem.IsMacOS())
        {
            _nativeMenu = new NativeMenu();
            foreach (var menu in menus)
            {
                var holder = new NativeMenuItem(menu.Title) { Menu = Native(menu.Items) };
                _nativeMenu.Items.Add(holder);
            }
            NativeMenu.SetMenu(this, _nativeMenu);
        }
        else
        {
            _menu!.ItemsSource = menus.Select(m => new MenuItem { Header = "_" + m.Title, ItemsSource = Managed(m.Items) }).ToList();
        }
    }

    private readonly Dictionary<CommandId, List<object>> _menuItems = [];

    private NativeMenu Native(IReadOnlyList<MenuEntry> entries)
    {
        var menu = new NativeMenu();
        foreach (var entry in entries)
        {
            switch (entry)
            {
                case SeparatorEntry:
                    menu.Items.Add(new NativeMenuItemSeparator());
                    break;
                case SubmenuEntry sub:
                    menu.Items.Add(new NativeMenuItem(sub.Title) { Menu = Native(sub.Items) });
                    break;
                case DynamicSubmenuEntry dynamic:
                    menu.Items.Add(NativeDynamic(dynamic));
                    break;
                case GitListEntry gitList:
                    menu.Items.Add(GitMenus.NativeList(_workspace, gitList));
                    break;
                case CommandEntry command:
                    var info = Commands.Info(command.Id);
                    var item = new NativeMenuItem(info.Title) { Gesture = info.Gesture };
                    item.Click += (_, _) => _ = Run(command.Id);
                    Remember(command.Id, item);
                    menu.Items.Add(item);
                    break;
            }
        }
        return menu;
    }

    private List<Control> Managed(IReadOnlyList<MenuEntry> entries)
    {
        var list = new List<Control>();
        foreach (var entry in entries)
        {
            switch (entry)
            {
                case SeparatorEntry:
                    list.Add(new Separator());
                    break;
                case SubmenuEntry sub:
                    list.Add(new MenuItem { Header = sub.Title, ItemsSource = Managed(sub.Items) });
                    break;
                case DynamicSubmenuEntry dynamic:
                    list.Add(ManagedDynamic(dynamic));
                    break;
                case GitListEntry gitList:
                    list.Add(GitMenus.ManagedList(_workspace, gitList));
                    break;
                case CommandEntry command:
                    var info = Commands.Info(command.Id);
                    var item = new MenuItem { Header = info.Title, InputGesture = info.Gesture };
                    item.Click += (_, _) => _ = Run(command.Id);
                    Remember(command.Id, item);
                    list.Add(item);
                    break;
            }
        }
        return list;
    }

    private void Remember(CommandId id, object item)
    {
        if (!_menuItems.TryGetValue(id, out var items))
        {
            _menuItems[id] = items = [];
        }
        items.Add(item);
    }

    /// <summary>Dims what cannot be done now and ticks what is on.</summary>
    private void UpdateCommandStates()
    {
        foreach (var (id, items) in _menuItems)
        {
            var enabled = _workspace.CanExecute(id);
            var isChecked = _workspace.IsChecked(id);
            var title = _workspace.GitTitle(id);
            foreach (var item in items)
            {
                switch (item)
                {
                    case NativeMenuItem native:
                        native.IsEnabled = enabled;
                        native.Header = title ?? native.Header;
                        if (IsToggle(id))
                        {
                            native.ToggleType = MenuItemToggleType.CheckBox;
                            native.IsChecked = isChecked;
                        }
                        break;
                    case MenuItem managed:
                        managed.IsEnabled = enabled;
                        managed.Header = title ?? managed.Header;
                        if (IsToggle(id))
                        {
                            managed.ToggleType = MenuItemToggleType.CheckBox;
                            managed.IsChecked = isChecked;
                        }
                        break;
                }
            }
        }
        _toolbar.UpdateStates();
    }

    private static bool IsToggle(CommandId id) => id is CommandId.ToggleHidden or CommandId.SortByName or CommandId.SortByExtension
        or CommandId.SortByDate or CommandId.SortBySize or CommandId.ToggleOutput or CommandId.ToggleTypeIntoCommandLine
        or CommandId.ToggleTerminal or CommandId.TerminalFullWindow
        or CommandId.ToggleToolbar or CommandId.QuickFilter;

    /// <summary>
    /// A tab dragged along its bar is reordered; onto the other panel's bar it
    /// moves there (with Alt, Option on macOS, it is copied; the only tab of a
    /// panel is always copied), and that panel becomes active.
    /// </summary>
    private void OnTabDragged(PaneView from, int index, Point point, bool dropped, bool copy)
    {
        var to = _left.InsertionAt(point) is not null ? _left : _right.InsertionAt(point) is not null ? _right : null;
        var target = to?.InsertionAt(point);
        foreach (var pane in new[] { _left, _right })
        {
            pane.ShowInsertion(dropped || pane != to ? null : target);
        }
        if (!dropped || to is null || target is not { } at)
        {
            return;
        }
        var source = _workspace.Panel(from.Side);
        if (to == from)
        {
            if (at != index && at != index + 1)
            {
                source.MoveTab(index, at);
            }
            return;
        }
        var destination = _workspace.Panel(to.Side);
        var tab = source.Tabs[index];
        destination.InsertTab(tab.Duplicate(), at);
        if (!copy && source.Tabs.Count > 1)
        {
            source.CloseTab(index);
        }
        _workspace.SetActive(to.Side);
        FocusActivePanel();
    }

    // Right-click menus

    private void ShowContextMenu(PaneView pane, FileItem? item, Point point)
    {
        _workspace.SetActive(pane.Side);
        var items = new List<Control>();
        MenuItem Command(CommandId id) => PaneView.Item(Commands.Info(id).Title, () => _ = Run(id), _workspace.CanExecute(id));
        if (item is not null)
        {
            items.Add(Command(CommandId.Open));
            if (item.IsNavigable)
            {
                items.Add(PaneView.Item(L("Apri nell'altro pannello"), () => _workspace.Other.Navigate(item.Path)));
                items.Add(Command(CommandId.OpenInNewTab));
            }
            else
            {
                items.Add(Command(CommandId.Edit));
            }
            items.Add(new Separator());
            items.Add(Command(CommandId.Copy));
            items.Add(Command(CommandId.Move));
            items.Add(Command(CommandId.Rename));
            items.Add(Command(CommandId.Trash));
            items.Add(Command(CommandId.Delete));
            if (UserCommandsSubmenu() is { } userCommands)
            {
                items.Add(new Separator());
                items.Add(userCommands);
            }
            AddGitItems(items);
            items.Add(new Separator());
            items.Add(Command(CommandId.Reveal));
            items.Add(Command(CommandId.CopyPath));
            items.Add(Command(CommandId.CopyAsContext));
            if (item.IsDirectory)
            {
                items.Add(PaneView.Item(L("Calcola dimensione"), () => _workspace.Active.ComputeSize(item)));
            }
        }
        else
        {
            items.Add(Command(CommandId.NewFolder));
            items.Add(Command(CommandId.NewFile));
            items.Add(Command(CommandId.PasteFiles));
            items.Add(Command(CommandId.Refresh));
            items.Add(new Separator());
            items.Add(new MenuItem
            {
                Header = L("Ordina"),
                ItemsSource = new List<Control>
                {
                    Toggle(CommandId.SortByName), Toggle(CommandId.SortByExtension), Toggle(CommandId.SortByDate), Toggle(CommandId.SortBySize),
                },
            });
            items.Add(Toggle(CommandId.ToggleHidden));
            items.Add(Command(CommandId.OpenTerminalHere));
            items.Add(Command(CommandId.LaunchAgent));
            items.Add(Command(CommandId.CalculateFolderSizes));
            items.Add(new Separator());
            items.Add(PaneView.Item(L("Copia percorso della cartella"), () => _workspace.ClipboardText = _workspace.Active.Directory));
            items.Add(PaneView.Item(Commands.Info(CommandId.Reveal).Title, () => _workspace.Platform.Open(_workspace.Active.Directory)));
            items.Add(Command(CommandId.AddBookmark));
        }
        var menu = new ContextMenu { ItemsSource = items, Placement = Avalonia.Controls.PlacementMode.Pointer };
        menu.Open(pane.List);
    }

    private MenuItem Toggle(CommandId id) =>
        PaneView.Item(Commands.Info(id).Title, () => _ = Run(id), isChecked: _workspace.IsChecked(id));
}
