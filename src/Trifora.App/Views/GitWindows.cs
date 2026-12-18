using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>The lists of the Git menu as menus: managed (Windows, Linux, right click) and native (the macOS menu bar).</summary>
internal static class GitMenus
{
    public static List<Control> Managed(IReadOnlyList<GitMenuItem> items)
    {
        var list = new List<Control>();
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                list.Add(new Separator());
                continue;
            }
            var menu = new MenuItem { Header = item.Title, IsEnabled = item.Action is not null || item.Children is not null };
            if (item.IsChecked)
            {
                menu.ToggleType = MenuItemToggleType.CheckBox;
                menu.IsChecked = true;
            }
            if (item.ToolTip is { } tip)
            {
                ToolTip.SetTip(menu, tip);
            }
            if (item.Children is { } children)
            {
                menu.ItemsSource = Managed(children);
            }
            else if (item.Action is { } action)
            {
                menu.Click += (_, _) => _ = action();
            }
            list.Add(menu);
        }
        return list;
    }

    public static void Fill(NativeMenu menu, IReadOnlyList<GitMenuItem> items)
    {
        menu.Items.Clear();
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                menu.Items.Add(new NativeMenuItemSeparator());
                continue;
            }
            var native = new NativeMenuItem(item.Title) { IsEnabled = item.Action is not null || item.Children is not null, ToolTip = item.ToolTip };
            if (item.IsChecked)
            {
                native.ToggleType = MenuItemToggleType.CheckBox;
                native.IsChecked = true;
            }
            if (item.Children is { } children)
            {
                native.Menu = new NativeMenu();
                Fill(native.Menu, children);
            }
            else if (item.Action is { } action)
            {
                native.Click += (_, _) => _ = action();
            }
            menu.Items.Add(native);
        }
    }

    /// <summary>A submenu of the menu bar filled when it opens.</summary>
    public static MenuItem ManagedList(Workspace workspace, GitListEntry entry)
    {
        var item = new MenuItem { Header = entry.Title, ItemsSource = new List<Control> { new MenuItem { Header = "…" } } };
        item.SubmenuOpened += (_, e) =>
        {
            if (ReferenceEquals(e.Source, item))
            {
                item.ItemsSource = Managed(workspace.GitMenu(entry.Kind));
            }
        };
        return item;
    }

    public static NativeMenuItem NativeList(Workspace workspace, GitListEntry entry)
    {
        var menu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem("…"));
        menu.NeedsUpdate += (_, _) => Fill(menu, workspace.GitMenu(entry.Kind));
        menu.Opening += (_, _) => Fill(menu, workspace.GitMenu(entry.Kind));
        return new NativeMenuItem(entry.Title) { Menu = menu };
    }

    /// <summary>The brush of a tone of the Git marks.</summary>
    public static IBrush Brush(Palette palette, GitTexts.Tone tone) => palette.Brush(tone switch
    {
        GitTexts.Tone.Staged => ThemeRole.GitStaged,
        GitTexts.Tone.Unstaged => ThemeRole.GitUnstaged,
        _ => ThemeRole.GitConflict,
    });

    /// <summary>A mark of the Git column as a line of coloured letters.</summary>
    public static TextBlock Badge(GitRowState? state, Palette palette)
    {
        var block = new TextBlock { FontFamily = new FontFamily(MainWindow.DefaultMonospace()), FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center };
        foreach (var (text, tone) in GitTexts.Badge(state))
        {
            block.Inlines!.Add(new Avalonia.Controls.Documents.Run(text) { Foreground = Brush(palette, tone) });
        }
        return block;
    }

    /// <summary>Esc closes a window.</summary>
    public static void ClosesOnEscape(Window window) => window.KeyDown += (_, e) =>
    {
        if (e.Key == Key.Escape)
        {
            window.Close();
            e.Handled = true;
        }
    };
}

/// <summary>Colours the lines of a patch: added green, removed red, headers dimmed.</summary>
internal sealed class DiffColorizer(IReadOnlyList<DiffLineKind> kinds) : DocumentColorizingTransformer
{
    protected override void ColorizeLine(DocumentLine line)
    {
        var index = line.LineNumber - 1;
        if (index >= kinds.Count || line.Length == 0)
        {
            return;
        }
        var palette = SourceStyle.Palette;
        IBrush? brush = kinds[index] switch
        {
            DiffLineKind.Added => palette.Brush(ThemeRole.SyntaxAdded),
            DiffLineKind.Removed => palette.Brush(ThemeRole.SyntaxRemoved),
            DiffLineKind.Hunk => palette.Brush(ThemeRole.SyntaxKeyword),
            DiffLineKind.Meta or DiffLineKind.Note => SourceStyle.Dimmed,
            _ => null,
        };
        var bold = kinds[index] is DiffLineKind.Title or DiffLineKind.FileHeader;
        if (brush is null && !bold)
        {
            return;
        }
        ChangeLinePart(line.Offset, line.EndOffset, element =>
        {
            if (brush is not null)
            {
                element.TextRunProperties.SetForegroundBrush(brush);
            }
            if (bold)
            {
                var typeface = element.TextRunProperties.Typeface;
                element.TextRunProperties.SetTypeface(new Typeface(typeface.FontFamily, typeface.Style, FontWeight.Bold));
            }
        });
    }
}

/// <summary>Option+F3: the differences of the chosen files, of a commit or of a stash. The viewer's find bar searches; Esc closes.</summary>
public sealed class DiffWindow : Window
{
    public DiffWindow(Workspace workspace, GitDiffSession session)
    {
        Title = session.Title;
        Width = 900;
        Height = 640;
        MinWidth = 420;
        MinHeight = 240;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var editor = SourceStyle.MakeEditor(workspace.Settings);
        editor.ShowLineNumbers = false;
        editor.WordWrap = false;
        editor.Document = new TextDocument(session.Text);
        editor.TextArea.TextView.LineTransformers.Add(new DiffColorizer(session.Kinds));
        Content = editor;
        GitMenus.ClosesOnEscape(this);
        Opened += (_, _) => editor.Focus();
    }
}

/// <summary>Dims what comes before the text of a line, more where the commit is the one of the line above.</summary>
internal sealed class BlameColorizer(GitBlameSession session) : DocumentColorizingTransformer
{
    private static readonly IBrush Faint = new SolidColorBrush(((ISolidColorBrush)SourceStyle.Dimmed).Color, 0.6).ToImmutable();

    protected override void ColorizeLine(DocumentLine line)
    {
        var index = line.LineNumber - 1;
        if (index >= session.Shown)
        {
            ChangeLinePart(line.Offset, line.EndOffset, element => element.TextRunProperties.SetForegroundBrush(SourceStyle.Dimmed));
            return;
        }
        var repeats = index > 0 && session.Lines[index - 1].Commit == session.Lines[index].Commit;
        ChangeLinePart(line.Offset, line.Offset + session.NumberStart,
            element => element.TextRunProperties.SetForegroundBrush(repeats ? Faint : SourceStyle.Dimmed));
        ChangeLinePart(line.Offset + session.NumberStart, line.Offset + session.TextStart,
            element => element.TextRunProperties.SetForegroundBrush(Faint));
        if (session.CommitAt(index) is { } commit)
        {
            ChangeLinePart(line.Offset, line.Offset + commit.ShortHash.Length,
                element => element.TextRunProperties.SetForegroundBrush(new SolidColorBrush(SourceStyle.Palette.Accent).ToImmutable()));
        }
    }
}

/// <summary>Git → Show Authors of the Lines. A click on a commit shows what it changed in the differences window, and this one stays; Esc closes.</summary>
public sealed class BlameWindow : Window
{
    private static readonly Cursor Hand = new(StandardCursorType.Hand);
    private readonly GitBlameSession _session;
    private readonly TextEditor _editor;

    public BlameWindow(Workspace workspace, GitBlameSession session)
    {
        _session = session;
        Title = session.Title;
        Width = 900;
        Height = 640;
        MinWidth = 420;
        MinHeight = 240;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _editor = SourceStyle.MakeEditor(workspace.Settings);
        _editor.ShowLineNumbers = false;
        _editor.WordWrap = false;
        _editor.Document = new TextDocument(session.Text);
        var view = _editor.TextArea.TextView;
        view.LineTransformers.Add(new BlameColorizer(session));
        // Before the text area, which would start a selection.
        view.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(view).Properties.IsLeftButtonPressed && CommitAt(e.GetPosition(view), onName: true) is { } commit)
            {
                e.Handled = true;
                _ = _session.ShowCommit(commit);
            }
        }, RoutingStrategies.Tunnel);
        view.PointerMoved += (_, e) =>
        {
            var position = e.GetPosition(view);
            view.Cursor = CommitAt(position, onName: true) is null ? null : Hand;
            var tip = CommitAt(position, onName: false) is { } commit ? session.Describe(commit) : null;
            if (ToolTip.GetTip(view) as string != tip)
            {
                // Closed first: one already open would stay where the last commit was.
                ToolTip.SetIsOpen(view, false);
                ToolTip.SetTip(view, tip);
            }
        };
        Content = _editor;
        GitMenus.ClosesOnEscape(this);
        Opened += (_, _) => _editor.Focus();
    }

    /// <summary>The commit at a point of the text: on its name only, or anywhere before the number of the line.</summary>
    private GitCommit? CommitAt(Point point, bool onName)
    {
        var view = _editor.TextArea.TextView;
        return view.GetPositionFloor(point + view.ScrollOffset) is { } position && _session.CommitAt(position.Line - 1) is { } commit
            && position.Column <= (onName ? commit.ShortHash.Length : _session.NumberStart) ? commit : null;
    }
}

/// <summary>Shift+Cmd+K: the message of the commit, and whether every change goes in. Return starts a new line, Cmd+Return (Ctrl+Enter) commits.</summary>
public sealed class CommitWindow : Window
{
    public CommitWindow(GitCommitSession session)
    {
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var message = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 140,
            FontFamily = new FontFamily(MainWindow.DefaultMonospace()),
        };
        var all = new CheckBox
        {
            Content = L("Includi tutte le modifiche, anche i file nuovi"),
        };
        var amend = new CheckBox { Content = L("Correggi l'ultimo commit invece di farne uno nuovo"), IsVisible = session.Last is not null };
        var warning = new TextBlock
        {
            Text = L("È già su un remote: dopo la correzione git rifiuta il push, che va forzato dalla riga di comando."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, LineHeight = 17, Foreground = Brushes.IndianRed,
            IsVisible = session.Last?.IsOnRemote == true,
        };
        var heading = new TextBlock { FontWeight = FontWeight.SemiBold };
        var commit = new Button { Content = L("Commit"), IsEnabled = false, IsDefault = false };
        var cancel = new Button { Content = L("Annulla"), IsCancel = true };
        message.TextChanged += (_, _) =>
        {
            session.Message = message.Text ?? "";
            commit.IsEnabled = session.CanCommit;
        };
        void ShowChoices()
        {
            Title = heading.Text = session.Title;
            message.Text = session.Message;
            amend.IsChecked = session.Amend;
            amend.IsEnabled = session.CanChangeAmend;
            all.IsChecked = session.IncludeAll;
            all.IsEnabled = session.CanChangeIncludeAll;
            // Kept in the layout: the dialog does not change size.
            warning.Opacity = session.Amend ? 1 : 0;
            commit.IsEnabled = session.CanCommit;
        }
        ShowChoices();
        all.IsCheckedChanged += (_, _) => session.IncludeAll = all.IsChecked == true;
        amend.IsCheckedChanged += (_, _) =>
        {
            session.Amend = amend.IsChecked == true;
            ShowChoices();
        };
        async Task Commit()
        {
            commit.IsEnabled = false;
            if (await session.Commit())
            {
                Close();
            }
            else
            {
                commit.IsEnabled = session.CanCommit;
            }
        }
        commit.Click += (_, _) => _ = Commit();
        cancel.Click += (_, _) => Close();
        message.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers == (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control) && session.CanCommit)
            {
                e.Handled = true;
                _ = Commit();
            }
        };
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 10,
            Children =
            {
                heading,
                new TextBlock { Text = session.Summary, TextWrapping = TextWrapping.Wrap },
                message,
                all,
                amend,
                warning,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, commit } },
            },
        };
        GitMenus.ClosesOnEscape(this);
        Opened += (_, _) => message.Focus();
    }
}

/// <summary>Ctrl+T: the status of the repository, one row per changed path; it follows the repository.</summary>
public sealed class GitStatusWindow : Window
{
    private const string Columns = "60,2*,2*";
    private readonly GitStatusSession _session;
    private readonly Workspace _workspace;
    private readonly ListBox _rows = new() { SelectionMode = SelectionMode.Multiple };
    private readonly TextBlock _branch = new() { Margin = new Thickness(16, 12, 16, 2), FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _summary = new() { Margin = new Thickness(16, 0, 16, 8) };
    private readonly TextBlock _status = new();
    private readonly Button _fill;
    private readonly Button _reveal;

    public GitStatusWindow(Workspace workspace, GitStatusSession session)
    {
        _workspace = workspace;
        _session = session;
        Title = session.Title;
        Width = 720;
        Height = 480;
        MinWidth = 480;
        MinHeight = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _fill = ToolViews.Button(L("Mostra nel pannello a fianco"), () =>
        {
            _session.Fill();
            (Owner as Window)?.Activate();
        });
        _reveal = ToolViews.Button(L("Vai al file"), Reveal);
        var top = new StackPanel { Children = { _branch, _summary, ToolViews.Header(Columns, L("Stato"), L("File"), L("Cosa è cambiato")) } };
        Content = ToolViews.Layout(top, _rows, ToolViews.BottomLine(_status, _fill, _reveal));
        _rows.DoubleTapped += (_, _) => Reveal();
        _rows.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Reveal();
                e.Handled = true;
            }
        };
        _rows.ContextRequested += (_, _) => _rows.ContextMenu = RowMenu();
        session.Changed += ShowRows;
        Closed += (_, _) =>
        {
            session.Changed -= ShowRows;
            session.Close();
        };
        GitMenus.ClosesOnEscape(this);
        ShowRows();
    }

    private List<GitStatusRow> Selected() => _rows.SelectedItems?.OfType<Control>().Select(c => c.Tag).OfType<GitStatusRow>().ToList() ?? [];

    private void Reveal()
    {
        if (Selected() is [var row, ..])
        {
            _session.Reveal(row);
            (Owner as Window)?.Activate();
        }
    }

    private ContextMenu RowMenu()
    {
        var rows = Selected();
        MenuItem Item(string title, Action action) => PaneView.Item(title, action, rows.Count > 0);
        return new ContextMenu
        {
            ItemsSource = new List<Control>
            {
                Item(L("Vai al file"), Reveal),
                new Separator(),
                Item(L("Aggiungi allo stage"), () => _ = _session.Stage(rows)),
                Item(L("Togli dallo stage"), () => _ = _session.Unstage(rows)),
                Item(L("Scarta le modifiche…"), () => _ = _session.Discard(rows)),
                new Separator(),
                Item(L("Copia percorso"), () => _workspace.ClipboardText = string.Join('\n', rows.Select(_session.FullPath))),
            },
        };
    }

    private void ShowRows()
    {
        var selected = Selected().Select(r => r.Entry.Path).ToHashSet(StringComparer.Ordinal);
        var palette = SourceStyle.Palette;
        var controls = new List<Control>();
        foreach (var row in _session.Rows)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Tag = row };
            var badge = GitMenus.Badge(row.State, palette);
            Grid.SetColumn(badge, 0);
            grid.Children.Add(badge);
            var path = ToolViews.Cell(grid, 1, row.Title);
            path.TextTrimming = TextTrimming.LeadingCharacterEllipsis;
            ToolTip.SetTip(path, row.Title);
            ToolViews.Cell(grid, 2, row.Description).Foreground = ToolViews.Dimmed;
            controls.Add(grid);
        }
        _rows.ItemsSource = controls;
        foreach (var control in controls.Where(c => c.Tag is GitStatusRow row && selected.Contains(row.Entry.Path)))
        {
            _rows.SelectedItems?.Add(control);
        }
        if (_rows.SelectedIndex < 0 && controls.Count > 0)
        {
            _rows.SelectedIndex = 0;
        }
        _branch.Text = _session.BranchLine;
        _summary.Text = _session.Summary;
        _fill.IsEnabled = _session.CanFill;
        _reveal.IsEnabled = controls.Count > 0;
    }
}

/// <summary>Ctrl+L: the commits, newest first. Return opens a commit in the panel beside; Option+F3 shows its differences.</summary>
public sealed class GitHistoryWindow : Window
{
    private const string Columns = "*,150";
    private readonly GitHistorySession _session;
    private readonly Workspace _workspace;
    private readonly ListBox _rows = new();
    private readonly TextBlock _status = new();

    public GitHistoryWindow(Workspace workspace, GitHistorySession session)
    {
        _workspace = workspace;
        _session = session;
        Title = session.Title;
        Width = 820;
        Height = 560;
        MinWidth = 480;
        MinHeight = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var open = ToolViews.Button(L("Apri"), Open);
        var diff = ToolViews.Button(L("Mostra differenze"), ShowDiff);
        var top = new StackPanel
        {
            Margin = new Thickness(0, 12, 0, 0),
            Children = { ToolViews.Header(Columns, L("Commit"), L("Data")) },
        };
        Content = ToolViews.Layout(top, _rows, ToolViews.BottomLine(_status, diff, open));
        _rows.DoubleTapped += (_, _) => Open();
        _rows.SelectionChanged += (_, _) => _status.Text = _session.Describe(Selected(), _workspace.Formatter);
        _rows.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Open();
                e.Handled = true;
            }
            else if (e.Key == Key.F3 && e.KeyModifiers == KeyModifiers.Alt)
            {
                ShowDiff();
                e.Handled = true;
            }
        };
        _rows.ContextRequested += (_, _) => _rows.ContextMenu = RowMenu();
        session.Changed += ShowRows;
        Closed += (_, _) =>
        {
            session.Changed -= ShowRows;
            session.Close();
        };
        GitMenus.ClosesOnEscape(this);
        ShowRows();
    }

    /// <summary>What can be done with, and made from, the commit chosen.</summary>
    private ContextMenu? RowMenu()
    {
        if (Selected() is not { } commit)
        {
            return null;
        }
        return new ContextMenu
        {
            ItemsSource = new List<Control>
            {
                PaneView.Item(L("Apri il commit"), Open),
                PaneView.Item(L("Mostra differenze"), ShowDiff),
                PaneView.Item(L("Apri sul sito del remote"), () => _ = _session.OpenOnSite(commit)),
                new Separator(),
                PaneView.Item(L("Nuovo branch da qui…"), () => _ = _session.NewBranch(commit)),
                PaneView.Item(L("Nuovo tag qui…"), () => _ = _session.NewTag(commit)),
                PaneView.Item(L("Applica al branch in uso (cherry-pick)…"), () => _ = Replay(GitPending.CherryPick, commit), _session.CanReplay),
                PaneView.Item(L("Annulla con un nuovo commit (revert)…"), () => _ = Replay(GitPending.Revert, commit), _session.CanReplay),
                new Separator(),
                PaneView.Item(L("Copia l'hash"), () => _workspace.ClipboardText = commit.Hash),
                PaneView.Item(L("Copia il messaggio"), () => _workspace.ClipboardText = commit.Subject),
            },
        };
    }

    /// <summary>The main window comes forward: it shows what git said, and the conflicts if it stopped.</summary>
    private async Task Replay(GitPending kind, GitCommit commit)
    {
        if (await _session.Replay(kind, commit))
        {
            (Owner as Window)?.Activate();
        }
    }

    private GitCommit? Selected() => (_rows.SelectedItem as Control)?.Tag as GitCommit;

    private void Open()
    {
        if (Selected() is { } commit)
        {
            _ = Open(commit);
        }
    }

    private async Task Open(GitCommit commit)
    {
        if (await _session.Open(commit))
        {
            (Owner as Window)?.Activate();
        }
    }

    private void ShowDiff()
    {
        if (Selected() is { } commit)
        {
            _ = _session.ShowDiff(commit);
        }
    }

    private void ShowRows()
    {
        var selected = Selected()?.Hash;
        var controls = new List<Control>();
        foreach (var commit in _session.Commits)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(Columns), Tag = commit };
            ToolViews.Cell(grid, 0, GitHistorySession.RowTitle(commit));
            ToolViews.Cell(grid, 1, _workspace.Formatter.Date(commit.Date.LocalDateTime)).Foreground = ToolViews.Dimmed;
            controls.Add(grid);
        }
        _rows.ItemsSource = controls;
        _rows.SelectedItem = controls.FirstOrDefault(c => (c.Tag as GitCommit)?.Hash == selected) ?? controls.FirstOrDefault();
        _status.Text = _session.Error ?? _session.Describe(Selected(), _workspace.Formatter);
    }
}

/// <summary>Git → Resolve Conflict: each conflict with the two sides, a choice for it, the file that results.</summary>
public sealed class MergeWindow : Window
{
    private readonly MergeSession _session;
    private readonly TextBlock _position = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _resolved = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _oursTitle = new() { FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _theirsTitle = new() { FontWeight = FontWeight.SemiBold };
    private readonly AvaloniaEdit.TextEditor _ours;
    private readonly AvaloniaEdit.TextEditor _theirs;
    private readonly AvaloniaEdit.TextEditor _result;
    private readonly Button _previous = new() { Content = "▲" };
    private readonly Button _next = new() { Content = "▼" };
    private readonly Button _save = new() { Content = L("Salva e segna risolto") };

    public MergeWindow(Workspace workspace, MergeSession session)
    {
        _session = session;
        Title = session.Title;
        Width = 980;
        Height = 720;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _ours = SourceStyle.MakeEditor(workspace.Settings);
        _theirs = SourceStyle.MakeEditor(workspace.Settings);
        _result = SourceStyle.MakeEditor(workspace.Settings);
        var command = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";
        ToolTip.SetTip(_previous, L("Conflitto precedente") + $" ({command}↑)");
        ToolTip.SetTip(_next, L("Conflitto successivo") + $" ({command}↓)");
        _previous.Click += (_, _) => session.Show(session.Current - 1);
        _next.Click += (_, _) => session.Show(session.Current + 1);

        var choices = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var labels = new (string Title, ConflictChoice Choice)[]
        {
            (L("Usa la nostra"), ConflictChoice.Ours), (L("Usa la loro"), ConflictChoice.Theirs),
            (L("Entrambe, prima la nostra"), ConflictChoice.OursThenTheirs), (L("Entrambe, prima la loro"), ConflictChoice.TheirsThenOurs),
        };
        for (var i = 0; i < labels.Length; i++)
        {
            var (title, choice) = labels[i];
            var button = ToolViews.Button(title, () => session.Choose(choice), $"{command}{i + 1}");
            choices.Children.Add(button);
        }
        var bar = new DockPanel { Margin = new Thickness(12, 10, 12, 6) };
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _previous, _next, _position } };
        DockPanel.SetDock(navigation, Dock.Left);
        bar.Children.Add(navigation);
        choices.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(choices);

        var sides = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*"), RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(12, 0) };
        sides.Children.Add(_oursTitle);
        Grid.SetColumn(_theirsTitle, 2);
        sides.Children.Add(_theirsTitle);
        var oursBorder = new Border { Child = _ours, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5) };
        Grid.SetRow(oursBorder, 1);
        sides.Children.Add(oursBorder);
        var theirsBorder = new Border { Child = _theirs, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5) };
        Grid.SetRow(theirsBorder, 1);
        Grid.SetColumn(theirsBorder, 2);
        sides.Children.Add(theirsBorder);

        var resultLabel = new TextBlock { Text = L("Il file che ne risulta:"), FontWeight = FontWeight.SemiBold, Margin = new Thickness(12, 8, 12, 2) };
        var editor = ToolViews.Button(L("Apri nell'editor"), session.OpenInEditor, L("Per risolvere a mano: il file com'è, con i suoi segni di conflitto."));
        var cancel = ToolViews.Button(L("Annulla"), Close);
        _save.Click += async (_, _) =>
        {
            if (await session.Save())
            {
                Close();
            }
        };
        var bottom = ToolViews.BottomLine(_resolved, editor, cancel, _save);
        bottom.Margin = new Thickness(12, 8, 12, 10);

        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,2*,Auto,3*,Auto") };
        grid.Children.Add(bar);
        Grid.SetRow(sides, 1);
        grid.Children.Add(sides);
        Grid.SetRow(resultLabel, 2);
        grid.Children.Add(resultLabel);
        var resultBorder = new Border { Child = _result, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5), Margin = new Thickness(12, 0) };
        Grid.SetRow(resultBorder, 3);
        grid.Children.Add(resultBorder);
        Grid.SetRow(bottom, 4);
        grid.Children.Add(bottom);
        Content = grid;

        KeyDown += (_, e) =>
        {
            var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            if (e.KeyModifiers != modifier)
            {
                if (e.Key == Key.Escape)
                {
                    Close();
                    e.Handled = true;
                }
                return;
            }
            switch (e.Key)
            {
                case Key.Up:
                    session.Show(session.Current - 1);
                    break;
                case Key.Down:
                    session.Show(session.Current + 1);
                    break;
                case >= Key.D1 and <= Key.D4:
                    session.Choose(labels[e.Key - Key.D1].Choice);
                    break;
                case Key.S:
                    _save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    break;
                default:
                    return;
            }
            e.Handled = true;
        };
        session.Changed += ShowRows;
        Closed += (_, _) => session.Changed -= ShowRows;
        ShowRows();
    }

    private void ShowRows()
    {
        var conflict = _session.Conflict;
        _position.Text = _session.Position;
        _resolved.Text = _session.Resolution;
        _oursTitle.Text = _session.OursTitle;
        _theirsTitle.Text = _session.TheirsTitle;
        _ours.Document = new TextDocument(string.Join('\n', conflict.Ours));
        _theirs.Document = new TextDocument(string.Join('\n', conflict.Theirs));
        _result.Document = new TextDocument(_session.Result.Replace("\r\n", "\n", StringComparison.Ordinal));
        var (first, count) = _session.ResultLines(_session.Current);
        if (count > 0 && first < _result.Document.LineCount)
        {
            var start = _result.Document.GetLineByNumber(first + 1);
            var end = _result.Document.GetLineByNumber(Math.Min(_result.Document.LineCount, first + count));
            _result.TextArea.Selection = AvaloniaEdit.Editing.Selection.Create(_result.TextArea, start.Offset, end.EndOffset);
            _result.ScrollToLine(first + 1);
        }
        _previous.IsEnabled = _session.CanGoBack;
        _next.IsEnabled = _session.CanGoForward;
        _save.IsEnabled = _session.CanSave;
    }
}
