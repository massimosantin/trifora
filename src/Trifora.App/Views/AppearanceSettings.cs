using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Trifora.App.Model;
using Trifora.Core;
using CoreTheme = Trifora.Core.Theme;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// Settings → Appearance, in four pages chosen at the top, as Bifora's: the
/// theme, its colours, the colours of names by kind, the fonts. Each page has
/// its preview; the page chosen last comes back. Every change applies at
/// once; a change to a ready-made theme makes a copy of it, "(custom)", and
/// puts it in use.
/// </summary>
/// <remarks>As Bifora's <c>AppearanceSettings.swift</c>, with Avalonia's colour picker for its colour wells.</remarks>
public sealed class AppearanceSettings : DockPanel
{
    /// <summary>The pages, by the names the settings keep.</summary>
    public static readonly IReadOnlyList<string> PageIds = ["theme", "colours", "names", "fonts"];

    private readonly Workspace _workspace;
    private readonly Action _apply;
    private readonly IDialogs _dialogs;
    private readonly Dictionary<string, ToggleButton> _selectors = [];
    private readonly Dictionary<string, Control> _pages = [];
    private readonly Panel _content = new();
    private readonly List<ThemePreview> _previews = [];
    private readonly List<TextBlock> _notes = [];
    private readonly Dictionary<string, string?> _builtFor = [];
    private bool _filling;

    public AppearanceSettings(Workspace workspace, Action apply, IDialogs dialogs)
    {
        _workspace = workspace;
        _apply = apply;
        _dialogs = dialogs;
        var titles = new[] { L("Tema"), L("Colori"), L("Colori dei nomi"), L("Font") };
        var selector = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 0, Margin = new Thickness(0, 0, 0, 12) };
        for (var i = 0; i < PageIds.Count; i++)
        {
            var id = PageIds[i];
            var button = new ToggleButton { Content = titles[i], Padding = new Thickness(14, 4), CornerRadius = new CornerRadius(i == 0 ? 4 : 0, i == PageIds.Count - 1 ? 4 : 0, i == PageIds.Count - 1 ? 4 : 0, i == 0 ? 4 : 0) };
            button.Click += (_, _) => ShowPage(id);
            _selectors[id] = button;
            selector.Children.Add(button);
        }
        SetDock(selector, Dock.Top);
        Children.Add(selector);
        Children.Add(_content);
        ShowPage(Settings.AppearancePage);
    }

    private AppSettings Settings => _workspace.Settings;

    /// <summary>The page shown: "theme", "colours", "names" or "fonts".</summary>
    public string Page { get; private set; } = "theme";

    public void ShowPage(string? id)
    {
        id = id is not null && PageIds.Contains(id) ? id : PageIds[0];
        Page = id;
        Settings.AppearancePage = id;
        if (!_pages.TryGetValue(id, out var page))
        {
            page = id switch
            {
                "colours" => ColoursPage(),
                "names" => NamesPage(),
                "fonts" => FontsPage(),
                _ => ThemePage(),
            };
            _pages[id] = page;
            _content.Children.Add(page);
        }
        foreach (var (key, control) in _pages)
        {
            control.IsVisible = key == id;
        }
        foreach (var (key, button) in _selectors)
        {
            button.IsChecked = key == id;
        }
        Refresh();
    }

    /// <summary>The page controls built so far (tests).</summary>
    internal Control? PageControl(string id) => _pages.GetValueOrDefault(id);

    // Themes

    private IReadOnlyList<Theme> All() => [.. CoreTheme.BuiltIn, .. Settings.UserThemes];

    /// <summary>The theme in use.</summary>
    public Theme Current => All().FirstOrDefault(t => t.Id == Settings.ThemeId) ?? CoreTheme.System;

    /// <summary>The theme a change goes to: the one in use, or, for a ready-made one, a copy of it made now and put in use.</summary>
    private Theme Editable()
    {
        var current = Current;
        if (!current.IsBuiltIn)
        {
            return current;
        }
        var copy = current with { Id = Guid.NewGuid().ToString("N"), Name = ThemeLibrary.UniqueName(L("%@ (personalizzato)", current.Name), All()) };
        Settings.UserThemes.Add(copy);
        Settings.ThemeId = copy.Id;
        // The lists stay: they were made for the theme the copy is of, and a well being used stays where it is.
        foreach (var key in _builtFor.Keys.ToList())
        {
            _builtFor[key] = copy.Id;
        }
        return copy;
    }

    private void Store(Theme theme)
    {
        var index = Settings.UserThemes.FindIndex(t => t.Id == theme.Id);
        if (index >= 0)
        {
            Settings.UserThemes[index] = theme;
        }
        else
        {
            Settings.UserThemes.Add(theme);
        }
        Applied();
    }

    private void Select(string id)
    {
        Settings.ThemeId = id;
        Applied();
    }

    /// <summary>After any change: the window, then what the pages show.</summary>
    private void Applied()
    {
        _apply();
        Refresh();
    }

    /// <summary>Whether the panels are dark now: the appearance chosen, or the system's.</summary>
    private bool IsDark => Settings.Appearance switch
    {
        "dark" => true,
        "light" => false,
        _ => Application.Current?.ActualThemeVariant == ThemeVariant.Dark,
    };

    private static Color Accent() =>
        Application.Current?.TryGetResource("SystemAccentColor", Application.Current.ActualThemeVariant, out var value) == true && value is Color c ? c : Colors.DodgerBlue;

    /// <summary>The colours the panels use now, for the previews.</summary>
    public Palette Palette => new(Current, IsDark, Accent()) { MarksSecrets = Settings.ProtectsSecrets };

    /// <summary>The colour a well shows: the theme's, or what the system uses there.</summary>
    private static Color Shown(ThemeRole role, string? hex, bool dark) =>
        hex is not null && Palette.Parse(hex) is { } color ? color : new Palette(CoreTheme.System, dark, Accent()).Color(role);

    private static string Hex(Color color) => ThemeColor.Hex(color.R / 255.0, color.G / 255.0, color.B / 255.0, color.A / 255.0);

    private void Refresh()
    {
        var theme = Current;
        foreach (var note in _notes)
        {
            note.Text = theme.IsBuiltIn
                ? L("Tema «%@», già pronto: cambiando un colore o una regola, Trifora ne fa una copia tua e la usa.", theme.Name)
                : L("Tema «%@», tuo: i cambiamenti restano qui.", theme.Name);
        }
        foreach (var preview in _previews)
        {
            preview.InvalidateVisual();
        }
        RefreshThemePage();
        // Lists are made again only for another theme.
        foreach (var (id, rebuild) in new (string, Action)[] { ("colours", RebuildColours), ("names", RebuildRules) })
        {
            if (_pages.ContainsKey(id) && _builtFor.GetValueOrDefault(id) != theme.Id)
            {
                _builtFor[id] = theme.Id;
                rebuild();
            }
        }
    }

    // Shared pieces

    private ThemePreview Preview(double height)
    {
        var preview = new ThemePreview(() => Palette, Settings, height) { HorizontalAlignment = HorizontalAlignment.Left };
        _previews.Add(preview);
        return preview;
    }

    private TextBlock ThemeNote()
    {
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left };
        _notes.Add(note);
        return note;
    }

    private static TextBlock Note(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>A row of the page: what it is on the left, the controls on the right, as Bifora's settings.</summary>
    private static Grid Rows(params (string? Label, Control Content)[] rows)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowSpacing = 10, ColumnSpacing = 10 };
        foreach (var (label, content) in rows)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var row = grid.RowDefinitions.Count - 1;
            if (label is not null)
            {
                var text = new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0) };
                Grid.SetRow(text, row);
                grid.Children.Add(text);
            }
            Grid.SetRow(content, row);
            Grid.SetColumn(content, 1);
            content.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(content);
        }
        return grid;
    }

    /// <summary>The heads of a list: what each row is, then light and dark.</summary>
    private static Grid Heads(string first, double width)
    {
        var grid = WellColumns(width);
        TextBlock Head(string text, int column)
        {
            var head = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeight.SemiBold, Opacity = 0.7 };
            Grid.SetColumn(head, column);
            return head;
        }
        grid.Children.Add(Head(first, 0));
        grid.Children.Add(Head(L("Chiaro"), 1));
        grid.Children.Add(Head(L("Scuro"), 3));
        grid.Margin = new Thickness(8, 0, 8, 0);
        return grid;
    }

    /// <summary>The columns of a row with wells: the thing, light well and its value, dark well and its value, a button.</summary>
    private static Grid WellColumns(double first) =>
        new() { ColumnDefinitions = new ColumnDefinitions($"{first},{WellWidth},{ValueWidth},{WellWidth},{ValueWidth},Auto"), ColumnSpacing = 6 };

    private const double WellWidth = 56;
    private const double ValueWidth = 80;

    private static ScrollViewer Scrolling(Control content, double height) => new()
    {
        Content = content,
        Height = height,
        Width = 520,
        HorizontalAlignment = HorizontalAlignment.Left,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        BorderBrush = Brushes.Gray,
        BorderThickness = new Thickness(0.5),
        Padding = new Thickness(8, 6),
    };

    /// <summary>
    /// A colour well: Avalonia's colour picker, with the value written next
    /// to it, to read and to type; an empty value is the system's colour.
    /// </summary>
    private (ColorPicker Well, TextBox Value) Well(ThemeRole role, string? hex, bool dark, Action<string?> changed)
    {
        var well = new ColorPicker
        {
            Color = Shown(role, hex, dark),
            Width = WellWidth,
            Height = 24,
            IsAlphaEnabled = true,
            IsAlphaVisible = true,
            IsAccentColorsVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(well, dark ? L("Scuro") : L("Chiaro"));
        var value = new TextBox
        {
            Text = hex ?? "",
            Width = ValueWidth,
            FontSize = 11,
            FontFamily = new FontFamily(MainWindow.DefaultMonospace()),
            PlaceholderText = L("sistema"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        well.ColorChanged += (_, e) =>
        {
            if (_filling)
            {
                return;
            }
            var chosen = Hex(e.NewColor);
            _filling = true;
            value.Text = chosen;
            _filling = false;
            changed(chosen);
        };
        void Typed()
        {
            if (_filling)
            {
                return;
            }
            var text = (value.Text ?? "").Trim();
            if (text.Length > 0 && ThemeColor.Components(text) is null)
            {
                // Not a colour: the field shows what is there.
                _filling = true;
                value.Text = hex ?? "";
                _filling = false;
                _dialogs.Beep();
                return;
            }
            var typed = text.Length == 0 ? null : text.StartsWith('#') ? text.ToUpperInvariant() : "#" + text.ToUpperInvariant();
            hex = typed;
            _filling = true;
            value.Text = typed ?? "";
            well.Color = Shown(role, typed, dark);
            _filling = false;
            changed(typed);
        }
        value.LostFocus += (_, _) => Typed();
        value.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                Typed();
                e.Handled = true;
            }
        };
        return (well, value);
    }

    // Theme

    private static readonly string[] Modes = ["system", "light", "dark"];
    private ComboBox? _themes;
    private ComboBox? _mode;
    private ComboBox? _header;
    private Button? _rename;
    private Button? _delete;
    private List<string?> _themeIds = [];

    private Control ThemePage()
    {
        _mode = new ComboBox { ItemsSource = new[] { L("Come il sistema"), L("Chiaro"), L("Scuro") }, MinWidth = 220 };
        _mode.SelectionChanged += (_, _) =>
        {
            if (!_filling && _mode.SelectedIndex >= 0)
            {
                SetMode(Modes[_mode.SelectedIndex]);
            }
        };
        _themes = new ComboBox { MinWidth = 220 };
        _themes.SelectionChanged += (_, _) =>
        {
            if (!_filling && _themes.SelectedIndex >= 0 && _themes.SelectedIndex < _themeIds.Count && _themeIds[_themes.SelectedIndex] is { } id && id != Settings.ThemeId)
            {
                Select(id);
            }
        };
        Button Make(string text, Func<Task> action)
        {
            var button = new Button { Content = text, Padding = new Thickness(10, 3) };
            button.Click += async (_, _) => await action();
            return button;
        }
        _rename = Make(L("Rinomina…"), Rename);
        _delete = Make(L("Elimina…"), Delete);
        var buttons = new WrapPanel
        {
            Children =
            {
                Make(L("Duplica"), () =>
                {
                    Duplicate();
                    return Task.CompletedTask;
                }),
                _rename, _delete, Make(L("Importa…"), ImportChosen), Make(L("Esporta…"), ExportChosen),
            },
        };
        foreach (var child in buttons.Children)
        {
            child.Margin = new Thickness(0, 0, 6, 4);
        }
        var rows = new List<(string?, Control)>
        {
            (L("Aspetto:"), _mode),
            (L("Tema:"), _themes),
            (null, buttons),
            (null, ThemeNote()),
            (L("Anteprima:"), Preview(190)),
        };
        _header = new ComboBox { ItemsSource = Enum.GetValues<HeaderStyle>().Select(HeaderTitle).ToList(), MinWidth = 220 };
        ToolTip.SetTip(_header, L("Come si distinguono dalle schede il menu dei luoghi e la stella dei segnalibri. I loro colori si scelgono nella pagina Colori."));
        _header.SelectionChanged += (_, _) =>
        {
            if (!_filling && _header.SelectedIndex >= 0)
            {
                Settings.HeaderStyle = (HeaderStyle)_header.SelectedIndex;
                Applied();
            }
        };
        rows.Add((L("Intestazione:"), _header));
        if (Workspace.HasCloudStates)
        {
            rows.Add((L("Cloud:"), CloudBox()));
        }
        return Rows([.. rows]);
    }

    /// <summary>The marks on the icons of the files of the cloud, on or off; not on Linux, which tells nothing of them.</summary>
    private CheckBox CloudBox()
    {
        var box = new CheckBox
        {
            Content = OperatingSystem.IsMacOS()
                ? L("Segna sulle icone i file solo nel cloud e quelli su questo Mac")
                : L("Segna sulle icone i file solo nel cloud e quelli su questo computer"),
            IsChecked = Settings.ShowsCloudState,
        };
        ToolTip.SetTip(box, L("Nelle cartelle di iCloud Drive, OneDrive e degli altri servizi: una nuvoletta o una spunta."));
        box.IsCheckedChanged += (_, _) => _workspace.SetShowsCloudState(box.IsChecked == true);
        return box;
    }

    private void RefreshThemePage()
    {
        if (_themes is null || _mode is null || _header is null)
        {
            return;
        }
        _filling = true;
        _mode.SelectedIndex = Settings.Appearance switch { "light" => 1, "dark" => 2, _ => 0 };
        _header.SelectedIndex = (int)Settings.HeaderStyle;
        // The ready-made themes, a line, the user's.
        var items = new List<object>();
        _themeIds = [];
        foreach (var theme in CoreTheme.BuiltIn)
        {
            items.Add(new ComboBoxItem { Content = theme.Name });
            _themeIds.Add(theme.Id);
        }
        if (Settings.UserThemes.Count > 0)
        {
            items.Add(new ComboBoxItem { Content = new Separator { Margin = new Thickness(0) }, IsEnabled = false, MinHeight = 6, Padding = new Thickness(4, 2) });
            _themeIds.Add(null);
            foreach (var theme in Settings.UserThemes)
            {
                items.Add(new ComboBoxItem { Content = theme.Name });
                _themeIds.Add(theme.Id);
            }
        }
        _themes.ItemsSource = items;
        _themes.SelectedIndex = Math.Max(0, _themeIds.IndexOf(Current.Id));
        _filling = false;
        _rename!.IsEnabled = !Current.IsBuiltIn;
        _delete!.IsEnabled = !Current.IsBuiltIn;
    }

    /// <summary>"system", "light" or "dark".</summary>
    public void SetMode(string mode)
    {
        Settings.Appearance = mode;
        Applied();
    }

    public void SelectTheme(string id) => Select(id);

    public void Duplicate()
    {
        var current = Current;
        var copy = current with { Id = Guid.NewGuid().ToString("N"), Name = ThemeLibrary.UniqueName(L("%@ (copia)", current.Name), All()) };
        Settings.UserThemes.Add(copy);
        Select(copy.Id);
    }

    public async Task Rename()
    {
        var theme = Current;
        if (theme.IsBuiltIn)
        {
            return;
        }
        var name = (await _dialogs.AskText(L("Rinomina il tema"), L("Nuovo nome:"), theme.Name, L("Rinomina")))?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return;
        }
        Store(theme with { Name = ThemeLibrary.UniqueName(name, All().Where(t => t.Id != theme.Id)) });
    }

    public async Task Delete()
    {
        var theme = Current;
        if (theme.IsBuiltIn || !await _dialogs.Confirm(L("Eliminare il tema «%@»?", theme.Name), L("Trifora torna al tema Sistema."), L("Elimina"), destructive: true))
        {
            return;
        }
        Settings.UserThemes.RemoveAll(t => t.Id == theme.Id);
        Select(CoreTheme.SystemId);
    }

    /// <summary>Writes the theme in use to a file, as JSON Bifora reads too.</summary>
    public Task Export(string path) => File.WriteAllTextAsync(path, ThemeLibrary.Encode([Current]));

    /// <summary>Reads a theme from a file and puts it in use, with a name of its own; a file that holds none is refused.</summary>
    public async Task<bool> Import(string path)
    {
        Theme? theme;
        try
        {
            theme = ThemeLibrary.Import(await File.ReadAllTextAsync(path), Guid.NewGuid().ToString("N"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowError(e.Message);
            return false;
        }
        if (theme is null)
        {
            await _dialogs.Inform(L("Non è un tema"), L("«%@» non contiene un tema di Bifora o di Trifora.", Path.GetFileName(path)));
            return false;
        }
        Settings.UserThemes.Add(theme with { Name = ThemeLibrary.UniqueName(theme.Name, All()) });
        Select(theme.Id);
        return true;
    }

    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private async Task ExportChosen()
    {
        if (Storage is not { } storage)
        {
            return;
        }
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions { SuggestedFileName = Current.Name + ".json", DefaultExtension = "json" });
        if (file?.TryGetLocalPath() is { } target)
        {
            try
            {
                await Export(target);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                await _dialogs.ShowError(e.Message);
            }
        }
    }

    private async Task ImportChosen()
    {
        if (Storage is not { } storage)
        {
            return;
        }
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = false,
            Title = L("Un tema di Bifora o di Trifora, esportato in un file JSON."),
            FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }, FilePickerFileTypes.All],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } source)
        {
            await Import(source);
        }
    }

    // Colours

    private readonly StackPanel _colours = new() { Spacing = 4 };

    private Control ColoursPage() => Rows(
        (null, ThemeNote()),
        (L("Anteprima:"), Preview(150)),
        (L("Colori:"), new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Note(L("Il colore di ogni parte di Trifora, per l'aspetto chiaro e per quello scuro. ↺ torna al colore del sistema.")),
                Heads(L("Parte"), 170),
                Scrolling(_colours, 260),
            },
        }));

    private void RebuildColours()
    {
        _filling = true;
        _colours.Children.Clear();
        var theme = Current;
        foreach (var group in Enum.GetValues<ThemeRoleGroup>())
        {
            _colours.Children.Add(new TextBlock { Text = GroupTitle(group), FontWeight = FontWeight.Bold, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });
            foreach (var role in Enum.GetValues<ThemeRole>().Where(r => r.Group() == group))
            {
                var value = theme.Color(role);
                var row = WellColumns(170);
                var label = new TextBlock { Text = RoleTitle(role), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                var reset = new Button { Content = "↺", Padding = new Thickness(6, 0), IsEnabled = value is not null, VerticalAlignment = VerticalAlignment.Center };
                ToolTip.SetTip(reset, L("Torna al colore del sistema"));
                reset.Click += (_, _) => ResetColor(role);
                var (light, lightValue) = Well(role, value?.Light, dark: false, hex => SetColor(role, dark: false, hex, reset));
                var (dark, darkValue) = Well(role, value?.Dark, dark: true, hex => SetColor(role, dark: true, hex, reset));
                Control[] cells = [label, light, lightValue, dark, darkValue, reset];
                for (var i = 0; i < cells.Length; i++)
                {
                    Grid.SetColumn(cells[i], i);
                    row.Children.Add(cells[i]);
                }
                row.Tag = role;
                _colours.Children.Add(row);
            }
        }
        _filling = false;
    }

    private void SetColor(ThemeRole role, bool dark, string? hex, Button? reset = null)
    {
        var theme = Editable();
        var old = theme.Color(role) ?? new ThemeColor(null, null);
        var updated = dark ? old with { Dark = hex } : old with { Light = hex };
        theme = theme.WithColor(role, updated);
        Store(theme);
        if (reset is not null)
        {
            reset.IsEnabled = theme.Color(role) is not null;
        }
    }

    /// <summary>Sets a colour as a well does; null is the system's.</summary>
    public void SetColor(ThemeRole role, bool dark, Color? color) => SetColor(role, dark, color is { } c ? Hex(c) : null);

    /// <summary>↺: the role goes back to the colour of the system, light and dark.</summary>
    public void ResetColor(ThemeRole role)
    {
        Store(Editable().WithColor(role, null));
        RebuildColours();
    }

    /// <summary>The wells of a role on the Colours page, light and dark (tests).</summary>
    internal (ColorPicker Light, ColorPicker Dark)? Wells(ThemeRole role) =>
        _colours.Children.OfType<Grid>().FirstOrDefault(g => Equals(g.Tag, role)) is { } row
            ? ((ColorPicker)row.Children[1], (ColorPicker)row.Children[3])
            : null;

    // Name colours

    private readonly StackPanel _rules = new() { Spacing = 4 };

    private Control NamesPage()
    {
        var add = new Button { Content = L("Aggiungi regola"), Padding = new Thickness(10, 3) };
        add.Click += (_, _) => AddRule();
        return Rows(
            (null, ThemeNote()),
            (L("Anteprima:"), Preview(170)),
            (L("Regole:"), new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    Note(L("I file il cui nome corrisponde a un modello (come *.zip;*.7z) sono scritti nel suo colore; vale la prima regola che corrisponde.")),
                    Heads(L("Modelli"), 170),
                    Scrolling(_rules, 180),
                    add,
                },
            }));
    }

    private void RebuildRules()
    {
        _filling = true;
        _rules.Children.Clear();
        var theme = Current;
        if (theme.Files.Count == 0)
        {
            _rules.Children.Add(new TextBlock { Text = L("Nessuna regola: i nomi hanno il colore dei nomi."), FontSize = 12, Opacity = 0.7 });
        }
        for (var index = 0; index < theme.Files.Count; index++)
        {
            var rule = theme.Files[index];
            var at = index;
            var row = WellColumns(170);
            var patterns = new TextBox { Text = rule.Patterns, FontSize = 12, PlaceholderText = "*.zip;*.7z", VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(patterns, rule.Patterns);
            void Edited()
            {
                if (!_filling)
                {
                    SetRulePatterns(at, patterns.Text ?? "");
                }
            }
            patterns.LostFocus += (_, _) => Edited();
            patterns.KeyDown += (_, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter)
                {
                    Edited();
                    e.Handled = true;
                }
            };
            var remove = new Button { Content = "−", Padding = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(remove, L("Togli la regola"));
            remove.Click += (_, _) => RemoveRule(at);
            var (light, lightValue) = Well(ThemeRole.Text, rule.Color.Light, dark: false, hex => SetRuleColor(at, dark: false, hex));
            var (dark, darkValue) = Well(ThemeRole.Text, rule.Color.Dark, dark: true, hex => SetRuleColor(at, dark: true, hex));
            Control[] cells = [patterns, light, lightValue, dark, darkValue, remove];
            for (var i = 0; i < cells.Length; i++)
            {
                Grid.SetColumn(cells[i], i);
                row.Children.Add(cells[i]);
            }
            _rules.Children.Add(row);
        }
        _filling = false;
    }

    /// <summary>A new rule for <c>*.md</c>, in a colour that reads well on the theme's background.</summary>
    public void AddRule()
    {
        var theme = Editable();
        Store(theme with { Files = [.. theme.Files, new FileColorRule("*.md", ThemeLibrary.NewRuleColor(theme))] });
        RebuildRules();
    }

    public void RemoveRule(int index)
    {
        var theme = Editable();
        if (index < 0 || index >= theme.Files.Count)
        {
            return;
        }
        Store(theme with { Files = theme.Files.Where((_, i) => i != index).ToList() });
        RebuildRules();
    }

    /// <summary>New patterns for a rule; none removes it.</summary>
    public void SetRulePatterns(int index, string patterns)
    {
        var text = patterns.Trim();
        if (index < 0 || index >= Current.Files.Count || text == Current.Files[index].Patterns)
        {
            return;
        }
        if (text.Length == 0)
        {
            RemoveRule(index);
            return;
        }
        var theme = Editable();
        Store(theme with { Files = theme.Files.Select((r, i) => i == index ? r with { Patterns = text } : r).ToList() });
    }

    private void SetRuleColor(int index, bool dark, string? hex)
    {
        var theme = Editable();
        if (index < 0 || index >= theme.Files.Count)
        {
            return;
        }
        Store(theme with
        {
            Files = theme.Files.Select((r, i) => i != index ? r : r with { Color = dark ? r.Color with { Dark = hex } : r.Color with { Light = hex } }).ToList(),
        });
    }

    /// <summary>Sets the colour of a rule as its well does.</summary>
    public void SetRuleColor(int index, bool dark, Color color) => SetRuleColor(index, dark, Hex(color));

    // Fonts

    private Control FontsPage()
    {
        var families = Families();
        var fixedWidth = FixedWidthFamilies(families);
        var monoNote = L("Font di sistema a larghezza fissa");
        Control Row(IReadOnlyList<string> list, string system, string? family, double size, (int Low, int High) sizes, Action<string?, double> changed)
        {
            var familyBox = new ComboBox { ItemsSource = new[] { system }.Concat(list).ToList(), MinWidth = 240, MaxDropDownHeight = 360 };
            var index = family is null ? -1 : list.ToList().IndexOf(family);
            familyBox.SelectedIndex = index >= 0 ? index + 1 : 0;
            var points = Enumerable.Range(sizes.Low, sizes.High - sizes.Low + 1).ToList();
            var sizeBox = new ComboBox { ItemsSource = points.Select(p => $"{p} pt").ToList(), MinWidth = 90, MaxDropDownHeight = 360 };
            sizeBox.SelectedIndex = Math.Max(0, points.IndexOf((int)Math.Round(size)));
            void Update()
            {
                if (familyBox.SelectedIndex >= 0 && sizeBox.SelectedIndex >= 0)
                {
                    changed(familyBox.SelectedIndex == 0 ? null : list[familyBox.SelectedIndex - 1], points[sizeBox.SelectedIndex]);
                }
            }
            familyBox.SelectionChanged += (_, _) => Update();
            sizeBox.SelectionChanged += (_, _) => Update();
            return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { familyBox, sizeBox } };
        }
        var (plus, minus) = OperatingSystem.IsMacOS() ? ("⌘+", "⌘−") : ("Ctrl++", "Ctrl+−");
        return Rows(
            (L("Pannelli:"), Row(families, L("Font di sistema"), Settings.PanelFont, Settings.PanelFontSize, (9, 24), (f, s) => SetFont(FontKind.Panels, f, s))),
            (L("Riga di comando:"), Row(fixedWidth, monoNote, Settings.CommandFont, Settings.CommandFontSize, (9, 24), (f, s) => SetFont(FontKind.CommandLine, f, s))),
            (L("Visualizzatore:"), Row(fixedWidth, monoNote, Settings.ViewerFont, Settings.ViewerFontSize,
                ((int)AppSettings.SmallestViewerFontSize, (int)AppSettings.LargestViewerFontSize), (f, s) => SetFont(FontKind.Viewer, f, s))),
            (null, Note(L("Le righe dei pannelli crescono e calano con il loro font. Nel visualizzatore la dimensione si cambia anche con %1$@ e %2$@.", plus, minus))),
            (L("Anteprima:"), Preview(190)));
    }

    public enum FontKind { Panels, CommandLine, Viewer }

    /// <summary>A family (null for the system's) and a size for the panels, the command line or the viewer.</summary>
    public void SetFont(FontKind kind, string? family, double size)
    {
        switch (kind)
        {
            case FontKind.Panels:
                Settings.PanelFont = family;
                Settings.PanelFontSize = size;
                break;
            case FontKind.CommandLine:
                Settings.CommandFont = family;
                Settings.CommandFontSize = size;
                break;
            default:
                Settings.ViewerFont = family;
                Settings.ViewerFontSize = Math.Clamp(size, AppSettings.SmallestViewerFontSize, AppSettings.LargestViewerFontSize);
                break;
        }
        Applied();
    }

    private static List<string>? _families;

    /// <summary>The families of the system that can be drawn, found once: asking each font takes a moment.</summary>
    private static List<string> Families()
    {
        if (_families is { } known)
        {
            return known;
        }
        try
        {
            return _families = FontManager.Current.SystemFonts.Select(f => f.Name).Distinct()
                .Where(name => FontCheck.Probe(name).Usable).Order(StringComparer.CurrentCulture).ToList();
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>The families whose letters are all as wide.</summary>
    private static List<string> FixedWidthFamilies(IReadOnlyList<string> families) => families.Where(name => FontCheck.Probe(name).FixedPitch).ToList();

    // Names

    private static string HeaderTitle(HeaderStyle style) => style switch
    {
        HeaderStyle.Plain => L("Normale"),
        HeaderStyle.Soft => L("Colori tenui"),
        HeaderStyle.Full => L("Colori pieni"),
        HeaderStyle.Zone => L("Zona a parte"),
        HeaderStyle.Attached => L("Schede unite al percorso"),
        _ => L("Stella nella barra del percorso"),
    };

    private static string GroupTitle(ThemeRoleGroup group) => group switch
    {
        ThemeRoleGroup.Panels => L("Pannelli"),
        ThemeRoleGroup.Header => L("Intestazione"),
        ThemeRoleGroup.Git => "Git",
        ThemeRoleGroup.CommandLine => L("Riga di comando"),
        ThemeRoleGroup.Viewer => L("Visualizzatore"),
        _ => L("Colori del codice"),
    };

    public static string RoleTitle(ThemeRole role) => role switch
    {
        ThemeRole.PanelBackground => L("Sfondo"),
        ThemeRole.Text => L("Nomi"),
        ThemeRole.Folder => L("Cartelle"),
        ThemeRole.Dimmed => L("Nascosti e ignorati"),
        ThemeRole.Marked => L("Selezionati"),
        ThemeRole.Secret => L("Segreti"),
        ThemeRole.BrokenLink => L("Link interrotti"),
        ThemeRole.Cursor => L("Cursore"),
        ThemeRole.CursorInactive => L("Cursore, pannello inattivo"),
        ThemeRole.Recent => L("Modificati da poco"),
        ThemeRole.HeaderActive => L("Pannello attivo"),
        ThemeRole.HeaderInactive => L("Pannello inattivo"),
        ThemeRole.HeaderText => L("Testo del pannello attivo"),
        ThemeRole.Locations => L("Menu dei luoghi"),
        ThemeRole.Bookmarks => L("Segnalibri"),
        ThemeRole.GitStaged => L("Nello stage"),
        ThemeRole.GitUnstaged => L("Non nello stage"),
        ThemeRole.GitConflict => L("In conflitto"),
        ThemeRole.CommandBackground => L("Sfondo della riga di comando"),
        ThemeRole.CommandText => L("Testo della riga di comando"),
        ThemeRole.OutputBackground => L("Sfondo dell'output"),
        ThemeRole.OutputText => L("Testo dell'output"),
        ThemeRole.OutputCommand => L("Comandi nell'output"),
        ThemeRole.ViewerBackground => L("Sfondo del visualizzatore"),
        ThemeRole.ViewerText => L("Testo del visualizzatore"),
        ThemeRole.SyntaxComment => L("Commenti"),
        ThemeRole.SyntaxString => L("Stringhe"),
        ThemeRole.SyntaxNumber => L("Numeri"),
        ThemeRole.SyntaxKeyword => L("Parole chiave"),
        ThemeRole.SyntaxPreprocessor => L("Direttive"),
        ThemeRole.SyntaxTag => L("Tag e chiavi"),
        ThemeRole.SyntaxAttribute => L("Attributi"),
        ThemeRole.SyntaxHeading => L("Titoli e sezioni"),
        ThemeRole.SyntaxAdded => L("Righe aggiunte"),
        _ => L("Righe tolte"),
    };
}
