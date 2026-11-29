using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// Tools → What Takes Space: the folder of the panel read once, then shown
/// a level at a time, largest first, down into any folder.
/// </summary>
/// <remarks>As Bifora's <c>DiskUsageWindowController</c> in <c>SpaceWindows.swift</c>.</remarks>
public sealed class DiskUsageWindow : Window
{
    private readonly DiskUsageSession _session;
    private readonly Workspace _workspace;
    private readonly ListBox _rows = new() { SelectionMode = SelectionMode.Single };
    private readonly TextBlock _path = new() { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.LeadingCharacterEllipsis };
    private readonly Button _up = new() { Content = "▲" };
    private readonly TextBlock _status = new();
    private readonly Button _reveal;
    private readonly Button _trash;
    private bool _showing;

    public DiskUsageWindow(Workspace workspace, DiskUsageSession session)
    {
        _workspace = workspace;
        _session = session;
        session.Dialogs = new Dialogs(this);
        Title = session.Title;
        Width = 720;
        Height = 520;
        MinWidth = 480;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        ToolTip.SetTip(_up, L("Cartella superiore (⌫)"));
        _up.Click += (_, _) => GoUp();
        var top = new DockPanel { Margin = new Thickness(14, 14, 14, 8) };
        DockPanel.SetDock(_up, Dock.Left);
        _up.Margin = new Thickness(0, 0, 8, 0);
        top.Children.Add(_up);
        top.Children.Add(_path);

        _reveal = ToolViews.Button(L("Mostra nel pannello"), Reveal, L("Porta il pannello attivo sull'elemento scelto"));
        _trash = ToolViews.Button(Commands.Info(CommandId.Trash).Title, () => _ = Trash(), L("Sposta nel Cestino l'elemento scelto"));
        _rows.SelectionChanged += (_, _) =>
        {
            if (!_showing)
            {
                session.Selected = _rows.SelectedIndex;
                UpdateButtons();
            }
        };
        _rows.DoubleTapped += (_, _) => session.Open();
        _rows.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                session.Open();
                e.Handled = true;
            }
            else if (e.Key == Key.Back)
            {
                GoUp();
                e.Handled = true;
            }
        };
        Content = ToolViews.Layout(new StackPanel { Children = { top, ToolViews.Header("3*,110,2*", L("Nome"), L("Su disco"), L("Quota")) } },
            _rows, ToolViews.BottomLine(_status, _reveal, _trash));
        session.Changed += ShowEntries;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
        Closed += (_, _) =>
        {
            session.Changed -= ShowEntries;
            session.Stop();
        };
        ShowEntries();
    }

    public DiskUsageSession Session => _session;

    private void ShowEntries()
    {
        _showing = true;
        var formatter = _workspace.Formatter;
        _path.Text = Workspace.Abbreviate(_session.Folder);
        ToolTip.SetTip(_path, _session.Folder);
        _up.IsEnabled = _session.CanGoUp;
        var rows = new List<Control>();
        foreach (var entry in _session.Entries)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,110,2*") };
            ToolTip.SetTip(ToolViews.Cell(grid, 0, entry.IsDirectory ? entry.Name + Path.DirectorySeparatorChar : entry.Name), entry.Path);
            ToolViews.Cell(grid, 1, formatter.Size(entry.Size), right: true);
            var share = _session.Share(entry);
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = share, Margin = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(bar, formatter.DecimalNumber(share * 100, 1) + "%");
            Grid.SetColumn(bar, 2);
            grid.Children.Add(bar);
            rows.Add(grid);
        }
        _rows.ItemsSource = rows;
        _rows.SelectedIndex = _session.Selected;
        if (_session.Selected >= 0 && _session.Selected < rows.Count)
        {
            _rows.ScrollIntoView(_session.Selected);
        }
        _status.Text = _session.Status;
        _status.Foreground = ToolViews.Dimmed;
        _showing = false;
        UpdateButtons();
        if (_session.Tree is not null && IsActive)
        {
            _rows.Focus();
        }
    }

    private void UpdateButtons()
    {
        var chosen = _session.Selected >= 0 && _session.Selected < _session.Entries.Count;
        _reveal.IsEnabled = chosen;
        _trash.IsEnabled = chosen;
    }

    private void GoUp()
    {
        if (!_session.GoUp())
        {
            Trifora.Platform.CurrentPlatform.Instance.Beep();
        }
    }

    private void Reveal()
    {
        _session.Reveal();
        (Owner as Window)?.Activate();
    }

    private async Task Trash() => await _session.Trash();
}

/// <summary>
/// Tools → Clean Up Build Folders: the folders that build tools and package
/// managers make again by themselves, under the folder of the panel (and
/// Xcode's DerivedData on macOS, if asked), to move to the Trash.
/// </summary>
/// <remarks>
/// As Bifora's <c>CleanupWindowController</c> in <c>SpaceWindows.swift</c>,
/// with its check for files kept by Git.
/// </remarks>
public sealed class CleanupWindow : Window
{
    private readonly CleanupSession _session;
    private readonly Workspace _workspace;
    private readonly ListBox _rows = new() { SelectionMode = SelectionMode.Single };
    private readonly CheckBox _derivedData = new() { Content = L("Anche la DerivedData di Xcode") };
    private readonly TextBlock _status = new();
    private readonly Button _reveal;
    private readonly Button _trash;
    private const string Columns = "28,3*,110,130,90,150";

    public CleanupWindow(Workspace workspace, CleanupSession session)
    {
        _workspace = workspace;
        _session = session;
        session.Dialogs = new Dialogs(this);
        Title = session.Title;
        Width = 880;
        Height = 480;
        MinWidth = 560;
        MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var note = new TextBlock
        {
            Text = L("Cartelle che gli strumenti rifanno da soli: node_modules accanto a package.json, .build accanto a Package.swift, target accanto a Cargo.toml o pom.xml, bin e obj accanto a un progetto .NET, e altre. Vanno nel Cestino."),
            TextWrapping = TextWrapping.Wrap,
            Foreground = ToolViews.Dimmed,
            FontSize = 12,
        };
        _derivedData.IsVisible = CleanupSession.OffersDerivedData;
        _derivedData.IsChecked = session.IncludeDerivedData;
        ToolTip.SetTip(_derivedData, L("Le cartelle di ~/Library/Developer/Xcode/DerivedData, una per progetto"));
        _derivedData.IsCheckedChanged += (_, _) => session.IncludeDerivedData = _derivedData.IsChecked == true;
        var top = new StackPanel { Spacing = 6, Margin = new Thickness(14, 14, 14, 8), Children = { note, _derivedData } };

        _reveal = ToolViews.Button(L("Mostra nel pannello"), Reveal, L("Porta il pannello attivo sulla cartella scelta"));
        _trash = ToolViews.Button(Commands.Info(CommandId.Trash).Title, () => _ = session.Trash(), L("Sposta nel Cestino le cartelle spuntate"));
        _rows.SelectionChanged += (_, _) => _reveal.IsEnabled = _rows.SelectedIndex >= 0;
        _rows.DoubleTapped += (_, _) => Reveal();
        _rows.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Reveal();
                e.Handled = true;
            }
        };
        var header = ToolViews.Header(Columns, "", L("Progetto"), L("Cartella"), L("Strumento"), L("Su disco"), L("Modificata"));
        Content = ToolViews.Layout(new StackPanel { Children = { top, header } }, _rows, ToolViews.BottomLine(_status, _reveal, _trash));
        session.Changed += ShowRows;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
        Closed += (_, _) =>
        {
            session.Changed -= ShowRows;
            session.Stop();
        };
        ShowRows();
    }

    public CleanupSession Session => _session;

    private void ShowRows()
    {
        var formatter = _workspace.Formatter;
        var selected = (_rows.SelectedItem as Control)?.Tag;
        var rows = new List<Control>();
        foreach (var row in _session.Rows)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Tag = row };
            var box = new CheckBox { IsChecked = row.Chosen, MinWidth = 0, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            if (row.Tracked)
            {
                box.IsEnabled = false;
                ToolTip.SetTip(box, L("Git tiene dei file in questa cartella: non è solo una cartella di build"));
            }
            box.IsCheckedChanged += (_, _) =>
            {
                row.Chosen = box.IsChecked == true;
                ShowStatus();
            };
            grid.Children.Add(box);
            var project = ToolViews.Cell(grid, 1, _session.ProjectName(row));
            project.TextTrimming = TextTrimming.LeadingCharacterEllipsis;
            ToolTip.SetTip(project, row.Folder.Path);
            ToolViews.Cell(grid, 2, Path.GetFileName(row.Folder.Path));
            ToolViews.Cell(grid, 3, row.Folder.Tool);
            ToolViews.Cell(grid, 4, row.Size is { } size ? formatter.Size(size) : "…", right: true);
            ToolViews.Cell(grid, 5, row.Modified is { } date ? formatter.Date(date) : "").Foreground = ToolViews.Dimmed;
            rows.Add(grid);
        }
        _rows.ItemsSource = rows;
        if (selected is not null)
        {
            _rows.SelectedItem = rows.FirstOrDefault(r => ReferenceEquals(r.Tag, selected));
        }
        _reveal.IsEnabled = _rows.SelectedIndex >= 0;
        ShowStatus();
    }

    private void ShowStatus()
    {
        _status.Text = _session.Status;
        _status.Foreground = ToolViews.Dimmed;
        _trash.IsEnabled = _session.CanTrash;
    }

    private void Reveal()
    {
        if ((_rows.SelectedItem as Control)?.Tag is CleanupRow row)
        {
            _session.Reveal(row);
            (Owner as Window)?.Activate();
        }
    }
}
