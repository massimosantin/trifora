using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Trifora.App.Model;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// Customize Toolbar (Bifora's TESTING.md, 9. Toolbar, B-03): every button
/// there is, on the left those not on the toolbar and on the right the
/// toolbar's, in order. Buttons go from one side to the other with the
/// buttons in the middle, a double click or a drag; they move up and down
/// with the buttons below or by dragging. The toolbar changes at once;
/// Restore Defaults brings back Bifora's set.
/// </summary>
/// <remarks>
/// Bifora uses the sheet macOS gives every toolbar; this window is Trifora's
/// own, the same on the three systems.
/// </remarks>
public sealed class CustomizeToolbarWindow : Window
{
    private readonly ToolbarView _toolbar;
    private readonly ListBox _available = new() { MinHeight = 320 };
    private readonly ListBox _shown = new() { MinHeight = 320 };
    private readonly Border _insertion = new() { Height = 2, IsVisible = false, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top };
    private readonly Button _add = new() { Content = L("Aggiungi") + " →", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly Button _remove = new() { Content = "← " + L("Rimuovi"), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly Button _up = new() { Content = L("Sposta su") };
    private readonly Button _down = new() { Content = L("Sposta giù") };
    private List<string> _availableIds = [];
    private bool _filling;

    public CustomizeToolbarWindow(ToolbarView toolbar)
    {
        _toolbar = toolbar;
        Title = L("Personalizza barra strumenti");
        Width = 620;
        Height = 560;
        MinWidth = 520;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _add.Click += (_, _) => AddSelected();
        _remove.Click += (_, _) => RemoveSelected();
        _up.Click += (_, _) => MoveSelected(-1);
        _down.Click += (_, _) => MoveSelected(1);
        _available.DoubleTapped += (_, _) => AddSelected();
        _shown.DoubleTapped += (_, _) => RemoveSelected();
        _available.SelectionChanged += (_, _) => UpdateButtons();
        _shown.SelectionChanged += (_, _) => UpdateButtons();
        _available.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                AddSelected();
                e.Handled = true;
            }
        };
        _shown.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Delete or Key.Back)
            {
                RemoveSelected();
                e.Handled = true;
            }
        };
        foreach (var list in new[] { _available, _shown })
        {
            list.AddHandler(PointerPressedEvent, OnListPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        }

        var restore = new Button { Content = L("Ripristina predefinite") };
        restore.Click += (_, _) =>
        {
            _toolbar.RestoreDefaults();
            Fill(null);
        };
        var done = new Button { Content = L("Fine"), IsDefault = true, IsCancel = true };
        done.Click += (_, _) => Close();

        static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        var left = new DockPanel { Children = { Heading(L("Pulsanti disponibili")), _available } };
        DockPanel.SetDock(left.Children[0], Dock.Top);
        var shownHolder = new Grid { Children = { _shown, _insertion } };
        var orderButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0), Children = { _up, _down } };
        var right = new DockPanel { Children = { Heading(L("Nella barra strumenti")), orderButtons, shownHolder } };
        DockPanel.SetDock(right.Children[0], Dock.Top);
        DockPanel.SetDock(orderButtons, Dock.Bottom);
        var middle = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0), Width = 110, Children = { _add, _remove } };

        var lists = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*") };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(middle, 1);
        Grid.SetColumn(right, 2);
        lists.Children.Add(left);
        lists.Children.Add(middle);
        lists.Children.Add(right);

        var note = new TextBlock
        {
            Text = L("Trascina i pulsanti da una lista all'altra, o nella barra strumenti per cambiarne l'ordine. Gli spazi si possono aggiungere più volte."),
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            FontSize = 12,
            Margin = new Thickness(0, 10, 0, 0),
        };
        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0), Children = { restore, done } };
        DockPanel.SetDock(restore, Dock.Left);
        done.HorizontalAlignment = HorizontalAlignment.Right;
        var root = new DockPanel { Margin = new Thickness(16), Children = { bottom, note, lists } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(note, Dock.Bottom);
        Content = root;

        _insertion.Background = Application.Current?.TryGetResource("SystemAccentColor", ActualThemeVariant, out var accent) == true && accent is Color c
            ? new SolidColorBrush(c)
            : Brushes.DodgerBlue;
        Fill(null);
        Closed += (_, _) => _toolbar.Workspace.SaveSettings();
    }

    /// <summary>The items on the toolbar, in order, as the right list shows them.</summary>
    public IReadOnlyList<string> Shown => _toolbar.Arrangement;

    /// <summary>The items that can be added, as the left list shows them: the buttons not on the toolbar, then the spaces.</summary>
    public IReadOnlyList<string> Available => _availableIds;

    private static Control Row(string id) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Spacing = 8,
        Children =
        {
            ToolbarItems.Button(id) is { } button && Icons.Create(button.Icon) is { } icon
                ? new Border { Width = 34, Child = icon, VerticalAlignment = VerticalAlignment.Center }
                : new TextBlock { Text = ToolbarItems.SpaceMark(id), Width = 34, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = ToolbarItems.Title(id), VerticalAlignment = VerticalAlignment.Center },
        },
    };

    /// <summary>Lists both sides again, selecting <paramref name="select"/> on the toolbar's side when given.</summary>
    private void Fill(int? select, int? selectAvailable = null)
    {
        _filling = true;
        var shown = _toolbar.Arrangement;
        _availableIds = ToolbarItems.Available(shown).ToList();
        _available.ItemsSource = _availableIds.Select(Row).ToList();
        _shown.ItemsSource = shown.Select(Row).ToList();
        _shown.SelectedIndex = select is { } index && shown.Count > 0 ? Math.Clamp(index, 0, shown.Count - 1) : -1;
        _available.SelectedIndex = selectAvailable is { } other && _availableIds.Count > 0 ? Math.Clamp(other, 0, _availableIds.Count - 1) : -1;
        _filling = false;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        if (_filling)
        {
            return;
        }
        _add.IsEnabled = _available.SelectedIndex >= 0;
        _remove.IsEnabled = _shown.SelectedIndex >= 0;
        _up.IsEnabled = _shown.SelectedIndex > 0;
        _down.IsEnabled = _shown.SelectedIndex >= 0 && _shown.SelectedIndex < _toolbar.Arrangement.Count - 1;
    }

    // Changes

    /// <summary>Puts an item on the toolbar at <paramref name="index"/>: after the one selected when not given.</summary>
    public void Add(string id, int? index = null)
    {
        var shown = _toolbar.Arrangement;
        var at = index ?? (_shown.SelectedIndex >= 0 ? _shown.SelectedIndex + 1 : shown.Count);
        var availableIndex = _availableIds.IndexOf(id);
        var arrangement = ToolbarItems.Insert(shown, id, at);
        _toolbar.SetArrangement(arrangement);
        var placed = ToolbarItems.IsSpace(id) ? Math.Clamp(at, 0, arrangement.Count - 1) : arrangement.IndexOf(id);
        Fill(placed, availableIndex);
    }

    public void AddSelected()
    {
        if (_available.SelectedIndex is >= 0 and var index && index < _availableIds.Count)
        {
            Add(_availableIds[index]);
        }
    }

    public void RemoveAt(int index)
    {
        var shown = _toolbar.Arrangement;
        if (index < 0 || index >= shown.Count)
        {
            return;
        }
        var id = shown[index];
        _toolbar.SetArrangement(ToolbarItems.RemoveAt(shown, index));
        Fill(index, ToolbarItems.IsSpace(id) ? null : ToolbarItems.Available(_toolbar.Arrangement).ToList().IndexOf(id));
    }

    public void RemoveSelected() => RemoveAt(_shown.SelectedIndex);

    /// <summary>Moves the item at <paramref name="from"/> to <paramref name="to"/> on the toolbar.</summary>
    public void Move(int from, int to)
    {
        var shown = _toolbar.Arrangement;
        if (from < 0 || from >= shown.Count)
        {
            return;
        }
        var target = Math.Clamp(to, 0, shown.Count - 1);
        _toolbar.SetArrangement(ToolbarItems.Move(shown, from, target));
        Fill(target);
    }

    public void MoveSelected(int delta)
    {
        if (_shown.SelectedIndex >= 0)
        {
            Move(_shown.SelectedIndex, _shown.SelectedIndex + delta);
        }
    }

    // Dragging, within the window: the same with any mouse on the three systems.

    private (ListBox From, int Index, Point Start)? _press;
    private bool _dragging;

    private void OnListPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ListBox list || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed)
        {
            return;
        }
        var index = IndexAt(list, e.GetPosition(list), insertion: false);
        _press = index is { } row ? (list, row, e.GetPosition(this)) : null;
        _dragging = false;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_press is not { } press)
        {
            return;
        }
        var point = e.GetPosition(this);
        if (!_dragging && Math.Abs(point.X - press.Start.X) + Math.Abs(point.Y - press.Start.Y) < 6)
        {
            return;
        }
        _dragging = true;
        e.Pointer.Capture(this);
        Cursor = new Cursor(StandardCursorType.DragMove);
        ShowInsertion(Over(_shown, point) ? IndexAt(_shown, e.GetPosition(_shown), insertion: true) : null);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var press = _press;
        var dragging = _dragging;
        _press = null;
        _dragging = false;
        ShowInsertion(null);
        Cursor = Cursor.Default;
        if (press is not { } from || !dragging)
        {
            return;
        }
        e.Pointer.Capture(null);
        var point = e.GetPosition(this);
        Drop(from.From == _shown, from.Index, Over(_shown, point) ? IndexAt(_shown, e.GetPosition(_shown), insertion: true) : null, Over(_available, point));
    }

    /// <summary>
    /// The end of a drag: from the toolbar's list (<paramref name="fromToolbar"/>)
    /// or the other one, item <paramref name="index"/>; dropped on the
    /// toolbar's list before <paramref name="toolbarIndex"/>, or on the list
    /// of the available ones.
    /// </summary>
    internal void Drop(bool fromToolbar, int index, int? toolbarIndex, bool onAvailable)
    {
        if (fromToolbar)
        {
            if (toolbarIndex is { } at)
            {
                // Before at: once taken out, the items after it move up by one.
                Move(index, at > index ? at - 1 : at);
            }
            else if (onAvailable)
            {
                RemoveAt(index);
            }
        }
        else if (toolbarIndex is { } at && index >= 0 && index < _availableIds.Count)
        {
            Add(_availableIds[index], at);
        }
    }

    private bool Over(Control control, Point pointInWindow) =>
        control.TranslatePoint(new Point(0, 0), this) is { } origin && new Rect(origin, control.Bounds.Size).Contains(pointInWindow);

    /// <summary>
    /// The row under a point of a list; with <paramref name="insertion"/>,
    /// the place a drop goes: before the row whose upper half it is in, after
    /// the last one below them all.
    /// </summary>
    private static int? IndexAt(ListBox list, Point point, bool insertion)
    {
        var count = list.ItemCount;
        for (var i = 0; i < count; i++)
        {
            if (list.ContainerFromIndex(i) is not Control container || container.TranslatePoint(new Point(0, 0), list) is not { } origin)
            {
                continue;
            }
            var bounds = new Rect(origin, container.Bounds.Size);
            if (insertion && point.Y < bounds.Center.Y)
            {
                return i;
            }
            if (!insertion && bounds.Contains(point))
            {
                return i;
            }
        }
        return insertion ? count : null;
    }

    private void ShowInsertion(int? index)
    {
        if (index is not { } at)
        {
            _insertion.IsVisible = false;
            return;
        }
        double y = 0;
        var count = _shown.ItemCount;
        if (count > 0)
        {
            var container = _shown.ContainerFromIndex(Math.Min(at, count - 1)) as Control;
            if (container?.TranslatePoint(new Point(0, 0), _shown) is { } origin)
            {
                y = at < count ? origin.Y : origin.Y + container.Bounds.Height;
            }
        }
        _insertion.Margin = new Thickness(4, Math.Max(0, y - 1), 4, 0);
        _insertion.IsVisible = true;
    }

    /// <summary>The list boxes, for the tests.</summary>
    internal ListBox AvailableList => _available;

    internal ListBox ShownList => _shown;

    internal Control? ShownRow(int index) => _shown.ContainerFromIndex(index) as Control ?? _shown.GetVisualDescendants().OfType<ListBoxItem>().ElementAtOrDefault(index);
}
