using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// The settings: one page per section, listed down the side with its icon,
/// in alphabetical order of their titles in the language of the interface,
/// as Bifora's toolbar of sections. Every change applies at once.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private readonly Workspace _workspace;
    private readonly Action _applyAppearance;
    private readonly ListBox _sections = new();
    private readonly TextBlock _heading = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, Margin = new Thickness(24, 16, 24, 4) };
    private readonly ContentControl _page = new();
    private readonly List<(string Id, string Title, Control Page)> _pages = [];

    public SettingsWindow(Workspace workspace, Action applyAppearance)
    {
        _workspace = workspace;
        _applyAppearance = applyAppearance;
        Title = L("Impostazioni");
        Width = 900;
        Height = 600;
        MinWidth = 700;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // Each section with the icon of Bifora's SF Symbol (Lucide's counterpart).
        var pages = new List<(string Id, string Title, string Icon, Control Content)>
        {
            ("appearance", L("Aspetto"), "palette", AppearancePage()),
            ("formats", L("Formati"), "hash", FormatsPage()),
            ("language", L("Lingua"), "globe", LanguagePage()),
            ("bookmarks", L("Segnalibri"), "star", BookmarksPage()),
            ("columns", L("Colonne"), "table-2", ColumnsPage()),
            ("terminal", L("Terminale"), "square-terminal", TerminalPage()),
            ("agents", L("Agenti"), "sparkles", AgentsPage()),
            ("commands", L("Comandi"), "command", CommandsPage()),
            ("developers", L("Per sviluppatori"), "code", DevelopersPage()),
            ("updates", L("Aggiornamenti"), "circle-arrow-down", UpdatesPage()),
            ("containers", L("Contenitori"), "package", ContainersPage()),
        };
        var items = new List<Control>();
        foreach (var (id, title, icon, content) in pages.OrderBy(p => p.Title, StringComparer.CurrentCulture))
        {
            _pages.Add((id, title, new ScrollViewer { Content = content, Padding = new Thickness(24, 8, 24, 24) }));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(2, 3) };
            if (Icons.Create(icon) is { } image)
            {
                row.Children.Add(image);
            }
            row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
            Avalonia.Automation.AutomationProperties.SetName(row, title);
            items.Add(row);
        }
        _sections.ItemsSource = items;
        _sections.Background = Brushes.Transparent;
        _sections.Margin = new Thickness(8);
        _sections.SelectionChanged += (_, _) => Show(_sections.SelectedIndex);

        var side = new Border
        {
            Width = 210,
            Child = _sections,
            BorderThickness = new Thickness(0, 0, 1, 0),
        };
        side.Bind(Border.BorderBrushProperty, side.GetResourceObservable("SystemControlForegroundBaseLowBrush"));
        side.Bind(Border.BackgroundProperty, side.GetResourceObservable("SystemControlBackgroundChromeMediumLowBrush"));
        var main = new DockPanel();
        DockPanel.SetDock(_heading, Dock.Top);
        main.Children.Add(_heading);
        main.Children.Add(_page);
        var layout = new DockPanel();
        DockPanel.SetDock(side, Dock.Left);
        layout.Children.Add(side);
        layout.Children.Add(main);
        Content = layout;
        ShowPage(_workspace.Settings.SettingsPage);
        Closed += (_, _) => _workspace.SaveSettings();
    }

    /// <summary>The page now shown, by its identifier ("terminal").</summary>
    public string? CurrentPage => _sections.SelectedIndex >= 0 ? _pages[_sections.SelectedIndex].Id : null;

    /// <summary>The content of a page, shown or not (tests).</summary>
    internal Control? PageControl(string id) =>
        _pages.FirstOrDefault(p => p.Id == id).Page is ScrollViewer { Content: Control content } ? content : null;

    public void ShowPage(string? id, Side? side = null)
    {
        if (side is { } chosen && _columnsSide is not null)
        {
            _columnsSide.SelectedIndex = chosen == Side.Left ? 0 : 1;
        }
        var index = _pages.FindIndex(p => p.Id == id);
        if (index >= 0)
        {
            _sections.SelectedIndex = index;
        }
        else if (_sections.SelectedIndex < 0 && _pages.Count > 0)
        {
            _sections.SelectedIndex = 0;
        }
    }

    private void Show(int index)
    {
        if (index < 0 || index >= _pages.Count)
        {
            return;
        }
        var (id, title, page) = _pages[index];
        _heading.Text = title;
        _page.Content = page;
        _workspace.Settings.SettingsPage = id;
    }

    private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 2) };

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12 };

    private static ComboBox Choice<T>(IReadOnlyList<(T Value, string Title)> options, T current, Action<T> changed)
    {
        var box = new ComboBox { ItemsSource = options.Select(o => o.Title).ToList(), MinWidth = 260 };
        box.SelectedIndex = Math.Max(0, options.ToList().FindIndex(o => EqualityComparer<T>.Default.Equals(o.Value, current)));
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0)
            {
                changed(options[box.SelectedIndex].Value);
            }
        };
        return box;
    }

    // Formats

    private Control FormatsPage()
    {
        var settings = _workspace.Settings;
        var example = new TextBlock { Margin = new Thickness(0, 12, 0, 0) };
        void Update()
        {
            _workspace.ApplyFormats();
            var f = _workspace.Formatter;
            example.Text = L("Esempio:") + "  " + f.Date(DateTime.Now) + "   ·   " + f.ColumnSize(1_234_567) + "   ·   " + f.Number(1_234_567);
        }
        var custom = new TextBox { Text = settings.CustomDatePattern, IsEnabled = settings.DateStyle == DateStyle.Custom, MinWidth = 260 };
        custom.TextChanged += (_, _) =>
        {
            settings.CustomDatePattern = custom.Text ?? "";
            Update();
        };
        var dates = Choice<DateStyle>(
        [
            (DateStyle.System, L("Come il sistema")), (DateStyle.DayMonthYear, "31/12/2026 23:59"), (DateStyle.MonthDayYear, "12/31/2026 11:59 PM"),
            (DateStyle.Iso, "2026-12-31 23:59"), (DateStyle.Dotted, "31.12.2026 23:59"), (DateStyle.Custom, L("Personalizzato")),
        ], settings.DateStyle, style =>
        {
            settings.DateStyle = style;
            custom.IsEnabled = style == DateStyle.Custom;
            Update();
        });
        var numbers = Choice<NumberStyle>(
        [
            (NumberStyle.System, L("Come il sistema")), (NumberStyle.PointComma, "1.234,56"), (NumberStyle.CommaPoint, "1,234.56"),
            (NumberStyle.SpaceComma, "1 234,56"), (NumberStyle.ApostrophePoint, "1'234.56"),
        ], settings.NumberStyle, style =>
        {
            settings.NumberStyle = style;
            Update();
        });
        var sizes = Choice<SizeStyle>(
            [(SizeStyle.Abbreviated, L("Abbreviate (1,2 MB)")), (SizeStyle.Bytes, L("In byte (1.234.567)"))],
            settings.SizeStyle, style =>
            {
                settings.SizeStyle = style;
                Update();
            });
        Update();
        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Label(L("Date")), dates, custom, Note(L("Lettere come in Bifora: yyyy anno, MM mese, MMMM nome del mese, dd giorno, EEE giorno della settimana, HH ore, mm minuti.")),
                Label(L("Numeri")), numbers,
                Label(L("Dimensioni dei file")), sizes,
                example,
            },
        };
    }

    // Language

    private Control LanguagePage()
    {
        var settings = _workspace.Settings;
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(0, 8, 0, 0) };
        var restart = new Button { Content = L("Riavvia ora"), IsEnabled = false };
        var language = Choice<string>(
            [(Localization.System, L("Lingua del sistema")), ("en", "English"), ("it", "Italiano")],
            settings.Language, value =>
            {
                settings.Language = value;
                var changed = Localization.Resolve(value, Localization.SystemLanguages()) != Localization.Language;
                note.Text = L("La lingua cambia al prossimo avvio di Trifora.");
                note.IsVisible = changed;
                restart.IsEnabled = changed;
            });
        restart.Click += (_, _) =>
        {
            _workspace.SaveSettings();
            if (Environment.ProcessPath is { } program)
            {
                Process.Start(new ProcessStartInfo(program) { UseShellExecute = false });
            }
            (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        };
        return new StackPanel { Spacing = 6, Children = { Label(L("Lingua dell'interfaccia")), language, note, restart } };
    }

    // Terminal

    private Control TerminalPage()
    {
        var settings = _workspace.Settings;
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(Label(L("Riga di comando:")));
        panel.Children.Add(Choice<CommandLineMode>(
            [(CommandLineMode.Terminal, L("Nel terminale integrato")), (CommandLineMode.Output, L("Nell'output dei comandi"))],
            settings.CommandLineMode, _workspace.SetCommandLineMode));
        panel.Children.Add(Note(CommandLineModeNote));
        panel.Children.Add(Label(L("Terminale esterno:")));
        panel.Children.Add(TerminalChoice());
        if (OperatingSystem.IsWindows())
        {
            panel.Children.Add(Label(L("Shell della riga di comando")));
            panel.Children.Add(Choice<string>([("powershell", "PowerShell"), ("cmd", L("Prompt dei comandi (cmd.exe)"))], settings.WindowsShell, value => settings.WindowsShell = value));
            panel.Children.Add(Note(L("PowerShell 7 quando è installato, altrimenti Windows PowerShell.")));
        }
        else
        {
            panel.Children.Add(Label(L("Shell della riga di comando")));
            panel.Children.Add(new TextBlock { Text = _workspace.Shell.Executable });
            panel.Children.Add(Note(L("La shell della variabile SHELL, con la tua configurazione: alias e funzioni funzionano come nel terminale.")));
        }
        var typing = new CheckBox { Content = L("Scrivi nella riga di comando dai pannelli"), IsChecked = settings.TypeIntoCommandLine };
        typing.IsCheckedChanged += (_, _) =>
        {
            settings.TypeIntoCommandLine = typing.IsChecked == true;
            _workspace.NotifyChanged();
        };
        panel.Children.Add(Label(L("Pannelli")));
        panel.Children.Add(typing);
        panel.Children.Add(Note(L("Senza questa opzione, una lettera porta il cursore al primo file che inizia con essa.")));
        panel.Children.Add(CommandLineToolSection());
        return panel;
    }

    private static string CommandLineModeNote => OperatingSystem.IsMacOS()
        ? L("Il terminale integrato è una shell vera sotto i pannelli, sempre aperta: vi, top e le domande funzionano, e un cd sposta il pannello. L'output dei comandi esegue ogni riga per conto suo e ne mostra l'output con il codice di uscita. Ctrl+O mostra quello scelto, Ctrl+Maiusc+O l'altro.")
        : L("Il terminale integrato è una shell vera sotto i pannelli, sempre aperta: vi, top e le domande funzionano, e un cd sposta il pannello. L'output dei comandi esegue ogni riga per conto suo e ne mostra l'output con il codice di uscita. Ctrl+O mostra quello scelto, Ctrl+Maiusc+O l'altro.")
            .Replace("Ctrl+Maiusc+O", "Alt+" + L("Maiusc") + "+O", StringComparison.Ordinal).Replace("Ctrl+Shift+O", "Alt+Shift+O", StringComparison.Ordinal);

    // Bookmarks

    private Control BookmarksPage()
    {
        var bookmarks = _workspace.Bookmarks;
        var list = new ListBox
        {
            Height = 260,
            // A long path is cut, and shows whole under the mouse. The row being renamed builds its field.
            ItemTemplate = new FuncDataTemplate<object>((row, _) => row is Func<Control> field
                ? field()
                : new TextBlock { Text = row as string, TextTrimming = TextTrimming.CharacterEllipsis }),
        };
        var title = new TextBox { PlaceholderText = L("Nome") };
        var path = new TextBox { PlaceholderText = L("Percorso") };
        var updating = false;
        Button? rename = null;
        void Reload(int select, int? editing = null)
        {
            updating = true;
            list.ItemsSource = bookmarks.Items
                .Select((b, index) => index == editing ? (Func<Control>)(() => NameField(index)) : (object)$"{b.Title}  —  {b.Path}").ToList();
            list.SelectedIndex = Math.Min(select, bookmarks.Items.Count - 1);
            updating = false;
            Fill();
            _workspace.Settings.Bookmarks = bookmarks.Encode().ToList();
            _workspace.NotifyChanged();
        }
        void Fill()
        {
            var index = list.SelectedIndex;
            updating = true;
            title.Text = index >= 0 ? bookmarks.Items[index].Title : "";
            path.Text = index >= 0 ? bookmarks.Items[index].Path : "";
            title.IsEnabled = path.IsEnabled = index >= 0;
            rename?.IsEnabled = index >= 0;
            updating = false;
        }
        // Rename: the name of the bookmark in a field of its row; Return keeps
        // it, as does a click elsewhere, Esc leaves it as it was.
        Control NameField(int index)
        {
            var bookmark = bookmarks.Items[index];
            var field = new TextBox { Text = bookmark.Title, MinWidth = 160, MinHeight = 0, Padding = new Thickness(4, 1) };
            var finished = false;
            void Finish(bool keep)
            {
                if (finished)
                {
                    return;
                }
                finished = true;
                // Found again by its folder: the list may have changed meanwhile.
                if (keep && bookmarks.IndexOf(bookmark.Path) is { } found)
                {
                    bookmarks.Rename(found, field.Text ?? "");
                }
                Reload(list.SelectedIndex);
            }
            field.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key is Key.Enter or Key.Escape)
                {
                    e.Handled = true;
                    Finish(keep: e.Key == Key.Enter);
                    list.Focus();
                }
            }, RoutingStrategies.Tunnel);
            // After the click that took the focus has chosen its row.
            field.LostFocus += (_, _) => Dispatcher.UIThread.Post(() => Finish(keep: true));
            field.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                field.Focus();
                field.SelectAll();
            }, DispatcherPriority.Loaded);
            var row = new DockPanel { Children = { field, new TextBlock { Text = $"  —  {bookmark.Path}", TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center } } };
            DockPanel.SetDock(field, Dock.Left);
            return row;
        }
        list.SelectionChanged += (_, _) =>
        {
            if (!updating)
            {
                Fill();
            }
        };
        title.LostFocus += (_, _) =>
        {
            if (!updating && list.SelectedIndex >= 0)
            {
                bookmarks.Rename(list.SelectedIndex, title.Text ?? "");
                Reload(list.SelectedIndex);
            }
        };
        path.LostFocus += (_, _) =>
        {
            if (!updating && list.SelectedIndex >= 0)
            {
                bookmarks.SetPath(list.SelectedIndex, path.Text ?? "");
                Reload(list.SelectedIndex);
            }
        };
        Button Make(string text, Action action)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => action();
            return button;
        }
        rename = Make(L("Rinomina"), () =>
        {
            if (list.SelectedIndex is >= 0 and var index)
            {
                Reload(index, editing: index);
            }
        });
        var tabTitles = new CheckBox
        {
            Content = L("Sulle schede, il nome del segnalibro al posto di quello della cartella"),
            IsChecked = _workspace.Settings.BookmarkTabTitles,
            Margin = new Thickness(0, 8, 0, 0),
        };
        ToolTip.SetTip(tabTitles, L("Il suggerimento della scheda mostra comunque il percorso completo."));
        tabTitles.IsCheckedChanged += (_, _) =>
        {
            _workspace.Settings.BookmarkTabTitles = tabTitles.IsChecked == true;
            _workspace.NotifyChanged();
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                Make(L("Aggiungi…"), async () =>
                {
                    var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false });
                    if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } chosen)
                    {
                        bookmarks.Add(chosen);
                        Reload(bookmarks.Items.Count - 1);
                    }
                }),
                rename,
                Make(L("Rimuovi"), () =>
                {
                    var index = list.SelectedIndex;
                    bookmarks.RemoveAt(index);
                    Reload(index);
                }),
                Make(L("Sposta su"), () =>
                {
                    if (bookmarks.Move(list.SelectedIndex, -1) is { } index)
                    {
                        Reload(index);
                    }
                }),
                Make(L("Sposta giù"), () =>
                {
                    if (bookmarks.Move(list.SelectedIndex, 1) is { } index)
                    {
                        Reload(index);
                    }
                }),
            },
        };
        Reload(0);
        return new StackPanel { Spacing = 6, Children = { list, buttons, Label(L("Nome")), title, Label(L("Percorso")), path, tabTitles } };
    }
}

/// <summary>Help → Keyboard Shortcuts: every key of the menus, and the keys of the file list; typing filters.</summary>
public sealed class ShortcutsWindow : Window
{
    /// <param name="git">Whether the git features are on: their keys are listed only then.</param>
    public ShortcutsWindow(bool git = true)
    {
        Title = L("Scorciatoie da tastiera");
        Width = 560;
        Height = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var rows = Commands.All.Values
            .Where(c => c.Gesture is not null && (git || !Workspace.IsGitFeature(c.Id)))
            .Select(c => (Title: c.Title, Keys: Commands.Describe(c.Gesture!)))
            .Concat(ListKeys())
            .DistinctBy(r => r.Title + r.Keys)
            .OrderBy(r => r.Title, StringComparer.CurrentCulture)
            .ToList();
        var filter = new TextBox { PlaceholderText = L("Cerca"), Margin = new Thickness(12, 12, 12, 6) };
        var list = new ListBox { Margin = new Thickness(12, 0, 12, 12) };
        void Fill()
        {
            var text = filter.Text?.Trim() ?? "";
            list.ItemsSource = rows
                .Where(r => text.Length == 0 || r.Title.Contains(text, StringComparison.CurrentCultureIgnoreCase) || r.Keys.Contains(text, StringComparison.OrdinalIgnoreCase))
                .Select(r => new DockPanel
                {
                    Children =
                    {
                        new TextBlock { Text = r.Keys, FontFamily = new FontFamily(MainWindow.DefaultMonospace()), [DockPanel.DockProperty] = Dock.Right },
                        new TextBlock { Text = r.Title, TextTrimming = TextTrimming.CharacterEllipsis },
                    },
                })
                .ToList();
        }
        filter.TextChanged += (_, _) => Fill();
        Fill();
        var root = new DockPanel();
        DockPanel.SetDock(filter, Dock.Top);
        root.Children.Add(filter);
        root.Children.Add(list);
        Content = root;
        Opened += (_, _) => filter.Focus();
    }

    private static IEnumerable<(string Title, string Keys)> ListKeys()
    {
        var command = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";
        yield return (L("Apri"), "Enter");
        yield return (L("Cartella superiore"), "Backspace");
        yield return (L("Cambia pannello"), "Tab");
        yield return (L("Seleziona e calcola la dimensione"), L("Spazio"));
        yield return (L("Seleziona e scendi"), "Insert, " + (OperatingSystem.IsMacOS() ? "⇧↓" : L("Maiusc") + "+↓"));
        yield return (L("Seleziona o deseleziona con il mouse"), command + "clic");
        yield return (L("Seleziona gruppo…"), "+ (" + L("tastierino") + ")");
        yield return (L("Deseleziona gruppo…"), "- (" + L("tastierino") + ")");
        yield return (L("Inverti selezione"), "* (" + L("tastierino") + ")");
        yield return (L("Esegui nel terminale"), OperatingSystem.IsMacOS() ? "⇧↩" : L("Maiusc") + "+Enter");
    }
}
