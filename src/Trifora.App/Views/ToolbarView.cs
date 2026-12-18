using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Trifora.App.Model;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// The toolbar: the buttons of the settings in their order, each dimmed
/// when its command cannot run and, for those that turn something on and
/// off, pressed while it is on. A right click offers Customize Toolbar.
/// </summary>
/// <remarks>As Bifora's toolbar (<c>Toolbar.swift</c>), drawn with glyphs as Trifora's always was.</remarks>
public sealed class ToolbarView : Grid
{
    private readonly Workspace _workspace;
    private readonly Func<CommandId, Task> _run;
    private readonly Dictionary<CommandId, List<Control>> _buttons = [];

    /// <summary>The width of a space between buttons.</summary>
    public const double SpaceWidth = 10;

    public ToolbarView(Workspace workspace, Func<CommandId, Task> run)
    {
        _workspace = workspace;
        _run = run;
        Margin = new Thickness(4, 3);
        // Transparent rather than nothing: a right click between the buttons opens the menu too.
        Background = Brushes.Transparent;
        // Flat buttons, of the toolbar's own grey: only the one under the pointer, pressed or on stands out.
        UseFlatButtons(Styles);
        var menu = new ContextMenu { ItemsSource = MenuItems() };
        menu.Opening += (_, _) => menu.ItemsSource = MenuItems();
        ContextMenu = menu;
        Rebuild();
    }

    public Workspace Workspace => _workspace;

    /// <summary>Buttons without a fill or a border of their own, as in Windows 11's command bars: the one under the pointer, pressed or on shows.</summary>
    internal static void UseFlatButtons(Styles styles)
    {
        foreach (var type in new[] { typeof(Button), typeof(ToggleButton) })
        {
            styles.Add(new Style(x => x.OfType(type))
            {
                Setters = { new Setter(BackgroundProperty, Brushes.Transparent), new Setter(Avalonia.Controls.Primitives.TemplatedControl.BorderBrushProperty, Brushes.Transparent) },
            });
            styles.Add(new Style(x => x.OfType(type).Class(":disabled").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters = { new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent), new Setter(ContentPresenter.BorderBrushProperty, Brushes.Transparent) },
            });
        }
    }

    private List<Control> MenuItems() =>
    [
        PaneView.Item(L("Personalizza barra strumenti…"), () => CustomizeRequested?.Invoke()),
        new Separator(),
        PaneView.Item(Commands.Info(CommandId.ToggleToolbar).Title, () => _ = _run(CommandId.ToggleToolbar), isChecked: _workspace.Settings.ToolbarVisible),
    ];

    /// <summary>Right click → Customize Toolbar…, or View → Customize Toolbar….</summary>
    public event Action? CustomizeRequested;

    /// <summary>Raised after the buttons change.</summary>
    public event Action? ArrangementChanged;

    /// <summary>The items shown, in order: buttons by their identifiers, and spaces.</summary>
    public IReadOnlyList<string> Arrangement => ToolbarItems.Arrangement(_workspace.Settings.ToolbarButtons, _workspace.Settings.ShowsGit);

    /// <summary>The items that can be added, as Customize Toolbar lists them.</summary>
    public IReadOnlyList<string> Available => ToolbarItems.Available(Arrangement, _workspace.Settings.ShowsGit);

    private IReadOnlyList<string> Defaults => ToolbarItems.DefaultsWith(_workspace.Settings.ShowsGit);

    /// <summary>The buttons shown, by the command they run (tests).</summary>
    public IReadOnlyDictionary<CommandId, List<Control>> Buttons => _buttons;

    /// <summary>Shows these items and keeps them in the settings; the defaults are kept as "none chosen".</summary>
    public void SetArrangement(IReadOnlyList<string> items)
    {
        _workspace.Settings.ToolbarButtons = items.SequenceEqual(Defaults) ? null : items.ToList();
        Rebuild();
        ArrangementChanged?.Invoke();
    }

    public void RestoreDefaults() => SetArrangement(Defaults);

    /// <summary>Makes the buttons again, as the settings have them now.</summary>
    public void Rebuild()
    {
        Children.Clear();
        ColumnDefinitions.Clear();
        _buttons.Clear();
        foreach (var id in Arrangement)
        {
            Control item;
            if (id == ToolbarItems.FlexibleSpace)
            {
                ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                item = new Border();
            }
            else if (id == ToolbarItems.Space)
            {
                ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
                item = new Border { Width = SpaceWidth };
            }
            else if (ToolbarItems.Button(id) is { } button)
            {
                ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
                item = MakeButton(button);
            }
            else
            {
                continue;
            }
            SetColumn(item, ColumnDefinitions.Count - 1);
            Children.Add(item);
        }
        UpdateStates();
    }

    private Control MakeButton(ToolbarButton button)
    {
        var id = button.Command;
        Control control;
        if (ToolbarItems.IsToggle(id))
        {
            var toggle = new ToggleButton { Content = Icons.Create(button.Icon), Padding = new Thickness(8, 2), Focusable = false, Margin = new Thickness(1, 0) };
            toggle.Click += (_, _) => _ = _run(id);
            control = toggle;
        }
        else
        {
            var plain = new Button { Content = Icons.Create(button.Icon), Padding = new Thickness(8, 2), Focusable = false, Margin = new Thickness(1, 0) };
            plain.Click += (_, _) => _ = _run(id);
            control = plain;
        }
        control.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(control, ToolbarItems.ToolTip(button));
        Avalonia.Automation.AutomationProperties.SetName(control, button.Label);
        if (!_buttons.TryGetValue(id, out var list))
        {
            _buttons[id] = list = [];
        }
        list.Add(control);
        return control;
    }

    /// <summary>Dims what cannot be done now and presses what is on.</summary>
    public void UpdateStates()
    {
        foreach (var (id, buttons) in _buttons)
        {
            var enabled = _workspace.CanExecute(id);
            foreach (var button in buttons)
            {
                button.IsEnabled = enabled;
                if (button is ToggleButton toggle)
                {
                    toggle.IsChecked = _workspace.IsChecked(id);
                }
            }
        }
    }
}
