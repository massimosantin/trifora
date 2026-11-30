using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Model;

/// <summary>
/// Servers beyond their files: how a server with no SFTP is reached, said
/// in the panel's status line; the command line on the panel's server or
/// container (the output mode: each line on its own, with sh there), the
/// terminal with ssh or docker exec there.
/// </summary>
/// <remarks>
/// As the parts of Bifora's <c>PanelViewController.swift</c>, <c>RemoteSessions.swift</c>,
/// <c>MainWindowController.swift</c> and <c>CommandLine.swift</c> added with 0.6.5 and 0.6.6.
/// </remarks>
public sealed partial class Workspace
{
    /// <summary>What a panel's status line adds about how its server is reached ("No SFTP, through the shell"), if anything.</summary>
    public string? RemoteNote(FilePanel panel) =>
        panel.Remote is { IsKubernetesConfig: true } ? L("Sola lettura")
        : panel.Remote is { IsContainer: false } location && Remote.IsOpen(location) && Remote.Connection(location) is SftpConnection { Note: { } note }
            ? note
            : null;

    /// <summary>
    /// What the header of a panel shows: its folder; on a server its address,
    /// a pod as <c>k8s://context/namespace/pod/container:folder</c>; inside the
    /// copy of an archive taken from a server, the archive's address there.
    /// </summary>
    public string HeaderPath(FilePanel panel) =>
        RemotePlace(panel) is { } remote ? remote.DisplayAddress : _nested.Shown(panel.Directory) ?? panel.Directory;

    /// <summary>Whether the header of a panel is red: it shows a pod of a production context.</summary>
    public bool ShowsProduction(FilePanel panel) => IsProduction(RemotePlace(panel));

    /// <summary>The server or container of a panel (with the folder it shows), or null on this computer.</summary>
    private static RemoteLocation? RemotePlace(FilePanel panel) =>
        panel.Remote ?? (RemoteLocation.IsAddress(panel.Directory) ? RemoteLocation.Parse(panel.Directory) : null);

    /// <summary>
    /// Where commands of a panel run when it is on a server or in a container:
    /// for the command line and the built-in terminal (<see cref="SftpConnection.OpenShell"/>,
    /// <see cref="IRemoteCommands.TerminalLaunch"/>); null on this computer.
    /// </summary>
    public IRemoteCommands? RemoteCommandsFor(FilePanel panel) =>
        RemotePlace(panel) is { } location ? Remote.Connection(location) as IRemoteCommands : null;

    /// <summary>Why the command line takes no commands now (a server that offers only SFTP); null when it does.</summary>
    public string? CommandLineUnavailable =>
        RemotePlace(Active) is { IsKubernetesConfig: true } ? L("Qui non si eseguono comandi")
        : RemotePlace(Active) is { IsContainer: false } location && Remote.IsOpen(location) && Remote.Connection(location) is IRemoteCommands { AcceptsCommands: false }
            ? L("Questo server offre solo SFTP: niente comandi")
            : null;

    /// <summary>What the empty command line says: that it runs sh on the server or in the container; null on this computer.</summary>
    public string? CommandLinePlaceholder => CommandLineUnavailable ?? (RemotePlace(Active) is { } location
        ? location.IsContainer ? L("Comando sh nel contenitore") : L("Comando sh sul server")
        : null);

    /// <summary>
    /// Once a server shows its files: whether it takes commands, learnt in the
    /// background without asking anything (a server that would ask again stays
    /// unknown until a command is run), so that the command line can say so.
    /// </summary>
    private void LearnCommands(IRemoteFileSystem connection)
    {
        if (connection is not SftpConnection { AcceptsCommands: null } sftp)
        {
            return;
        }
        _ = Task.Run(() =>
        {
            if (sftp.CheckCommandsQuietly() is not null)
            {
                _post(() => Changed?.Invoke());
            }
        });
    }

    /// <summary>
    /// Return on the command line with the active panel on a server or in a
    /// container: the line runs there with sh, in the panel's folder; output
    /// and errors in the output pane, and a cd moves the panel. False on this computer.
    /// </summary>
    private bool RunOnServer(string command)
    {
        var panel = Active;
        if (RemotePlace(panel) is not { } location)
        {
            return false;
        }
        if (CommandLineUnavailable is not null)
        {
            _dialogs.Beep();
            return true;
        }
        History.Add(command);
        CommandText = "";
        CommandTextReplaced?.Invoke();
        var connection = Remote.Connection(location);
        var remote = new RemoteCommand(command, location.Path, () =>
        {
            connection.Connect();
            return connection as IRemoteCommands ?? throw new RemoteException(RemoteException.Reason.Failed, L("Questo server offre solo SFTP: niente comandi"));
        });
        AppendOutput(new OutputPiece(Prompt(panel.Directory) + command + "\n", OutputKind.Command));
        if (!OutputVisible)
        {
            OutputVisible = true;
            Requested?.Invoke(UiRequest.OutputChanged);
        }
        remote.OnOutput = text => _post(() => AppendOutput(new OutputPiece(TerminalText.Plain(text), OutputKind.Text)));
        remote.OnExit = result => _post(() =>
        {
            _running = null;
            if (result.WasTerminated)
            {
                AppendOutput(new OutputPiece(L("Interrotto") + "\n", OutputKind.Failure));
            }
            else if (result.ExitCode != 0)
            {
                AppendOutput(new OutputPiece(L("Codice di uscita %d", result.ExitCode) + "\n", OutputKind.Failure));
            }
            // A cd in any form moves the panel, if it is still there.
            var here = RemotePlace(panel);
            if (result.Directory is { } directory && here is not null && here.Server == location.Server && directory != here.Path)
            {
                panel.Navigate((here with { Path = directory }).Address);
            }
            else
            {
                panel.Refresh();
            }
            Other.Refresh();
            Changed?.Invoke();
            CommandFinished?.Invoke();
        });
        _running = remote;
        remote.Start();
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// Shift+Return and Open Terminal Here with the active panel on a server or in
    /// a container: ssh (or docker exec -it) in the system's terminal, in the
    /// panel's folder, running <paramref name="command"/> first if there is one.
    /// </summary>
    private void OpenRemoteTerminal(string? command)
    {
        if (RemoteCommandsFor(Active) is not { } place || RemotePlace(Active) is not { } location)
        {
            _dialogs.Beep();
            return;
        }
        if (place.AcceptsCommands == false)
        {
            _dialogs.Beep();
            return;
        }
        var launch = place.TerminalLaunch(location.Path, command ?? "");
        OpenInTerminal(launch.CommandLine(Shell.Family), Paths.Home);
    }
}
