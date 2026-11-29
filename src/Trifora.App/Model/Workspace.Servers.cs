using Trifora.Core;

namespace Trifora.App.Model;

/// <summary>
/// Servers beyond their files: how a server with no SFTP is reached, said
/// in the panel's status line.
/// </summary>
/// <remarks>As the parts of Bifora's <c>PanelViewController.swift</c> and <c>RemoteSessions.swift</c> added with 0.6.5.</remarks>
public sealed partial class Workspace
{
    /// <summary>What a panel's status line adds about how its server is reached ("No SFTP, through the shell"), if anything.</summary>
    public string? RemoteNote(FilePanel panel) =>
        panel.Remote is { IsContainer: false } location && Remote.IsOpen(location) && Remote.Connection(location) is SftpConnection { Note: { } note }
            ? note
            : null;
}
