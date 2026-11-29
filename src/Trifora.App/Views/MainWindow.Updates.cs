using Trifora.App.Model;

namespace Trifora.App.Views;

/// <summary>The updates as the window sees them: a check when it opens, a new version shown, the installation on quitting.</summary>
public sealed partial class MainWindow
{
    private UpdateWindow? _updateWindow;

    private void ConnectUpdates()
    {
        _workspace.UpdateFound += ShowUpdate;
        _workspace.UpdatesChanged += UpdateCommandStates;
        Opened += (_, _) => _ = _workspace.CheckForUpdatesAtStart();
        Closed += (_, _) => _workspace.InstallDownloadedUpdateOnQuit();
    }

    private void ShowUpdate(AvailableUpdate update)
    {
        _updateWindow?.Close();
        var window = new UpdateWindow(_workspace, update);
        window.Closed += (_, _) =>
        {
            if (_updateWindow == window)
            {
                _updateWindow = null;
            }
        };
        _updateWindow = window;
        window.Show(this);
    }

    /// <summary>The window of the new version, while it is open.</summary>
    internal UpdateWindow? UpdateWindow => _updateWindow;
}
