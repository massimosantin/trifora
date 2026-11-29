using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

public sealed partial class SettingsWindow
{
    /// <summary>The examples Add offers, each a name and a command, as Bifora's, for the tools of each system.</summary>
    private static IReadOnlyList<(string Name, string Command)> CommandExamples() => OperatingSystem.IsWindows()
        ?
        [
            (L("Apri in Visual Studio Code"), "code {files}"),
            (L("Confronta con il file dell'altro pannello"), "fc.exe {file} {otherFile}"),
        ]
        :
        [
            (L("Apri in Visual Studio Code"), "code {files}"),
            (L("Copia nell'altro pannello con rsync"), "rsync -av --progress {files} {other}"),
            (L("Archivio tar.gz"), "tar czf {ask:" + L("Nome dell'archivio") + "}.tar.gz {files}"),
            (L("Confronta con il file dell'altro pannello"), "diff -u {file} {otherFile}"),
            (L("Rendi eseguibile ed esegui"), "chmod +x {file} && {file}"),
        ];

    /// <summary>The keys of the first nine commands, as the menus write them.</summary>
    internal static string UserCommandKeysText()
    {
        var first = Commands.Info(CommandId.UserCommand1).Gesture!;
        var text = Commands.Describe(first);
        return text[..^1] + "1…9";
    }

    /// <summary>
    /// Settings → Commands: the list of the user's commands, and the one chosen
    /// in it to edit, with what it would run now.
    /// </summary>
    /// <remarks>As Bifora's <c>UserCommandsSettingsViewController</c>.</remarks>
    private Control CommandsPage()
    {
        var commands = _workspace.UserCommands.ToList();
        var list = new ListBox { Height = 170 };
        var name = new TextBox { PlaceholderText = L("Come appare nel menu"), MinWidth = 400 };
        var command = new TextBox { PlaceholderText = "code {files}", MinWidth = 400, FontFamily = new FontFamily(MainWindow.DefaultMonospace()) };
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxLines = 3, FontSize = 11, MinHeight = 44, FontFamily = new FontFamily(MainWindow.DefaultMonospace()) };
        var terminal = OperatingSystem.IsMacOS() ? L("Nel Terminale") : L("In un terminale");
        var modes = new[] { (UserCommandMode.Console, L("Nel pannello dei comandi")), (UserCommandMode.Terminal, terminal), (UserCommandMode.Background, L("In secondo piano")) };
        var mode = new ComboBox { ItemsSource = modes.Select(m => m.Item2).ToList(), MinWidth = 260 };
        ToolTip.SetTip(mode, L("Nel pannello dei comandi l'output si vede sotto i pannelli; nel Terminale per i programmi che fanno domande; in secondo piano si vede solo se non riesce."));
        var asks = new CheckBox { Content = L("Chiedi prima di eseguirlo") };
        ToolTip.SetTip(asks, L("Mostra il comando completo, con i file al posto dei segnaposto, e chiede conferma."));
        var remove = new Button { Content = L("Rimuovi") };
        var up = new Button { Content = L("Sposta su") };
        var down = new Button { Content = L("Sposta giù") };
        var loading = false;

        int Row() => list.SelectedIndex;

        void Save() => _workspace.SetUserCommands(commands);

        string KeyOf(int index) => UserCommandKeys.Command(index) is { } id && Commands.Info(id).Gesture is { } gesture ? Commands.Describe(gesture) : "";

        void Reload(int select)
        {
            loading = true;
            list.ItemsSource = commands.Select((c, i) => new DockPanel
            {
                Children =
                {
                    new TextBlock { Text = KeyOf(i), Width = 90, Opacity = 0.6, [DockPanel.DockProperty] = Dock.Left },
                    new TextBlock { Text = c.Name, Width = 190, TextTrimming = TextTrimming.CharacterEllipsis, [DockPanel.DockProperty] = Dock.Left },
                    new TextBlock { Text = c.Command, Opacity = 0.7, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = new FontFamily(MainWindow.DefaultMonospace()) },
                },
            }).ToList();
            list.SelectedIndex = select >= 0 && select < commands.Count ? select : -1;
            loading = false;
            Load();
        }

        // The fields show the command chosen in the list.
        void Load()
        {
            loading = true;
            var chosen = Row() >= 0 && Row() < commands.Count ? commands[Row()] : null;
            name.Text = chosen?.Name ?? "";
            command.Text = chosen?.Command ?? "";
            mode.SelectedIndex = Math.Max(0, Array.FindIndex(modes, m => m.Item1 == chosen?.Mode));
            asks.IsChecked = chosen?.AsksFirst == true;
            foreach (var control in new Control[] { name, command, mode, asks, remove })
            {
                control.IsEnabled = chosen is not null;
            }
            up.IsEnabled = Row() > 0;
            down.IsEnabled = Row() >= 0 && Row() < commands.Count - 1;
            loading = false;
            UpdatePreview();
        }

        // What the command would run with the panels as they are now.
        void UpdatePreview()
        {
            preview.ClearValue(TextBlock.ForegroundProperty);
            preview.Opacity = 0.7;
            if (Row() < 0 || Row() >= commands.Count)
            {
                preview.Text = commands.Count == 0 ? L("Nessun comando: Aggiungi ne crea uno, anche da un esempio.") : "";
                return;
            }
            var template = commands[Row()].Command;
            var unknown = UserCommandTemplate.UnknownPlaceholders(template);
            if (unknown.Count > 0)
            {
                preview.Text = L("Segnaposto sconosciuti: %@", string.Join(", ", unknown.Select(u => "{" + u + "}")));
                preview.Foreground = Brushes.Firebrick;
                preview.Opacity = 1;
                return;
            }
            try
            {
                var line = UserCommandTemplate.Expand(template, _workspace.UserCommandContext(), text => ShellQuote.For(_workspace.Shell.Family, text), question => "‹" + question + "›");
                preview.Text = L("Adesso eseguirebbe: %@", line);
            }
            catch (UserCommandException e)
            {
                preview.Text = L("Adesso non si può eseguire: %@", e.Message);
                preview.Foreground = Brushes.DarkOrange;
                preview.Opacity = 1;
            }
        }

        void Edited()
        {
            if (loading || Row() < 0 || Row() >= commands.Count)
            {
                return;
            }
            commands[Row()] = new UserCommand(name.Text ?? "", command.Text ?? "", modes[Math.Max(0, mode.SelectedIndex)].Item1, asks.IsChecked == true);
            Save();
            Reload(Row());
        }

        list.SelectionChanged += (_, _) =>
        {
            if (!loading)
            {
                Load();
            }
        };
        name.TextChanged += (_, _) => Edited();
        command.TextChanged += (_, _) => Edited();
        mode.SelectionChanged += (_, _) => Edited();
        asks.IsCheckedChanged += (_, _) => Edited();

        void Add(UserCommand added, bool focusCommand)
        {
            commands.Add(added);
            Save();
            Reload(commands.Count - 1);
            (focusCommand ? command : name).Focus();
        }
        var examples = new List<Control> { PaneView.Item(L("Comando vuoto"), () => Add(new UserCommand(L("Nuovo comando"), ""), false)), new Separator() };
        foreach (var (title, line) in CommandExamples())
        {
            var item = PaneView.Item(title, () => Add(new UserCommand(title, line), true));
            ToolTip.SetTip(item, line);
            examples.Add(item);
        }
        var add = new Button { Content = L("Aggiungi") + " ▾", Flyout = new MenuFlyout { ItemsSource = examples } };
        remove.Click += (_, _) =>
        {
            var index = Row();
            if (index >= 0 && index < commands.Count)
            {
                commands.RemoveAt(index);
                Save();
                Reload(Math.Min(index, commands.Count - 1));
            }
        };
        void Move(int offset)
        {
            var index = Row();
            var target = index + offset;
            if (index < 0 || target < 0 || target >= commands.Count)
            {
                return;
            }
            (commands[index], commands[target]) = (commands[target], commands[index]);
            Save();
            Reload(target);
        }
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);

        // The panels may have moved since the page was shown: the preview follows them.
        Activated += (_, _) => UpdatePreview();

        Reload(commands.Count > 0 ? 0 : -1);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto"), Margin = new Thickness(0, 10, 0, 0) };
        void Place(Control control, int row, int column)
        {
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            control.Margin = new Thickness(column == 0 ? 0 : 8, 3);
            if (column == 0)
            {
                control.VerticalAlignment = VerticalAlignment.Center;
                control.HorizontalAlignment = HorizontalAlignment.Right;
            }
            grid.Children.Add(control);
        }
        Place(new TextBlock { Text = L("Nome:") }, 0, 0);
        Place(name, 0, 1);
        Place(new TextBlock { Text = L("Comando:") }, 1, 0);
        Place(command, 1, 1);
        Place(preview, 2, 1);
        Place(new TextBlock { Text = L("Si esegue:") }, 3, 0);
        Place(mode, 3, 1);
        Place(asks, 4, 1);
        return new StackPanel
        {
            Spacing = 6,
            Children =
            {
                list,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { add, remove, up, down } },
                grid,
                Note(L("Segnaposto: {files} i file segnati (o quello sotto il cursore), {file} quello sotto il cursore, {name}, {base} e {ext} il suo nome, {dir} la cartella del pannello, {other} quella dell'altro, {otherFile} il file sotto il cursore dell'altro, {repo} la radice del repository, {ask:Domanda} un valore chiesto al momento. Vanno scritti senza virgolette: Trifora le mette da sé. I primi nove comandi si eseguono con %@, tutti dal menu Comandi → Comandi personali.", UserCommandKeysText())),
            },
        };
    }
}
