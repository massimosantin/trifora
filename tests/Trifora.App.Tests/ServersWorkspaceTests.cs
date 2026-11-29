using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using Trifora.Platform;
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

    private static (MainWindow Main, ServersWindow Window) OpenServers(RemoteBench bench)
    {
        var main = new MainWindow(bench.Workspace);
        main.Show();
        Dispatcher.UIThread.RunJobs();
        _ = main.Run(CommandId.ConnectSftp);
        Dispatcher.UIThread.RunJobs();
        return (main, main.OwnedWindows.OfType<ServersWindow>().Single());
    }

    /// <summary>Opens the editor of a server (New or Edit), lets the test fill it, and waits for it to close.</summary>
    private static async Task<ServerEditorWindow> Edit(ServersWindow window, Func<Task> open, Action<ServerEditorWindow> fill)
    {
        var editing = open();
        Dispatcher.UIThread.RunJobs();
        var editor = window.Editor!;
        fill(editor);
        await editing;
        return editor;
    }

    [AvaloniaFact]
    public async Task F11_saves_servers_refuses_wrong_ones_and_connects_with_their_own_key()
    {
        using var server = TestServer.Start();
        server.File("remote/a.txt", "a");
        // The workspace's own key is not the server's: only the saved server's key gets in.
        using var bench = new RemoteBench(server, key: "stranger");
        bench.Workspace.Remote.Saved = new ServerStore(bench.PathOf("settings/servers.json"));
        var (main, window) = OpenServers(bench);
        Assert.Equal(L("Server SFTP"), window.Title);

        // A host with a space and a port out of range: refused in red, nothing kept.
        await Edit(window, window.New, editor =>
        {
            editor.Set("host", "two words");
            editor.Set("port", "99999");
            editor.Save();
            Assert.NotNull(editor.Problem);
            editor.Set("host", "127.0.0.1");
            editor.Save();
            Assert.Equal(L("La porta va da 1 a 65535."), editor.Problem);
            editor.Close();
        });
        Assert.Empty(bench.Workspace.Remote.Saved.List);

        await Edit(window, window.New, editor =>
        {
            Assert.Equal(L("Nuovo server"), editor.Title);
            editor.Set("name", "Test box");
            editor.Set("group", "Lavoro");
            editor.Set("host", "127.0.0.1");
            editor.Set("user", server.User);
            editor.Set("port", server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
            editor.Set("folder", server.RemotePath("remote"));
            editor.Set("key", server.PathOf("client"));
            editor.Set("notes", "the test's own");
            Assert.Equal(L("Nessuna salvata"), editor.PasswordState);
            editor.Save();
            Assert.Null(editor.Problem);
        });
        var saved = Assert.Single(bench.Workspace.Remote.Saved.List);
        Assert.Equal("Lavoro", saved.Group);
        Assert.Contains("# Lavoro\nTest box — " + saved.Address, window.RowsText, StringComparison.Ordinal);
        Assert.Contains("\"keyFile\"", File.ReadAllText(bench.PathOf("settings/servers.json")), StringComparison.Ordinal);

        // Connect: the panel opens in its folder, with its key.
        Assert.Equal(saved.Id, window.Session.SelectedServer?.Id);
        await window.Connect(other: false);
        await RemoteBench.Settled(bench.Left);
        Assert.Null(bench.Left.Error);
        Assert.True(bench.Left.IsRemote);
        Assert.Equal(saved.Location.Address, bench.Left.Directory);
        Assert.Contains("a.txt", Bench.Names(bench.Left));
        Assert.False(window.IsVisible);

        // In the locations dropdown by name, with its group, and marked.
        var items = RemoteMenus.Items(bench.Workspace, Side.Left, () => { }).OfType<MenuItem>().ToList();
        var item = items.Single(i => (string?)i.Header == "Test box  —  Lavoro");
        Assert.Equal("✓", (item.Icon as TextBlock)?.Text);
        // Not twice, as a server used lately.
        Assert.DoesNotContain(items, i => (string?)i.Header == saved.Location.Title);

        // Duplicate makes a copy with a name of its own; Delete asks, then deletes.
        window = ReopenServers(main);
        window.Session.Selected = window.Session.Rows.ToList().FindIndex(r => r is ServersSession.Row.Saved);
        window.Session.Duplicate();
        Assert.Contains(bench.Workspace.Remote.Saved.List, s => s.Name == L("%@ (copia)", "Test box"));
        Assert.Equal(L("%@ (copia)", "Test box"), window.Session.SelectedServer?.Name);
        bench.Dialogs.Confirmations.Enqueue(true);
        await window.Session.Delete();
        Assert.Contains(L("Eliminare «%@» dai server salvati?", L("%@ (copia)", "Test box")), bench.Dialogs.Asked);
        Assert.Equal(["Test box"], bench.Workspace.Remote.Saved.List.Select(s => s.Name));
        window.Close();
        main.Close();
    }

    private static ServersWindow ReopenServers(MainWindow main)
    {
        _ = main.Run(CommandId.ConnectSftp);
        Dispatcher.UIThread.RunJobs();
        return main.OwnedWindows.OfType<ServersWindow>().Single();
    }

    [AvaloniaFact]
    public async Task F11_saves_a_server_used_lately_and_keeps_its_password_in_the_store()
    {
        using var server = TestServer.Start();
        server.File("remote/a.txt", "a");
        using var bench = new RemoteBench(server);
        bench.Workspace.Remote.Saved = new ServerStore(bench.PathOf("settings/servers.json"));
        var secrets = new MemorySecretStore();
        bench.Workspace.Remote.Secrets = secrets;
        await RemoteBench.Show(bench.Left, bench.Address("remote"));
        // Keys were enough: the store was not even read.
        Assert.Equal(0, secrets.Reads);

        var (main, window) = OpenServers(bench);
        var recent = window.Session.Rows.ToList().FindIndex(r => r is ServersSession.Row.Recent);
        Assert.True(recent > 0);
        Assert.Contains("# " + L("Recenti"), window.RowsText, StringComparison.Ordinal);
        window.Session.Selected = recent;
        Assert.Equal(L("Salva…"), window.EditButton.Content);
        var location = new RemoteLocation { User = server.User, Host = "127.0.0.1", Port = server.Port };
        await Edit(window, window.Edit, editor =>
        {
            editor.Set("name", "Kept");
            editor.Set("password", "s3cret");
            editor.Save();
        });
        Assert.Equal("Kept", Assert.Single(bench.Workspace.Remote.Saved.List).Name);
        Assert.Equal("s3cret", secrets.Read(SecretKey.For(location)));
        // Saved: no longer among the recent ones.
        Assert.DoesNotContain(window.Session.Rows, r => r is ServersSession.Row.Recent);

        // The editor says a password is kept without reading it, and forgets it.
        var reads = secrets.Reads;
        await Edit(window, window.Edit, editor =>
        {
            Assert.Equal(L("Modifica server"), editor.Title);
            Assert.Equal(L("Salvata nel Portachiavi"), editor.PasswordState);
            editor.Forget();
            Assert.Equal(L("Nessuna salvata"), editor.PasswordState);
            editor.Close();
        });
        Assert.Equal(reads, secrets.Reads);
        Assert.False(secrets.Contains(SecretKey.For(location)));
        window.Close();
        main.Close();
    }

    [AvaloniaFact]
    public async Task A_password_typed_is_kept_only_when_asked_and_once_accepted()
    {
        using var server = TestServer.Start();
        using var bench = new RemoteBench(server);
        var secrets = new MemorySecretStore();
        bench.Workspace.Remote.Secrets = secrets;
        var dialogs = new RememberingDialogs();
        bench.Workspace.RemoteDialogs = dialogs;
        var location = new RemoteLocation { User = server.User, Host = "127.0.0.1", Port = server.Port };
        var connection = (SftpConnection)bench.Workspace.Remote.Connection(location);
        var prompts = bench.Workspace.Remote.Prompts;

        dialogs.Answers.Enqueue(("typed", true));
        Assert.Equal("typed", await Task.Run(() => prompts.Password(location, again: false)));
        Assert.Equal(L("Ricorda nel Portachiavi"), dialogs.Offered.Single());
        // Not kept until the server has taken it.
        Assert.False(secrets.Contains(SecretKey.For(location)));
        connection.Login.PasswordAccepted!("typed");
        Assert.Equal("typed", secrets.Read(SecretKey.For(location)));

        // Without the box ticked, nothing is kept.
        secrets.Delete(SecretKey.For(location));
        dialogs.Answers.Enqueue(("other", false));
        await Task.Run(() => prompts.Password(location, again: true));
        connection.Login.PasswordAccepted!("other");
        Assert.False(secrets.Contains(SecretKey.For(location)));

        // Where no store answers, Remember is not offered.
        bench.Workspace.Remote.Secrets = new MemorySecretStore(SecretStoreKind.None);
        dialogs.Answers.Enqueue(("third", false));
        await Task.Run(() => prompts.Password(location, again: false));
        Assert.Null(dialogs.Offered.Last());
    }
}

/// <summary>F-12: the command line on the panel's server, in the output mode.</summary>
[Collection(nameof(RemoteServers))]
public class RemoteCommandLineTests
{
    private static async Task Run(RemoteBench bench, string line)
    {
        var finished = false;
        void Done() => finished = true;
        bench.Workspace.CommandFinished += Done;
        bench.Workspace.CommandText = line;
        bench.Workspace.RunCommandLine();
        await Bench.WaitFor(() => finished, 30);
        bench.Workspace.CommandFinished -= Done;
        await RemoteBench.Settled(bench.Left);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task F12_runs_the_line_on_the_server_and_a_cd_moves_the_panel(bool sftp)
    {
        using var server = TestServer.Start(sftp: sftp);
        server.File("remote/sub dir/b.txt", "b");
        using var bench = new RemoteBench(server);
        var launcher = new FakeLauncher();
        bench.Workspace.Launcher = launcher;
        bench.Workspace.Locator = Wave3.Linux("gnome-terminal");
        await RemoteBench.Show(bench.Left, bench.Address("remote"));
        Assert.Equal(L("Comando sh sul server"), bench.Workspace.CommandLinePlaceholder);
        Assert.Null(bench.Workspace.CommandLineUnavailable);

        await Run(bench, "seq 1 200 2>/dev/null || awk 'BEGIN { for (i = 1; i <= 200; i++) print i }'");
        Assert.EndsWith("199\n200\n", bench.Workspace.OutputText(), StringComparison.Ordinal);
        Assert.Equal(bench.Address("remote"), bench.Left.Directory);

        await Run(bench, "cd 'sub dir' && ls");
        Assert.Contains("b.txt\n", bench.Workspace.OutputText(), StringComparison.Ordinal);
        Assert.Equal(bench.Address("remote/sub dir"), bench.Left.Directory);
        Assert.Contains("b.txt", Bench.Names(bench.Left));

        await Run(bench, "exit 4");
        Assert.Contains(L("Codice di uscita %d", 4), bench.Workspace.OutputText(), StringComparison.Ordinal);

        // Shift+Return and Open Terminal Here: ssh with a terminal, in the folder.
        bench.Workspace.CommandText = "ls";
        await bench.Workspace.Execute(CommandId.RunInTerminal);
        await bench.Workspace.Execute(CommandId.OpenTerminalHere);
        Assert.Equal(2, launcher.Started.Count);
        var scripts = launcher.Started.Select(s => s.Arguments[^1]).ToList();
        var texts = scripts.Select(File.ReadAllText).ToList();
        scripts.ForEach(File.Delete);
        foreach (var text in texts)
        {
            Assert.Contains("ssh -t ", text, StringComparison.Ordinal);
            Assert.Contains("sub dir", text, StringComparison.Ordinal);
        }
        // The line typed runs there first; then the login shell.
        Assert.Contains("&& ls; exec", texts[0], StringComparison.Ordinal);
        Assert.DoesNotContain("&& ls; exec", texts[1], StringComparison.Ordinal);
        Assert.Equal("", bench.Workspace.CommandText);
    }

    [AvaloniaFact]
    public async Task F12_a_server_that_offers_only_SFTP_dims_the_command_line_until_the_panel_is_elsewhere()
    {
        using var server = TestServer.Start(onlySftp: true);
        server.File("remote/a.txt");
        using var bench = new RemoteBench(server);
        await RemoteBench.Show(bench.Left, bench.Address("remote"));
        await Bench.WaitFor(() => bench.Workspace.CommandLineUnavailable is not null, 30);
        Assert.Equal(L("Questo server offre solo SFTP: niente comandi"), bench.Workspace.CommandLineUnavailable);
        Assert.Equal(L("Questo server offre solo SFTP: niente comandi"), bench.Workspace.CommandLinePlaceholder);
        Assert.False(bench.Workspace.CanExecute(CommandId.OpenTerminalHere));

        // Typing does not reach it, nor does Return run anything.
        bench.Workspace.TypeIntoCommandLine("ls");
        Assert.Equal("", bench.Workspace.CommandText);
        bench.Workspace.CommandText = "ls";
        bench.Workspace.RunCommandLine();
        Assert.False(bench.Workspace.CommandRunning);
        Assert.DoesNotContain("ls", bench.Workspace.OutputText(), StringComparison.Ordinal);

        // On the local panel it works again.
        bench.Workspace.SetActive(Side.Right);
        Assert.Null(bench.Workspace.CommandLineUnavailable);
        Assert.Null(bench.Workspace.CommandLinePlaceholder);
        bench.Workspace.TypeIntoCommandLine("x");
        Assert.Equal("lsx", bench.Workspace.CommandText);
    }

    [AvaloniaFact]
    public async Task F12_the_command_line_is_dimmed_in_the_window()
    {
        using var server = TestServer.Start(onlySftp: true);
        using var bench = new RemoteBench(server);
        var main = new MainWindow(bench.Workspace);
        main.Show();
        Dispatcher.UIThread.RunJobs();
        await RemoteBench.Show(bench.Left, bench.Address(""));
        await Bench.WaitFor(() => bench.Workspace.CommandLineUnavailable is not null, 30);
        bench.Workspace.NotifyChanged();
        Dispatcher.UIThread.RunJobs();
        var box = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(main).OfType<CommandLineView>().Single().Box;
        Assert.False(box.IsEnabled);
        Assert.Equal(L("Questo server offre solo SFTP: niente comandi"), box.PlaceholderText);
        bench.Workspace.SetActive(Side.Right);
        Dispatcher.UIThread.RunJobs();
        Assert.True(box.IsEnabled);
        main.Close();
    }
}

/// <summary>Answers the password prompt with Remember, as a test says; no window.</summary>
internal sealed class RememberingDialogs : IRemoteDialogs, IServerDialogs
{
    public Queue<(string Password, bool Remember)> Answers { get; } = [];
    public List<string?> Offered { get; } = [];

    public Task<(string Container, string Folder)?> AskContainer(IReadOnlyList<DockerContainer> containers) => Task.FromResult<(string, string)?>(null);

    public void ShowServers(ServersSession session)
    {
    }

    public Task<(string Password, bool Remember)?> AskServerPassword(string title, string message, string? rememberTitle)
    {
        Offered.Add(rememberTitle);
        return Task.FromResult<(string Password, bool Remember)?>(Answers.Count > 0 ? Answers.Dequeue() : null);
    }
}
