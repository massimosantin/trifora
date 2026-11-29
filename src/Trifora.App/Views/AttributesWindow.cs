using System.Globalization;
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
/// Tools → Change Attributes: the dates, the permission bits (the
/// attributes on Windows), the owner and the group of the marked files, or
/// of the one under the cursor. What the files share fills the form; only
/// what is changed is applied. A modal window over the main one.
/// </summary>
/// <remarks>As Bifora's <c>AttributesSheet.swift</c>, without Finder tags.</remarks>
public sealed class AttributesWindow : Window
{
    private const string DateFormat = "yyyy-MM-dd HH:mm:ss";

    private readonly AttributesSession _session;
    private readonly CheckBox _modifiedOn = new() { Content = L("Modificato:") };
    private readonly CheckBox _createdOn = new() { Content = L("Creato:") };
    private readonly TextBox _modified = new() { Width = 190, PlaceholderText = DateFormat };
    private readonly TextBox _created = new() { Width = 190, PlaceholderText = DateFormat };
    private readonly TextBox _octal = new() { Width = 60, MaxLength = 3 };
    private readonly Dictionary<int, MixedBox> _bits = [];
    private readonly Dictionary<FileAttributes, MixedBox> _flags = [];
    private readonly ComboBox _owner = new() { MinWidth = 240 };
    private readonly ComboBox _group = new() { MinWidth = 240 };
    private readonly List<uint?> _ownerIds = [];
    private readonly List<uint?> _groupIds = [];
    private readonly CheckBox _recursive = new() { Content = L("Anche il contenuto delle cartelle") };
    private readonly TextBlock _error = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, IsVisible = false, MaxWidth = 480 };
    private bool _filling;

    public AttributesWindow(AttributesSession session)
    {
        _session = session;
        Title = session.Title;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto"), RowSpacing = 8, ColumnSpacing = 10 };
        var row = 0;
        void Row(Control label, Control control)
        {
            form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            label.HorizontalAlignment = label is CheckBox ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(label, row);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            form.Children.Add(label);
            form.Children.Add(control);
            row++;
        }

        // Dates
        var differ = session.Files.Count > 1 ? L("Le date dei file sono diverse: spunta per dare a tutti questa.") : null;
        ShowDates();
        if (session.Shared.Modified is null)
        {
            ToolTip.SetTip(_modifiedOn, differ);
        }
        if (session.Shared.Created is null)
        {
            ToolTip.SetTip(_createdOn, differ);
        }
        _modifiedOn.IsCheckedChanged += (_, _) => session.ModifiedOn = _modifiedOn.IsChecked == true;
        _createdOn.IsCheckedChanged += (_, _) => session.CreatedOn = _createdOn.IsChecked == true;
        _modified.TextChanged += (_, _) => DateEdited(_modified, _modifiedOn, date => session.Modified = date);
        _created.TextChanged += (_, _) => DateEdited(_created, _createdOn, date => session.Created = date);
        var now = new Button { Content = L("Adesso"), VerticalAlignment = VerticalAlignment.Center };
        now.Click += (_, _) => SetNow();
        Row(_modifiedOn, Line(_modified, now));
        if (AttributesSession.CanSetCreated)
        {
            Row(_createdOn, _created);
        }

        if (AttributesSession.HasPermissions)
        {
            // Owner, group, others × read, write, execute.
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"), ColumnSpacing = 14 };
            void Put(Control control, int r, int c)
            {
                control.HorizontalAlignment = c == 0 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
                control.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(control, r);
                Grid.SetColumn(control, c);
                grid.Children.Add(control);
            }
            string[] columns = [L("Lettura"), L("Scrittura"), L("Esecuzione")];
            for (var c = 0; c < 3; c++)
            {
                Put(new TextBlock { Text = columns[c] }, 0, c + 1);
            }
            string[] rows = [L("Proprietario"), L("Gruppo"), L("Altri")];
            for (var r = 0; r < 3; r++)
            {
                Put(new TextBlock { Text = rows[r] }, r + 1, 0);
                for (var c = 0; c < 3; c++)
                {
                    var bit = ChangeAttributes.PermissionBits[r * 3 + c];
                    var box = new MixedBox(session.Bits[bit], value =>
                    {
                        session.Bits[bit] = value;
                        ShowOctal();
                    });
                    _bits[bit] = box;
                    Put(box.Control, r + 1, c + 1);
                }
            }
            Row(ToolViews.Label(L("Permessi:")), grid);
            _octal.FontFamily = new FontFamily(MainWindow.DefaultMonospace());
            _octal.TextChanged += (_, _) =>
            {
                if (!_filling && session.SetOctal(_octal.Text ?? ""))
                {
                    foreach (var (bit, box) in _bits)
                    {
                        box.Set(session.Bits[bit]);
                    }
                }
            };
            Row(new Border(), _octal);
            ShowOctal();

            Fill(_owner, _ownerIds, session.Users, session.Shared.Owner);
            Fill(_group, _groupIds, session.Groups, session.Shared.Group);
            ToolTip.SetTip(_owner, L("Dare i file a un altro utente richiede la password di un amministratore."));
            ToolTip.SetTip(_group, L("Senza password si possono dare solo ai gruppi di cui fai parte."));
            _owner.SelectionChanged += (_, _) => session.Owner = _owner.SelectedIndex >= 0 ? _ownerIds[_owner.SelectedIndex] : session.Shared.Owner;
            _group.SelectionChanged += (_, _) => session.Group = _group.SelectedIndex >= 0 ? _groupIds[_group.SelectedIndex] : session.Shared.Group;
            Row(ToolViews.Label(L("Proprietario:")), _owner);
            Row(ToolViews.Label(L("Gruppo:")), _group);
        }
        else
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            foreach (var flag in ChangeAttributes.WindowsAttributes)
            {
                var box = new MixedBox(session.Flags[flag], value => session.Flags[flag] = value, FlagName(flag));
                _flags[flag] = box;
                line.Children.Add(box.Control);
            }
            Row(ToolViews.Label(L("Attributi:")), line);
        }

        _recursive.IsVisible = session.HasFolders;
        ToolTip.SetTip(_recursive, L("Date, permessi, proprietario, gruppo ed etichette vanno anche a tutto ciò che le cartelle contengono."));
        _recursive.IsCheckedChanged += (_, _) => session.Recursive = _recursive.IsChecked == true;

        var cancel = new Button { Content = L("Annulla"), IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();
        var apply = new Button { Content = L("Applica"), IsDefault = true, MinWidth = 80 };
        apply.Classes.Add("accent");
        apply.Click += (_, _) => Apply();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, apply } };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = session.Title, FontWeight = FontWeight.SemiBold, FontSize = 15 },
                form, _recursive, _error, buttons,
            },
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
    }

    public AttributesSession Session => _session;

    private static StackPanel Line(params Control[] controls)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var control in controls)
        {
            line.Children.Add(control);
        }
        return line;
    }

    private static string FlagName(FileAttributes flag) => flag switch
    {
        FileAttributes.ReadOnly => L("Sola lettura"),
        FileAttributes.Hidden => L("Nascosto"),
        FileAttributes.System => L("Di sistema"),
        _ => L("Archivio"),
    };

    /// <summary>The users or the groups, the files' one chosen; when the files differ, a first item that leaves each as it is.</summary>
    private static void Fill(ComboBox box, List<uint?> ids, IReadOnlyList<Account> accounts, uint? current)
    {
        var titles = new List<string>();
        ids.Clear();
        if (current is null)
        {
            titles.Add(L("Diversi: restano come sono"));
            ids.Add(null);
        }
        foreach (var account in accounts)
        {
            var full = account.FullName.Trim();
            titles.Add(account.Name + (full.Length == 0 || full == account.Name ? "" : $" ({full})"));
            ids.Add(account.Id);
        }
        box.ItemsSource = titles;
        box.SelectedIndex = Math.Max(0, ids.IndexOf(current));
    }

    /// <summary>A date typed: once it is one, it is taken and its box ticked.</summary>
    private void DateEdited(TextBox box, CheckBox on, Action<DateTime> set)
    {
        // Only what is typed: the text put there is not an edit.
        if (_filling || box.Text == box.Tag as string)
        {
            return;
        }
        if (DateTime.TryParseExact((box.Text ?? "").Trim(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date))
        {
            set(DateTime.SpecifyKind(date, DateTimeKind.Local));
            on.IsChecked = true;
            box.ClearValue(TextBox.ForegroundProperty);
        }
        else
        {
            box.Foreground = Brushes.Firebrick;
        }
    }

    /// <summary>Both dates to now, ticked.</summary>
    private void SetNow()
    {
        _session.SetNow();
        ShowDates();
        _modifiedOn.IsChecked = _session.ModifiedOn;
        _createdOn.IsChecked = _session.CreatedOn;
    }

    private void ShowDates()
    {
        _filling = true;
        foreach (var (box, date) in new[] { (_modified, _session.Modified), (_created, _session.Created) })
        {
            box.Text = date.ToString(DateFormat, CultureInfo.InvariantCulture);
            box.Tag = box.Text;
            box.ClearValue(TextBox.ForegroundProperty);
        }
        _filling = false;
    }

    private void ShowOctal()
    {
        _filling = true;
        _octal.Text = _session.Octal;
        _filling = false;
    }

    private void Apply()
    {
        if (_session.Apply())
        {
            Close();
            return;
        }
        // The error is shown here, and the window stays.
        _error.Text = _session.Error;
        _error.IsVisible = true;
    }

    /// <summary>
    /// A box that may start half ticked, when the files differ: a click on
    /// it ticks it, as in Bifora, rather than going back to half.
    /// </summary>
    private sealed class MixedBox
    {
        private bool _mixed;
        private bool _setting;

        public MixedBox(bool? value, Action<bool> changed, string? title = null)
        {
            Control = new CheckBox { Content = title, IsChecked = value, MinWidth = 0 };
            _mixed = value is null;
            Control.Click += (_, _) =>
            {
                if (_setting)
                {
                    return;
                }
                if (_mixed)
                {
                    _mixed = false;
                    _setting = true;
                    Control.IsChecked = true;
                    _setting = false;
                }
                changed(Control.IsChecked == true);
            };
        }

        public CheckBox Control { get; }

        public void Set(bool? value)
        {
            _setting = true;
            Control.IsChecked = value;
            _mixed = value is null;
            _setting = false;
        }
    }
}
