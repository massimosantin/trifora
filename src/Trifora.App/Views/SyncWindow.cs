using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// Tools → Synchronize Folders: the two folders compared down through their
/// subfolders, an action proposed for every row, each one changeable, then
/// done all at once.
/// </summary>
/// <remarks>As Bifora's <c>SyncWindow.swift</c>.</remarks>
public sealed class SyncWindow : Window
{
    private readonly Workspace _workspace;
    private readonly Dialogs _dialogs;
    private readonly TextBox _left = new();
    private readonly TextBox _right = new();
    private readonly CheckBox _subfolders = new() { Content = L("Sottocartelle"), IsChecked = true };
    private readonly CheckBox _content = new() { Content = L("Per contenuto") };
    private readonly CheckBox _ignoreDates = new() { Content = L("Ignora la data") };
    private readonly CheckBox _hourShift = new() { Content = L("Ignora differenze di un'ora esatta") };
    private readonly CheckBox _hidden = new() { Content = L("File nascosti") };
    private readonly TextBox _pattern = new() { PlaceholderText = L("Tutti i file, oppure per esempio *.jpg; *.png"), Width = 260 };
    private readonly ComboBox _direction = new() { ItemsSource = new[] { L("Nei due sensi"), L("Da sinistra a destra"), L("Da destra a sinistra") }, SelectedIndex = 0 };
    private readonly CheckBox _deleteExtra = new() { Content = L("Elimina dalla destinazione ciò che manca nell'origine"), IsEnabled = false };
    private readonly CheckBox _showEqual = new() { Content = L("Uguali") };
    private readonly ListBox _rows = new();
    private readonly TextBlock _status = new() { Margin = new Thickness(12, 4), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _compare = new() { Content = L("Confronta") };
    private readonly Button _sync = new() { Content = L("Sincronizza…"), IsEnabled = false };
    private IReadOnlyList<ComparisonEntry> _entries = [];
    private SyncAction[] _actions = [];
    private DirectoryComparison? _comparison;
    private SyncOperation? _running;

    public SyncWindow(Workspace workspace)
    {
        _workspace = workspace;
        _dialogs = new Dialogs(this);
        Title = L("Sincronizza cartelle");
        Width = 980;
        Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _left.Text = workspace.Left.Directory;
        _right.Text = workspace.Right.Directory;

        var folders = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,*"), Margin = new Thickness(12, 12, 12, 4) };
        void Place(Control control, int column)
        {
            Grid.SetColumn(control, column);
            control.Margin = new Thickness(4, 0);
            folders.Children.Add(control);
        }
        var swap = new Button { Content = "⇄" };
        ToolTip.SetTip(swap, L("Scambia le due cartelle"));
        swap.Click += (_, _) =>
        {
            (_left.Text, _right.Text) = (_right.Text, _left.Text);
            Compare();
        };
        Place(new TextBlock { Text = L("Sinistra:"), VerticalAlignment = VerticalAlignment.Center }, 0);
        Place(_left, 1);
        Place(swap, 2);
        Place(new TextBlock { Text = L("Destra:"), VerticalAlignment = VerticalAlignment.Center }, 3);
        Place(_right, 4);

        var options = new WrapPanel { Margin = new Thickness(12, 4) };
        foreach (var control in new Control[] { new TextBlock { Text = L("Confronta:"), VerticalAlignment = VerticalAlignment.Center }, _subfolders, _content, _ignoreDates, _hourShift, _hidden, new TextBlock { Text = L("File:"), VerticalAlignment = VerticalAlignment.Center }, _pattern })
        {
            control.Margin = new Thickness(0, 0, 12, 4);
            options.Children.Add(control);
        }
        ToolTip.SetTip(_content, L("Legge i file della stessa dimensione e li confronta byte per byte: più lento, ma esatto"));
        ToolTip.SetTip(_hourShift, L("Capita con i dischi formattati FAT dopo il cambio dell'ora legale"));
        ToolTip.SetTip(_deleteExtra, L("La destinazione diventa una copia esatta dell'origine: i file in più vanno nel Cestino e quelli diversi vengono sostituiti, anche se più recenti"));
        foreach (var box in new[] { _subfolders, _content, _ignoreDates, _hourShift, _hidden })
        {
            box.IsCheckedChanged += (_, _) => Compare();
        }
        _pattern.LostFocus += (_, _) => Compare();

        var actions = new WrapPanel { Margin = new Thickness(12, 4) };
        foreach (var control in new Control[] { new TextBlock { Text = L("Direzione:"), VerticalAlignment = VerticalAlignment.Center }, _direction, _deleteExtra, new TextBlock { Text = L("Mostra:"), VerticalAlignment = VerticalAlignment.Center }, _showEqual, _compare, _sync })
        {
            control.Margin = new Thickness(0, 0, 12, 4);
            actions.Children.Add(control);
        }
        _direction.SelectionChanged += (_, _) =>
        {
            _deleteExtra.IsEnabled = _direction.SelectedIndex > 0;
            if (!_deleteExtra.IsEnabled)
            {
                _deleteExtra.IsChecked = false;
            }
            Propose();
        };
        _deleteExtra.IsCheckedChanged += (_, _) => Propose();
        _showEqual.IsCheckedChanged += (_, _) => ShowRows();
        _compare.Click += (_, _) => Compare();
        _sync.Click += async (_, _) => await Synchronize();
        // Cmd+Return (Ctrl+Enter): Return belongs to the list, where it shows the row in the panels (Bifora 428d07b).
        ToolTip.SetTip(_sync, OperatingSystem.IsMacOS()
            ? L("Sincronizza le cartelle, dopo una conferma (⌘↩)")
            : L("Sincronizza le cartelle, dopo una conferma (⌘↩)").Replace("⌘↩", "Ctrl+Enter", StringComparison.Ordinal));
        KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers == SyncModifier && _sync.IsEnabled)
            {
                e.Handled = true;
                await Synchronize();
            }
        };

        _rows.KeyDown += OnRowKey;
        _rows.DoubleTapped += (_, _) => ShowInPanels();

        var top = new StackPanel { Children = { folders, options, actions } };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(_status);
        root.Children.Add(new Border { Child = _rows, Margin = new Thickness(12, 0) });
        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (_running is not null || _comparison is not null)
                {
                    _running?.Cancel();
                    _comparison?.Cancel();
                }
                else
                {
                    Close();
                }
                e.Handled = true;
            }
        };
        Closing += (_, e) =>
        {
            // Never in the middle of copying and deleting.
            if (_running is not null)
            {
                e.Cancel = true;
                _dialogs.Beep();
            }
        };
        Opened += (_, _) => Compare();
    }

    private ComparisonOptions Options() => new()
    {
        IncludeSubfolders = _subfolders.IsChecked == true,
        ByContent = _content.IsChecked == true,
        IgnoreDates = _ignoreDates.IsChecked == true,
        IgnoreHourShift = _hourShift.IsChecked == true,
        IncludeHidden = _hidden.IsChecked == true,
        Pattern = _pattern.Text ?? "",
    };

    private void Compare()
    {
        _comparison?.Cancel();
        var left = Paths.ExpandTilde((_left.Text ?? "").Trim());
        var right = Paths.ExpandTilde((_right.Text ?? "").Trim());
        foreach (var folder in new[] { left, right })
        {
            if (!Directory.Exists(folder))
            {
                _status.Text = Archive.Locate(folder) is not null ? L("Si possono sincronizzare solo cartelle, non archivi.") : L("La cartella «%@» non esiste.", folder);
                _entries = [];
                ShowRows();
                return;
            }
        }
        if (Paths.Same(left, right))
        {
            _status.Text = L("A sinistra e a destra c'è la stessa cartella.");
            _entries = [];
            ShowRows();
            return;
        }
        var comparison = new DirectoryComparison(left, right, Options());
        _comparison = comparison;
        _status.Text = L("Confronto in corso…");
        _sync.IsEnabled = false;
        var lastFolder = 0L;
        comparison.OnFolder = folder =>
        {
            var now = Environment.TickCount64;
            if (now - lastFolder > 150)
            {
                lastFolder = now;
                Dispatcher.UIThread.Post(() =>
                {
                    if (_comparison == comparison)
                    {
                        _status.Text = L("Confronto in corso… %@", folder);
                    }
                });
            }
        };
        _ = Task.Run(comparison.Run).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (_comparison != comparison)
            {
                return;
            }
            _comparison = null;
            if (!t.IsCompletedSuccessfully)
            {
                _status.Text = L("Confronto interrotto");
                return;
            }
            _entries = t.Result;
            Propose();
        }), TaskScheduler.Default);
    }

    private SyncDirection Direction => (SyncDirection)Math.Max(0, _direction.SelectedIndex);

    /// <summary>Every row gets the action the direction proposes.</summary>
    private void Propose()
    {
        _actions = _entries.Select(e => e.ProposedAction(Direction, _deleteExtra.IsChecked == true)).ToArray();
        ShowRows();
    }

    private static string Arrow(SyncAction action) => action switch
    {
        SyncAction.CopyToRight => "→",
        SyncAction.CopyToLeft => "←",
        SyncAction.DeleteLeft => "✕ ←",
        SyncAction.DeleteRight => "→ ✕",
        _ => "",
    };

    private static string StateMark(ComparisonState state) => state switch
    {
        ComparisonState.Equal => "=",
        ComparisonState.Different or ComparisonState.KindMismatch => "≠",
        ComparisonState.Unreadable => "!",
        _ => "",
    };

    private void ShowRows()
    {
        var formatter = _workspace.Formatter;
        var rows = new List<Control>();
        for (var i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            if (entry.State == ComparisonState.Equal && _showEqual.IsChecked != true)
            {
                continue;
            }
            var depth = entry.Path.Count(c => c == '/');
            string Side(ComparedItem? item) => item is null ? "" : item.Kind == ComparedItem.Kinds.Directory ? "<DIR>"
                : formatter.ColumnSize(item.Size) + "   " + (item.Modified is { } date ? formatter.Date(date.ToLocalTime()) : "");
            var action = _actions[i];
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,2*,70,2*"), Tag = i };
            Control Cell(int column, string text, IBrush? brush = null, bool strike = false)
            {
                var block = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0), Foreground = brush };
                if (strike)
                {
                    block.TextDecorations = TextDecorations.Strikethrough;
                }
                Grid.SetColumn(block, column);
                return block;
            }
            var name = new string(' ', depth * 3) + entry.Name + (entry.IsDirectory ? Path.DirectorySeparatorChar.ToString() : "");
            grid.Children.Add(Cell(0, name));
            grid.Children.Add(Cell(1, Side(entry.Left), strike: action == SyncAction.DeleteLeft));
            var middle = Cell(2, Arrow(action) is { Length: > 0 } arrow ? arrow : StateMark(entry.State), action is SyncAction.DeleteLeft or SyncAction.DeleteRight ? Brushes.Firebrick : null);
            ((TextBlock)middle).TextAlignment = TextAlignment.Center;
            ((TextBlock)middle).FontWeight = FontWeight.SemiBold;
            middle.PointerPressed += (_, e) =>
            {
                // A click cycles through the copies and nothing.
                SetAction((int)grid.Tag!, action switch
                {
                    SyncAction.CopyToRight => SyncAction.CopyToLeft,
                    SyncAction.CopyToLeft => SyncAction.None,
                    _ => SyncAction.CopyToRight,
                });
                e.Handled = true;
            };
            grid.Children.Add(middle);
            grid.Children.Add(Cell(3, Side(entry.Right), strike: action == SyncAction.DeleteRight));
            grid.ContextMenu = RowMenu(i);
            rows.Add(grid);
        }
        var selected = (_rows.SelectedItem as Control)?.Tag;
        _rows.ItemsSource = rows;
        if (selected is int index)
        {
            _rows.SelectedItem = rows.FirstOrDefault(r => r.Tag is int t && t == index);
        }
        UpdateStatus();
    }

    private ContextMenu RowMenu(int index)
    {
        var entry = _entries[index];
        MenuItem Item(string title, SyncAction action) => PaneView.Item(title, () => SetAction(index, action), entry.Allows(action));
        return new ContextMenu
        {
            ItemsSource = new List<Control>
            {
                Item(L("Copia a destra →"), SyncAction.CopyToRight),
                Item(L("Copia a sinistra ←"), SyncAction.CopyToLeft),
                Item(L("Nessuna azione"), SyncAction.None),
                Item(L("Sposta nel Cestino a sinistra"), SyncAction.DeleteLeft),
                Item(L("Sposta nel Cestino a destra"), SyncAction.DeleteRight),
                new Separator(),
                PaneView.Item(L("Azione proposta"), () => SetAction(index, entry.ProposedAction(Direction, _deleteExtra.IsChecked == true))),
                PaneView.Item(L("Mostra nei pannelli"), ShowInPanels),
            },
        };
    }

    /// <summary>Changes the action of a row; a folder passes it to what it holds.</summary>
    private void SetAction(int index, SyncAction action)
    {
        if (!_entries[index].Allows(action))
        {
            _dialogs.Beep();
            return;
        }
        var end = _entries[index].IsDirectory ? SyncPlan.SubtreeEnd(index, _entries) : index + 1;
        for (var i = index; i < end; i++)
        {
            _actions[i] = _entries[i].Allows(action) ? action : SyncAction.None;
        }
        ShowRows();
    }

    private void OnRowKey(object? sender, KeyEventArgs e)
    {
        if ((_rows.SelectedItem as Control)?.Tag is not int index)
        {
            return;
        }
        SyncAction? action = e.Key switch
        {
            Key.Right => SyncAction.CopyToRight,
            Key.Left => SyncAction.CopyToLeft,
            Key.OemPlus when e.KeyModifiers == KeyModifiers.None => SyncAction.None,
            Key.Space => _entries[index].ProposedAction(Direction, _deleteExtra.IsChecked == true),
            _ => null,
        };
        if (action is { } chosen)
        {
            SetAction(index, chosen);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            ShowInPanels();
            e.Handled = true;
        }
    }

    /// <summary>The modifier of Synchronize's key: Command on macOS, Control elsewhere.</summary>
    internal static KeyModifiers SyncModifier => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    private SyncPlan Plan() => new(_entries, _actions, (_left.Text ?? "").Trim(), (_right.Text ?? "").Trim());

    private void UpdateStatus()
    {
        if (_comparison is not null || _running is not null)
        {
            return;
        }
        var plan = Plan();
        var formatter = _workspace.Formatter;
        if (plan.IsEmpty)
        {
            _status.Text = _entries.Count == 0 ? "" : L("Niente da sincronizzare");
            _sync.IsEnabled = false;
            return;
        }
        var parts = new List<string>();
        if (plan.FilesToRight > 0)
        {
            parts.Add(L("Da copiare a destra: %d file (%@)", plan.FilesToRight, formatter.Size(plan.BytesToRight)));
        }
        if (plan.FilesToLeft > 0)
        {
            parts.Add(L("Da copiare a sinistra: %d file (%@)", plan.FilesToLeft, formatter.Size(plan.BytesToLeft)));
        }
        if (plan.DeletionsLeft + plan.DeletionsRight > 0)
        {
            parts.Add(L("Da spostare nel Cestino: %d a sinistra, %d a destra", plan.DeletionsLeft, plan.DeletionsRight));
        }
        if (parts.Count == 0)
        {
            parts.Add(L("Solo cartelle da creare"));
        }
        _status.Text = string.Join("  ·  ", parts);
        _sync.IsEnabled = true;
    }

    private async Task Synchronize()
    {
        var plan = Plan();
        if (plan.IsEmpty || _running is not null)
        {
            return;
        }
        var left = Paths.LastComponent((_left.Text ?? "").Trim());
        var right = Paths.LastComponent((_right.Text ?? "").Trim());
        if (!await _dialogs.Confirm(L("Sincronizzare «%1$@» e «%2$@»?", left, right), _status.Text + "\n\n" + L("I file già presenti dove vengono copiati sono sostituiti."), L("Sincronizza")))
        {
            return;
        }
        var operation = new SyncOperation(plan) { MoveToTrash = _workspace.Platform.MoveToTrash };
        var progress = _dialogs.BeginProgress(L("Sincronizzazione in corso…"), operation.Cancel);
        operation.OnProgress = p => Dispatcher.UIThread.Post(() => progress.Update(p));
        operation.OnError = (path, error) => Ask(() => _dialogs.AskError(Path.GetFileName(path), error.Message));
        operation.OnTrashFailed = (path, error) => Ask(() => _dialogs.AskTrashFailed(Path.GetFileName(path), error.Message));
        _running = operation;
        _sync.IsEnabled = false;
        FileOperation.Summary summary;
        try
        {
            summary = await Task.Run(operation.Run);
        }
        finally
        {
            progress.Close();
            _running = null;
        }
        if (summary.Cancelled)
        {
            _status.Text = L("Sincronizzazione interrotta");
        }
        else if (summary.Failures.Count > 0)
        {
            await _dialogs.ShowError(L("Alcuni file non sono stati sincronizzati") + "\n\n" + string.Join('\n', summary.Failures.Take(8).Select(f => $"{Path.GetFileName(f.Path)}: {f.Message}")));
        }
        _workspace.Left.Refresh();
        _workspace.Right.Refresh();
        Compare();
    }

    private static T Ask<T>(Func<Task<T>> question)
    {
        var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                answer.SetResult(await question());
            }
            catch (Exception e)
            {
                answer.SetException(e);
            }
        });
        return answer.Task.GetAwaiter().GetResult();
    }

    /// <summary>Both panels open the folders of the row, the cursor on the file where it exists.</summary>
    private void ShowInPanels()
    {
        if ((_rows.SelectedItem as Control)?.Tag is not int index)
        {
            return;
        }
        var entry = _entries[index];
        var relative = entry.Path.Replace('/', Path.DirectorySeparatorChar);
        var folder = Path.GetDirectoryName(relative) ?? "";
        _workspace.Left.Navigate(Path.Combine((_left.Text ?? "").Trim(), folder), entry.Left is null ? null : entry.Name);
        _workspace.Right.Navigate(Path.Combine((_right.Text ?? "").Trim(), folder), entry.Right is null ? null : entry.Name);
        (Owner as Window)?.Activate();
    }
}
