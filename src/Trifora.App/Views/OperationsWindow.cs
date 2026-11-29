using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Trifora.App.Model;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// Window → Operations in Progress: the operations going on in the
/// background, each with what it is doing and a button to stop it.
/// </summary>
/// <remarks>As Bifora's operations panel (<c>Operations.swift</c>).</remarks>
public sealed class OperationsWindow : Window
{
    private readonly Workspace _workspace;
    private readonly StackPanel _rows = new() { Spacing = 10, Margin = new Thickness(14) };

    public OperationsWindow(Workspace workspace)
    {
        _workspace = workspace;
        Title = L("Operazioni in corso");
        Width = 460;
        SizeToContent = SizeToContent.Height;
        MinHeight = 80;
        CanResize = false;
        ShowInTaskbar = false;
        Content = new ScrollViewer { Content = _rows, MaxHeight = 500 };
        workspace.Background.CollectionChanged += OnChanged;
        Closed += (_, _) => workspace.Background.CollectionChanged -= OnChanged;
        Rebuild();
    }

    private void OnChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    private void Rebuild()
    {
        _rows.Children.Clear();
        if (_workspace.Background.Count == 0)
        {
            _rows.Children.Add(new TextBlock { Text = L("Nessuna operazione in corso"), Opacity = 0.7 });
            return;
        }
        foreach (var operation in _workspace.Background)
        {
            var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 6 };
            var name = new TextBlock { FontSize = 11, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis };
            var stop = new Button { Content = "✕", Padding = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(stop, L("Annulla"));
            void Show()
            {
                bar.IsIndeterminate = operation.Fraction is null;
                bar.Value = operation.Fraction ?? 0;
                name.Text = operation.IsCancelling ? L("Annullamento in corso…") : operation.CurrentName;
                stop.IsEnabled = !operation.IsCancelling;
            }
            operation.Changed += () => Avalonia.Threading.Dispatcher.UIThread.Post(Show);
            stop.Click += (_, _) => operation.Cancel();
            Show();
            var text = new StackPanel { Spacing = 3, Children = { new TextBlock { Text = operation.Title, FontWeight = FontWeight.SemiBold }, bar, name } };
            var row = new DockPanel();
            DockPanel.SetDock(stop, Dock.Right);
            stop.Margin = new Thickness(10, 0, 0, 0);
            row.Children.Add(stop);
            row.Children.Add(text);
            _rows.Children.Add(row);
        }
    }
}
