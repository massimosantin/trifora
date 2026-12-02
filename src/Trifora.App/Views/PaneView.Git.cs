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
/// The branch at the right end of the header (with the commits to push and
/// to pull and the changed files; a click opens the Branch menu there), the
/// Git column of the list, and the count of the rows changed lately.
/// </summary>
public sealed partial class PaneView
{
    private readonly TextBlock _branch = new()
    {
        FontWeight = FontWeight.SemiBold,
        Margin = new Thickness(10, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Cursor = new Cursor(StandardCursorType.Hand),
        IsVisible = false,
    };

    /// <summary>What the header holds: the path, and the branch at its right.</summary>
    private DockPanel HeaderContent(Control path)
    {
        var content = new DockPanel();
        DockPanel.SetDock(_branch, Dock.Right);
        content.Children.Add(_branch);
        content.Children.Add(path);
        return content;
    }

    private void InitializeGit()
    {
        List.GitState = item => _workspace.GitStateOf(_panel, item);
        List.IsRecent = item => _workspace.IsRecent(_panel, item);
        List.CloudStateOf = item => _workspace.CloudStateOf(_panel, item);
        List.RecentDescription = _workspace.RecentDescription;
        _workspace.GitChanged += side =>
        {
            if (side == Side)
            {
                RefreshGit();
                _status.Text = StatusText();
                List.InvalidateVisual();
            }
        };
        _branch.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            _workspace.SetActive(Side);
            var menu = new ContextMenu { ItemsSource = GitMenus.Managed(_workspace.GitMenu(GitList.Branches)) };
            menu.Open(_branch);
        };
    }

    /// <summary>The branch in the header and the Git column: there inside a repository whose state is known.</summary>
    private void RefreshGit()
    {
        var header = _workspace.GitHeader(_panel);
        _branch.IsVisible = header is not null;
        if (header is var (summary, details))
        {
            _branch.Text = summary;
            ToolTip.SetTip(_branch, details);
        }
        _branch.Foreground = _path.Foreground;
        List.ShowsGit = header is not null;
    }

    /// <summary>What the status line adds: how many rows were changed lately.</summary>
    private string GitStatusSuffix() =>
        _workspace.RecentCount(_panel) is > 0 and var recent ? "  ·  " + L("Modificati da poco: %d", recent) : "";
}
