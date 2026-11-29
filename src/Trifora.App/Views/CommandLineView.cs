using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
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
    private Palette _palette = Palette.Current(global::Trifora.Core.Theme.System);

    public OutputView(Workspace workspace)
    {
        _workspace = workspace;
        _scroller = new ScrollViewer { Content = _text, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Child = _scroller;
        workspace.OutputAppended += piece =>
        {
            _text.Inlines ??= [];
            _text.Inlines.Add(Run(piece));
            _scroller.ScrollToEnd();
        };
        workspace.OutputTrimmed += Rebuild;
        ContextMenu = new ContextMenu
        {
            ItemsSource = new List<Control>
            {
                PaneView.Item(L("Copia tutto"), () => _workspace.ClipboardText = _workspace.OutputText()),
                PaneView.Item(L("Interrompi"), _workspace.StopCommand),
                PaneView.Item(L("Cancella output"), () => _ = _workspace.Execute(CommandId.ClearOutput)),
            },
        };
    }

    public void ApplyAppearance(Palette palette, FontFamily font, double size)
    {
        _palette = palette;
        Background = palette.Brush(ThemeRole.OutputBackground);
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
        _scroller.ScrollToEnd();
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

    public FunctionKeyBar(Workspace workspace)
    {
        _workspace = workspace;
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

    /// <summary>Called by the window as Shift, Alt and the others are pressed and released.</summary>
    public void Update(KeyModifiers modifiers)
    {
        // Command and Control leave the labels alone, as in Bifora.
        modifiers &= KeyModifiers.Shift | KeyModifiers.Alt;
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
