using Avalonia.Threading;

namespace Trifora.App.Views;

/// <summary>The toolbar, and its Customize Toolbar window.</summary>
public sealed partial class MainWindow
{
    private CustomizeToolbarWindow? _customizeToolbar;

    public ToolbarView Toolbar => _toolbar;

    private bool _commandStatesPending;

    /// <summary>
    /// What a panel shows decides what can run (Back without history, Up at
    /// the root, Stage on a clean file): the buttons and the menus follow its
    /// changes, once for all the changes of a moment, so that holding an
    /// arrow down in a large folder does not ask every command at each row.
    /// </summary>
    private void FollowPanelsForCommandStates()
    {
        void Schedule()
        {
            if (_commandStatesPending)
            {
                return;
            }
            _commandStatesPending = true;
            Dispatcher.UIThread.Post(() =>
            {
                _commandStatesPending = false;
                UpdateCommandStates();
            }, DispatcherPriority.Background);
        }
        _workspace.Left.Changed += Schedule;
        _workspace.Right.Changed += Schedule;
    }

    /// <summary>Right click on the toolbar → Customize Toolbar…, or View → Customize Toolbar…: one window, brought forward when open.</summary>
    public void ShowCustomizeToolbar()
    {
        if (_customizeToolbar is { } open)
        {
            open.Activate();
            return;
        }
        var window = new CustomizeToolbarWindow(_toolbar);
        window.Closed += (_, _) => _customizeToolbar = null;
        _customizeToolbar = window;
        window.Show(this);
    }
}
