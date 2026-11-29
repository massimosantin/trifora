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
/// File → Multi-Rename (Ctrl+M): many files renamed at once, with a preview
/// of every new name before anything is touched, as Total Commander's
/// Multi-Rename Tool. A modal window over the main one.
/// </summary>
/// <remarks>As Bifora's <c>MultiRenameWindow.swift</c>.</remarks>
public sealed class MultiRenameWindow : Window
{
    private readonly MultiRenameSession _session;
    private readonly TextBox _name = new() { Width = 300 };
    private readonly TextBox _extension = new() { Width = 120 };
    private readonly TextBox _search = new() { Width = 200 };
    private readonly TextBox _replace = new() { Width = 200 };
    private readonly CheckBox _regex = new() { Content = L("Espressione regolare ($1 nella sostituzione)") };
    private readonly CheckBox _case = new() { Content = L("Maiuscole e minuscole distinte") };
    private readonly ComboBox _letters = new()
    {
        ItemsSource = new[] { L("Come sono"), L("tutte minuscole"), L("TUTTE MAIUSCOLE"), L("Iniziale maiuscola"), L("Iniziali Delle Parole") },
        SelectedIndex = 0,
    };
    private readonly TextBox _start = new() { Width = 60, Text = "1" };
    private readonly TextBox _step = new() { Width = 60, Text = "1" };
    private readonly ComboBox _digits = new() { ItemsSource = Enumerable.Range(1, 6).Select(d => d.ToString(CultureInfo.InvariantCulture)).ToList(), SelectedIndex = 0 };
    private readonly ListBox _rows = new();
    private readonly TextBlock _status = new();
    private readonly Button _rename = new() { Content = L("Rinomina"), IsDefault = true };
    private readonly Button _undo = new() { Content = L("Annulla la rinomina"), IsVisible = false };
    private readonly Button _close = new() { Content = L("Annulla"), IsCancel = true };
    private TextBox _lastMask;

    public MultiRenameWindow(MultiRenameSession session)
    {
        _session = session;
        _lastMask = _name;
        Title = L("Rinomina multipla");
        Width = 780;
        Height = 580;
        MinWidth = 620;
        MinHeight = 420;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _rename.Classes.Add("accent");
        _name.Text = session.Options.NameMask;
        _extension.Text = session.Options.ExtensionMask;
        foreach (var box in new[] { _name, _extension, _search, _replace })
        {
            box.FontFamily = new FontFamily(MainWindow.DefaultMonospace());
        }

        var placeholders = new Button { Content = L("Segnaposto") + " ▾", Focusable = false };
        (string Token, string Title)[] tokens =
        [
            ("[N]", L("[N] il nome")), ("[N1-3]", L("[N1-3] le lettere da 1 a 3 del nome")),
            ("[N4-]", L("[N4-] il nome dalla quarta lettera")), ("[E]", L("[E] l'estensione")),
            ("[C]", L("[C] il contatore")), ("[P]", L("[P] la cartella")),
            ("[Y]-[M]-[D]", L("[Y]-[M]-[D] la data di modifica")), ("[h].[m].[s]", L("[h].[m].[s] l'ora di modifica")),
        ];
        placeholders.Flyout = new MenuFlyout
        {
            ItemsSource = tokens.Select(t => PaneView.Item(t.Title, () => InsertPlaceholder(t.Token))).ToList(),
        };
        _name.GotFocus += (_, _) => _lastMask = _name;
        _extension.GotFocus += (_, _) => _lastMask = _extension;

        var form = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,Auto"),
            Margin = new Thickness(16, 16, 16, 8),
        };
        void Row(int row, string label, Control control)
        {
            var text = ToolViews.Label(label);
            text.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetRow(text, row);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            control.Margin = new Thickness(0, 3);
            form.Children.Add(text);
            form.Children.Add(control);
        }
        StackPanel Line(params Control[] controls)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var control in controls)
            {
                control.VerticalAlignment = VerticalAlignment.Center;
                line.Children.Add(control);
            }
            return line;
        }
        Row(0, L("Nome:"), Line(_name, placeholders));
        Row(1, L("Estensione:"), Line(_extension));
        Row(2, L("Cerca:"), Line(_search, ToolViews.Label(L("Sostituisci con:")), _replace));
        Row(3, "", Line(_regex, _case));
        Row(4, L("Lettere:"), Line(_letters));
        Row(5, L("Contatore:"), Line(ToolViews.Label(L("da")), _start, ToolViews.Label(L("passo")), _step, ToolViews.Label(L("cifre")), _digits));

        foreach (var box in new[] { _name, _extension, _search, _replace, _start, _step })
        {
            box.TextChanged += (_, _) => Changed(edited: true);
        }
        foreach (var check in new[] { _regex, _case })
        {
            check.IsCheckedChanged += (_, _) => Changed(edited: false);
        }
        _letters.SelectionChanged += (_, _) => Changed(edited: false);
        _digits.SelectionChanged += (_, _) => Changed(edited: false);
        _rename.Click += (_, _) => Rename();
        _undo.Click += (_, _) => Undo();
        _close.Click += (_, _) => Close();

        var top = new StackPanel { Children = { form, ToolViews.Header("*,*", L("Nome attuale"), L("Nome nuovo")) } };
        Content = ToolViews.Layout(top, _rows, ToolViews.BottomLine(_status, _undo, _close, _rename));
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
        Opened += (_, _) => _name.Focus();
        ShowPlan();
    }

    public MultiRenameSession Session => _session;

    private void Changed(bool edited)
    {
        var options = _session.Options;
        options.NameMask = _name.Text ?? "";
        options.ExtensionMask = _extension.Text ?? "";
        options.Search = _search.Text ?? "";
        options.Replacement = _replace.Text ?? "";
        options.UsesRegularExpression = _regex.IsChecked == true;
        options.MatchesCase = _case.IsChecked == true;
        options.LetterCase = (RenameCase)Math.Max(0, _letters.SelectedIndex);
        options.CounterStart = int.TryParse((_start.Text ?? "").Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var start) ? start : 1;
        options.CounterStep = int.TryParse((_step.Text ?? "").Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var step) ? step : 1;
        options.CounterDigits = Math.Max(1, _digits.SelectedIndex + 1);
        if (edited)
        {
            _session.Edited();
        }
        else
        {
            _session.Update();
        }
        ShowPlan();
    }

    /// <summary>Puts a placeholder where the caret is, in the mask that had the keyboard last.</summary>
    private void InsertPlaceholder(string token)
    {
        var box = _lastMask;
        var text = box.Text ?? "";
        var start = Math.Clamp(Math.Min(box.SelectionStart, box.SelectionEnd), 0, text.Length);
        var end = Math.Clamp(Math.Max(box.SelectionStart, box.SelectionEnd), 0, text.Length);
        if (start == end)
        {
            start = end = Math.Clamp(box.CaretIndex, 0, text.Length);
        }
        box.Text = text[..start] + token + text[end..];
        box.Focus();
        box.SelectionStart = box.SelectionEnd = box.CaretIndex = start + token.Length;
    }

    /// <summary>The rows, the status line and the buttons, from the session.</summary>
    private void ShowPlan()
    {
        var rows = new List<Control>();
        foreach (var item in _session.Plan)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
            var old = ToolViews.Cell(grid, 0, item.Entry.Name);
            ToolTip.SetTip(old, Path.GetDirectoryName(item.Entry.Path));
            var renamed = ToolViews.Cell(grid, 1, item.NewName);
            if (item.Status == RenameStatus.Unchanged)
            {
                renamed.Foreground = ToolViews.Dimmed;
            }
            else if (MultiRenameSession.Problem(item.Status) is { } problem)
            {
                renamed.Foreground = Brushes.Firebrick;
                ToolTip.SetTip(renamed, problem);
            }
            rows.Add(grid);
        }
        _rows.ItemsSource = rows;
        _status.Text = _session.Status;
        ToolViews.Paint(_status, _session.Tone, ToolViews.Dimmed);
        ToolTip.SetTip(_status, _session.FailureDetails);
        _rename.IsEnabled = _session.CanRename;
        _undo.IsVisible = _session.CanUndo;
        _close.Content = _session.HasRenamed ? L("Fine") : L("Annulla");
    }

    private void Rename()
    {
        if (!_session.Rename())
        {
            Trifora.Platform.CurrentPlatform.Instance.Beep();
        }
        ShowPlan();
    }

    private void Undo()
    {
        if (_session.Undo())
        {
            // Everything has its old name again: the window goes.
            Close();
            return;
        }
        ShowPlan();
    }
}
