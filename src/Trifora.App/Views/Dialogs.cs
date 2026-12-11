using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>The dialogs of Trifora, as small modal windows over the main one.</summary>
public sealed class Dialogs(Window owner) : IDialogs
{
    public async Task<string?> AskText(string title, string message, string initial, string okTitle, bool selectBaseName = false,
        IReadOnlyList<string>? history = null, Action<string>? forget = null)
    {
        if (history is not null)
        {
            return await AskWithList(title, message, initial, okTitle, history, forget ?? (_ => { }));
        }
        var box = new TextBox { Text = initial, MinWidth = 420 };
        var dialog = new DialogWindow(title, message, box, [(okTitle, "ok", true, false), (L("Annulla"), "cancel", false, true)]);
        dialog.Opened += (_, _) =>
        {
            box.Focus();
            var dot = initial.LastIndexOf('.');
            if (selectBaseName && dot > 0)
            {
                box.SelectionStart = 0;
                box.SelectionEnd = dot;
            }
            else
            {
                box.SelectAll();
            }
        };
        await dialog.ShowDialog(owner);
        return dialog.Result == "ok" ? box.Text ?? "" : null;
    }

    /// <summary>
    /// The field of a prompt that keeps its answers: they complete what is
    /// typed and are listed when it is emptied; under it the button that
    /// takes the one shown off the list. As Bifora's <c>HistoryField</c>.
    /// </summary>
    private async Task<string?> AskWithList(string title, string message, string initial, string okTitle, IReadOnlyList<string> history, Action<string> forget)
    {
        var items = new System.Collections.ObjectModel.ObservableCollection<string>(history);
        var box = new AutoCompleteBox
        {
            Text = initial, MinWidth = 420, ItemsSource = items, MinimumPrefixLength = 0,
            FilterMode = AutoCompleteFilterMode.StartsWith, IsTextCompletionEnabled = true,
        };
        var remove = new Button { Content = L("Togli dall'elenco"), FontSize = 11, Padding = new Thickness(8, 2), HorizontalAlignment = HorizontalAlignment.Left };
        void Update() => remove.IsEnabled = items.Contains(box.Text ?? "");
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutoCompleteBox.TextProperty)
            {
                Update();
            }
        };
        remove.Click += (_, _) =>
        {
            var text = box.Text ?? "";
            forget(text);
            items.Remove(text);
            box.Text = "";
            box.Focus();
        };
        Update();
        var field = new StackPanel { Spacing = 6, Children = { box, remove } };
        var dialog = new DialogWindow(title, message, field, [(okTitle, "ok", true, false), (L("Annulla"), "cancel", false, true)]);
        dialog.Opened += (_, _) =>
        {
            box.Focus();
            box.GetVisualDescendants().OfType<TextBox>().FirstOrDefault()?.SelectAll();
        };
        await dialog.ShowDialog(owner);
        return dialog.Result == "ok" ? box.Text ?? "" : null;
    }

    public async Task<TextOrBackground?> AskTextOrBackground(string title, string message, string initial, string okTitle)
    {
        var box = new TextBox { Text = initial, MinWidth = 420 };
        var dialog = new DialogWindow(title, message, box,
            [(okTitle, "ok", true, false), (L("In secondo piano"), "background", false, false), (L("Annulla"), "cancel", false, true)]);
        // Option+Return (Alt+Enter) is In Background, as in Bifora.
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter && e.KeyModifiers == Avalonia.Input.KeyModifiers.Alt)
            {
                dialog.Choose("background");
                e.Handled = true;
            }
        };
        dialog.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        await dialog.ShowDialog(owner);
        return dialog.Result is "ok" or "background" ? new TextOrBackground(box.Text ?? "", dialog.Result == "background") : null;
    }

    public async Task<bool> Confirm(string title, string message, string okTitle, bool destructive = false)
    {
        var dialog = new DialogWindow(title, message, null, [(okTitle, "ok", !destructive, false), (L("Annulla"), "cancel", destructive, true)], destructiveFirst: destructive);
        await dialog.ShowDialog(owner);
        return dialog.Result == "ok";
    }

    public async Task<FileOperation.ConflictChoice> AskConflict(string name, string folder, string existing, string incoming)
    {
        var dialog = new DialogWindow(L("«%@» esiste già", name), L("In %@\n\nEsistente: %@\nNuovo: %@", folder, existing, incoming), null,
        [
            (L("Sovrascrivi"), "overwrite", true, false), (L("Sovrascrivi tutti"), "overwriteAll", false, false),
            (L("Salta"), "skip", false, false), (L("Salta tutti"), "skipAll", false, false), (L("Annulla"), "cancel", false, true),
        ]);
        await dialog.ShowDialog(owner);
        return dialog.Result switch
        {
            "overwrite" => FileOperation.ConflictChoice.Overwrite,
            "overwriteAll" => FileOperation.ConflictChoice.OverwriteAll,
            "skip" => FileOperation.ConflictChoice.Skip,
            "skipAll" => FileOperation.ConflictChoice.SkipAll,
            _ => FileOperation.ConflictChoice.Cancel,
        };
    }

    public async Task<FileOperation.ErrorChoice> AskError(string name, string message)
    {
        var dialog = new DialogWindow(L("Errore su «%@»", name), message, null,
            [(L("Salta"), "skip", true, false), (L("Salta tutti"), "skipAll", false, false), (L("Annulla"), "cancel", false, true)]);
        await dialog.ShowDialog(owner);
        return dialog.Result switch
        {
            "skip" => FileOperation.ErrorChoice.Skip,
            "skipAll" => FileOperation.ErrorChoice.SkipAll,
            _ => FileOperation.ErrorChoice.Cancel,
        };
    }

    public async Task<FileOperation.TrashChoice> AskTrashFailed(string name, string message)
    {
        var text = message + "\n\n" + L("Su questo volume il Cestino potrebbe non esistere, come capita con i volumi di rete. Eliminarlo definitivamente? L'operazione non può essere annullata.");
        // Return must not delete: the default is to leave the file there.
        var dialog = new DialogWindow(L("Impossibile spostare «%@» nel Cestino", name), text, null,
        [
            (L("Elimina"), "delete", false, false), (L("Elimina tutti"), "deleteAll", false, false),
            (L("Salta"), "skip", true, false), (L("Annulla"), "cancel", false, true),
        ], destructiveFirst: true);
        await dialog.ShowDialog(owner);
        return dialog.Result switch
        {
            "delete" => FileOperation.TrashChoice.Delete,
            "deleteAll" => FileOperation.TrashChoice.DeleteAll,
            "skip" => FileOperation.TrashChoice.Skip,
            _ => FileOperation.TrashChoice.Cancel,
        };
    }

    public async Task ShowError(string message)
    {
        var dialog = new DialogWindow(L("Operazione non riuscita"), message, null, [("OK", "ok", true, true)]);
        await dialog.ShowDialog(owner);
    }

    public async Task<string?> AskPassword(string title, string message, bool confirming = false)
    {
        var note = message;
        while (true)
        {
            var first = new TextBox { PasswordChar = '•', MinWidth = 320, PlaceholderText = L("Password") };
            var second = new TextBox { PasswordChar = '•', MinWidth = 320, PlaceholderText = L("Ripeti la password") };
            var boxes = new StackPanel { Spacing = 6, Children = { first } };
            if (confirming)
            {
                boxes.Children.Add(second);
            }
            var dialog = new DialogWindow(title, note, boxes, [("OK", "ok", true, false), (L("Annulla"), "cancel", false, true)]);
            dialog.Opened += (_, _) => first.Focus();
            await dialog.ShowDialog(owner);
            var typed = first.Text ?? "";
            if (dialog.Result != "ok" || typed.Length == 0)
            {
                return null;
            }
            if (!confirming || typed == (second.Text ?? ""))
            {
                return typed;
            }
            note = L("Le due password non sono uguali: scrivila di nuovo.");
        }
    }

    public Task Inform(string title, string message)
    {
        var dialog = new DialogWindow(title, message, null, [("OK", "ok", true, true)]);
        return dialog.ShowDialog(owner);
    }

    public IProgressSheet BeginProgress(string title, Action cancel, Action? toBackground = null) => new ProgressSheet(owner, title, cancel, toBackground);

    public async Task<int> Choose(string title, string message, IReadOnlyList<string> answers)
    {
        var dialog = new DialogWindow(title, message, null,
            answers.Select((answer, index) => (answer, index.ToString(System.Globalization.CultureInfo.InvariantCulture), index == 0, answer == L("Annulla"))).ToList());
        await dialog.ShowDialog(owner);
        return int.TryParse(dialog.Result, System.Globalization.CultureInfo.InvariantCulture, out var chosen) ? chosen : -1;
    }

    public void Beep() => Trifora.Platform.CurrentPlatform.Instance.Beep();
}

/// <summary>A modal window with a title, a message, an optional control and a row of buttons.</summary>
public sealed class DialogWindow : Window
{
    /// <param name="buttons">Title, result, whether Return chooses it, whether Esc chooses it.</param>
    public DialogWindow(string title, string message, Control? content, IReadOnlyList<(string Title, string Result, bool IsDefault, bool IsCancel)> buttons, bool destructiveFirst = false)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 360;
        MaxWidth = 640;

        var stack = new StackPanel { Margin = new Thickness(20), Spacing = 12 };
        stack.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 15, TextWrapping = TextWrapping.Wrap });
        if (message.Length > 0)
        {
            stack.Children.Add(new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 600 });
        }
        if (content is not null)
        {
            stack.Children.Add(content);
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (buttonTitle, result, isDefault, isCancel) in buttons)
        {
            var button = new Button { Content = buttonTitle, IsDefault = isDefault, IsCancel = isCancel, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            if (isDefault)
            {
                button.Classes.Add("accent");
            }
            if (destructiveFirst && result is "ok" or "delete" or "deleteAll")
            {
                button.Foreground = Brushes.Firebrick;
            }
            button.Click += (_, _) =>
            {
                Result = result;
                Close();
            };
            row.Children.Add(button);
        }
        stack.Children.Add(row);
        Content = stack;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Result = buttons.FirstOrDefault(b => b.IsCancel).Result;
                Close();
                e.Handled = true;
            }
        };
    }

    /// <summary>The result of the button pressed; null when the window was closed otherwise.</summary>
    public string? Result { get; private set; }

    /// <summary>Closes with this result, as its button would.</summary>
    public void Choose(string result)
    {
        Result = result;
        Close();
    }
}

/// <summary>The progress of an operation: appears only after a moment, says the file in hand, can stop it.</summary>
public sealed class ProgressSheet : IProgressSheet
{
    private readonly Window _owner;
    private readonly string _title;
    private readonly Action _cancel;
    private readonly DispatcherTimer _delay;
    private Window? _window;
    private ProgressBar? _bar;
    private TextBlock? _name;
    private FileOperation.Progress? _last;
    private bool _closed;

    private readonly Action? _toBackground;

    public ProgressSheet(Window owner, string title, Action cancel, Action? toBackground = null)
    {
        _owner = owner;
        _title = title;
        _cancel = cancel;
        _toBackground = toBackground;
        _delay = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Normal, (_, _) => Show());
        _delay.Start();
    }

    private void Show()
    {
        _delay.Stop();
        if (_closed)
        {
            return;
        }
        _bar = new ProgressBar { Minimum = 0, Maximum = 1, Width = 380, IsIndeterminate = true };
        _name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Width = 380 };
        var cancel = new Button { Content = L("Annulla"), IsCancel = true };
        cancel.Click += (_, _) => _cancel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (_toBackground is { } toBackground)
        {
            var background = new Button { Content = L("In secondo piano") };
            ToolTip.SetTip(background, L("L'operazione continua nel pannello delle operazioni e la finestra torna libera"));
            background.Click += (_, _) => toBackground();
            buttons.Children.Add(background);
        }
        buttons.Children.Add(cancel);
        _window = new Window
        {
            Title = _title,
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 10,
                Children = { new TextBlock { Text = _title, FontWeight = FontWeight.SemiBold }, _bar, _name, buttons },
            },
        };
        _window.Closing += (_, e) =>
        {
            if (!_closed)
            {
                // Closing the window is asking to stop.
                _cancel();
                e.Cancel = true;
            }
        };
        if (_last is not null)
        {
            Update(_last);
        }
        _window.Show(_owner);
    }

    public void Update(FileOperation.Progress progress)
    {
        _last = progress;
        if (_bar is null || _name is null)
        {
            return;
        }
        _bar.IsIndeterminate = progress.Fraction is null;
        _bar.Value = progress.Fraction ?? 0;
        _name.Text = progress.CurrentName;
    }

    public void Close()
    {
        _closed = true;
        _delay.Stop();
        _window?.Close();
    }
}
