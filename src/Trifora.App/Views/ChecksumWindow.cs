using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// Tools → Checksums: the MD5, SHA-1, SHA-256 and SHA-512 of the files,
/// compared with a value pasted in; or, on a file of checksums
/// (<c>.sha256</c>, <c>SHA256SUMS</c>…), the files it lists checked against it.
/// </summary>
/// <remarks>As Bifora's <c>ChecksumWindow.swift</c>.</remarks>
public sealed class ChecksumWindow : Window
{
    private readonly ChecksumSession _session;
    private readonly Dialogs _dialogs;
    private readonly ComboBox _algorithm = new() { ItemsSource = ChecksumAlgorithms.All.Select(a => a.Name()).ToList() };
    private readonly TextBox _compare = new() { PlaceholderText = L("Incolla qui il checksum atteso"), MinWidth = 420 };
    private readonly ListBox _rows = new() { SelectionMode = SelectionMode.Multiple };
    private readonly TextBlock _status = new();
    private readonly List<(TextBlock Hash, TextBlock Result)> _cells = [];

    public ChecksumWindow(ChecksumSession session)
    {
        _session = session;
        _dialogs = new Dialogs(this);
        Title = session.Title;
        Width = 900;
        Height = 440;
        MinWidth = 560;
        MinHeight = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _algorithm.SelectedIndex = ChecksumAlgorithms.All.ToList().IndexOf(session.Algorithm);
        _algorithm.SelectionChanged += (_, _) =>
        {
            session.Algorithm = ChecksumAlgorithms.All[Math.Max(0, _algorithm.SelectedIndex)];
            ShowAll();
        };
        _compare.FontFamily = new FontFamily(MainWindow.DefaultMonospace());
        _compare.TextChanged += (_, _) =>
        {
            session.CompareWith = _compare.Text ?? "";
            ShowAll();
        };
        Control top = session.IsVerifying
            ? new TextBlock { Text = L("Ogni file è confrontato con il checksum della lista.") }
            : new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { ToolViews.Label(L("Algoritmo:")), _algorithm, ToolViews.Label(L("Confronta con:")), _compare },
            };
        top.Margin = new Thickness(14, 14, 14, 8);
        var header = session.IsVerifying
            ? ToolViews.Header("2*,4*,150", L("File"), L("Checksum atteso"), L("Esito"))
            : ToolViews.Header("2*,4*,110", L("File"), L("Checksum"), "");

        var copy = ToolViews.Button(L("Copia"), () => _ = Copy(), L("Copia i checksum scelti, o tutti, come li scrive shasum"));
        var save = ToolViews.Button(L("Salva…"), () => _ = Save(), L("Salva i checksum in un file, come li scrive shasum"));
        copy.IsVisible = save.IsVisible = !session.IsVerifying;

        var columns = session.IsVerifying ? "2*,4*,150" : "2*,4*,110";
        var rows = new List<Control>();
        foreach (var row in session.Rows)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) };
            ToolTip.SetTip(ToolViews.Cell(grid, 0, row.Name), row.Path);
            var hash = ToolViews.Cell(grid, 1, "", monospaced: true);
            var result = ToolViews.Cell(grid, 2, "");
            _cells.Add((hash, result));
            rows.Add(grid);
        }
        _rows.ItemsSource = rows;

        Content = ToolViews.Layout(new StackPanel { Children = { top, header } }, _rows, ToolViews.BottomLine(_status, copy, save));
        session.RowChanged += index =>
        {
            ShowRow(index);
            ShowStatus();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
        Closed += (_, _) => session.Stop();
        ShowAll();
    }

    public ChecksumSession Session => _session;

    private void ShowAll()
    {
        for (var i = 0; i < _cells.Count; i++)
        {
            ShowRow(i);
        }
        ShowStatus();
    }

    private void ShowRow(int index)
    {
        var row = _session.Rows[index];
        var (hash, result) = _cells[index];
        var (hashText, hashTone) = _session.HashText(row);
        hash.Text = hashText;
        ToolViews.Paint(hash, hashTone, row.IsDone || row.Expected is not null ? null : ToolViews.Dimmed);
        var (resultText, resultTone) = _session.ResultText(row);
        result.Text = resultText;
        ToolViews.Paint(result, resultTone);
    }

    private void ShowStatus()
    {
        var (text, tone) = _session.Status();
        _status.Text = text;
        ToolViews.Paint(_status, tone, ToolViews.Dimmed);
    }

    private List<int> Chosen() => _rows.Selection.SelectedIndexes.ToList();

    private async Task Copy()
    {
        var text = _session.Lines(Chosen());
        if (text.Length == 0 || Clipboard is not { } clipboard)
        {
            _dialogs.Beep();
            return;
        }
        await clipboard.SetTextAsync(text);
    }

    private async Task Save()
    {
        if (_session.Rows.Count == 0)
        {
            return;
        }
        var folder = _session.ProposedSaveFolder is { } path ? await StorageProvider.TryGetFolderFromPathAsync(path) : null;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = _session.ProposedSaveName,
            SuggestedStartLocation = folder,
            ShowOverwritePrompt = true,
        });
        if (file?.TryGetLocalPath() is not { } target)
        {
            return;
        }
        try
        {
            _session.Save(target, Chosen());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowError(e.Message);
        }
    }
}
