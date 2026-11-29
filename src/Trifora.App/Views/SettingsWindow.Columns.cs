using Avalonia.Controls;
using Avalonia.Layout;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

public sealed partial class SettingsWindow
{
    private ComboBox? _columnsSide;

    /// <summary>The columns of each side: ticked to show, in their order, moved with the buttons; how permissions and owners are written.</summary>
    /// <remarks>As Bifora's <c>ColumnSettings.swift</c>.</remarks>
    private Control ColumnsPage()
    {
        var settings = _workspace.Settings;
        var side = new ComboBox { ItemsSource = new[] { L("Sinistro"), L("Destro") }, SelectedIndex = 0, MinWidth = 160 };
        _columnsSide = side;
        var list = new ListBox { Height = 300 };
        Side Chosen() => side.SelectedIndex == 1 ? Side.Right : Side.Left;
        void Fill(SortKey? select = null)
        {
            var layout = _workspace.Columns(Chosen());
            // The name, then the columns shown in their order, then the others.
            var keys = new[] { SortKey.Name }.Concat(layout.Keys).Concat(SortKeys.All.Where(k => k != SortKey.Name && !layout.Contains(k))).ToList();
            var rows = keys.Select(key =>
            {
                var box = new CheckBox { Content = key.Title(), IsChecked = layout.Contains(key), IsEnabled = key != SortKey.Name, Tag = key };
                ToolTip.SetTip(box, key.Help());
                box.IsCheckedChanged += (_, _) =>
                {
                    var changed = _workspace.Columns(Chosen());
                    if (changed.Contains(key) != (box.IsChecked == true))
                    {
                        changed.Toggle(key);
                        _workspace.SetColumns(Chosen(), changed);
                        Fill(key);
                    }
                };
                return (Control)box;
            }).ToList();
            list.ItemsSource = rows;
            if (select is { } chosenKey)
            {
                list.SelectedItem = rows.FirstOrDefault(r => r.Tag is SortKey k && k == chosenKey);
            }
        }
        void Move(int offset)
        {
            if ((list.SelectedItem as Control)?.Tag is not SortKey key)
            {
                return;
            }
            var layout = _workspace.Columns(Chosen());
            var index = layout.Keys.ToList().IndexOf(key);
            var target = index + offset;
            if (index < 0 || target < 0 || target >= layout.Keys.Count)
            {
                return;
            }
            layout.Move(index, offset > 0 ? target + 1 : target);
            _workspace.SetColumns(Chosen(), layout);
            Fill(key);
        }
        side.SelectionChanged += (_, _) => Fill();
        Button Make(string text, Action action)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => action();
            return button;
        }
        void Restyle()
        {
            _workspace.SetColumns(Side.Left, _workspace.Columns(Side.Left));
            _workspace.SetColumns(Side.Right, _workspace.Columns(Side.Right));
        }
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                Make(L("Sposta su"), () => Move(-1)),
                Make(L("Sposta giù"), () => Move(1)),
                Make(L("Ripristina predefinite"), () =>
                {
                    _workspace.SetColumns(Chosen(), ColumnLayout.Standard);
                    Fill();
                }),
                Make(L("Copia nell'altro pannello"), () =>
                    _workspace.SetColumns(Chosen() == Side.Left ? Side.Right : Side.Left, _workspace.Columns(Chosen()))),
            },
        };
        Fill();
        var panel = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Label(L("Pannello:")), side,
                Label(L("Colonne:")), list, buttons,
                Note(L("Spunta le colonne da mostrare e trascinale per cambiarne l'ordine. Ogni pannello ha le sue colonne, uguali per tutte le sue schede; si scelgono anche con il tasto destro sulle intestazioni delle colonne.")),
            },
        };
        if (!OperatingSystem.IsWindows())
        {
            panel.Children.Add(Label(L("Permessi:")));
            panel.Children.Add(Choice<PermissionsStyle>(
                [(PermissionsStyle.Symbolic, L("Simboli (rwxr-xr-x)")), (PermissionsStyle.Octal, L("Numero ottale (755)"))],
                settings.PermissionsStyle, style =>
                {
                    settings.PermissionsStyle = style;
                    Restyle();
                }));
            panel.Children.Add(Label(L("Proprietario e gruppo:")));
            panel.Children.Add(Choice<OwnerStyle>(
                [(OwnerStyle.Name, L("Per nome")), (OwnerStyle.Number, L("Per numero (uid e gid)"))],
                settings.OwnerStyle, style =>
                {
                    settings.OwnerStyle = style;
                    Restyle();
                }));
        }
        return panel;
    }
}
