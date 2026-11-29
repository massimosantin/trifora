using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// A new version of Trifora: its number, what is new in it, and Install and
/// Relaunch, which downloads it, quits, and lets Velopack's updater install
/// it and open Trifora again.
/// </summary>
/// <remarks>Where Bifora shows Sparkle's window (U-05).</remarks>
public sealed class UpdateWindow : Window
{
    private readonly Workspace _workspace;
    private readonly AvailableUpdate _update;
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 100, IsVisible = false, Height = 6 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.7 };
    private readonly Button _later;

    public UpdateWindow(Workspace workspace, AvailableUpdate update)
    {
        _workspace = workspace;
        _update = update;
        Title = "Trifora";
        Width = 560;
        Height = 460;
        MinWidth = 420;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        Headline = L("È disponibile una nuova versione di Trifora");
        Message = L("Trifora %1$@ è disponibile; tu hai la %2$@.", update.Version, workspace.Updates.CurrentVersion);
        var top = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(16, 16, 16, 8),
            Children =
            {
                new TextBlock { Text = Headline, FontWeight = FontWeight.SemiBold, FontSize = 15, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = Message, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = L("Note di questa versione:"), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) },
            },
        };

        // The notes given to vpk, in Markdown; the release on GitHub when there are none.
        Control notes = update.Notes is { } text
            ? MarkdownView.Render(MarkdownDocument.Blocks(text), 12, uri => workspace.OpenAddress(uri.ToString()))
            : new TextBlock { Text = L("Nessuna nota per questa versione."), Margin = new Thickness(16, 4), Opacity = 0.7 };
        var notesView = new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Gray,
            Margin = new Thickness(16, 0),
            Child = new ScrollViewer { Content = notes },
        };

        var onGitHub = new Button { Content = L("Novità di questa versione") };
        onGitHub.Click += (_, _) => workspace.OpenAddress(HelpLinks.ReleaseNotes(update.Version));
        _later = new Button { Content = L("Più tardi"), IsCancel = true };
        _later.Click += (_, _) => Close();
        InstallButton = new Button { Content = L("Installa e riapri"), IsDefault = true };
        InstallButton.Click += (_, _) => Installing = Install();
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _later, InstallButton } };
        Grid.SetColumn(right, 2);
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(16, 8, 16, 16) };
        buttons.Children.Add(onGitHub);
        buttons.Children.Add(right);

        var bottom = new StackPanel { Spacing = 4, Margin = new Thickness(16, 8, 16, 0), Children = { _progress, _status } };
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(buttons);
        root.Children.Add(bottom);
        root.Children.Add(notesView);
        Content = root;
    }

    internal string Headline { get; }

    internal string Message { get; }

    internal string? Notes => _update.Notes;

    internal Button InstallButton { get; }

    /// <summary>The installation started by the button, for the tests to wait on.</summary>
    internal Task? Installing { get; private set; }

    private async Task Install()
    {
        InstallButton.IsEnabled = _later.IsEnabled = false;
        _progress.IsVisible = true;
        _status.Text = L("Scaricamento…");
        try
        {
            await _workspace.InstallUpdateAndRelaunch(_update, percent => Dispatcher.UIThread.Post(() => _progress.Value = percent));
            _status.Text = L("Trifora si chiude e si riapre aggiornato.");
        }
#pragma warning disable CA1031 // Whatever stops the download or the updater is shown, and the window stays.
        catch (Exception e)
#pragma warning restore CA1031
        {
            _progress.IsVisible = false;
            _status.Text = L("Non è stato possibile installare l'aggiornamento: %@", e.Message);
            InstallButton.IsEnabled = _later.IsEnabled = true;
        }
    }
}
