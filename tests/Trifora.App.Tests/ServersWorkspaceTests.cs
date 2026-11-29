using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;
using Trifora.TestSupport;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Section 12l of Bifora's test plan, F-10 to F-12: servers with no SFTP, saved servers, commands on servers.</summary>
[Collection(nameof(RemoteServers))]
public class ServersWorkspaceTests
{
    [AvaloniaFact]
    public async Task F10_a_server_with_no_SFTP_is_shown_through_its_shell()
    {
        using var server = TestServer.Start(sftp: false);
        server.File("remote/a file.txt", "one");
        server.File("remote/sub/deep.txt", "deep");
        using var bench = new RemoteBench(server);
        var panel = bench.Left;
        await RemoteBench.Show(panel, bench.Address("remote"));

        Assert.True(panel.IsRemote);
        Assert.Null(panel.Error);
        Assert.Equal(["..", "sub", "a file.txt"], Bench.Names(panel));
        Assert.Equal(L("Senza SFTP, con la shell"), bench.Workspace.RemoteNote(panel));
        Assert.Null(bench.Workspace.RemoteNote(bench.Right));

        // Copied here as with SFTP.
        panel.SetCursor("a file.txt");
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Copy);
        await Bench.WaitFor(() => File.Exists(bench.PathOf("right/a file.txt")));
        Assert.Equal("one", File.ReadAllText(bench.PathOf("right/a file.txt")));
    }
}
