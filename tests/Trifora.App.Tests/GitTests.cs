using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Repositories for the tests, made with the user's own git configuration kept out; a test is skipped where git is not installed.</summary>
internal static class GitBench
{
    private static readonly Lazy<bool> Prepared = new(() =>
    {
        var empty = Path.Combine(Path.GetTempPath(), "TriforaAppTests-empty.gitconfig");
        File.WriteAllText(empty, "[init]\n\tdefaultBranch = main\n[commit]\n\tgpgsign = false\n[core]\n\tautocrlf = false\n");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", empty);
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_NAME", "Test");
        Environment.SetEnvironmentVariable("GIT_AUTHOR_EMAIL", "test@example.com");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_NAME", "Test");
        Environment.SetEnvironmentVariable("GIT_COMMITTER_EMAIL", "test@example.com");
        return true;
    });

    public static void Require()
    {
        _ = Prepared.Value;
        if (!Git.IsAvailable)
        {
            Assert.Skip("git is not installed here");
        }
    }

    /// <summary>Runs git as from a terminal; with <paramref name="check"/> it must succeed.</summary>
    public static string Run(string directory, string[] arguments, bool check = true)
    {
        var start = new ProcessStartInfo(Git.Executable!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = directory,
        };
        foreach (var argument in (string[])["-c", "core.hooksPath=" + (OperatingSystem.IsWindows() ? "NUL" : "/dev/null"), .. arguments])
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(!check || process.ExitCode == 0, "git " + string.Join(' ', arguments) + ": " + errors.Result);
        return output;
    }

    public static string G(this Bench bench, string folder, params string[] arguments) => Run(bench.PathOf(folder), arguments);

    /// <summary>
    /// TESTING.md 17's setup in the left panel: a commit, then a file
    /// modified, another staged, a staged one changed again, a new file
    /// staged, one untracked, a file changed in a subfolder, and an ignored
    /// folder and pattern.
    /// </summary>
    public static Bench Repository(Action<Bench>? more = null, Trifora.Platform.IPlatform? platform = null) => new(b =>
    {
        Require();
        b.G("left", "init", "-q");
        b.File("left/.gitignore", "build/\n*.log\n");
        b.File("left/modified.txt", "one\n");
        b.File("left/staged.txt", "one\n");
        b.File("left/both.txt", "one\n");
        b.File("left/src/deep.txt", "one\n");
        b.File("left/clean.txt", "one\n");
        b.G("left", "add", "-A");
        b.G("left", "commit", "-q", "-m", "one");
        b.File("left/modified.txt", "two\n");
        b.File("left/staged.txt", "two\n");
        b.File("left/both.txt", "two\n");
        b.G("left", "add", "staged.txt", "both.txt");
        b.File("left/both.txt", "three\n");
        b.File("left/added.txt", "new\n");
        b.G("left", "add", "added.txt");
        b.File("left/untracked.txt", "u\n");
        b.File("left/src/deep.txt", "two\n");
        b.File("left/build/out.o", "o");
        b.File("left/trace.log", "l");
        more?.Invoke(b);
    }, platform);

    public static Task Ready(Bench bench, FilePanel panel) => Bench.WaitFor(() => bench.Workspace.GitStatusOf(panel) is not null);

    public static GitRowState? State(Bench bench, FilePanel panel, string name) =>
        bench.Workspace.GitStateOf(panel, panel.Items.First(i => i.Name == name));

    /// <summary>A mark as letters, "M+" for green, "M-" for orange, "U!" for red.</summary>
    public static string Badge(Bench bench, FilePanel panel, string name) =>
        string.Concat(GitTexts.Badge(State(bench, panel, name)).Select(p => p.Text + p.Tone switch
        {
            GitTexts.Tone.Staged => "+",
            GitTexts.Tone.Unstaged => "-",
            _ => "!",
        }));
}

/// <summary>Bifora's TESTING.md section 17 (Git), with 12d (worktrees), 12z, 12za and the Git parts of 12n.</summary>
public class GitTests
{
    private static readonly string[] AgedFiles = ["left/README.md", "left/docs/guide.md", "left/src/deep/x.swift"];
    private static readonly string[] AgedFolders = ["left/docs", "left/src/deep", "left/src"];

    [AvaloniaFact]
    public async Task G01_G02_G03_G04_marks_folders_ignored_files_and_the_header()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        Assert.Equal("M-", GitBench.Badge(bench, bench.Left, "modified.txt"));
        Assert.Equal("M+", GitBench.Badge(bench, bench.Left, "staged.txt"));
        Assert.Equal("M+M-", GitBench.Badge(bench, bench.Left, "both.txt"));
        Assert.Equal("A+", GitBench.Badge(bench, bench.Left, "added.txt"));
        Assert.Equal("?-", GitBench.Badge(bench, bench.Left, "untracked.txt"));
        Assert.Equal("", GitBench.Badge(bench, bench.Left, "clean.txt"));
        // A folder: a dot, orange for what is not staged.
        Assert.Equal("●-", GitBench.Badge(bench, bench.Left, "src"));
        // Ignored: no mark, the state says so (the list dims it).
        Assert.Equal(GitStateKind.Ignored, GitBench.State(bench, bench.Left, "trace.log")?.Entry?.Kind);
        Assert.Equal("", GitBench.Badge(bench, bench.Left, "trace.log"));
        Assert.Equal(GitStateKind.Ignored, GitBench.State(bench, bench.Left, "build")?.Entry?.Kind);
        // The header: the branch and the changed files.
        var (summary, details) = ws.GitHeader(bench.Left)!.Value;
        Assert.Equal("main ●6", summary);
        Assert.Contains(L("Branch: %@", "main"), details, StringComparison.Ordinal);
        Assert.Equal(L("In stage: %@", L("modificato")) + " · " + L("Non in stage: %@", L("modificato")),
            GitTexts.Description(GitBench.State(bench, bench.Left, "both.txt")!.Value));
    }

    [AvaloniaFact]
    public async Task G05_G06_subfolders_and_outside_a_repository()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Left.Navigate(bench.PathOf("left/src"));
        Assert.Equal("src/", ws.GitLocationOf(bench.Left)?.Prefix);
        Assert.Equal("M-", GitBench.Badge(bench, bench.Left, "deep.txt"));
        // The right panel is outside any repository: no column, no branch.
        Assert.Null(ws.GitLocationOf(bench.Right));
        Assert.Null(ws.GitHeader(bench.Right));
        bench.Left.Navigate(bench.PathOf("right"));
        Assert.Null(ws.GitHeader(bench.Left));
    }

    [AvaloniaFact]
    public async Task G07_G09_changes_made_elsewhere_show_in_both_panels()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        bench.Right.Navigate(bench.PathOf("left/src"));
        await GitBench.Ready(bench, bench.Left);
        await GitBench.Ready(bench, bench.Right);
        Assert.Same(ws.GitStatusOf(bench.Left), ws.GitStatusOf(bench.Right));
        // From a terminal: a clean file changed, the untracked one added.
        bench.File("left/clean.txt", "changed\n");
        bench.G("left", "add", "untracked.txt");
        await Bench.WaitFor(() => GitBench.Badge(bench, bench.Left, "clean.txt") == "M-" && GitBench.Badge(bench, bench.Left, "untracked.txt") == "A+");
        Assert.Equal("main ●7", ws.GitHeader(bench.Right)!.Value.Summary);
    }

    [AvaloniaFact]
    public async Task G10_the_state_turned_off_and_on()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        ws.Settings.ShowsGit = false;
        ws.GitSettingsChanged();
        Assert.Null(ws.GitHeader(bench.Left));
        Assert.Null(GitBench.State(bench, bench.Left, "modified.txt"));
        // Nor a command of git, inside a repository or outside; the changes from now are not git's.
        ws.SetActive(Side.Right);
        Assert.False(ws.CanExecute(CommandId.GitInit));
        Assert.True(ws.CanExecute(CommandId.ToggleRecentMark));
        ws.SetActive(Side.Left);
        Assert.False(ws.CanExecute(CommandId.GitStage));
        ws.Settings.ShowsGit = true;
        ws.GitSettingsChanged();
        await GitBench.Ready(bench, bench.Left);
        Assert.NotNull(ws.GitHeader(bench.Left));
    }

    /// <summary>G-10: turned off, git has no menu, no buttons and no keys; turned on, the usual buttons are back.</summary>
    [AvaloniaFact]
    public void G10_git_off_leaves_no_menu_no_buttons_and_no_keys()
    {
        using var bench = new Bench();
        var ws = bench.Workspace;
        ws.Settings.ShowsGit = false;
        var main = new Views.MainWindow(ws);
        main.Show();
        Assert.DoesNotContain(CommandId.GitStatus, main.Toolbar.Buttons.Keys);
        Assert.DoesNotContain(main.Toolbar.Available, id => id.StartsWith("git", StringComparison.Ordinal));
        Assert.DoesNotContain(Commands.Menus(git: false), m => m.Title == "Git");
        var key = Commands.Info(CommandId.GitStage).Gesture!;
        Assert.Null(Commands.ForGesture(key.Key, key.KeyModifiers, git: false));
        Assert.Equal(CommandId.GitStage, Commands.ForGesture(key.Key, key.KeyModifiers));

        // The defaults put back while git is off are still "none chosen".
        main.Toolbar.RestoreDefaults();
        Assert.Null(ws.Settings.ToolbarButtons);
        // Arranged while git is off: turned on, the buttons come before the flexible space.
        main.Toolbar.SetArrangement(["goBack", ToolbarItems.FlexibleSpace, "openTerminalHere"]);
        ws.Settings.ShowsGit = true;
        ws.GitSettingsChanged();
        Assert.Contains(CommandId.GitStatus, main.Toolbar.Buttons.Keys);
        Assert.Equal("gitShowStatus", main.Toolbar.Arrangement[1]);
        Assert.Equal([ToolbarItems.FlexibleSpace, "openTerminalHere"], main.Toolbar.Arrangement.TakeLast(2));
        main.Close();
    }

    /// <summary>The trash of the tests: what goes there, and nothing in the user's own.</summary>
    private static Bench RepositoryWithTrash(out RecordingPlatform trash, Action<Bench>? more = null)
    {
        trash = new RecordingPlatform();
        return GitBench.Repository(more, trash);
    }

    [AvaloniaFact]
    public async Task Discard_takes_the_chosen_files_back_to_the_last_commit()
    {
        using var bench = RepositoryWithTrash(out var trash);
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Left.SetCursor("clean.txt");
        Assert.False(ws.CanExecute(CommandId.GitDiscard));
        bench.Left.SetMarks(["both.txt", "untracked.txt", "src"]);
        Assert.True(ws.CanExecute(CommandId.GitDiscard));

        // No: nothing changes.
        await ws.Execute(CommandId.GitDiscard);
        Assert.Equal([L("Scartare le modifiche di %d elementi?", 3)], bench.Dialogs.Asked);
        Assert.Empty(trash.Trashed);
        Assert.Equal("three\n", File.ReadAllText(bench.PathOf("left/both.txt")));

        bench.Dialogs.Confirmations.Enqueue(true);
        await ws.Execute(CommandId.GitDiscard);
        Assert.Empty(bench.Dialogs.Errors);
        Assert.Equal("one\n", File.ReadAllText(bench.PathOf("left/both.txt")));
        Assert.Equal("one\n", File.ReadAllText(bench.PathOf("left/src/deep.txt")));
        Assert.False(File.Exists(bench.PathOf("left/untracked.txt")));
        Assert.Equal(["both.txt", "deep.txt", "untracked.txt"], trash.Trashed.Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal));
        Assert.Empty(bench.Left.Marked);
        // What was not chosen is as it was.
        Assert.Equal("two\n", File.ReadAllText(bench.PathOf("left/modified.txt")));
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)!.ChangeCount == 3);

        // From the rows of the status window too.
        await ws.Execute(CommandId.GitStatus);
        var status = ws.GitStatusSession!;
        bench.Dialogs.Confirmations.Enqueue(true);
        Assert.True(await status.Discard([status.Rows.Single(r => r.Entry.Path == "modified.txt")]));
        Assert.Equal(L("Scartare le modifiche di «%@»?", "modified.txt"), bench.Dialogs.Asked[^1]);
        Assert.Equal("one\n", File.ReadAllText(bench.PathOf("left/modified.txt")));
        status.Close();
    }

    /// <summary>G-80: what is chosen goes into the stash, what is staged elsewhere stays staged.</summary>
    [AvaloniaFact]
    public async Task Stash_the_chosen_files_only()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        GitMenuItem Item() => ws.GitMenu(GitList.Stashes).Single(i => i.Title == L("Metti da parte i file scelti…"));
        bench.Left.SetCursor("clean.txt");
        Assert.Null(Item().Action);
        bench.Left.SetMarks(["modified.txt", "untracked.txt", "src"]);
        // Cancelled: nothing moves.
        await Item().Action!();
        Assert.Empty(Git.Stashes(bench.PathOf("left")));

        bench.Dialogs.Texts.Enqueue("some");
        await Item().Action!();
        Assert.Empty(bench.Dialogs.Errors);
        Assert.Equal("On main: some", Git.Stashes(bench.PathOf("left")).Single().Message);
        Assert.Equal("one\n", File.ReadAllText(bench.PathOf("left/modified.txt")));
        Assert.Equal("one\n", File.ReadAllText(bench.PathOf("left/src/deep.txt")));
        Assert.False(File.Exists(bench.PathOf("left/untracked.txt")));
        Assert.Equal("A  added.txt\nMM both.txt\nM  staged.txt\n", bench.G("left", "status", "--porcelain"));
        Assert.Empty(bench.Left.Marked);
    }

    /// <summary>G-77: each line with its commit; a click shows the commit and this window stays.</summary>
    [AvaloniaFact]
    public async Task Blame_lists_the_lines_with_their_commits()
    {
        using var bench = GitBench.Repository(b =>
        {
            b.File("left/lines.txt", "first\nsecond\n");
            b.G("left", "add", "lines.txt");
            b.G("left", "commit", "-q", "-m", "lines", "--", "lines.txt");
            b.File("left/lines.txt", "first\nsecond\na\rb\n");
        });
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        foreach (var name in (string[])["untracked.txt", "src"])
        {
            bench.Left.SetCursor(name);
            Assert.False(ws.CanExecute(CommandId.GitBlame), name);
        }
        bench.Left.SetMarks(["lines.txt", "clean.txt"]);
        Assert.False(ws.CanExecute(CommandId.GitBlame));
        bench.Left.MarkAll(false);
        bench.Left.SetCursor("lines.txt");
        Assert.True(ws.CanExecute(CommandId.GitBlame));
        await ws.Execute(CommandId.GitBlame);

        var blame = ws.GitBlameSession!;
        var commit = Git.Log(bench.PathOf("left"), 1)[0];
        var lines = blame.Text.Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.StartsWith(commit.Hash[..8] + "  " + commit.Date.LocalDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "  Test", lines[0], StringComparison.Ordinal);
        Assert.Equal(["first", "second", "a b"], lines.Select(l => l[blame.TextStart..]));
        Assert.Equal(["1", "2", "3"], lines.Select(l => l[blame.NumberStart..blame.TextStart].Trim()));
        Assert.Contains(L("non in un commit"), lines[2], StringComparison.Ordinal);
        Assert.Null(blame.CommitAt(2));
        Assert.Null(blame.CommitAt(3));

        // A click on the name of the commit, not beside it.
        var window = new Views.BlameWindow(ws, blame);
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var view = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<AvaloniaEdit.Rendering.TextView>().Single();
        void Click(int line, int column)
        {
            var place = view.GetVisualPosition(new AvaloniaEdit.TextViewPosition(line, column), AvaloniaEdit.Rendering.VisualYPosition.LineMiddle) + new Avalonia.Point(2, 0);
            var point = Avalonia.VisualExtensions.TranslatePoint(view, place, window)!.Value;
            Avalonia.Headless.HeadlessWindowExtensions.MouseDown(window, point, Avalonia.Input.MouseButton.Left);
            Avalonia.Headless.HeadlessWindowExtensions.MouseUp(window, point, Avalonia.Input.MouseButton.Left);
        }
        Click(1, blame.TextStart + 1);
        Click(3, 3);
        Assert.Null(ws.GitDiffSession);
        Click(2, 3);
        await Bench.WaitFor(() => ws.GitDiffSession is not null);
        Assert.Contains("+second", ws.GitDiffSession!.Text, StringComparison.Ordinal);
        Assert.True(window.IsVisible);
        window.Close();
    }

    /// <summary>G-78, G-79: the page of what is chosen opens in the browser; what was not pushed is an error.</summary>
    [AvaloniaFact]
    public async Task Open_on_the_website_of_the_remote()
    {
        using var bench = RepositoryWithTrash(out var platform, b =>
        {
            GitBench.Run(b.Root, ["init", "-q", "--bare", "origin.git"]);
            b.G("left", "remote", "add", "origin", "../origin.git");
            b.G("left", "push", "-q", "-u", "origin", "main");
            b.G("left", "remote", "set-url", "origin", "https://user:secret@github.com/o/n.git");
        });
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Left.SetMarks(["clean.txt", "src"]);
        Assert.False(ws.CanExecute(CommandId.GitOpenOnSite));
        bench.Left.MarkAll(false);
        foreach (var name in (string[])["clean.txt", "src", ".."])
        {
            bench.Left.SetCursor(name);
            await ws.Execute(CommandId.GitOpenOnSite);
        }
        Assert.Equal(["https://github.com/o/n/blob/main/clean.txt", "https://github.com/o/n/tree/main/src", "https://github.com/o/n/tree/main"], platform.Opened);

        bench.Left.SetCursor("untracked.txt");
        await ws.Execute(CommandId.GitOpenOnSite);
        Assert.Equal([L("«%@» non è ancora sul remote: prima va inviato con Push.", "untracked.txt")], bench.Dialogs.Errors);
        Assert.Equal(3, platform.Opened.Count);

        bench.Left.SetCursor("..");
        await ws.Execute(CommandId.GitHistory);
        var history = ws.GitHistorySession!;
        await history.Loaded;
        await history.OpenOnSite(history.Commits[0]);
        Assert.Equal("https://github.com/o/n/commit/" + history.Commits[0].Hash, platform.Opened[^1]);
        history.Close();
    }

    [AvaloniaFact]
    public async Task Stop_tracking_leaves_the_file_on_disk()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Left.SetCursor("untracked.txt");
        Assert.False(ws.CanExecute(CommandId.GitUntrack));
        bench.Left.SetCursor("clean.txt");
        Assert.True(ws.CanExecute(CommandId.GitUntrack));
        bench.Dialogs.Confirmations.Enqueue(true);
        await ws.Execute(CommandId.GitUntrack);
        Assert.Equal([L("Smettere di tracciare «%@»?", "clean.txt")], bench.Dialogs.Asked);
        Assert.True(File.Exists(bench.PathOf("left/clean.txt")));
        Assert.DoesNotContain("clean.txt", bench.G("left", "ls-files"), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Amend_starts_from_the_last_message_and_is_all_there_is_with_nothing_to_commit()
    {
        using var bench = GitBench.Repository(b => b.G("left", "reset", "-q"));
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        await ws.Execute(CommandId.GitCommit);
        var commit = ws.GitCommitSession!;
        Assert.True(commit.CanChangeAmend);
        Assert.True(commit.IncludeAll);
        Assert.False(commit.CanChangeIncludeAll);
        // Ticked: the last message, and only it unless asked; unticked: as before.
        commit.Amend = true;
        Assert.Equal("one", commit.Message);
        Assert.Equal(L("Correggi l'ultimo commit su %@", "main"), commit.Title);
        Assert.False(commit.IncludeAll);
        Assert.True(commit.CanChangeIncludeAll);
        commit.Amend = false;
        Assert.Equal("", commit.Message);
        Assert.True(commit.IncludeAll);
        // A message already written is kept.
        commit.Message = "everything";
        commit.Amend = true;
        commit.IncludeAll = true;
        Assert.Equal("everything", commit.Message);
        Assert.True(await commit.Commit());
        Assert.Equal(["everything"], Git.Log(bench.PathOf("left"), 10).Select(c => c.Subject));

        // Nothing to commit: the dialog corrects the last one, and cannot do otherwise.
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)!.ChangeCount == 0);
        Assert.True(ws.CanExecute(CommandId.GitCommit));
        Assert.False(ws.CanExecute(CommandId.GitStageAll));
        await ws.Execute(CommandId.GitCommit);
        commit = ws.GitCommitSession!;
        Assert.True(commit.Amend);
        commit.Amend = false;
        Assert.True(commit.Amend);
        Assert.Equal("everything", commit.Message);
        Assert.False(commit.Last!.Value.IsOnRemote);
    }

    [AvaloniaFact]
    public async Task The_commit_window_follows_the_choice_to_amend()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        await ws.Execute(CommandId.GitCommit);
        var window = new Views.CommitWindow(ws.GitCommitSession!);
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var amend = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.CheckBox>()
            .Single(b => b.Content as string == L("Correggi l'ultimo commit invece di farne uno nuovo"));
        var message = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.TextBox>().Single();
        amend.IsChecked = true;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal("one", message.Text);
        Assert.Equal(L("Correggi l'ultimo commit su %@", "main"), window.Title);
        message.Text = "";
        amend.IsChecked = false;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(L("Commit su %@", "main"), window.Title);
        window.Close();
    }

    /// <summary>A conflict in <c>app.txt</c> between <c>main</c>, checked out, and <c>side</c>; nothing has been merged yet.</summary>
    private static void Diverged(Bench b)
    {
        GitBench.Require();
        b.File("left/app.txt", "base\n");
        b.G("left", "init", "-q");
        b.G("left", "add", "-A");
        b.G("left", "commit", "-q", "-m", "base");
        b.G("left", "switch", "-q", "-c", "side");
        b.File("left/app.txt", "side\n");
        b.G("left", "commit", "-q", "-am", "side");
        b.G("left", "switch", "-q", "main");
        b.File("left/app.txt", "main\n");
        b.G("left", "commit", "-q", "-am", "main");
    }

    [AvaloniaFact]
    public async Task Merge_a_branch_from_the_menu_then_abandon_it_or_complete_it()
    {
        using var bench = new Bench(Diverged);
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        Assert.False(ws.CanExecute(CommandId.GitContinue));
        Assert.Equal(L("Continua ciò che si è interrotto"), ws.GitTitle(CommandId.GitContinue));

        async Task Merge()
        {
            bench.Dialogs.Confirmations.Enqueue(true);
            await ws.GitMenu(GitList.Branches).Single(i => i.Title == L("Unisci in «%@»", "main")).Children!.Single().Action!();
            Assert.Equal(L("Unire «%1$@» in «%2$@»?", "side", "main"), bench.Dialogs.Asked[^1]);
            await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)!.IsMerging);
        }
        await Merge();
        Assert.Contains("git merge --no-edit side", ws.OutputText(), StringComparison.Ordinal);
        Assert.True(ws.OutputVisible);
        Assert.Equal(L("Continua il %1$@", "merge", "Merge") + "…", ws.GitTitle(CommandId.GitContinue));
        await ws.Execute(CommandId.GitStatus);
        Assert.Contains(L("Merge da completare con un commit"), ws.GitStatusSession!.BranchLine, StringComparison.Ordinal);
        ws.GitStatusSession.Close();

        // The conflict is open: no commit, and the file is named.
        await ws.Execute(CommandId.GitContinue);
        Assert.Contains("app.txt", bench.Dialogs.Errors.Single(), StringComparison.Ordinal);
        Assert.Null(ws.GitCommitSession);
        bench.Dialogs.Confirmations.Enqueue(true);
        await ws.Execute(CommandId.GitAbort);
        Assert.Equal(L("Abbandonare il %@?", "merge"), bench.Dialogs.Asked[^1]);
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)!.Pending is null);
        Assert.Equal("main\n", File.ReadAllText(bench.PathOf("left/app.txt")));

        // Resolved with our lines: nothing differs, and the commit still completes the merge.
        await Merge();
        bench.File("left/app.txt", "main\n");
        bench.G("left", "add", "app.txt");
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)!.ChangeCount == 0);
        await ws.Execute(CommandId.GitContinue);
        var commit = ws.GitCommitSession!;
        Assert.EndsWith(L("Questo commit completa il merge."), commit.Summary, StringComparison.Ordinal);
        Assert.False(commit.CanChangeAmend);
        commit.Message = "merge side";
        Assert.True(await commit.Commit());
        Assert.Equal(2, bench.G("left", "log", "-1", "--format=%P").Trim().Split(' ').Length);
    }

    [AvaloniaFact]
    public async Task A_rebase_that_stopped_goes_on_from_the_menu()
    {
        using var bench = new Bench(b =>
        {
            Diverged(b);
            GitBench.Run(b.PathOf("left"), ["rebase", "-q", "side"], check: false);
        });
        var ws = bench.Workspace;
        var main = new Views.MainWindow(ws);
        main.Show();
        await GitBench.Ready(bench, bench.Left);
        Assert.Equal(GitPending.Rebase, ws.GitStatusOf(bench.Left)!.Pending);
        Assert.False(ws.GitStatusOf(bench.Left)!.CanAmend);
        Assert.Equal(L("Abbandona il %1$@…", "rebase", "Rebase"), ws.GitTitle(CommandId.GitAbort));
        bench.File("left/app.txt", "both\n");
        bench.G("left", "add", "app.txt");
        await ws.Execute(CommandId.GitContinue);
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)!.Pending is null);
        Assert.Equal("main\nside\nbase\n", bench.G("left", "log", "--format=%s"));
        main.Close();
    }

    [AvaloniaFact]
    public async Task The_history_of_a_branch_gives_its_commits_to_the_one_in_use()
    {
        using var bench = new Bench(b =>
        {
            Diverged(b);
            b.G("left", "switch", "-q", "side");
            b.File("left/extra.txt", "x\n");
            b.G("left", "add", "-A");
            b.G("left", "commit", "-q", "-m", "extra");
            b.G("left", "switch", "-q", "main");
        });
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        await ws.GitMenu(GitList.Branches).Single(i => i.Title == L("Mostra la cronologia di")).Children!.Single().Action!();
        var history = ws.GitHistorySession!;
        await history.Loaded;
        Assert.Equal(["extra", "side", "base"], history.Commits.Select(c => c.Subject));
        Assert.Equal(L("%1$@ — cronologia di %2$@", Workspace.Abbreviate(bench.PathOf("left")), "side"), history.Title);

        // Its commit on the branch in use, then undone there.
        var extra = history.Commits[0];
        Assert.True(history.CanReplay);
        Assert.False(await history.Replay(GitPending.CherryPick, extra));
        bench.Dialogs.Confirmations.Enqueue(true);
        Assert.True(await history.Replay(GitPending.CherryPick, extra));
        Assert.True(File.Exists(bench.PathOf("left/extra.txt")));
        bench.Dialogs.Confirmations.Enqueue(true);
        Assert.True(await history.Replay(GitPending.Revert, extra));
        Assert.Equal(L("Annullare %1$@ in «%2$@»?", extra.ShortHash, "main"), bench.Dialogs.Asked[^1]);
        Assert.False(File.Exists(bench.PathOf("left/extra.txt")));
        Assert.Empty(bench.Dialogs.Errors);

        // One in conflict stops: no other until it is settled.
        bench.Dialogs.Confirmations.Enqueue(true);
        await history.Replay(GitPending.CherryPick, history.Commits.First(c => c.Subject == "side"));
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)!.Pending == GitPending.CherryPick);
        Assert.False(history.CanReplay);
        bench.Dialogs.Confirmations.Enqueue(true);
        await ws.Execute(CommandId.GitAbort);
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)!.Pending is null);

        // A tag and a branch made from a commit show in the open history at once.
        bench.Dialogs.Texts.Enqueue("old");
        bench.Dialogs.Texts.Enqueue("");
        await history.NewTag(history.Commits[^1]);
        await Bench.WaitFor(() => history.Commits[^1].Refs.Contains("tag: old"));
        bench.Dialogs.Texts.Enqueue("again");
        await history.NewBranch(history.Commits[^1]);
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)!.Branch == "again" && history.Commits[^1].Refs.Any(r => r.EndsWith("again", StringComparison.Ordinal)));
        history.Close();
    }

    [AvaloniaFact]
    public async Task Tags_are_made_sent_and_deleted_from_the_menu()
    {
        using var bench = GitBench.Repository(b =>
        {
            GitBench.Run(b.Root, ["init", "-q", "--bare", "origin.git"]);
            b.G("left", "remote", "add", "origin", "../origin.git");
        });
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        Assert.Equal([L("Nuovo tag…")], ws.GitMenu(GitList.Tags).Select(i => i.Title));
        bench.Dialogs.Texts.Enqueue("v1");
        bench.Dialogs.Texts.Enqueue("The first");
        await ws.GitMenu(GitList.Tags)[0].Action!();
        Assert.Equal(L("Nome del tag da dare a %@:", "main"), bench.Dialogs.Asked[0].Split('|')[1]);
        var tag = ws.GitMenu(GitList.Tags)[2];
        Assert.StartsWith("v1 — ", tag.Title, StringComparison.Ordinal);
        await tag.Children!.Single(i => i.Title == L("Invia al remote")).Action!();
        Assert.Equal("v1\n", GitBench.Run(bench.PathOf("origin.git"), ["tag"]));
        await tag.Children!.Single(i => i.Title == L("Mostra cronologia")).Action!();
        await ws.GitHistorySession!.Loaded;
        Assert.Equal("v1", ws.GitHistorySession.Reference);
        Assert.Equal(["one"], ws.GitHistorySession.Commits.Select(c => c.Subject));
        ws.GitHistorySession.Close();
        bench.Dialogs.Confirmations.Enqueue(true);
        await tag.Children!.Single(i => i.Title == L("Elimina…")).Action!();
        Assert.Equal([L("Nuovo tag…")], ws.GitMenu(GitList.Tags).Select(i => i.Title));
        Assert.Equal("v1\n", GitBench.Run(bench.PathOf("origin.git"), ["tag"]));
    }

    [AvaloniaFact]
    public async Task G15_G50_what_the_git_menu_offers_inside_and_outside()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Left.SetCursor("modified.txt");
        Assert.True(ws.CanExecute(CommandId.GitStage));
        Assert.True(ws.CanExecute(CommandId.GitCommit));
        Assert.True(ws.CanExecute(CommandId.GitHistory));
        Assert.False(ws.CanExecute(CommandId.GitInit));
        Assert.False(ws.CanExecute(CommandId.GitResolveConflict));
        // Outside: only Create and Clone.
        ws.SetActive(Side.Right);
        Assert.True(ws.CanExecute(CommandId.GitInit));
        Assert.True(ws.CanExecute(CommandId.GitClone));
        foreach (var id in new[] { CommandId.GitStage, CommandId.GitCommit, CommandId.GitStatus, CommandId.GitHistory, CommandId.GitPush })
        {
            Assert.False(ws.CanExecute(id));
        }
        // G-49: the lists say the panel is not in a repository.
        Assert.Equal([L("Il pannello attivo non è in un repository git")], ws.GitMenu(GitList.Branches).Select(i => i.Title));
        Assert.Null(ws.GitMenu(GitList.Branches)[0].Action);
    }

    [AvaloniaFact]
    public async Task G16_G17_stage_and_unstage_the_marked_files()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Left.SetMarks(["modified.txt", "untracked.txt", "src", "trace.log"]);
        await ws.Execute(CommandId.GitStage);
        await Bench.WaitFor(() => GitBench.Badge(bench, bench.Left, "modified.txt") == "M+");
        Assert.Equal("A+", GitBench.Badge(bench, bench.Left, "untracked.txt"));
        Assert.Equal("●+", GitBench.Badge(bench, bench.Left, "src"));
        Assert.Equal(GitStateKind.Ignored, GitBench.State(bench, bench.Left, "trace.log")?.Entry?.Kind);
        Assert.Empty(bench.Dialogs.Errors);
        Assert.Empty(bench.Left.Marked);

        bench.Left.SetMarks(["staged.txt", "src", "clean.txt"]);
        await ws.Execute(CommandId.GitUnstage);
        await Bench.WaitFor(() => GitBench.Badge(bench, bench.Left, "staged.txt") == "M-");
        Assert.Equal("●-", GitBench.Badge(bench, bench.Left, "src"));
        Assert.Equal("two\n", File.ReadAllText(bench.PathOf("left/staged.txt")));
        Assert.Empty(bench.Dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task Staging_a_private_key_asks_first()
    {
        using var bench = GitBench.Repository(b => b.File("left/id_ed25519", "-----BEGIN OPENSSH PRIVATE KEY-----\n"));
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Left.SetMarks(["id_ed25519"]);
        // Cancel: nothing goes into the index.
        bench.Dialogs.Choices.Enqueue(0);
        await ws.Execute(CommandId.GitStage);
        Assert.Empty(bench.Dialogs.Choices);
        Assert.DoesNotContain("id_ed25519", GitBench.Run(bench.PathOf("left"), ["diff", "--cached", "--name-only"]), StringComparison.Ordinal);

        // Stage All asks too; going on stages it.
        bench.Dialogs.Choices.Enqueue(1);
        await ws.Execute(CommandId.GitStageAll);
        await Bench.WaitFor(() => GitBench.Run(bench.PathOf("left"), ["diff", "--cached", "--name-only"]).Contains("id_ed25519", StringComparison.Ordinal));
        Assert.Empty(bench.Dialogs.Choices);
    }

    [AvaloniaFact]
    public async Task G19_show_diff_in_sections()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Left.SetMarks(["both.txt", "untracked.txt"]);
        await ws.Execute(CommandId.GitDiff);
        var diff = ws.GitDiffSession!;
        Assert.Equal(L("Differenze — %@", L("%d elementi", 2)), diff.Title);
        var text = diff.Text;
        Assert.Contains("━━ " + L("In stage") + " ━━", text, StringComparison.Ordinal);
        Assert.Contains("━━ " + L("Non in stage") + " ━━", text, StringComparison.Ordinal);
        Assert.Contains("━━ " + L("Non tracciati") + " ━━", text, StringComparison.Ordinal);
        var lines = text.Split('\n');
        Assert.Equal(DiffLineKind.Added, diff.Kinds[Array.IndexOf(lines, "+three")]);
        Assert.Equal(DiffLineKind.Removed, diff.Kinds[Array.IndexOf(lines, "-two")]);
        Assert.Equal(DiffLineKind.Added, diff.Kinds[Array.IndexOf(lines, "+u")]);
        // On "..": the whole folder.
        bench.Left.MarkAll(false);
        bench.Left.SetCursor(0);
        await ws.Execute(CommandId.GitDiff);
        Assert.Contains("src/deep.txt", ws.GitDiffSession!.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task G20_G21_G22_changed_files_follow_stage_and_commit()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        await ws.Execute(CommandId.GitShowChanges);
        Assert.True(bench.Left.InResults);
        Assert.Equal(L("Modifiche"), bench.Left.Tab.Title);
        Assert.Equal(L("%@ — file modificati", Workspace.Abbreviate(bench.PathOf("left"))), ws.GitHeaderPath(bench.Left));
        Assert.Equal(["added.txt", "both.txt", "modified.txt", Path.Combine("src", "deep.txt"), "staged.txt", "untracked.txt"],
            Bench.Names(bench.Left).Where(n => n != "..").Order(StringComparer.Ordinal));
        Assert.Equal("M+", GitBench.Badge(bench, bench.Left, "staged.txt"));

        // Commit what is staged: the list follows.
        await ws.Execute(CommandId.GitCommit);
        var commit = ws.GitCommitSession!;
        Assert.Equal(L("Commit su %@", "main"), commit.Title);
        Assert.Equal(3, commit.Staged);
        Assert.False(commit.IncludeAll);
        Assert.False(commit.CanCommit);
        commit.Message = "Two\n\nWith a second paragraph.";
        Assert.True(await commit.Commit());
        await Bench.WaitFor(() => !Bench.Names(bench.Left).Contains("staged.txt"));
        Assert.Contains("both.txt", Bench.Names(bench.Left));
        Assert.Equal(["Two", "one"], Git.Log(bench.PathOf("left"), 10).Select(c => c.Subject));
    }

    [AvaloniaFact]
    public async Task G23_with_nothing_staged_every_change_is_committed()
    {
        using var bench = GitBench.Repository(b => b.G("left", "reset", "-q"));
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        await ws.Execute(CommandId.GitCommit);
        var commit = ws.GitCommitSession!;
        Assert.True(commit.IncludeAll);
        Assert.False(commit.CanChangeIncludeAll);
        commit.IncludeAll = false;
        Assert.True(commit.IncludeAll);
        commit.Message = "everything";
        Assert.True(await commit.Commit());
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)!.Entries.All(e => e.State.Kind == GitStateKind.Ignored));
    }

    [AvaloniaFact]
    public async Task G27_G28_G29_G32_the_history_opens_commits_and_their_differences()
    {
        using var bench = GitBench.Repository(b =>
        {
            b.G("left", "commit", "-q", "-m", "two");
            b.G("left", "tag", "v2");
        });
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Left.SetCursor(0);
        await ws.Execute(CommandId.GitHistory);
        var history = ws.GitHistorySession!;
        await history.Loaded;
        Assert.Equal(["two", "one"], history.Commits.Select(c => c.Subject));
        Assert.Contains("tag: v2", GitHistorySession.RowTitle(history.Commits[0]), StringComparison.Ordinal);
        Assert.Equal(L("Commit: %d", 2), history.Describe(null, ws.Formatter));
        Assert.StartsWith(history.Commits[1].ShortHash + " · Test · ", history.Describe(history.Commits[1], ws.Formatter), StringComparison.Ordinal);

        // A commit opens as a folder in the panel beside.
        Assert.True(await history.Open(history.Commits[1]));
        Assert.True(bench.Right.InArchive);
        Assert.Equal(Side.Right, ws.ActiveSide);
        Assert.Contains("staged.txt", Bench.Names(bench.Right));
        Assert.DoesNotContain("added.txt", Bench.Names(bench.Right));

        // Its differences: author, message, patch.
        await history.ShowDiff(history.Commits[0]);
        Assert.Contains("Author: Test <test@example.com>", ws.GitDiffSession!.Text, StringComparison.Ordinal);
        Assert.Contains("+two", ws.GitDiffSession.Text, StringComparison.Ordinal);
        history.Close();

        // G-28: of a file only its commits.
        ws.SetActive(Side.Left);
        bench.Left.SetCursor("clean.txt");
        await ws.Execute(CommandId.GitHistory);
        await ws.GitHistorySession!.Loaded;
        Assert.Equal(["one"], ws.GitHistorySession.Commits.Select(c => c.Subject));
        Assert.True(ws.GitHistorySession.Follow);
        Assert.True(await ws.GitHistorySession.Open(ws.GitHistorySession.Commits[0]));
        Assert.Equal("clean.txt", bench.Right.CursorItem?.Name);
        ws.GitHistorySession.Close();
    }

    [AvaloniaFact]
    public async Task G37_push_fetch_and_pull_write_to_the_output()
    {
        using var bench = GitBench.Repository(b =>
        {
            GitBench.Run(b.Root, ["init", "-q", "--bare", "origin.git"]);
            b.G("left", "commit", "-q", "-am", "two");
            b.G("left", "remote", "add", "origin", "../origin.git");
        });
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        await ws.Execute(CommandId.GitPush);
        Assert.Contains("git push -u origin main", ws.OutputText(), StringComparison.Ordinal);
        Assert.False(ws.OutputVisible);
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)?.Upstream == "origin/main");
        await ws.Execute(CommandId.GitFetch);
        await ws.Execute(CommandId.GitPull);
        Assert.Contains("git fetch --all", ws.OutputText(), StringComparison.Ordinal);
        Assert.Contains("git pull --no-edit", ws.OutputText(), StringComparison.Ordinal);
        Assert.Empty(bench.Dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task G41_G42_G44_G45_branches()
    {
        using var bench = GitBench.Repository(b => b.G("left", "commit", "-q", "-am", "two"));
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        var items = ws.GitMenu(GitList.Branches);
        Assert.Equal("main", items[0].Title);
        Assert.True(items[0].IsChecked);
        var newBranch = items.First(i => i.Title == L("Nuovo branch…"));
        bench.Dialogs.Texts.Enqueue("topic");
        await newBranch.Action!();
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)?.Branch == "topic");
        Assert.Equal(L("Nome del branch da creare a partire da %@:", "main"), bench.Dialogs.Asked[^1].Split('|')[1]);

        // Back to main from the list; then topic deleted, after a question.
        await ws.GitMenu(GitList.Branches).First(i => i.Title == "main").Action!();
        await Bench.WaitFor(() => ws.GitStatusOf(bench.Left)?.Branch == "main");
        var delete = ws.GitMenu(GitList.Branches).First(i => i.Title == L("Elimina branch")).Children!;
        bench.Dialogs.Confirmations.Enqueue(true);
        await delete.First(i => i.Title == "topic…").Action!();
        Assert.Equal(["main"], Git.Branches(bench.PathOf("left")).Select(b => b.Name));
    }

    [AvaloniaFact]
    public async Task G46_G47_G48_stash_and_remotes()
    {
        using var bench = GitBench.Repository();
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Dialogs.Texts.Enqueue("half an idea");
        await ws.GitMenu(GitList.Stashes)[0].Action!();
        Assert.False(File.Exists(bench.PathOf("left/untracked.txt")));
        Assert.True(File.Exists(bench.PathOf("left/trace.log")));
        var stashes = ws.GitMenu(GitList.Stashes);
        Assert.StartsWith("On main: half an idea — ", stashes[4].Title, StringComparison.Ordinal);
        await stashes[2].Action!();
        Assert.True(File.Exists(bench.PathOf("left/untracked.txt")));
        Assert.Null(ws.GitMenu(GitList.Stashes)[2].Action);

        bench.Dialogs.Texts.Enqueue("origin");
        bench.Dialogs.Texts.Enqueue("../elsewhere.git");
        await ws.GitMenu(GitList.Remotes).First(i => i.Title == L("Aggiungi remote…")).Action!();
        Assert.Equal("origin — ../elsewhere.git", ws.GitMenu(GitList.Remotes)[0].Title);
        bench.Dialogs.Confirmations.Enqueue(true);
        await ws.GitMenu(GitList.Remotes)[0].Children!.First(i => i.Title == L("Rimuovi…")).Action!();
        Assert.Equal([L("Aggiungi remote…")], ws.GitMenu(GitList.Remotes).Select(i => i.Title));
    }

    [AvaloniaFact]
    public async Task G51_G52_create_and_clone_a_repository()
    {
        GitBench.Require();
        using var bench = new Bench(b => b.File("right/a.txt", "a"));
        var ws = bench.Workspace;
        ws.SetActive(Side.Right);
        bench.Dialogs.Confirmations.Enqueue(true);
        await ws.Execute(CommandId.GitInit);
        Assert.True(Directory.Exists(bench.PathOf("right/.git")));
        Assert.Equal(Git.SystemFilesIgnored, File.ReadAllText(bench.PathOf("right/.gitignore")));
        await GitBench.Ready(bench, bench.Right);
        Assert.Equal("?-", GitBench.Badge(bench, bench.Right, "a.txt"));
        Assert.False(ws.CanExecute(CommandId.GitInit));

        bench.G("right", "add", "-A");
        bench.G("right", "commit", "-q", "-m", "one");
        ws.SetActive(Side.Left);
        bench.Dialogs.Texts.Enqueue(bench.PathOf("right"));
        bench.Dialogs.Texts.Enqueue("copy");
        await ws.Execute(CommandId.GitClone);
        Assert.Equal("a", File.ReadAllText(bench.PathOf("left/copy/a.txt")));
        Assert.Equal("copy", bench.Left.CursorItem?.Name);
        Assert.Contains("git clone -- ", ws.OutputText(), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task G55_G56_add_to_gitignore()
    {
        using var bench = GitBench.Repository(b => b.File("left/drafts/x.txt", "x"));
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Left.SetCursor("drafts");
        await ws.Execute(CommandId.GitIgnore);
        Assert.EndsWith("/drafts/\n", File.ReadAllText(bench.PathOf("left/.gitignore")), StringComparison.Ordinal);
        await Bench.WaitFor(() => GitBench.State(bench, bench.Left, "drafts")?.Entry?.Kind == GitStateKind.Ignored);
        Assert.Empty(bench.Dialogs.Asked);
        // A file git tracks: the line, then whether to stop tracking it. No leaves it tracked.
        bench.Left.SetCursor("clean.txt");
        await ws.Execute(CommandId.GitIgnore);
        Assert.Equal([L("Già seguiti da git: %d. Smettere di tracciarli?", 1)], bench.Dialogs.Asked);
        Assert.EndsWith("/clean.txt\n", File.ReadAllText(bench.PathOf("left/.gitignore")), StringComparison.Ordinal);
        Assert.Contains("clean.txt", bench.G("left", "ls-files"), StringComparison.Ordinal);

        bench.Dialogs.Confirmations.Enqueue(true);
        await ws.Execute(CommandId.GitIgnore);
        Assert.DoesNotContain("clean.txt", bench.G("left", "ls-files"), StringComparison.Ordinal);
        Assert.True(File.Exists(bench.PathOf("left/clean.txt")));
    }

    [AvaloniaFact]
    public async Task G58_G59_the_status_window_and_its_list_in_the_other_panel()
    {
        using var bench = GitBench.Repository(b => b.G("left", "mv", "clean.txt", "renamed.txt"));
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        await ws.Execute(CommandId.GitStatus);
        var status = ws.GitStatusSession!;
        Assert.Equal(L("Stato — %@", "left"), status.Title);
        Assert.Equal(L("Branch: %@", "main") + " — " + L("Non segue un branch remoto"), status.BranchLine);
        Assert.Equal(L("In stage: %d · Non in stage: %d · Non tracciati: %d", 4, 3, 1), status.Summary);
        Assert.Equal(["added.txt", "both.txt", "clean.txt → renamed.txt", "staged.txt", "modified.txt", "src/deep.txt", "untracked.txt"],
            status.Rows.Select(r => r.Title));
        Assert.Equal(L("Non tracciato"), status.Rows[^1].Description);

        await status.Stage([status.Rows[^1]]);
        await Bench.WaitFor(() => status.Rows.All(r => r.Entry.State.Kind != GitStateKind.Untracked));
        status.Fill();
        Assert.Equal(Side.Right, ws.ActiveSide);
        Assert.True(bench.Right.InResults);
        Assert.Contains("untracked.txt", Bench.Names(bench.Right));

        // Stage in the window's menu names files that may hold secrets first, as the Git menu does (Bifora bc73d27): cancelled, nothing staged.
        File.WriteAllText(bench.PathOf("left/.env"), "API_TOKEN=abc123\n");
        await Bench.WaitFor(() => status.Rows.Any(r => r.Entry.Path == ".env"), 20);
        Assert.False(await status.Stage([status.Rows.Single(r => r.Entry.Path == ".env")]));
        Assert.Equal(GitStateKind.Untracked, status.Rows.Single(r => r.Entry.Path == ".env").Entry.State.Kind);
        status.Close();
    }

    [AvaloniaFact]
    public async Task W01_W02_worktrees()
    {
        using var bench = GitBench.Repository(b => b.G("left", "commit", "-q", "-am", "two"));
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        var items = ws.GitMenu(GitList.Worktrees);
        Assert.True(items[0].IsChecked);
        Assert.StartsWith("main — ", items[0].Title, StringComparison.Ordinal);
        bench.Dialogs.Texts.Enqueue("feature");
        bench.Dialogs.Texts.Enqueue(null);
        await items.First(i => i.Title == L("Nuovo worktree…")).Action!();
        Assert.EndsWith(bench.PathOf("left-feature"), bench.Dialogs.Asked[^1], StringComparison.Ordinal);

        bench.Dialogs.Texts.Enqueue("feature");
        bench.Dialogs.Texts.Enqueue(bench.PathOf("left-feature"));
        await ws.GitMenu(GitList.Worktrees).First(i => i.Title == L("Nuovo worktree…")).Action!();
        Assert.Equal(2, bench.Left.Tabs.Count);
        Assert.Equal(bench.PathOf("left-feature"), bench.Left.Directory);
        await GitBench.Ready(bench, bench.Left);
        Assert.Equal("feature", ws.GitStatusOf(bench.Left)?.Branch);
        var trees = ws.GitMenu(GitList.Worktrees);
        Assert.False(trees[0].IsChecked);
        Assert.True(trees[1].IsChecked);
        Assert.StartsWith("feature — ", trees[1].Title, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task B01_B02_compare_with_a_tag()
    {
        GitBench.Require();
        using var bench = new Bench(b =>
        {
            b.File("left/a.txt", "one\n");
            b.File("left/b.txt", "two\n");
            b.File("left/docs/c.md", "three\n");
            b.G("left", "init", "-q");
            b.G("left", "add", "-A");
            b.G("left", "commit", "-q", "-m", "first");
            b.G("left", "tag", "v1");
            b.File("left/a.txt", "one, changed\n");
            File.Delete(b.PathOf("left/b.txt"));
            b.File("left/docs/new.md", "new\n");
        });
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Dialogs.Texts.Enqueue("v1");
        await ws.Execute(CommandId.GitCompare);
        Assert.Equal(L("%1$@ — rispetto a %2$@", Workspace.Abbreviate(bench.PathOf("left")), "v1"), ws.GitHeaderPath(bench.Left));
        Assert.Equal(["a.txt", Path.Combine("docs", "new.md")], Bench.Names(bench.Left).Where(n => n != ".."));
        Assert.Equal(L("Rispetto a %1$@: %2$d file diversi, di cui %3$d nuovi; %4$d tolti (sono nell'altro pannello)", "v1", 2, 1, 1), ws.LastNotice);
        Assert.True(bench.Right.InArchive);
        Assert.Contains("b.txt", Bench.Names(bench.Right));

        CompareRequest? request = null;
        ws.CompareRequested += r => request = r;
        bench.Left.SetCursor("a.txt");
        await ws.Execute(CommandId.CompareFiles);
        Assert.Equal("v1:a.txt", request?.LeftPath);
        Assert.Equal("one\n", File.ReadAllText(request!.Left));
        Assert.Equal(bench.PathOf("left/a.txt"), request.Right);
        // B-03: a new file was not there.
        bench.Left.SetCursor(Path.Combine("docs", "new.md"));
        await ws.Execute(CommandId.CompareFiles);
        Assert.Equal([L("«%@» è nuovo", "new.md")], bench.Dialogs.Told);
    }

    [AvaloniaFact]
    public async Task MC01_MC04_resolve_a_merge_conflict()
    {
        static string Lines(int changed, string text) =>
            string.Concat(Enumerable.Range(1, 20).Select(i => (i == 2 || i == 18) && changed > 0 ? $"{text} {i}\n" : $"line {i}\n"));
        GitBench.Require();
        using var bench = new Bench(b =>
        {
            b.File("left/app.swift", Lines(0, ""));
            b.G("left", "init", "-q");
            b.G("left", "add", "-A");
            b.G("left", "commit", "-q", "-m", "base");
            b.G("left", "switch", "-q", "-c", "feature");
            b.File("left/app.swift", Lines(1, "theirs"));
            b.G("left", "commit", "-q", "-am", "feature");
            b.G("left", "switch", "-q", "main");
            b.File("left/app.swift", Lines(1, "ours"));
            b.G("left", "commit", "-q", "-am", "main");
            GitBench.Run(b.PathOf("left"), ["merge", "-q", "feature"], check: false);
        });
        var ws = bench.Workspace;
        await GitBench.Ready(bench, bench.Left);
        bench.Left.SetCursor("app.swift");
        Assert.Equal("U!", GitBench.Badge(bench, bench.Left, "app.swift"));
        Assert.True(ws.CanExecute(CommandId.GitResolveConflict));
        await ws.Execute(CommandId.GitResolveConflict);
        var merge = ws.MergeSession!;
        Assert.Equal(L("Conflitto %1$d di %2$d", 1, 2), merge.Position);
        Assert.Equal(L("La nostra (%@)", "HEAD"), merge.OursTitle);
        Assert.Equal(L("La loro (%@)", "feature"), merge.TheirsTitle);
        Assert.False(merge.CanSave);
        merge.Choose(ConflictChoice.Ours);
        Assert.Equal(1, merge.Current);
        merge.Choose(ConflictChoice.TheirsThenOurs);
        Assert.Equal(L("Risolti: %1$d di %2$d", 2, 2), merge.Resolution);
        Assert.True(merge.CanSave);
        Assert.True(await merge.Save());
        Assert.Contains("ours 2\n", File.ReadAllText(bench.PathOf("left/app.swift")), StringComparison.Ordinal);
        Assert.Contains("theirs 18\nours 18\n", File.ReadAllText(bench.PathOf("left/app.swift")), StringComparison.Ordinal);
        await Bench.WaitFor(() => GitBench.Badge(bench, bench.Left, "app.swift") == "M+");
        Assert.False(ws.CanExecute(CommandId.GitResolveConflict));
    }

    [AvaloniaFact]
    public async Task R01_R03_files_changed_lately_and_from_now()
    {
        using var bench = new Bench(b =>
        {
            var old = DateTime.Now.AddHours(-2);
            foreach (var path in AgedFiles)
            {
                File.SetLastWriteTime(b.File(path, "a"), old);
            }
            b.File("left/src/deep/x.swift", "changed");
            b.File("left/notes.md", "new");
            foreach (var folder in AgedFolders)
            {
                Directory.SetLastWriteTime(b.PathOf(folder), old);
            }
        });
        var ws = bench.Workspace;
        ws.Settings.HighlightsRecentChanges = true;
        ws.Settings.RecentChangesPeriodMinutes = 15;
        ws.RecentSettingsChanged();
        bool Recent(string name) => ws.IsRecent(bench.Left, bench.Left.Items.First(i => i.Name == name));
        await Bench.WaitFor(() => Recent("src"));
        Assert.True(Recent("notes.md"));
        Assert.False(Recent("docs"));
        Assert.False(Recent("README.md"));
        Assert.Equal(2, ws.RecentCount(bench.Left));

        await ws.Execute(CommandId.ToggleRecentMark);
        Assert.True(ws.IsChecked(CommandId.ToggleRecentMark));
        await Bench.WaitFor(() => !Recent("src"));
        Assert.Equal(0, ws.RecentCount(bench.Left));
        await ws.Execute(CommandId.ToggleRecentMark);
        Assert.False(ws.IsChecked(CommandId.ToggleRecentMark));
        await Bench.WaitFor(() => Recent("src"));
    }

    [AvaloniaFact]
    public async Task D05_clean_up_leaves_the_folders_git_keeps_files_in()
    {
        GitBench.Require();
        using var bench = new Bench(b =>
        {
            b.File("left/web/package.json", "{}");
            b.File("left/web/node_modules/lib/index.js", "n");
            b.File("left/repo/Cargo.toml", "[package]");
            b.File("left/repo/target/kept.txt", "k");
            b.G("left/repo", "init", "-q");
            b.G("left/repo", "add", "-A");
            b.G("left/repo", "commit", "-q", "-m", "one");
        });
        var ws = bench.Workspace;
        await ws.Execute(CommandId.CleanUpBuildFolders);
        var session = ws.CleanupSession!;
        await Bench.WaitFor(() => session.Ready.IsCompleted);
        var target = session.Rows.First(r => r.Folder.Path.EndsWith("target", StringComparison.Ordinal));
        Assert.True(target.Tracked);
        Assert.False(target.Chosen);
        Assert.True(session.Rows.First(r => r.Folder.Path.EndsWith("node_modules", StringComparison.Ordinal)).Chosen);
        Assert.Contains(L("con file tenuti da git, lasciate stare: %@", ws.Formatter.Number(1)), session.Status, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Search_in_files_reads_what_git_lists()
    {
        using var bench = GitBench.Repository();
        await Task.CompletedTask;
        var files = Git.RepositoryFiles(bench.PathOf("left"))!.Select(p => Path.GetFileName(p)).ToHashSet();
        Assert.Contains("untracked.txt", files);
        Assert.DoesNotContain("trace.log", files);
        Assert.Null(Git.RepositoryFiles(bench.PathOf("right")));
    }

    [AvaloniaFact]
    public void Menus_have_the_git_menu_and_its_keys()
    {
        var git = Commands.Menus().First(m => m.Title == "Git");
        Assert.Contains(git.Items, e => e is GitListEntry { Kind: GitList.Worktrees });
        Assert.Equal(OperatingSystem.IsMacOS() ? new Avalonia.Input.KeyGesture(Avalonia.Input.Key.S, Avalonia.Input.KeyModifiers.Control)
            : new Avalonia.Input.KeyGesture(Avalonia.Input.Key.S, Avalonia.Input.KeyModifiers.Alt | Avalonia.Input.KeyModifiers.Shift),
            Commands.Info(CommandId.GitStage).Gesture);
        // No key of the Git commands is taken by another command.
        var gestures = Commands.All.Values.Where(c => c.Gesture is not null).GroupBy(c => c.Gesture!.ToString())
            .Where(g => g.Count() > 1 && g.Any(c => c.Id.ToString().StartsWith("Git", StringComparison.Ordinal))).Select(g => g.Key).ToList();
        Assert.Empty(gestures);
    }
}

/// <summary>The Git windows open from their commands and show what their sessions hold; the header shows the branch.</summary>
public class GitWindowTests
{
    private static List<string> Texts(Avalonia.Controls.Control control) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(control).OfType<Avalonia.Controls.TextBlock>().Select(t => t.Text ?? "").ToList();

    private static T Owned<T>(Views.MainWindow main) where T : Avalonia.Controls.Window
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return main.OwnedWindows.OfType<T>().Last();
    }

    [AvaloniaFact]
    public async Task The_windows_of_git_open_and_the_header_shows_the_branch()
    {
        using var bench = GitBench.Repository();
        var main = new Views.MainWindow(bench.Workspace);
        main.Show();
        await GitBench.Ready(bench, bench.Left);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Contains("main ●6", Texts(main));

        bench.Left.SetCursor("both.txt");
        await main.Run(CommandId.GitStatus);
        var status = Owned<Views.GitStatusWindow>(main);
        Assert.Contains("both.txt", Texts(status));
        Assert.Contains(bench.Workspace.GitStatusSession!.Summary, Texts(status));
        status.Close();

        await main.Run(CommandId.GitDiff);
        var diff = Owned<Views.DiffWindow>(main);
        Assert.Equal(bench.Workspace.GitDiffSession!.Title, diff.Title);
        diff.Close();

        await main.Run(CommandId.GitHistory);
        var history = Owned<Views.GitHistoryWindow>(main);
        await bench.Workspace.GitHistorySession!.Loaded;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Contains(GitHistorySession.RowTitle(bench.Workspace.GitHistorySession.Commits[0]), Texts(history));
        history.Close();

        await main.Run(CommandId.GitCommit);
        var commit = Owned<Views.CommitWindow>(main);
        Assert.Contains(bench.Workspace.GitCommitSession!.Summary, Texts(commit));
        commit.Close();
        main.Close();
    }

    [AvaloniaFact]
    public async Task The_merge_window_shows_both_sides()
    {
        GitBench.Require();
        using var bench = new Bench(b =>
        {
            b.File("left/a.txt", "base\n");
            b.G("left", "init", "-q");
            b.G("left", "add", "-A");
            b.G("left", "commit", "-q", "-m", "base");
            b.G("left", "switch", "-q", "-c", "feature");
            b.File("left/a.txt", "theirs\n");
            b.G("left", "commit", "-q", "-am", "feature");
            b.G("left", "switch", "-q", "main");
            b.File("left/a.txt", "ours\n");
            b.G("left", "commit", "-q", "-am", "main");
            GitBench.Run(b.PathOf("left"), ["merge", "-q", "feature"], check: false);
        });
        var main = new Views.MainWindow(bench.Workspace);
        main.Show();
        await GitBench.Ready(bench, bench.Left);
        bench.Left.SetCursor("a.txt");
        await main.Run(CommandId.GitResolveConflict);
        var merge = Owned<Views.MergeWindow>(main);
        Assert.Contains(L("Conflitto %1$d di %2$d", 1, 1), Texts(merge));
        Assert.Contains(L("La loro (%@)", "feature"), Texts(merge));
        merge.Close();
        main.Close();
    }
}
