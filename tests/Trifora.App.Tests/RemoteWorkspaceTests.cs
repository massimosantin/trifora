using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.Core;
using Trifora.Platform;
using Trifora.TestSupport;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>The system as it is, except what would leave the test: the Trash, the editor, other applications.</summary>
internal sealed class RecordingPlatform : IPlatform
{
    private readonly IPlatform _real = CurrentPlatform.Instance;

    public List<string> Trashed { get; } = [];
    public List<string> Edited { get; } = [];
    public List<string> Opened { get; } = [];

    public PlatformKind Kind => _real.Kind;
    public ShellInfo Shell => _real.Shell;
    public string FileManagerName => _real.FileManagerName;

    public void MoveToTrash(string path)
    {
        lock (Trashed)
        {
            Trashed.Add(path);
        }
        FileOperation.DeleteItem(path);
    }

    public void Open(string path) => Opened.Add(path);
    public void Edit(string path) => Edited.Add(path);
    public void Reveal(string path) => Opened.Add(path);
    public void OpenTerminal(string folder, string? command) => Opened.Add(folder);
    public IReadOnlyList<Place> Volumes() => _real.Volumes();
    public IReadOnlyList<Place> Favourites() => _real.Favourites();
    public void Beep()
    {
    }
}

/// <summary>Picks the container a test says.</summary>
internal sealed class ScriptedRemoteDialogs : IRemoteDialogs
{
    public (string Container, string Folder)? Answer { get; set; }
    public List<IReadOnlyList<DockerContainer>> Offered { get; } = [];

    public Task<(string Container, string Folder)?> AskContainer(IReadOnlyList<DockerContainer> containers)
    {
        Offered.Add(containers);
        return Task.FromResult(Answer);
    }

    /// <summary>The pod Open a Kubernetes Pod chooses; what it was offered.</summary>
    public RemoteLocation? Pod { get; set; }
    public List<(IReadOnlyList<string> Contexts, string? Current, IReadOnlyList<KubePod> Pods)> PodsOffered { get; } = [];

    public Task<RemoteLocation?> AskPod(IReadOnlyList<string> contexts, string? current, IReadOnlyList<KubePod> pods, Func<string, Task<IReadOnlyList<KubePod>>> podsOf)
    {
        PodsOffered.Add((contexts, current, pods));
        return Task.FromResult(Pod);
    }

    /// <summary>The item of a list chosen, by its title; the lists offered.</summary>
    public string? Choice { get; set; }
    public List<IReadOnlyList<string>> Lists { get; } = [];

    public Task<int> AskFromList(string title, string message, IReadOnlyList<string> items)
    {
        Lists.Add(items);
        return Task.FromResult(Choice is null ? -1 : items.ToList().IndexOf(Choice));
    }
}

/// <summary>A workspace with a local folder in each panel and a private ssh server, whose files are in <see cref="Server"/>.</summary>
internal sealed class RemoteBench : IDisposable
{
    public RemoteBench(TestServer server, string key = "client", bool knowsHost = true, IEnumerable<SavedTab>? leftTabs = null)
    {
        Server = server;
        Root = Paths.Standardize(Directory.CreateTempSubdirectory("TriforaRemote-").FullName);
        Directory.CreateDirectory(Path.Combine(Root, "left"));
        Directory.CreateDirectory(Path.Combine(Root, "right"));
        if (knowsHost)
        {
            System.IO.File.WriteAllText(server.PathOf("known_hosts"), server.KnownHostsLine() + "\n" + server.KnownHostsLine().Replace("[127.0.0.1]", "[localhost]", StringComparison.Ordinal) + "\n");
        }
        Settings = new AppSettings
        {
            Left = new SavedSide(leftTabs?.ToList() ?? [new SavedTab(Path.Combine(Root, "left"))]),
            Right = new SavedSide([new SavedTab(Path.Combine(Root, "right"))]),
        };
        Workspace = new Workspace(Settings, Dialogs, Platform, action => Dispatcher.UIThread.Post(action));
        Workspace.Remote.Options = server.Options(key);
        Workspace.Remote.DockerTool = null;
        Workspace.Remote.Kubectl = (null, new Dictionary<string, string>());
        Workspace.RemoteDialogs = RemoteDialogs;
        Workspace.Start();
    }

    public TestServer Server { get; }
    public string Root { get; }
    public AppSettings Settings { get; }
    public FakeDialogs Dialogs { get; } = new();
    public RecordingPlatform Platform { get; } = new();
    public ScriptedRemoteDialogs RemoteDialogs { get; } = new();
    public Workspace Workspace { get; }
    public FilePanel Left => Workspace.Left;
    public FilePanel Right => Workspace.Right;

    public string PathOf(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public string File(string relative, string content = "x")
    {
        var path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    /// <summary>The address of a folder of the test server.</summary>
    public string Address(string relative, string host = "127.0.0.1") =>
        new RemoteLocation { User = Server.User, Host = host, Port = Server.Port, Path = Server.RemotePath(relative) }.Address;

    /// <summary>Shows a folder of the server in a panel and waits for it.</summary>
    public static async Task Show(FilePanel panel, string address)
    {
        Assert.True(panel.Navigate(address));
        await Settled(panel);
    }

    /// <summary>Waits for the listings of a panel to end.</summary>
    public static Task Settled(FilePanel panel) => Bench.WaitFor(() => panel.Pending is null, 20);

    public void Dispose()
    {
        Workspace.Dispose();
        try
        {
            FileOperation.DeleteItem(Root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Section 12l of Bifora's test plan (SFTP panels), on the workspace and a private sshd.</summary>
[Collection(nameof(RemoteServers))]
public class SftpWorkspaceTests
{
    [AvaloniaFact]
    public async Task The_terminal_of_a_server_panel_is_a_shell_on_the_server()
    {
        using var server = TestServer.Start();
        server.File("remote/a.txt", "one");
        using var bench = new RemoteBench(server);
        await RemoteBench.Show(bench.Left, bench.Address("remote"));
        bench.Workspace.HasTerminalScreen = true;
        var session = bench.Workspace.ShowTerminal();
        Assert.StartsWith("ssh ", session.Title, StringComparison.Ordinal);
        await Bench.WaitFor(() => session.IsRunning, 20);
        bench.Workspace.TerminateTerminals();
    }

    [AvaloniaFact]
    public async Task F01_shows_a_folder_of_the_server()
    {
        using var server = TestServer.Start();
        server.File("remote/a file [1].txt", "one");
        server.File("remote/star *.txt", "two");
        server.File("remote/it's \"quoted\".txt", "three");
        server.File("remote/sub/deep.txt", "deep");
        server.File("remote/.hidden", "h");
        using var bench = new RemoteBench(server);
        var panel = bench.Left;
        await RemoteBench.Show(panel, bench.Address("remote"));

        Assert.True(panel.IsRemote);
        Assert.Null(panel.Error);
        Assert.Equal(["..", "sub", "a file [1].txt", "it's \"quoted\".txt", "star *.txt"], Bench.Names(panel));
        Assert.Equal(bench.Address("remote"), panel.Directory);
        Assert.Equal("remote", panel.Tab.Title);
        Assert.Equal(3, panel.Items.Single(i => i.Name == "a file [1].txt").Size);
        // The server is remembered, without any password.
        Assert.Equal([new RemoteLocation { User = server.User, Host = "127.0.0.1", Port = server.Port }.Address], bench.Settings.SftpServers);
        Assert.Contains(bench.Workspace.Remote.Servers(), s => s.Port == server.Port);
        Assert.Contains(bench.Address("remote"), bench.Workspace.Recent.Entries);

        // Into a folder and back with the cursor on it.
        await bench.Workspace.Open(panel.Items.Single(i => i.Name == "sub"));
        await RemoteBench.Settled(panel);
        Assert.Equal(["..", "deep.txt"], Bench.Names(panel));
        panel.GoUp();
        await RemoteBench.Settled(panel);
        Assert.Equal(bench.Address("remote"), panel.Directory);
        Assert.Equal("sub", panel.CursorItem?.Name);

        // Hidden files follow the setting.
        await bench.Workspace.Execute(CommandId.ToggleHidden);
        await RemoteBench.Settled(panel);
        Assert.Contains(".hidden", Bench.Names(panel));

        // Back through the history, to this computer.
        panel.GoBack();
        await RemoteBench.Settled(panel);
        Assert.Equal(bench.Address("remote/sub"), panel.Directory);
        panel.GoBack();
        await RemoteBench.Settled(panel);
        panel.GoBack();
        Assert.False(panel.IsRemote);
        Assert.Equal(bench.PathOf("left"), panel.Directory);
    }

    [AvaloniaFact]
    public async Task F02_asks_to_trust_the_server_and_for_the_passphrase_and_cancel_leaves_the_panel()
    {
        using var server = TestServer.Start();
        server.File("remote/a.txt");
        using var bench = new RemoteBench(server, "locked", knowsHost: false);
        var panel = bench.Left;

        // Cancelling the passphrase: the panel stays where it was, and nothing is said.
        bench.Dialogs.Confirmations.Enqueue(true);
        await RemoteBench.Show(panel, bench.Address("remote"));
        Assert.False(panel.IsRemote);
        Assert.Equal(bench.PathOf("left"), panel.Directory);
        Assert.Contains(L("Server mai visto: %@", $"{server.User}@127.0.0.1:{server.Port}"), bench.Dialogs.Asked);
        Assert.Contains(bench.Dialogs.Asked, a => a.StartsWith("password:", StringComparison.Ordinal));
        Assert.Empty(bench.Dialogs.Errors);
        Assert.True(File.Exists(server.PathOf("known_hosts")));

        // The passphrase, typed once: the server is known now.
        bench.Dialogs.Asked.Clear();
        bench.Dialogs.Passwords.Enqueue(TestServer.Passphrase);
        await RemoteBench.Show(panel, bench.Address("remote"));
        Assert.True(panel.IsRemote);
        Assert.Equal(["..", "a.txt"], Bench.Names(panel));
        Assert.Single(bench.Dialogs.Asked);
        Assert.Contains(L("La chiave %@ è protetta da una passphrase.", Workspace.Abbreviate(server.PathOf("locked"))), bench.Dialogs.Asked[0], StringComparison.Ordinal);

        // A job of its own does not ask again.
        bench.Dialogs.Asked.Clear();
        panel.SetCursor("a.txt");
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Equal("x", File.ReadAllText(bench.PathOf("right/a.txt")));
        Assert.DoesNotContain(bench.Dialogs.Asked, a => a.StartsWith("password:", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task F03_copies_and_moves_both_ways_asking_before_replacing()
    {
        using var server = TestServer.Start();
        server.File("remote/same.txt", "from the server");
        server.File("remote/folder/inner.txt", "inner");
        server.File("remote/blocked/sub", "a file where a folder goes");
        using var bench = new RemoteBench(server);
        bench.File("right/same.txt", "local");
        var left = bench.Left;
        await RemoteBench.Show(left, bench.Address("remote"));

        // F5 to the local panel: each file there already is asked about first.
        left.SetMarks(["same.txt", "folder"]);
        bench.Dialogs.Confirmations.Enqueue(true);
        bench.Dialogs.Conflicts.Enqueue(FileOperation.ConflictChoice.Overwrite);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Contains("conflict:same.txt", bench.Dialogs.Asked);
        Assert.Contains(L("Copiare %@?", L("%d elementi", 2)), bench.Dialogs.Asked);
        Assert.Equal("from the server", File.ReadAllText(bench.PathOf("right/same.txt")));
        Assert.Equal("inner", File.ReadAllText(bench.PathOf("right/folder/inner.txt")));
        Assert.Empty(left.Marked);

        // F6 of a local folder to the server, where a file has the name of one of its subfolders.
        bench.File("right/blocked/sub/x.txt", "x");
        bench.File("right/blocked/free.txt", "free");
        bench.Right.Refresh();
        bench.Workspace.SetActive(Side.Right);
        bench.Right.SetCursor("blocked");
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Move);
        Assert.Equal("free", server.Read("remote/blocked/free.txt"));
        Assert.Equal("a file where a folder goes", server.Read("remote/blocked/sub"));
        Assert.Contains(L("Alcuni elementi non sono stati copiati"), bench.Dialogs.Told);
        // Only what was copied went to the Trash.
        Assert.Equal([bench.PathOf("right/blocked/free.txt")], bench.Platform.Trashed);
        Assert.True(File.Exists(bench.PathOf("right/blocked/sub/x.txt")));
        await RemoteBench.Settled(left);
        Assert.Contains("blocked", Bench.Names(left));

        // F6 from the server: what was copied is gone from it.
        bench.Workspace.SetActive(Side.Left);
        left.SetCursor("folder");
        bench.Dialogs.Confirmations.Enqueue(true);
        bench.Dialogs.Conflicts.Enqueue(FileOperation.ConflictChoice.Skip);
        await bench.Workspace.Execute(CommandId.Move);
        // Skipped: it stays on the server, and so does its folder.
        Assert.Equal("inner", server.Read("remote/folder/inner.txt"));

        // Files that may hold secrets are named before they leave.
        bench.File("right/secrets.json", "{}");
        bench.Right.Refresh();
        bench.Workspace.SetActive(Side.Right);
        bench.Right.SetCursor("secrets.json");
        bench.Dialogs.Choices.Enqueue(0);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Contains(bench.Dialogs.Asked, a => a.StartsWith("choose:" + L("«%@» potrebbe contenere segreti", "secrets.json"), StringComparison.Ordinal));
        Assert.False(server.Exists("remote/secrets.json"));
        bench.Workspace.SetActive(Side.Left);

        // Cancelling a question stops it all.
        bench.Dialogs.Confirmations.Enqueue(true);
        bench.Dialogs.Conflicts.Enqueue(FileOperation.ConflictChoice.Cancel);
        left.SetCursor("same.txt");
        await bench.Workspace.Execute(CommandId.Move);
        Assert.True(server.Exists("remote/same.txt"));
        Assert.Empty(bench.Dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task F06_a_link_to_a_folder_moved_to_the_server_leaves_what_it_leads_to()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symbolic links need rights on Windows.");
        using var server = TestServer.Start();
        server.File("remote/link/sub", "a file where a folder goes");
        using var bench = new RemoteBench(server);
        await RemoteBench.Show(bench.Left, bench.Address("remote"));
        bench.File("real/sub/x.txt", "x");
        bench.File("real/free.txt", "free");
        bench.File("real/empty/y.txt", "y");
        Directory.CreateSymbolicLink(bench.PathOf("right/link"), bench.PathOf("real"));
        bench.Right.Refresh();
        bench.Workspace.SetActive(Side.Right);

        // Not all of it could go: nothing behind the link is touched, nor the link.
        bench.Right.SetCursor("link");
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Move);
        Assert.Equal("free", server.Read("remote/link/free.txt"));
        Assert.Empty(bench.Platform.Trashed);
        Assert.True(File.Exists(bench.PathOf("real/free.txt")));
        Assert.True(File.Exists(bench.PathOf("real/empty/y.txt")));

        // All sent: only the link goes to the Trash.
        File.Delete(server.PathOf("remote/link/sub"));
        Directory.Delete(server.PathOf("remote/link"), recursive: true);
        bench.Right.SetCursor("link");
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Move);
        Assert.Equal("x", server.Read("remote/link/sub/x.txt"));
        Assert.Equal([bench.PathOf("right/link")], bench.Platform.Trashed);
        Assert.True(File.Exists(bench.PathOf("real/free.txt")));
        Assert.False(Path.Exists(bench.PathOf("right/link")));
    }

    [AvaloniaFact]
    public async Task F04_makes_renames_and_deletes_on_the_server()
    {
        using var server = TestServer.Start();
        server.File("remote/old.txt", "old");
        server.File("remote/taken.txt", "taken");
        server.File("remote/gone/inner.txt");
        using var bench = new RemoteBench(server);
        var panel = bench.Left;
        await RemoteBench.Show(panel, bench.Address("remote"));

        bench.Dialogs.Texts.Enqueue("made");
        await bench.Workspace.Execute(CommandId.NewFolder);
        await RemoteBench.Settled(panel);
        Assert.True(Directory.Exists(server.PathOf("remote/made")));
        Assert.Equal("made", panel.CursorItem?.Name);
        bench.Dialogs.Texts.Enqueue("made");
        await bench.Workspace.Execute(CommandId.NewFolder);
        Assert.Contains(L("«%@» esiste già.", "made"), bench.Dialogs.Errors);

        panel.SetCursor("old.txt");
        bench.Dialogs.Texts.Enqueue("new.txt");
        await bench.Workspace.Execute(CommandId.Rename);
        await RemoteBench.Settled(panel);
        Assert.Equal("old", server.Read("remote/new.txt"));
        Assert.Equal("new.txt", panel.CursorItem?.Name);

        // A name taken is refused.
        bench.Dialogs.Texts.Enqueue("taken.txt");
        await bench.Workspace.Execute(CommandId.Rename);
        Assert.Contains(L("«%@» esiste già.", "taken.txt"), bench.Dialogs.Errors);
        Assert.Equal("old", server.Read("remote/new.txt"));
        Assert.Equal("taken", server.Read("remote/taken.txt"));

        // F-22: the name typed in place, after a long press, renames on the server too, with no question.
        var asked = bench.Dialogs.Asked.Count;
        Assert.True(bench.Workspace.CanRenameInPlace(panel.CursorItem!));
        await bench.Workspace.RenameInPlace(panel, panel.Items.Single(i => i.Name == "new.txt"), "typed.txt");
        await RemoteBench.Settled(panel);
        Assert.Equal("old", server.Read("remote/typed.txt"));
        Assert.Equal("typed.txt", panel.CursorItem?.Name);
        Assert.Equal(asked, bench.Dialogs.Asked.Count);

        // F8 says there is no Trash, then deletes for good.
        panel.SetCursor("gone");
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Trash);
        await RemoteBench.Settled(panel);
        Assert.Contains(L("Eliminare definitivamente %@ dal server?", "«gone»"), bench.Dialogs.Asked);
        Assert.False(server.Exists("remote/gone"));
        Assert.DoesNotContain("gone", Bench.Names(panel));
        Assert.Empty(bench.Platform.Trashed);
    }

    [AvaloniaFact]
    public async Task F05_views_and_opens_a_copy_of_a_file_of_the_server()
    {
        using var server = TestServer.Start();
        server.File("remote/note.txt", "on the server");
        using var bench = new RemoteBench(server);
        var asked = new List<ViewRequest>();
        bench.Workspace.ViewRequested += asked.Add;
        var panel = bench.Left;
        await RemoteBench.Show(panel, bench.Address("remote"));
        panel.SetCursor("note.txt");
        await bench.Workspace.Execute(CommandId.View);
        var request = Assert.Single(asked);
        Assert.Equal("on the server", File.ReadAllText(request.Path));
        Assert.Equal(bench.Address("remote/note.txt"), request.DisplayPath);

        await bench.Workspace.Open(panel.CursorItem!);
        Assert.Equal("on the server", File.ReadAllText(Assert.Single(bench.Platform.Opened)));
    }

    [AvaloniaFact]
    public async Task F06_moves_within_a_server_and_copies_between_two()
    {
        using var server = TestServer.Start();
        server.File("remote/a/free.txt", "free");
        server.File("remote/a/taken/inner.txt", "new inner");
        server.File("remote/b/taken/other.txt", "other");
        // The same server by another name, from the test's ~/.ssh/config.
        server.File("ssh_config", "Host other\n  HostName 127.0.0.1\n");
        using var bench = new RemoteBench(server);
        await RemoteBench.Show(bench.Left, bench.Address("remote/a"));
        await RemoteBench.Show(bench.Right, bench.Address("remote/b"));

        // The free name is renamed; the taken one is copied file by file, then removed.
        bench.Left.SetMarks(["free.txt", "taken"]);
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Move);
        Assert.Equal("free", server.Read("remote/b/free.txt"));
        Assert.Equal("new inner", server.Read("remote/b/taken/inner.txt"));
        Assert.Equal("other", server.Read("remote/b/taken/other.txt"));
        Assert.False(server.Exists("remote/a/free.txt"));
        Assert.False(server.Exists("remote/a/taken/inner.txt"));

        // Another server (the same one by another name): through a folder of this computer.
        server.File("remote/c/copied.txt", "copied");
        await RemoteBench.Show(bench.Left, bench.Address("remote/c", "other"));
        Assert.True(bench.Left.IsRemote);
        bench.Left.SetCursor("copied.txt");
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Equal("copied", server.Read("remote/b/copied.txt"));
        Assert.Equal("copied", server.Read("remote/c/copied.txt"));
    }

    [AvaloniaFact]
    public async Task F07_a_tab_on_the_server_connects_again_at_launch()
    {
        using var server = TestServer.Start();
        server.File("remote/kept.txt");
        var address = new RemoteLocation { User = server.User, Host = "127.0.0.1", Port = server.Port, Path = server.RemotePath("remote") }.Address;
        using var bench = new RemoteBench(server, leftTabs: [new SavedTab(address)]);
        await RemoteBench.Settled(bench.Left);
        Assert.True(bench.Left.IsRemote);
        Assert.Equal(["..", "kept.txt"], Bench.Names(bench.Left));
        Assert.Equal(address, bench.Left.Save().Tabs[0].Path);
    }

    [AvaloniaFact]
    public async Task F08_commands_that_need_files_here_are_dimmed()
    {
        using var server = TestServer.Start();
        server.File("remote/a.txt");
        using var bench = new RemoteBench(server);
        await RemoteBench.Show(bench.Left, bench.Address("remote"));
        foreach (var id in new[] { CommandId.Pack, CommandId.Unpack, CommandId.Checksums, CommandId.MultiRename, CommandId.CompareFiles, CommandId.FindFiles,
                     CommandId.SearchInFiles, CommandId.CompareFolders, CommandId.AddBookmark, CommandId.CalculateFolderSizes, CommandId.ChangeAttributes,
                     CommandId.NewFile, CommandId.Reveal, CommandId.PasteFiles })
        {
            Assert.False(bench.Workspace.CanExecute(id), id.ToString());
        }
        // Open Terminal Here opens ssh there (F-12).
        foreach (var id in new[] { CommandId.Copy, CommandId.Move, CommandId.Rename, CommandId.NewFolder, CommandId.Trash, CommandId.View, CommandId.Edit, CommandId.Disconnect, CommandId.OpenTerminalHere })
        {
            Assert.True(bench.Workspace.CanExecute(id), id.ToString());
        }
        // With the server in the other panel, what compares or links the two panels.
        await bench.Workspace.Execute(CommandId.SwitchPanel);
        Assert.False(bench.Workspace.CanExecute(CommandId.CompareFolders));
        Assert.False(bench.Workspace.CanExecute(CommandId.MakeSymbolicLink));
        Assert.True(bench.Workspace.CanExecute(CommandId.Pack));
        Assert.False(bench.Workspace.CanExecute(CommandId.Disconnect));
    }

    [AvaloniaFact]
    public async Task F09_each_save_of_an_edited_copy_goes_back_to_the_server()
    {
        using var server = TestServer.Start();
        server.File("remote/edit me.txt", "first");
        using var bench = new RemoteBench(server);
        var panel = bench.Left;
        await RemoteBench.Show(panel, bench.Address("remote"));
        panel.SetCursor("edit me.txt");
        await bench.Workspace.Execute(CommandId.Edit);
        var local = Assert.Single(bench.Platform.Edited);
        Assert.Equal("first", File.ReadAllText(local));
        Assert.Equal(L("Ogni salvataggio di «%@» torna sul server", "edit me.txt"), bench.Workspace.LastNotice);

        var uploads = new List<string>();
        bench.Workspace.RemoteEdits.Uploaded += (path, error) => uploads.Add(path + (error is null ? "" : ": " + error.Message));
        foreach (var text in new[] { "second", "third" })
        {
            // A save made from the shell, a while ago: the editor has left it alone.
            File.WriteAllText(local, text);
            File.SetLastWriteTimeUtc(local, DateTime.UtcNow.AddSeconds(-2 - uploads.Count));
            var before = uploads.Count;
            bench.Workspace.RemoteEdits.Check();
            await Bench.WaitFor(() => uploads.Count > before, 20);
            Assert.Equal(local, uploads[^1]);
            Assert.Equal(text, server.Read("remote/edit me.txt"));
        }
        Assert.Equal(L("«%@» salvato su %@", "edit me.txt", $"{server.User}@127.0.0.1:{server.Port}"), bench.Workspace.LastNotice);
        // Nothing changed since: nothing goes up.
        bench.Workspace.RemoteEdits.Check();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, uploads.Count);

        // F4 again: a copy that matches the server is read again; one with changes not sent yet is opened as it is.
        File.WriteAllText(server.PathOf("remote/edit me.txt"), "changed on the server");
        await bench.Workspace.Execute(CommandId.Edit);
        Assert.Equal("changed on the server", File.ReadAllText(local));
        File.WriteAllText(local, "not sent yet");
        Assert.False(bench.Workspace.RemoteEdits.NeedsDownload(local));
        await bench.Workspace.Execute(CommandId.Edit);
        Assert.Equal("not sent yet", File.ReadAllText(local));
    }

    [AvaloniaFact]
    public async Task Errors_are_said_and_the_panel_stays()
    {
        using var server = TestServer.Start();
        using var bench = new RemoteBench(server);
        var panel = bench.Left;
        // A folder that is not there.
        await RemoteBench.Show(panel, bench.Address("missing"));
        Assert.False(panel.IsRemote);
        Assert.Equal(bench.PathOf("left"), panel.Directory);
        Assert.Single(bench.Dialogs.Errors);

        // A port nobody listens on.
        using var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        await bench.Workspace.GoTo($"sftp://{server.User}@127.0.0.1:{port}/x");
        await RemoteBench.Settled(panel);
        Assert.Equal(2, bench.Dialogs.Errors.Count);
        Assert.Contains("127.0.0.1", bench.Dialogs.Errors[1], StringComparison.Ordinal);
        Assert.Equal(bench.PathOf("left"), panel.Directory);

        // A key the server does not know.
        using var stranger = new RemoteBench(server, "stranger");
        await RemoteBench.Show(stranger.Left, stranger.Address("."));
        Assert.Contains(L("%@ non ha accettato né le chiavi né la password.", $"{server.User}@127.0.0.1:{server.Port}"), Assert.Single(stranger.Dialogs.Errors), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Addresses_open_from_the_command_line_and_go_to_folder_and_disconnect_comes_back()
    {
        using var server = TestServer.Start();
        server.File("remote/sub/x.txt");
        using var bench = new RemoteBench(server);
        var panel = bench.Left;

        bench.Workspace.CommandText = "cd " + bench.Address("remote");
        bench.Workspace.RunCommandLine();
        await RemoteBench.Settled(panel);
        Assert.Equal(bench.Address("remote"), panel.Directory);
        Assert.False(bench.Workspace.CommandRunning);
        Assert.Equal("cd " + bench.Address("remote"), bench.Workspace.History.Entries[^1]);

        // Go to Folder: a folder of the server the panel is on.
        bench.Dialogs.Texts.Enqueue("sub");
        await bench.Workspace.Execute(CommandId.GoToFolder);
        await RemoteBench.Settled(panel);
        Assert.Equal(bench.Address("remote/sub"), panel.Directory);

        // Connect to SFTP Server: the last server is proposed.
        bench.Dialogs.Texts.Enqueue(bench.Address("remote"));
        await bench.Workspace.Execute(CommandId.ConnectSftp);
        await RemoteBench.Settled(panel);
        Assert.Contains(bench.Dialogs.Asked, a => a.EndsWith("|" + new RemoteLocation { User = server.User, Host = "127.0.0.1", Port = server.Port }.Address, StringComparison.Ordinal));
        Assert.Equal(bench.Address("remote"), panel.Directory);
        bench.Dialogs.Texts.Enqueue("not an address at all");
        await bench.Workspace.Execute(CommandId.ConnectSftp);
        Assert.Contains(L("Indirizzo non valido"), bench.Dialogs.Told);

        // Disconnect: back to the last folder of this computer.
        await bench.Workspace.Execute(CommandId.Disconnect);
        Assert.False(panel.IsRemote);
        Assert.Equal(bench.PathOf("left"), panel.Directory);
        Assert.False(bench.Workspace.Remote.IsOpen(new RemoteLocation { User = server.User, Host = "127.0.0.1", Port = server.Port }));
    }
}

/// <summary>Section 12l2 of Bifora's test plan (Docker containers): only where docker or podman runs and the image is there already.</summary>
[Collection(nameof(RemoteServers))]
public class ContainerWorkspaceTests
{
    [AvaloniaFact]
    public async Task DK_opens_browses_and_changes_a_container()
    {
        var tool = DockerTool.Executable;
        Assert.SkipWhen(tool is null, "Neither docker nor podman is here.");
        var image = Environment.GetEnvironmentVariable("TRIFORA_TEST_IMAGE") is { Length: > 0 } chosen ? chosen : "docker.io/library/redis:6";
        var runner = new DockerConnection(RemoteLocation.Container("-"), tool);
        try
        {
            await Task.Run(() => runner.Run(["image", "inspect", image], timeout: TimeSpan.FromSeconds(30)));
        }
        catch (RemoteException e)
        {
            Assert.Skip($"The image {image} is not here, or the tool does not answer: {e.Message}");
        }
        var name = "trifora-test-" + Guid.NewGuid().ToString("N")[..8];
        await Task.Run(() =>
        {
            runner.Run(["run", "-d", "--rm", "--pull=never", "--name", name, "--entrypoint", "sleep", image, "infinity"], timeout: TimeSpan.FromMinutes(2));
            runner.Run(["exec", name, "sh", "-c", "mkdir -p '/srv/app/sub dir' && printf hello > '/srv/app/a file.txt' && printf b > '/srv/app/sub dir/b.txt'"]);
        });
        using var bench = new Bench();
        try
        {
            var workspace = bench.Workspace;
            var dialogs = new ScriptedRemoteDialogs { Answer = (name, "/srv/app") };
            workspace.RemoteDialogs = dialogs;
            workspace.Remote.DockerTool = tool;
            await workspace.Execute(CommandId.OpenContainer);
            await RemoteBench.Settled(bench.Left);
            Assert.Contains(dialogs.Offered[0], c => c.Name == name);
            Assert.Equal(RemoteLocation.Container(name, "/srv/app").Address, bench.Left.Directory);
            Assert.Equal(["..", "sub dir", "a file.txt"], Bench.Names(bench.Left));

            // F5 to this computer; F7, Shift+F6 and F8 in the container.
            bench.Left.SetCursor("sub dir");
            bench.Dialogs.Confirmations.Enqueue(true);
            await workspace.Execute(CommandId.Copy);
            Assert.Equal("b", File.ReadAllText(bench.PathOf("right/sub dir/b.txt")));
            bench.Dialogs.Texts.Enqueue("made");
            await workspace.Execute(CommandId.NewFolder);
            await RemoteBench.Settled(bench.Left);
            bench.Left.SetCursor("a file.txt");
            bench.Dialogs.Texts.Enqueue("renamed.txt");
            await workspace.Execute(CommandId.Rename);
            await RemoteBench.Settled(bench.Left);
            bench.Left.SetCursor("made");
            bench.Dialogs.Confirmations.Enqueue(true);
            await workspace.Execute(CommandId.Delete);
            await RemoteBench.Settled(bench.Left);
            Assert.Contains(L("Eliminare definitivamente %@ dal contenitore?", "«made»"), bench.Dialogs.Asked);
            Assert.Equal(["..", "sub dir", "renamed.txt"], Bench.Names(bench.Left));

            // A container that is not running: said, and the panel stays.
            await workspace.GoTo(RemoteLocation.Container(name + "-gone").Address, Side.Right);
            await RemoteBench.Settled(bench.Right);
            Assert.Contains(bench.Dialogs.Errors, e => e.Contains(L("Il contenitore «%@» non è in esecuzione.", name + "-gone"), StringComparison.Ordinal));
            Assert.Equal(bench.PathOf("right"), bench.Right.Directory);
        }
        finally
        {
            await Task.Run(() =>
            {
                try
                {
                    runner.Run(["rm", "-f", name], timeout: TimeSpan.FromSeconds(60));
                }
                catch (RemoteException)
                {
                }
            });
        }
    }

    [AvaloniaFact]
    public async Task Without_docker_or_podman_the_containers_are_not_offered()
    {
        using var bench = new Bench();
        bench.Workspace.Remote.DockerTool = null;
        bench.Workspace.Remote.Options = new SshOptions { ConfigFile = bench.PathOf("no-config"), UseDefaultKeys = false };
        await bench.Workspace.Execute(CommandId.OpenContainer);
        Assert.Contains(L("Docker non trovato"), bench.Dialogs.Told);
        Assert.False(bench.Workspace.Remote.HasDocker);
    }
}

/// <summary>Section 7 of Bifora's test plan, the remote part of the locations dropdown, and DK-01, DK-07.</summary>
public class RemoteLocationsMenuTests
{
    private static List<string?> Headers(Bench bench) =>
        Views.RemoteMenus.Items(bench.Workspace, Side.Left, () => { }).OfType<Avalonia.Controls.MenuItem>().Select(m => m.Header as string).ToList();

    [AvaloniaFact]
    public async Task Lists_recent_servers_the_hosts_of_the_ssh_configuration_and_the_containers()
    {
        using var bench = new Bench(b => b.File("ssh/config", "Host myserver web\n  HostName 192.0.2.5\nHost *.internal\n  User x\n"));
        var remote = bench.Workspace.Remote;
        remote.Options = new SshOptions { ConfigFile = bench.PathOf("ssh/config"), UseDefaultKeys = false };
        remote.DockerTool = null;
        remote.Remember(new RemoteLocation { User = "me", Host = "host", Port = 2222, Path = "/srv" });
        remote.Remember(RemoteLocation.Container("not remembered"));
        Assert.Equal(["sftp://me@host:2222"], bench.Workspace.Settings.SftpServers);
        // Without docker or podman there is no Containers section.
        Assert.Equal(["SFTP", "me@host:2222", "myserver", "web", Commands.Info(CommandId.ConnectSftp).Title], Headers(bench));

        // A tool that does not answer: said, with the reason in the tip.
        remote.DockerTool = OperatingSystem.IsWindows() ? @"C:\nowhere\docker.exe" : "/usr/bin/false";
        Assert.Contains(L("Ricerca dei contenitori…"), Headers(bench));
        await Bench.WaitFor(() => remote.ContainersRead && !remote.ReadingContainers);
        var headers = Headers(bench);
        Assert.Contains(L("Contenitori"), headers);
        Assert.Contains(L("Docker non risponde"), headers);
        Assert.Contains(L("Apri un contenitore…"), headers);
    }

    [AvaloniaFact]
    public async Task REM32_Delete_takes_a_host_of_the_ssh_configuration_off_the_lists_and_leaves_the_file()
    {
        const string config = "Host myserver web\n  HostName 192.0.2.5\n";
        using var bench = new Bench(b => b.File("ssh/config", config));
        var remote = bench.Workspace.Remote;
        remote.Options = new SshOptions { ConfigFile = bench.PathOf("ssh/config"), UseDefaultKeys = false };
        remote.DockerTool = null;
        var session = new ServersSession(bench.Workspace);
        session.Selected = session.Rows.ToList().FindIndex(r => r is ServersSession.Row.Configured { Host: "web" });
        Assert.True(session.CanDelete);
        await session.Delete();
        Assert.DoesNotContain(session.Rows, r => r is ServersSession.Row.Configured { Host: "web" });
        Assert.Contains(session.Rows, r => r is ServersSession.Row.Configured { Host: "myserver" });
        Assert.Equal(["SFTP", "myserver", Commands.Info(CommandId.ConnectSftp).Title], Headers(bench));
        Assert.Equal(["web"], bench.Workspace.Settings.HiddenSshHosts);
        Assert.Equal(config, File.ReadAllText(bench.PathOf("ssh/config")));
        Assert.Empty(bench.Dialogs.Asked);
    }
}

[CollectionDefinition(nameof(RemoteServers), DisableParallelization = true)]
public class RemoteServers;
