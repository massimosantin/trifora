using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// The settings: one tab per section, in alphabetical order of their titles in
/// the language of the interface, as in Bifora. Every change applies at once.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private readonly Workspace _workspace;
    private readonly Action _applyAppearance;
    private readonly TabControl _tabs = new();
    private readonly Dictionary<string, TabItem> _pages = [];

    public SettingsWindow(Workspace workspace, Action applyAppearance)
    {
        _workspace = workspace;
        _applyAppearance = applyAppearance;
        Title = L("Impostazioni");
        Width = 720;
        Height = 560;
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var pages = new List<(string Id, string Title, Control Content)>
        {
            ("appearance", L("Aspetto"), AppearancePage()),
            ("formats", L("Formati"), FormatsPage()),
            ("language", L("Lingua"), LanguagePage()),
            ("bookmarks", L("Segnalibri"), BookmarksPage()),
            ("columns", L("Colonne"), ColumnsPage()),
            ("terminal", L("Terminale"), TerminalPage()),
            ("agents", L("Agenti"), AgentsPage()),
            ("commands", L("Comandi"), CommandsPage()),
            ("developers", L("Per sviluppatori"), DevelopersPage()),
            ("git", "Git", GitPage()),
            ("updates", L("Aggiornamenti"), UpdatesPage()),
        };
        foreach (var (id, title, content) in pages.OrderBy(p => p.Title, StringComparer.CurrentCulture))
        {
            var tab = new TabItem { Header = title, Content = new ScrollViewer { Content = content, Padding = new Thickness(16) } };
            _pages[id] = tab;
            _tabs.Items.Add(tab);
        }
        _tabs.SelectionChanged += (_, _) =>
        {
            if (_tabs.SelectedItem is TabItem selected)
            {
                _workspace.Settings.SettingsPage = _pages.First(p => p.Value == selected).Key;
            }
        };
        Content = _tabs;
        ShowPage(_workspace.Settings.SettingsPage);
        Closed += (_, _) => _workspace.SaveSettings();
    }

    public void ShowPage(string? id, Side? side = null)
    {
        if (side is { } chosen && _columnsSide is not null)
        {
            _columnsSide.SelectedIndex = chosen == Side.Left ? 0 : 1;
        }
        if (id is not null && _pages.TryGetValue(id, out var tab))
        {
            _tabs.SelectedItem = tab;
        }
        else if (_tabs.SelectedItem is null && _tabs.Items.Count > 0)
        {
            _tabs.SelectedIndex = 0;
        }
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

    // Bookmarks

    private Control BookmarksPage()
    {
        var bookmarks = _workspace.Bookmarks;
        var list = new ListBox { Height = 260 };
        var title = new TextBox { PlaceholderText = L("Nome") };
        var path = new TextBox { PlaceholderText = L("Percorso") };
        var updating = false;
        void Reload(int select)
        {
            updating = true;
            list.ItemsSource = bookmarks.Items.Select(b => $"{b.Title}  —  {b.Path}").ToList();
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
            updating = false;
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
        return new StackPanel { Spacing = 6, Children = { list, buttons, Label(L("Nome")), title, Label(L("Percorso")), path } };
    }

    // Appearance

    private Control AppearancePage()
    {
        var settings = _workspace.Settings;
        var themes = new ComboBox { MinWidth = 260 };
        var colours = new StackPanel { Spacing = 2 };
        var rules = new StackPanel { Spacing = 2 };

        IReadOnlyList<global::Trifora.Core.Theme> All() => [.. global::Trifora.Core.Theme.BuiltIn, .. settings.UserThemes];
        global::Trifora.Core.Theme Current() => All().FirstOrDefault(t => t.Id == settings.ThemeId) ?? global::Trifora.Core.Theme.System;

        void ReloadThemes()
        {
            var all = All();
            themes.ItemsSource = all.Select(t => t.Name).ToList();
            themes.SelectedIndex = Math.Max(0, all.ToList().FindIndex(t => t.Id == settings.ThemeId));
            FillColours();
        }

        // A change to a ready-made theme makes a copy of it, "(custom)", and puts it in use.
        global::Trifora.Core.Theme Editable()
        {
            var current = Current();
            if (!current.IsBuiltIn)
            {
                return current;
            }
            var copy = current with
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = ThemeLibrary.UniqueName(L("%@ (personalizzato)", current.Name), All()),
            };
            settings.UserThemes.Add(copy);
            settings.ThemeId = copy.Id;
            return copy;
        }

        void Store(global::Trifora.Core.Theme theme)
        {
            var index = settings.UserThemes.FindIndex(t => t.Id == theme.Id);
            if (index >= 0)
            {
                settings.UserThemes[index] = theme;
            }
            _applyAppearance();
        }

        void FillColours()
        {
            colours.Children.Clear();
            rules.Children.Clear();
            var theme = Current();
            var dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
            foreach (var role in Enum.GetValues<ThemeRole>().Where(r => r.Group() is not (ThemeRoleGroup.Git or ThemeRoleGroup.Viewer or ThemeRoleGroup.Syntax)))
            {
                var value = theme.Color(role)?.Value(dark) ?? "";
                var swatch = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(3), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
                void Paint(string hex) => swatch.Background = Palette.Parse(hex) is { } c ? new SolidColorBrush(c) : Brushes.Transparent;
                Paint(value);
                var box = new TextBox { Text = value, Width = 110, PlaceholderText = L("sistema") };
                box.LostFocus += (_, _) =>
                {
                    var hex = (box.Text ?? "").Trim();
                    if (hex.Length > 0 && ThemeColor.Components(hex) is null)
                    {
                        box.Text = value;
                        return;
                    }
                    var editable = Editable();
                    var old = editable.Color(role);
                    var updated = dark ? new ThemeColor(old?.Light, hex.Length == 0 ? null : hex) : new ThemeColor(hex.Length == 0 ? null : hex, old?.Dark);
                    Store(editable.WithColor(role, updated));
                    Paint(hex);
                    ReloadThemes();
                };
                var row = new DockPanel { Children = { swatch, box, new TextBlock { Text = RoleTitle(role), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) } } };
                DockPanel.SetDock(swatch, Dock.Left);
                DockPanel.SetDock(box, Dock.Left);
                swatch.Margin = new Thickness(0, 0, 6, 0);
                colours.Children.Add(row);
            }
            foreach (var rule in theme.Files)
            {
                var hex = rule.Color.Value(dark) ?? "";
                rules.Children.Add(new TextBlock { Text = $"{rule.Patterns}  →  {hex}", Foreground = Palette.Parse(hex) is { } c ? new SolidColorBrush(c) : null });
            }
        }

        themes.SelectionChanged += (_, _) =>
        {
            var all = All();
            if (themes.SelectedIndex >= 0 && themes.SelectedIndex < all.Count && all[themes.SelectedIndex].Id != settings.ThemeId)
            {
                settings.ThemeId = all[themes.SelectedIndex].Id;
                _applyAppearance();
                FillColours();
            }
        };

        var appearance = Choice<string>([("system", L("Come il sistema")), ("light", L("Chiaro")), ("dark", L("Scuro"))], settings.Appearance, value =>
        {
            settings.Appearance = value;
            _applyAppearance();
            FillColours();
        });

        Button Make(string text, Func<Task> action)
        {
            var button = new Button { Content = text };
            button.Click += async (_, _) => await action();
            return button;
        }
        var dialogs = new Dialogs(this);
        var themeButtons = new WrapPanel
        {
            Children =
            {
                Make(L("Duplica"), () =>
                {
                    var current = Current();
                    var copy = current with { Id = Guid.NewGuid().ToString("N"), Name = ThemeLibrary.UniqueName(L("%@ (copia)", current.Name), All()) };
                    settings.UserThemes.Add(copy);
                    settings.ThemeId = copy.Id;
                    _applyAppearance();
                    ReloadThemes();
                    return Task.CompletedTask;
                }),
                Make(L("Rinomina…"), async () =>
                {
                    if (Current().IsBuiltIn)
                    {
                        dialogs.Beep();
                        return;
                    }
                    var name = (await dialogs.AskText(L("Rinomina"), L("Nuovo nome per «%@»:", Current().Name), Current().Name, L("Rinomina")))?.Trim();
                    if (!string.IsNullOrEmpty(name))
                    {
                        Store(Current() with { Name = name });
                        ReloadThemes();
                    }
                }),
                Make(L("Elimina…"), async () =>
                {
                    var current = Current();
                    if (current.IsBuiltIn)
                    {
                        dialogs.Beep();
                        return;
                    }
                    if (await dialogs.Confirm(L("Eliminare il tema «%@»?", current.Name), "", L("Elimina"), destructive: true))
                    {
                        settings.UserThemes.RemoveAll(t => t.Id == current.Id);
                        settings.ThemeId = global::Trifora.Core.Theme.SystemId;
                        _applyAppearance();
                        ReloadThemes();
                    }
                }),
                Make(L("Aggiungi regola…"), async () =>
                {
                    var patterns = (await dialogs.AskText(L("Aggiungi regola"), L("Nomi da colorare (per esempio *.md; *.txt):"), "*.md", L("Aggiungi")))?.Trim();
                    if (string.IsNullOrEmpty(patterns))
                    {
                        return;
                    }
                    var colour = (await dialogs.AskText(L("Aggiungi regola"), L("Colore, come #RRGGBB:"), "#0080FF", L("Aggiungi")))?.Trim();
                    if (colour is null || ThemeColor.Components(colour) is null)
                    {
                        dialogs.Beep();
                        return;
                    }
                    var editable = Editable();
                    Store(editable with { Files = [.. editable.Files, new FileColorRule(patterns, ThemeColor.Of(colour))] });
                    ReloadThemes();
                }),
                Make(L("Esporta…"), async () =>
                {
                    var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = Current().Name + ".json", DefaultExtension = "json" });
                    if (file?.TryGetLocalPath() is { } target)
                    {
                        await File.WriteAllTextAsync(target, ThemeLibrary.Encode([Current()]));
                    }
                }),
                Make(L("Importa…"), async () =>
                {
                    var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false });
                    if (files.Count == 0 || files[0].TryGetLocalPath() is not { } source)
                    {
                        return;
                    }
                    var theme = ThemeLibrary.Import(await File.ReadAllTextAsync(source), Guid.NewGuid().ToString("N"));
                    if (theme is null)
                    {
                        await dialogs.ShowError(L("Il file non contiene un tema."));
                        return;
                    }
                    settings.UserThemes.Add(theme with { Name = ThemeLibrary.UniqueName(theme.Name, All()) });
                    settings.ThemeId = theme.Id;
                    _applyAppearance();
                    ReloadThemes();
                }),
            },
        };
        foreach (var child in themeButtons.Children)
        {
            child.Margin = new Thickness(0, 0, 6, 6);
        }

        var families = FontManager.Current.SystemFonts.Select(f => f.Name).Order(StringComparer.CurrentCulture).ToList();
        Control FontRow(string? current, double size, Action<string?, double> changed)
        {
            var family = new ComboBox { ItemsSource = new[] { L("Predefinito") }.Concat(families).ToList(), MinWidth = 220 };
            family.SelectedIndex = current is null ? 0 : Math.Max(0, families.IndexOf(current) + 1);
            var points = new NumericUpDown { Minimum = 8, Maximum = 32, Increment = 1, Value = (decimal)size, Width = 120, FormatString = "0" };
            void Update() => changed(family.SelectedIndex <= 0 ? null : families[family.SelectedIndex - 1], (double)(points.Value ?? 13));
            family.SelectionChanged += (_, _) => Update();
            points.ValueChanged += (_, _) => Update();
            return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { family, points } };
        }

        ReloadThemes();
        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Label(L("Tema")), themes, themeButtons,
                Label(L("Aspetto")), appearance,
                Label(L("Caratteri")),
                new TextBlock { Text = L("Pannelli") },
                FontRow(settings.PanelFont, settings.PanelFontSize, (f, s) =>
                {
                    settings.PanelFont = f;
                    settings.PanelFontSize = s;
                    _applyAppearance();
                }),
                new TextBlock { Text = L("Riga di comando") },
                FontRow(settings.CommandFont, settings.CommandFontSize, (f, s) =>
                {
                    settings.CommandFont = f;
                    settings.CommandFontSize = s;
                    _applyAppearance();
                }),
                Label(L("Colori")), Note(L("Un colore vuoto è quello del sistema. Cambiare un tema già pronto ne crea una copia personalizzata.")), colours,
                Label(L("Colori dei nomi")), rules,
            },
        };
    }

    private static string RoleTitle(ThemeRole role) => role switch
    {
        ThemeRole.PanelBackground => L("Sfondo dei pannelli"),
        ThemeRole.Text => L("Nomi"),
        ThemeRole.Folder => L("Cartelle"),
        ThemeRole.Dimmed => L("Nascosti e ignorati"),
        ThemeRole.Marked => L("Selezionati"),
        ThemeRole.Secret => L("Segreti"),
        ThemeRole.BrokenLink => L("Link interrotti"),
        ThemeRole.Cursor => L("Cursore"),
        ThemeRole.CursorInactive => L("Cursore del pannello inattivo"),
        ThemeRole.Recent => L("Modificati da poco"),
        ThemeRole.HeaderActive => L("Barra del pannello attivo"),
        ThemeRole.HeaderInactive => L("Barra del pannello inattivo"),
        ThemeRole.HeaderText => L("Testo della barra"),
        ThemeRole.CommandBackground => L("Sfondo della riga di comando"),
        ThemeRole.CommandText => L("Testo della riga di comando"),
        ThemeRole.OutputBackground => L("Sfondo dell'output"),
        ThemeRole.OutputText => L("Testo dell'output"),
        ThemeRole.OutputCommand => L("Comandi nell'output"),
        _ => role.ToString(),
    };
}

/// <summary>Help → Keyboard Shortcuts: every key of the menus, and the keys of the file list; typing filters.</summary>
public sealed class ShortcutsWindow : Window
{
    public ShortcutsWindow()
    {
        Title = L("Scorciatoie da tastiera");
        Width = 560;
        Height = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var rows = Commands.All.Values
            .Where(c => c.Gesture is not null)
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
                        new TextBlock { Text = r.Title },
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
