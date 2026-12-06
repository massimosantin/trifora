using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>The output of the commands, in a pane that opens above the command line.</summary>
public sealed class OutputView : Border
{
    private readonly Workspace _workspace;
    private readonly SelectableTextBlock _text = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 4) };
    private readonly ScrollViewer _scroller;
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button _stop;
    private Palette _palette = Palette.Current(global::Trifora.Core.Theme.System);
    private bool _follows = true;
    private bool _scrolling;

    /// <summary>The height of the header: the pane is never made smaller than this and the command line under it.</summary>
    public const double HeaderHeight = 26;

    public OutputView(Workspace workspace)
    {
        _workspace = workspace;
        _scroller = new ScrollViewer { Content = _text, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        // The header, as Bifora's: the command, how it went, Stop while it runs, and × to hide the pane (Esc).
        _stop = new Button
        {
            Content = L("Interrompi"),
            FontSize = 11,
            Padding = new Thickness(8, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            IsVisible = false,
            Focusable = false,
        };
        ToolTip.SetTip(_stop, StopTip);
        _stop.Click += (_, _) => _workspace.StopCommand();
        var close = new Button
        {
            Content = "✕",
            FontSize = 11,
            Padding = new Thickness(6, 1),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Focusable = false,
        };
        ToolTip.SetTip(close, L("Nasconde l'output (Esc)"));
        Avalonia.Automation.AutomationProperties.SetName(close, L("Chiudi l'output"));
        close.Click += (_, _) => _workspace.ShowOutput(false);
        CloseButton = close;
        var header = new DockPanel { Height = HeaderHeight, Margin = new Thickness(8, 0, 4, 0) };
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(_stop, Dock.Right);
        DockPanel.SetDock(_status, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(_stop);
        header.Children.Add(_status);
        header.Children.Add(_title);
        var separator = new Border { Height = 1, Background = new SolidColorBrush(Colors.Gray, 0.35) };
        DockPanel.SetDock(separator, Dock.Top);
        DockPanel.SetDock(header, Dock.Top);
        Child = new DockPanel { Children = { separator, header, _scroller } };
        // The end stays in sight unless the user scrolls back to read; at the
        // end again, it is followed again. Hidden or small, it is followed too.
        _scroller.ScrollChanged += (_, e) =>
        {
            // Only a move of the user's counts: text added grows the extent and leaves the offset.
            if (!_scrolling && e.OffsetDelta.Y != 0 && _scroller.IsEffectivelyVisible && _scroller.Viewport.Height > 0)
            {
                _follows = AtEnd;
            }
        };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
            {
                FollowEnd();
            }
        };

        workspace.OutputAppended += piece =>
        {
            _text.Inlines ??= [];
            _text.Inlines.Add(Run(piece));
            FollowEnd();
            UpdateHeader();
        };
        workspace.OutputTrimmed += Rebuild;
        workspace.Changed += UpdateHeader;
        ContextMenu = new ContextMenu
        {
            ItemsSource = new List<Control>
            {
                PaneView.Item(L("Copia tutto"), () => _workspace.ClipboardText = _workspace.OutputText()),
                PaneView.Item(L("Interrompi"), _workspace.StopCommand),
                PaneView.Item(L("Cancella output"), () => _ = _workspace.Execute(CommandId.ClearOutput)),
                new Separator(),
                PaneView.Item(L("Chiudi l'output"), () => _workspace.ShowOutput(false)),
            },
        };
    }

    /// <summary>The × of the header, which hides the pane: for the tests.</summary>
    internal Button CloseButton { get; }

    /// <summary>What the header says: the last command and how it went.</summary>
    internal string HeaderText => $"{_title.Text} · {_status.Text}";

    private static string StopTip => OperatingSystem.IsMacOS()
        ? L("Interrompe il comando in corso (⌃C)")
        : L("Interrompe il comando in corso (⌃C)").Replace("⌃C", "Ctrl+C", StringComparison.Ordinal);

    /// <summary>The command shown in the header, and its outcome: running, done, or what went wrong.</summary>
    private void UpdateHeader()
    {
        var output = _workspace.Output;
        var last = output.FindLastIndex(p => p.Kind == OutputKind.Command);
        if (last < 0)
        {
            _title.Text = "";
            _status.Text = "";
            _stop.IsVisible = false;
            return;
        }
        var command = output[last].Text.TrimEnd('\n');
        var mark = command.IndexOf(" › ", StringComparison.Ordinal);
        _title.Text = mark >= 0 ? command[(mark + 3)..] : command;
        ToolTip.SetTip(_title, _title.Text);
        var running = _workspace.CommandRunning;
        _stop.IsVisible = running;
        var failure = output.Skip(last + 1).LastOrDefault(p => p.Kind == OutputKind.Failure);
        _status.Text = running ? L("in esecuzione…") : failure is not null ? failure.Text.Trim() : L("completato");
        _status.Foreground = !running && failure is not null ? _palette.Brush(ThemeRole.Marked) : _palette.Brush(ThemeRole.Dimmed);
    }

    public void ApplyAppearance(Palette palette, FontFamily font, double size)
    {
        _palette = palette;
        Background = palette.Brush(ThemeRole.OutputBackground);
        _title.Foreground = palette.Brush(ThemeRole.OutputText);
        _text.FontFamily = font;
        _text.FontSize = size;
        Rebuild();
    }

    public void Rebuild()
    {
        _text.Inlines = [];
        foreach (var piece in _workspace.Output)
        {
            _text.Inlines.Add(Run(piece));
        }
        FollowEnd();
        UpdateHeader();
    }

    /// <summary>Whether the last line is in sight.</summary>
    internal bool AtEnd => _scroller.Offset.Y >= _scroller.Extent.Height - _scroller.Viewport.Height - 2;

    /// <summary>The scrolling of the text: for the tests.</summary>
    internal ScrollViewer Scroller => _scroller;

    /// <summary>Whether new lines bring the end into sight: false while the user reads back.</summary>
    internal bool Follows => _follows;

    /// <summary>
    /// Brings the last line into sight, once the new text is laid out (at
    /// once it would go to where the end was), unless the user reads back.
    /// </summary>
    private void FollowEnd()
    {
        if (!_follows)
        {
            return;
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (!_follows)
            {
                return;
            }
            _scrolling = true;
            _scroller.ScrollToEnd();
            _scrolling = false;
        }, DispatcherPriority.Background);
    }

    private Run Run(OutputPiece piece) => new(piece.Text)
    {
        Foreground = piece.Kind switch
        {
            OutputKind.Command => _palette.Brush(ThemeRole.OutputCommand),
            OutputKind.Failure => _palette.Brush(ThemeRole.Marked),
            OutputKind.Note => _palette.Brush(ThemeRole.Dimmed),
            _ => _palette.Brush(ThemeRole.OutputText),
        },
        FontWeight = piece.Kind == OutputKind.Command ? FontWeight.SemiBold : FontWeight.Normal,
    };
}

/// <summary>
/// The command line under the panels: the folder of the active panel, then
/// the field. What is typed in a panel lands here, so the panel keeps the
/// keyboard; Return runs it.
/// </summary>
public sealed class CommandLineView : DockPanel
{
    private readonly Workspace _workspace;
    private readonly TextBlock _prompt = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0), MaxWidth = 260, TextTrimming = TextTrimming.PrefixCharacterEllipsis };
    private bool _updating;

    public CommandLineView(Workspace workspace)
    {
        _workspace = workspace;
        Box = new TextBox { PlaceholderText = "", BorderThickness = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center, AcceptsReturn = false };
        SetDock(_prompt, Dock.Left);
        Children.Add(_prompt);
        Children.Add(Box);
        Height = 30;
        Box.TextChanged += (_, _) =>
        {
            if (!_updating)
            {
                _workspace.CommandText = Box.Text ?? "";
            }
        };
        Box.AddHandler(KeyDownEvent, OnKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        workspace.CommandTextReplaced += ShowText;
        workspace.Changed += () => _prompt.Text = Paths.LastComponent(workspace.Active.Directory) + (OperatingSystem.IsWindows() ? ">" : " ›");
        workspace.Changed += () => RemoteCommandLine.Apply(Box, workspace);
        Box.ContextMenu = new ContextMenu { ItemsSource = MenuItems() };
    }

    public TextBox Box { get; }

    /// <summary>Asked when Tab or Escape should give the keyboard back to the panel.</summary>
    public event Action? ReturnToPanel;

    public void ApplyAppearance(Palette palette, FontFamily font, double size)
    {
        Background = palette.Brush(ThemeRole.CommandBackground);
        Box.Background = Brushes.Transparent;
        Box.Foreground = palette.Brush(ThemeRole.CommandText);
        Box.FontFamily = font;
        Box.FontSize = size;
        _prompt.Foreground = palette.Brush(ThemeRole.Dimmed);
        _prompt.FontFamily = font;
        _prompt.FontSize = size;
        _prompt.Text = Paths.LastComponent(_workspace.Active.Directory) + (OperatingSystem.IsWindows() ? ">" : " ›");
    }

    /// <summary>Shows the workspace's text with the caret at the end: the end of a long line stays visible.</summary>
    private void ShowText()
    {
        _updating = true;
        Box.Text = _workspace.CommandText;
        Box.CaretIndex = Box.Text?.Length ?? 0;
        _updating = false;
    }

    private List<Control> MenuItems()
    {
        var history = new MenuItem { Header = L("Cronologia") };
        history.SubmenuOpened += (_, _) =>
        {
            history.ItemsSource = _workspace.History.Entries.Reverse().Take(20).Select(entry => PaneView.Item(entry, () =>
            {
                _workspace.CommandText = entry;
                ShowText();
            })).ToList();
        };
        history.ItemsSource = new List<Control> { new MenuItem { Header = "…" } };
        return
        [
            PaneView.Item(L("Taglia"), () => Box.Cut()),
            PaneView.Item(L("Copia"), () => Box.Copy()),
            PaneView.Item(L("Incolla"), () => Box.Paste()),
            new Separator(),
            history,
            PaneView.Item(L("Inserisci nome del file"), () => _ = _workspace.Execute(CommandId.InsertName)),
            PaneView.Item(L("Inserisci percorso del file"), () => _ = _workspace.Execute(CommandId.InsertPath)),
            PaneView.Item(L("Inserisci cartella corrente"), () => _ = _workspace.Execute(CommandId.InsertDirectory)),
            PaneView.Item(Commands.Info(CommandId.RunInTerminal).Title, () => _ = _workspace.Execute(CommandId.RunInTerminal)),
            PaneView.Item(L("Cancella la riga"), () =>
            {
                _workspace.CommandText = "";
                ShowText();
            }),
        ];
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var modifiers = e.KeyModifiers;
        switch (e.Key)
        {
            case Key.Enter when modifiers == KeyModifiers.None:
                _workspace.RunCommandLine();
                e.Handled = true;
                break;
            case Key.Enter when modifiers == KeyModifiers.Shift:
                _ = _workspace.Execute(CommandId.RunInTerminal);
                e.Handled = true;
                break;
            case Key.Up when modifiers == KeyModifiers.None:
                if (_workspace.History.Previous(_workspace.CommandText) is { } previous)
                {
                    _workspace.CommandText = previous;
                    ShowText();
                }
                e.Handled = true;
                break;
            case Key.Down when modifiers == KeyModifiers.None:
                if (_workspace.History.Next() is { } next)
                {
                    _workspace.CommandText = next;
                    ShowText();
                }
                e.Handled = true;
                break;
            case Key.Escape:
                if ((Box.Text ?? "").Length > 0)
                {
                    _workspace.CommandText = "";
                    ShowText();
                }
                else if (_workspace.BottomVisible)
                {
                    // As in Bifora: Esc on an empty line hides the output or the terminal, leaving the command line alone.
                    _workspace.HideBottom();
                }
                else
                {
                    ReturnToPanel?.Invoke();
                }
                e.Handled = true;
                break;
            case Key.Tab when modifiers == KeyModifiers.None:
                ReturnToPanel?.Invoke();
                e.Handled = true;
                break;
            case Key.C when modifiers == KeyModifiers.Control && _workspace.CommandRunning && Box.SelectionStart == Box.SelectionEnd:
                // Ctrl+C with nothing selected stops the command, as in a terminal.
                _workspace.StopCommand();
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// A key pressed in a panel that belongs to the command line while it has
    /// text: Return runs it, Backspace deletes, Space types, Escape clears.
    /// </summary>
    public bool WantsKey(Key key) => key switch
    {
        Key.Enter or Key.Back or Key.Space => _workspace.CommandText.Length > 0,
        _ => false,
    };

    /// <summary>Does what <see cref="WantsKey"/> claimed, for a key pressed in a panel.</summary>
    public void HandleKeyFromPanel(Key key)
    {
        switch (key)
        {
            case Key.Enter:
                _workspace.RunCommandLine();
                break;
            case Key.Back:
                var text = _workspace.CommandText;
                _workspace.CommandText = text.Length > 0 ? text[..^1] : text;
                ShowText();
                break;
        }
    }
}

/// <summary>
/// The row of function keys at the bottom, as in the orthodox file managers:
/// each button does what its key does, and with Shift or Alt held the labels
/// change to what the key does with them.
/// </summary>
public sealed class FunctionKeyBar : Grid
{
    private readonly Workspace _workspace;
    private readonly List<(int Key, Button Button)> _buttons = [];
    private KeyModifiers _modifiers;
    private bool _labelled;

    public FunctionKeyBar(Workspace workspace)
    {
        _workspace = workspace;
        ToolbarView.UseFlatButtons(Styles);
        for (var key = 2; key <= 8; key++)
        {
            ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var number = key;
            var button = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(2, 3),
                Margin = new Thickness(1),
                Focusable = false,
            };
            button.Click += (_, _) =>
            {
                if (Action(number, _modifiers) is { } id)
                {
                    _ = _workspace.Execute(id);
                }
            };
            button.ContextMenu = KeyMenu(number);
            SetColumn(button, key - 2);
            Children.Add(button);
            _buttons.Add((number, button));
        }
        Update(KeyModifiers.None);
    }

    /// <summary>
    /// Right click on a key: what it does alone, then with Shift, Alt and
    /// Control; what cannot be done now is dimmed.
    /// </summary>
    private ContextMenu KeyMenu(int key)
    {
        var menu = new ContextMenu();
        menu.Opening += (_, _) =>
        {
            var items = new List<Control>();
            foreach (var (modifiers, prefix) in new[]
            {
                (KeyModifiers.None, ""), (KeyModifiers.Shift, OperatingSystem.IsMacOS() ? "⇧" : L("Maiusc") + "+"),
                (KeyModifiers.Alt, OperatingSystem.IsMacOS() ? "⌥" : "Alt+"), (KeyModifiers.Control, OperatingSystem.IsMacOS() ? "⌃" : "Ctrl+"),
            })
            {
                var id = Action(key, modifiers) ?? (modifiers == KeyModifiers.Control ? SortCommand(key) : null);
                if (id is { } command)
                {
                    var item = PaneView.Item($"{Commands.Info(command).Title}  ({prefix}F{key})", () => _ = _workspace.Execute(command), _workspace.CanExecute(command));
                    items.Add(item);
                }
            }
            menu.ItemsSource = items;
        };
        return menu;
    }

    private static CommandId? SortCommand(int key) => key switch
    {
        3 => CommandId.SortByName,
        4 => CommandId.SortByExtension,
        5 => CommandId.SortByDate,
        6 => CommandId.SortBySize,
        _ => null,
    };

    /// <summary>What a function key does with the modifiers held; null where it does nothing.</summary>
    public static CommandId? Action(int key, KeyModifiers modifiers) => (key, modifiers) switch
    {
        (2, KeyModifiers.None) => CommandId.Refresh,
        (3, KeyModifiers.None) => CommandId.View,
        (4, KeyModifiers.None) => CommandId.Edit,
        (3, KeyModifiers.Shift) => CommandId.CompareFiles,
        (5, KeyModifiers.None) => CommandId.Copy,
        (6, KeyModifiers.None) => CommandId.Move,
        (7, KeyModifiers.None) => CommandId.NewFolder,
        (8, KeyModifiers.None) => CommandId.Trash,
        (4, KeyModifiers.Shift) => CommandId.NewFile,
        (6, KeyModifiers.Shift) => CommandId.Rename,
        (8, KeyModifiers.Shift) => CommandId.Delete,
        (2, KeyModifiers.Alt) => CommandId.RightVolumes,
        (5, KeyModifiers.Alt) => CommandId.Pack,
        (2, KeyModifiers.Shift) => CommandId.CompareFolders,
        (7, KeyModifiers.Alt) => CommandId.FindFiles,
        _ => null,
    };

    private static string Label(int key, CommandId? command) => command switch
    {
        CommandId.Refresh => L("Aggiorna"),
        CommandId.View => L("Visualizza"),
        CommandId.Edit => L("Modifica"),
        CommandId.CompareFiles => L("Confronta"),
        CommandId.Copy => L("Copia"),
        CommandId.Move => L("Sposta"),
        CommandId.NewFolder => L("Nuova cartella"),
        CommandId.Trash => L("Cestino"),
        CommandId.NewFile => L("Nuovo file"),
        CommandId.Rename => L("Rinomina"),
        CommandId.Delete => L("Elimina"),
        CommandId.RightVolumes => L("Volumi del pannello destro"),
        CommandId.Pack => L("Comprimi"),
        CommandId.FindFiles => L("Cerca file"),
        CommandId.CompareFolders => L("Confronta"),
        _ => "",
    };

    /// <summary>
    /// The modifiers held once <paramref name="key"/> is pressed or released.
    /// macOS and Windows report them as they are after the key; X11, which
    /// Avalonia uses on Linux, as they were before it, so that releasing Shift
    /// alone would leave the labels on Shift until the next key.
    /// </summary>
    public static KeyModifiers ModifiersAfter(Key key, KeyModifiers reported, bool pressed)
    {
        var own = key switch
        {
            Key.LeftShift or Key.RightShift => KeyModifiers.Shift,
            Key.LeftAlt or Key.RightAlt => KeyModifiers.Alt,
            Key.LeftCtrl or Key.RightCtrl => KeyModifiers.Control,
            Key.LWin or Key.RWin => KeyModifiers.Meta,
            _ => KeyModifiers.None,
        };
        return pressed ? reported | own : reported & ~own;
    }

    /// <summary>Called by the window as Shift, Alt and the others are pressed and released.</summary>
    public void Update(KeyModifiers modifiers)
    {
        // Command and Control leave the labels alone, as in Bifora.
        modifiers &= KeyModifiers.Shift | KeyModifiers.Alt;
        // Every key goes by here, twice: the labels are made again only when they change.
        if (_labelled && modifiers == _modifiers)
        {
            return;
        }
        _labelled = true;
        _modifiers = modifiers;
        foreach (var (key, button) in _buttons)
        {
            var command = Action(key, modifiers);
            button.Content = new TextBlock
            {
                Text = $"F{key} {Label(key, command)}".TrimEnd(),
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 12,
            };
            button.IsEnabled = command is not null;
            ToolTip.SetTip(button, command is { } id ? Commands.Info(id).Title : key == 3 ? L("Il visualizzatore arriva con la seconda fase di Trifora.") : null);
        }
    }
}
