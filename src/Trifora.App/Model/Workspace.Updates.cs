using Velopack;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// Check for Updates, the check when Trifora starts, the installation when it
/// quits; and the pages of the Help menu.
/// </summary>
/// <remarks>
/// As Bifora's <c>Updates.swift</c>, where Sparkle does the work, and
/// <c>HelpMenu.swift</c>. Without Sparkle's own windows, Trifora tells "up to
/// date" and the errors itself, and shows a new version in <c>UpdateWindow</c>.
/// </remarks>
public sealed partial class Workspace
{
    private Updates? _updates;
    private VelopackAsset? _downloadedUpdate;
    private bool _updateWillInstall;

    /// <summary>This copy's updates; the tests give one reading a folder of their own.</summary>
    public Updates Updates
    {
        get => _updates ??= Updates.ForThisCopy();
        set => _updates = value;
    }

    /// <summary>Opens a page of the Help menu; the tests put one in its place that only remembers.</summary>
    public Action<string> OpenAddress { get; set; } = address => Trifora.Platform.CurrentPlatform.Instance.Open(address);

    public bool CheckingForUpdates { get; private set; }

    /// <summary>A newer version was found, to show with its notes: asked for, or found by itself with automatic installs off.</summary>
    public event Action<AvailableUpdate>? UpdateFound;

    /// <summary>A check started or ended: Settings → Updates shows the date of the last one.</summary>
    public event Action? UpdatesChanged;

    /// <summary>The version downloaded by itself, installed when Trifora quits.</summary>
    public string? UpdateReadyToInstall => _downloadedUpdate?.Version.ToString();

    private bool CanExecuteHelp(CommandId id) => id switch
    {
        CommandId.CheckForUpdates => Updates.IsAvailable && !CheckingForUpdates,
        _ => true,
    };

    private async Task ExecuteHelp(CommandId id)
    {
        switch (id)
        {
            case CommandId.CheckForUpdates:
                await CheckForUpdates(asked: true);
                break;
            case CommandId.Manual:
                OpenAddress(HelpLinks.Manual);
                break;
            case CommandId.WhatsNew:
                OpenAddress(HelpLinks.ReleaseNotes(Updates.CurrentVersion));
                break;
            case CommandId.Repository:
                OpenAddress(HelpLinks.Project);
                break;
            case CommandId.ReportProblem:
                OpenAddress(HelpLinks.NewIssue(Updates.CurrentVersion, HelpLinks.SystemDescription()));
                break;
            case CommandId.Acknowledgements:
                ShowAcknowledgements();
                break;
        }
    }

    /// <summary>
    /// Help → Acknowledgements: the notices of what Trifora uses, laid out in
    /// the viewer; on GitHub when the program has none beside it (as Bifora).
    /// </summary>
    private void ShowAcknowledgements()
    {
        var notices = Path.Combine(AcknowledgementsFolder ?? AppContext.BaseDirectory, HelpLinks.NoticesFile);
        if (File.Exists(notices))
        {
            ViewRequested?.Invoke(new ViewRequest(notices, notices, Formatted: true));
        }
        else
        {
            OpenAddress(HelpLinks.Notices);
        }
    }

    /// <summary>Where the notices are looked for instead of beside the program (tests).</summary>
    internal string? AcknowledgementsFolder { get; set; }

    /// <summary>When Trifora starts: a check in the background, if Settings → Updates wants one.</summary>
    public Task CheckForUpdatesAtStart() =>
        Settings.ChecksForUpdates && Updates.IsAvailable ? CheckForUpdates(asked: false) : Task.CompletedTask;

    /// <summary>
    /// Reads the list of versions. Asked for (the menu, Check Now), it tells
    /// when there is nothing newer and when the list cannot be read, and shows
    /// a newer version. In the background it says nothing unless it finds
    /// one: with automatic installs on it downloads it, to install it when
    /// Trifora quits; otherwise it shows it.
    /// </summary>
    public async Task CheckForUpdates(bool asked)
    {
        if (!Updates.IsAvailable || CheckingForUpdates)
        {
            return;
        }
        CheckingForUpdates = true;
        UpdatesChanged?.Invoke();
        try
        {
            var found = await Updates.Check();
            Settings.LastUpdateCheck = DateTime.Now;
            if (found is null)
            {
                if (asked)
                {
                    await _dialogs.Inform(L("Hai la versione più recente"), L("Trifora %@ è la versione più recente disponibile.", Updates.CurrentVersion));
                }
            }
            else if (!asked && Settings.InstallsUpdatesAutomatically)
            {
                await Updates.Download(found);
                _downloadedUpdate = found.Package;
            }
            else
            {
                UpdateFound?.Invoke(found);
            }
        }
#pragma warning disable CA1031 // Velopack and the network fail in many ways: each is told, or ignored in the background.
        catch (Exception e)
#pragma warning restore CA1031
        {
            if (asked)
            {
                await _dialogs.ShowError(L("Non è stato possibile controllare gli aggiornamenti: %@", e.Message));
            }
            else
            {
                Console.Error.WriteLine("Trifora: the check for updates failed: " + e.Message);
            }
        }
        finally
        {
            CheckingForUpdates = false;
            UpdatesChanged?.Invoke();
        }
    }

    /// <summary>
    /// Install and Relaunch: downloads the version if needed, has Velopack's
    /// updater wait for Trifora to quit, then quits. The updater installs it
    /// and opens Trifora again.
    /// </summary>
    public async Task InstallUpdateAndRelaunch(AvailableUpdate update, Action<int>? progress = null)
    {
        await Updates.Download(update, progress);
        Updates.InstallWhenTriforaQuits(update.Package, relaunch: true);
        _updateWillInstall = true;
        Requested?.Invoke(UiRequest.Quit);
    }

    /// <summary>
    /// Trifora is quitting: with automatic installs on, a version downloaded
    /// by itself (now or in an earlier session) is installed, without opening
    /// Trifora again.
    /// </summary>
    public void InstallDownloadedUpdateOnQuit()
    {
        if (_updateWillInstall || !Settings.InstallsUpdatesAutomatically || !Settings.ChecksForUpdates || !Updates.IsAvailable)
        {
            return;
        }
        if ((_downloadedUpdate ?? Updates.DownloadedBefore()) is not { } package)
        {
            return;
        }
        try
        {
            Updates.InstallWhenTriforaQuits(package, relaunch: false);
            _updateWillInstall = true;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            // The updater could not start: the package stays, and is tried again next time.
        }
    }
}
