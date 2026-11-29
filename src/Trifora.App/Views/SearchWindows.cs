using System.Globalization;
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

/// <summary>
/// Tools → Find Files: by name or pattern, contained text, size and date,
/// in a folder and its subfolders. Results arrive while it searches; one can
/// be gone to, or they all become the list of the active panel.
/// </summary>
/// <remarks>As Bifora's <c>SearchWindow.swift</c>, without Spotlight.</remarks>
public sealed class FindFilesWindow : Window
{
    private readonly Workspace _workspace;
    private readonly TextBox _folder = new();
    private readonly TextBox _name = new() { PlaceholderText = L("Nome o modello, per esempio *.txt; relazione*") };
    private readonly TextBox _text = new() { PlaceholderText = L("Facoltativo: testo che il file deve contenere") };
    private readonly CheckBox _subfolders = new() { Content = L("Sottocartelle"), IsChecked = true };
    private readonly CheckBox _hidden = new() { Content = L("File nascosti") };
    private readonly CheckBox _case = new() { Content = L("Distingui maiuscole e minuscole") };
    private readonly ComboBox _sizeKind = new() { ItemsSource = new[] { L("Qualsiasi dimensione"), L("Almeno"), L("Al massimo") }, SelectedIndex = 0 };
    private readonly TextBox _sizeValue = new() { Width = 90, IsEnabled = false };
    private readonly ComboBox _sizeUnit = new() { ItemsSource = new[] { L("byte"), "KB", "MB", "GB" }, SelectedIndex = 1, IsEnabled = false };
    private readonly ComboBox _dateKind = new()
    {
        ItemsSource = new[] { L("Qualsiasi data"), L("Oggi"), L("Ultimi 7 giorni"), L("Ultimi 30 giorni"), L("Ultimo anno"), L("Tra due date") },
        SelectedIndex = 0,
    };
    private readonly CalendarDatePicker _from = new() { IsVisible = false };
    private readonly CalendarDatePicker _to = new() { IsVisible = false };
    private readonly Button _start = new() { Content = L("Avvia ricerca"), IsDefault = true };
    private readonly ListBox _results = new();
    private readonly TextBlock _status = new() { Margin = new Thickness(0, 4), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly List<FileItem> _found = [];
    private FileSearch? _search;
    private string _root = "";
    private (string Key, bool Descending) _sort = ("name", false);

    public FindFilesWindow(Workspace workspace)
    {
        _workspace = workspace;
        Title = L("Cerca file");
        Width = 820;
        Height = 620;
        MinWidth = 600;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _folder.Text = workspace.Active.InArchive || workspace.Active.InResults ? Paths.Home : workspace.Active.Directory;

        _sizeKind.SelectionChanged += (_, _) => _sizeValue.IsEnabled = _sizeUnit.IsEnabled = _sizeKind.SelectedIndex > 0;
        _dateKind.SelectionChanged += (_, _) => _from.IsVisible = _to.IsVisible = _dateKind.SelectedIndex == 5;
        _start.Click += (_, _) => StartOrStop();

        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto"), Margin = new Thickness(12) };
        void Row(int row, string label, Control control)
        {
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
            Grid.SetRow(text, row);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            control.Margin = new Thickness(0, 3);
            form.Children.Add(text);
            form.Children.Add(control);
        }
        Row(0, L("In:"), _folder);
        Row(1, L("Cerca:"), _name);
        Row(2, L("Testo contenuto:"), _text);
        Row(3, "", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { _subfolders, _hidden, _case } });
        Row(4, L("Dimensione:"), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _sizeKind, _sizeValue, _sizeUnit } });
        Row(5, L("Modificato:"), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _dateKind, _from, _to } });

        Button Make(string text, Action action)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => action();
            return button;
        }
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(12, 0, 12, 6),
            Children = { _start, Make(L("Vai al file"), GoToSelected), Make(L("Mostra nel pannello"), ShowInPanel), Make(L("Copia percorso"), CopyPath) },
        };
        var headers = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*,90,140"), Margin = new Thickness(16, 0, 16, 2) };
        void Header(int column, string title, string key)
        {
            var button = new Button { Content = title, Padding = new Thickness(4, 1), Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch };
            button.Click += (_, _) =>
            {
                _sort = (key, _sort.Key == key && !_sort.Descending);
                ShowResults();
            };
            Grid.SetColumn(button, column);
            headers.Children.Add(button);
        }
        Header(0, L("Nome"), "name");
        Header(1, L("Cartella"), "folder");
        Header(2, L("Dimensione"), "size");
        Header(3, L("Data"), "date");
        _results.DoubleTapped += (_, _) => GoToSelected();
        _results.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                GoToSelected();
                e.Handled = true;
            }
        };

        var top = new StackPanel { Children = { form, buttons, headers } };
        var root = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(top, Dock.Top);
        var statusHolder = new Border { Child = _status, Margin = new Thickness(12, 0) };
        DockPanel.SetDock(statusHolder, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(statusHolder);
        root.Children.Add(new Border { Child = _results, Margin = new Thickness(12, 0) });
        Content = root;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (_search is not null)
                {
                    _search.Cancel();
                }
                else
                {
                    Close();
                }
                e.Handled = true;
            }
        };
        Opened += (_, _) => _name.Focus();
        Closed += (_, _) => _search?.Cancel();
    }

    /// <summary>The criteria from the form, or the reason they cannot be used.</summary>
    internal (SearchCriteria? Criteria, string? Error) Criteria()
    {
        var folder = Paths.ExpandTilde((_folder.Text ?? "").Trim());
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            return (null, L("La cartella «%@» non esiste.", folder));
        }
        long? minimum = null, maximum = null;
        if (_sizeKind.SelectedIndex > 0)
        {
            // "1,5" and "1.5" both: the comma is the decimal separator in half the world.
            var typed = (_sizeValue.Text ?? "").Trim().Replace(',', '.');
            if (!double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < 0)
            {
                return (null, L("Indica una dimensione valida."));
            }
            var bytes = (long)Math.Round(value * Math.Pow(1000, _sizeUnit.SelectedIndex));
            if (_sizeKind.SelectedIndex == 1)
            {
                minimum = bytes;
            }
            else
            {
                maximum = bytes;
            }
        }
        DateTime? from = null, to = null;
        var today = DateTime.Today;
        switch (_dateKind.SelectedIndex)
        {
            case 1:
                from = today;
                break;
            case 2:
                from = today.AddDays(-6);
                break;
            case 3:
                from = today.AddDays(-29);
                break;
            case 4:
                from = today.AddYears(-1);
                break;
            case 5:
                from = _from.SelectedDate?.Date;
                to = _to.SelectedDate?.Date.AddDays(1).AddTicks(-1);
                break;
        }
        return (new SearchCriteria(Paths.Standardize(folder))
        {
            Name = _name.Text?.Trim() ?? "",
            Text = _text.Text ?? "",
            CaseSensitive = _case.IsChecked == true,
            IncludeSubfolders = _subfolders.IsChecked == true,
            IncludeHidden = _hidden.IsChecked == true,
            MinimumSize = minimum,
            MaximumSize = maximum,
            ModifiedFrom = from,
            ModifiedTo = to,
        }, null);
    }

    private void StartOrStop()
    {
        if (_search is not null)
        {
            _search.Cancel();
            return;
        }
        var (criteria, error) = Criteria();
        if (criteria is null)
        {
            _status.Text = error;
            _status.Foreground = Brushes.Firebrick;
            return;
        }
        _status.ClearValue(TextBlock.ForegroundProperty);
        _root = criteria.Directory;
        _found.Clear();
        ShowResults();
        var search = new FileSearch(criteria);
        _search = search;
        _start.Content = L("Interrompi");
        _status.Text = L("Ricerca in corso…");
        search.OnMatches = items => Dispatcher.UIThread.Post(() =>
        {
            _found.AddRange(items);
            ShowResults();
        });
        var lastFolder = 0L;
        search.OnDirectory = folder =>
        {
            var now = Environment.TickCount64;
            if (now - lastFolder > 150)
            {
                lastFolder = now;
                Dispatcher.UIThread.Post(() =>
                {
                    if (_search == search)
                    {
                        _status.Text = L("Ricerca in corso…") + "  " + folder;
                    }
                });
            }
        };
        _ = Task.Run(search.Run).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            _search = null;
            _start.Content = L("Avvia ricerca");
            var summary = t.IsCompletedSuccessfully ? t.Result : new FileSearch.Summary(_found.Count, true);
            _status.Text = summary.Truncated ? L("Mostrati i primi %d risultati: restringi la ricerca.", _found.Count)
                : summary.Cancelled ? L("%d trovati, ricerca interrotta", _found.Count)
                : L("%d trovati", _found.Count);
            ShowResults();
        }), TaskScheduler.Default);
    }

    private IEnumerable<FileItem> Sorted()
    {
        IEnumerable<FileItem> sorted = _sort.Key switch
        {
            "folder" => _found.OrderBy(i => Path.GetDirectoryName(i.Path), StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            "size" => _found.OrderBy(i => i.Size),
            "date" => _found.OrderBy(i => i.Modified),
            _ => _found.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        return _sort.Descending ? sorted.Reverse() : sorted;
    }

    private void ShowResults()
    {
        var selected = (_results.SelectedItem as Control)?.Tag as FileItem;
        var formatter = _workspace.Formatter;
        var rows = Sorted().Select(item =>
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*,90,140"), Tag = item };
            var folder = Path.GetRelativePath(_root, Path.GetDirectoryName(item.Path) ?? _root);
            Control Cell(int column, string text, bool right = false)
            {
                var block = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0), TextAlignment = right ? TextAlignment.Right : TextAlignment.Left };
                Grid.SetColumn(block, column);
                return block;
            }
            grid.Children.Add(Cell(0, item.IsDirectory ? item.Name + Path.DirectorySeparatorChar : item.Name));
            grid.Children.Add(Cell(1, folder == "." ? "" : folder));
            grid.Children.Add(Cell(2, item.IsDirectory ? "<DIR>" : formatter.ColumnSize(item.Size), right: true));
            grid.Children.Add(Cell(3, item.Modified is { } date ? formatter.Date(date) : ""));
            ToolTip.SetTip(grid, item.Path);
            return grid;
        }).ToList();
        _results.ItemsSource = rows;
        if (selected is not null)
        {
            _results.SelectedItem = rows.FirstOrDefault(r => ReferenceEquals(r.Tag, selected));
        }
    }

    private FileItem? Selected => (_results.SelectedItem as Control)?.Tag as FileItem;

    /// <summary>The active panel opens the folder of the result, with the cursor on it.</summary>
    private void GoToSelected()
    {
        if (Selected is not { } item || Path.GetDirectoryName(item.Path) is not { } folder)
        {
            return;
        }
        _workspace.Active.Navigate(folder, item.Name);
        (Owner as Window)?.Activate();
    }

    /// <summary>The results become the list of the active panel.</summary>
    private void ShowInPanel()
    {
        if (_found.Count == 0)
        {
            return;
        }
        _workspace.Active.ShowResults(_root, Sorted().Select(i => i.Path));
        (Owner as Window)?.Activate();
    }

    private void CopyPath()
    {
        if (Selected is { } item)
        {
            _workspace.ClipboardText = item.Path;
        }
    }
}

/// <summary>
/// Tools → Search in Files: a text or a regular expression, line by line in
/// the files of a folder, results grouped by file with lines around.
/// </summary>
/// <remarks>As Bifora's <c>CodeSearchWindow.swift</c>.</remarks>
public sealed class SearchInFilesWindow : Window
{
    private readonly Workspace _workspace;
    private readonly TextBox _folder = new();
    private readonly TextBox _query = new() { PlaceholderText = L("Testo o espressione regolare") };
    private readonly TextBox _files = new() { PlaceholderText = L("Tutti i file; per esempio *.swift; *.cs") };
    private readonly CheckBox _regex = new() { Content = L("Espressione regolare") };
    private readonly CheckBox _case = new() { Content = L("Maiuscole e minuscole distinte") };
    private readonly CheckBox _word = new() { Content = L("Parola intera") };
    private readonly CheckBox _skip = new() { Content = L("Salta i file che git ignora (fuori da un repository: nascosti, dipendenze, build)"), IsChecked = true };
    private readonly NumericUpDown _around = new() { Minimum = 0, Maximum = 5, Value = 1, Increment = 1, FormatString = "0", Width = 110 };
    private readonly Button _start = new() { Content = L("Cerca"), IsDefault = true };
    private readonly ListBox _results = new();
    private readonly TextBlock _status = new() { Margin = new Thickness(12, 4), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly List<TextMatch> _matches = [];
    private TextSearch? _search;
    private int _filesWithMatches;

    public SearchInFilesWindow(Workspace workspace)
    {
        _workspace = workspace;
        Title = L("Cerca nel testo");
        Width = 900;
        Height = 650;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _folder.Text = workspace.Active.InArchive || workspace.Active.InResults ? Paths.Home : workspace.Active.Directory;
        _start.Click += (_, _) => StartOrStop();

        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"), Margin = new Thickness(12) };
        void Row(int row, string label, Control control)
        {
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
            Grid.SetRow(text, row);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            control.Margin = new Thickness(0, 3);
            form.Children.Add(text);
            form.Children.Add(control);
        }
        Row(0, L("Cartella:"), _folder);
        Row(1, L("Cerca:"), _query);
        Row(2, L("Nei file:"), _files);
        var around = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { new TextBlock { Text = L("Righe intorno: %@", ""), VerticalAlignment = VerticalAlignment.Center }, _around } };
        Row(3, "", new WrapPanel { Children = { _regex, _case, _word, around, _skip } });
        foreach (var child in ((WrapPanel)form.Children[^1]).Children)
        {
            child.Margin = new Thickness(0, 0, 16, 4);
        }

        Button Make(string text, Action action)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => action();
            return button;
        }
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(12, 0, 12, 6),
            Children = { _start, Make(L("Visualizza (F3)"), ViewSelected), Make(L("Apri nell'editor (↩)"), EditSelected), Make(L("Mostra nel pannello"), ShowInPanel), Make(L("Copia percorso e riga"), CopyPathAndLine) },
        };
        _results.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                EditSelected();
                e.Handled = true;
            }
            else if (e.Key == Key.F3)
            {
                ViewSelected();
                e.Handled = true;
            }
        };
        _results.DoubleTapped += (_, _) => ViewSelected();

        var top = new StackPanel { Children = { form, buttons } };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(_status);
        root.Children.Add(new Border { Child = _results, Margin = new Thickness(12, 0) });
        Content = root;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (_search is not null)
                {
                    _search.Cancel();
                }
                else
                {
                    Close();
                }
                e.Handled = true;
            }
        };
        Opened += (_, _) => _query.Focus();
        Closed += (_, _) => _search?.Cancel();
    }

    /// <summary>Opens the viewer at a line; set by the window once the viewer exists.</summary>
    public static Action<Window, string, int>? Viewer { get; set; }

    private void StartOrStop()
    {
        if (_search is not null)
        {
            _search.Cancel();
            return;
        }
        var folder = Paths.ExpandTilde((_folder.Text ?? "").Trim());
        if (!Directory.Exists(folder) || (_query.Text ?? "").Length == 0)
        {
            _status.Text = Directory.Exists(folder) ? "" : L("La cartella «%@» non esiste.", folder);
            _status.Foreground = Brushes.Firebrick;
            return;
        }
        _status.ClearValue(TextBlock.ForegroundProperty);
        var query = new TextSearchQuery(_query.Text ?? "")
        {
            IsRegularExpression = _regex.IsChecked == true,
            MatchesCase = _case.IsChecked == true,
            WholeWord = _word.IsChecked == true,
            Files = _files.Text ?? "",
            ContextLines = (int)(_around.Value ?? 0),
            SkipsIgnored = _skip.IsChecked == true,
        };
        var search = new TextSearch(folder, query) { ListRepositoryFiles = Git.RepositoryFiles };
        _search = search;
        _matches.Clear();
        _filesWithMatches = 0;
        _results.ItemsSource = new List<Control>();
        _start.Content = L("Ferma");
        _status.Text = L("Ricerca…");
        search.OnMatches = found => Dispatcher.UIThread.Post(() =>
        {
            _matches.AddRange(found);
            _filesWithMatches++;
            AddRows(found);
        });
        _ = Task.Run(search.Run).ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            _search = null;
            _start.Content = L("Cerca");
            if (!t.IsCompletedSuccessfully)
            {
                return;
            }
            var summary = t.Result;
            if (summary.Error is { } error)
            {
                _status.Text = L("Espressione regolare non valida: %@", error);
                _status.Foreground = Brushes.Firebrick;
                return;
            }
            var formatter = _workspace.Formatter;
            var text = L("Righe trovate: %@ in %@ file; file letti: %@",
                formatter.Number(summary.Matches), formatter.Number(summary.FilesWithMatches), formatter.Number(summary.Files));
            if (summary.Truncated)
            {
                text += " — " + L("ferma alle prime %@", formatter.Number(TextSearch.MatchLimit));
            }
            else if (summary.Cancelled)
            {
                text += " — " + L("interrotta");
            }
            _status.Text = text;
        }), TaskScheduler.Default);
    }

    /// <summary>The matches of one file: its path with the count, then each line with the word picked out and the lines around in grey.</summary>
    private void AddRows(IReadOnlyList<TextMatch> found)
    {
        if (found.Count == 0)
        {
            return;
        }
        var rows = ((IEnumerable<Control>?)_results.ItemsSource ?? []).ToList();
        rows.Add(new TextBlock { Text = $"{found[0].Path}  ({found.Count})", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 2), IsHitTestVisible = false });
        var mono = new FontFamily(MainWindow.DefaultMonospace());
        foreach (var match in found)
        {
            var block = new SelectableTextBlock { FontFamily = mono, FontSize = 12, Tag = match, TextWrapping = TextWrapping.NoWrap };
            var inlines = new InlineCollection();
            var grey = Brushes.Gray;
            for (var i = 0; i < match.Before.Count; i++)
            {
                inlines.Add(new Run($"{match.Line - match.Before.Count + i,6}  {match.Before[i]}\n") { Foreground = grey });
            }
            var (offset, length) = match.Range.GetOffsetAndLength(match.Text.Length);
            inlines.Add(new Run($"{match.Line,6}  "));
            inlines.Add(new Run(match.Text[..offset]));
            inlines.Add(new Run(match.Text.Substring(offset, length)) { Background = Brushes.Gold, Foreground = Brushes.Black, FontWeight = FontWeight.SemiBold });
            inlines.Add(new Run(match.Text[(offset + length)..]));
            for (var i = 0; i < match.After.Count; i++)
            {
                inlines.Add(new Run($"\n{match.Line + 1 + i,6}  {match.After[i]}") { Foreground = grey });
            }
            block.Inlines = inlines;
            rows.Add(block);
        }
        _results.ItemsSource = rows;
    }

    private TextMatch? Selected => (_results.SelectedItem as Control)?.Tag as TextMatch;

    private void ViewSelected()
    {
        if (Selected is { } match)
        {
            Viewer?.Invoke(this, match.File, match.Line);
        }
    }

    private void EditSelected()
    {
        if (Selected is { } match)
        {
            _workspace.OpenInEditor([match.File], match.Line);
        }
    }

    private void ShowInPanel()
    {
        if (Selected is { } match && Path.GetDirectoryName(match.File) is { } folder)
        {
            _workspace.Active.Navigate(folder, Path.GetFileName(match.File));
            (Owner as Window)?.Activate();
        }
    }

    private void CopyPathAndLine()
    {
        if (Selected is { } match)
        {
            _workspace.ClipboardText = $"{match.File}:{match.Line}";
        }
    }
}
