using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>G-81 of Bifora's TESTING.md: a repository whose configuration runs commands is asked about before git is used there.</summary>
public class GitTrustTests
{
    private static string Title => L("Il repository «%@» fa eseguire dei comandi", "left");

    private static string Command(Bench bench) => $"touch '{bench.PathOf("ran").Replace('\\', '/')}'; false";

    private static Bench Prepared(bool accepts) => GitBench.Repository(b =>
    {
        b.G("left", "config", "core.fsmonitor", Command(b));
        b.Dialogs.Confirmations.Enqueue(accepts);
    });

    private static int Questions(Bench bench) => bench.Dialogs.Asked.Count(asked => asked == Title);

    [AvaloniaFact]
    public async Task G81_after_a_no_git_is_not_used_and_the_question_does_not_come_back()
    {
        using var bench = Prepared(accepts: false);
        var ws = bench.Workspace;
        await Bench.WaitFor(() => Questions(bench) == 1);
        // Leaving and coming back makes another monitor, which reads again.
        bench.Left.Navigate(bench.PathOf("right"));
        Assert.Equal(0, ws.GitMonitorCount);
        bench.Left.Navigate(bench.PathOf("left"));
        var answered = false;
        ws.GitChanged += _ => answered = true;
        await Bench.WaitFor(() => answered);
        Assert.Null(ws.GitStatusOf(bench.Left));
        Assert.Equal(1, Questions(bench));
        Assert.Empty(ws.Settings.TrustedGitRepositories);
        Assert.False(File.Exists(bench.PathOf("ran")));

        // Other settings ask again.
        bench.Dialogs.Confirmations.Enqueue(false);
        bench.G("left", "config", "filter.x.clean", "cat");
        bench.Left.Navigate(bench.PathOf("right"));
        bench.Left.Navigate(bench.PathOf("left"));
        await Bench.WaitFor(() => Questions(bench) == 2);
        Assert.False(File.Exists(bench.PathOf("ran")));
    }

    [AvaloniaFact]
    public async Task G81_after_a_yes_the_marks_appear_and_the_answer_is_kept()
    {
        using var bench = Prepared(accepts: true);
        await GitBench.Ready(bench, bench.Left);
        Assert.Equal("M-", GitBench.Badge(bench, bench.Left, "modified.txt"));
        Assert.Equal(1, Questions(bench));
        Assert.Equal("core.fsmonitor=" + Command(bench), bench.Workspace.Settings.TrustedGitRepositories[bench.PathOf("left")]);
    }

    [AvaloniaFact]
    public async Task G81_an_answer_of_another_launch_is_not_asked_again()
    {
        using var bench = GitBench.Repository();
        bench.Workspace.Dispose();
        bench.G("left", "config", "filter.x.clean", "cat");
        var settings = new AppSettings
        {
            Left = new SavedSide([new SavedTab(bench.PathOf("left"))]), Right = new SavedSide([new SavedTab(bench.PathOf("right"))]), ShowsGit = true,
            TrustedGitRepositories = { [bench.PathOf("left")] = "filter.x.clean=cat" },
        };
        using var next = new Workspace(settings, bench.Dialogs, Trifora.Platform.CurrentPlatform.Instance, action => Dispatcher.UIThread.Post(action));
        next.Start();
        await Bench.WaitFor(() => next.GitStatusOf(next.Left) is not null);
        Assert.Equal(0, Questions(bench));
    }

    [AvaloniaTheory]
    [InlineData(Key.Enter, PhysicalKey.Enter)]
    [InlineData(Key.Space, PhysicalKey.Space)]
    public async Task G81_no_key_confirms_it(Key key, PhysicalKey physical)
    {
        var owner = new Window();
        owner.Show();
        var asking = new Dialogs(owner).Confirm("title", "message", "ok", destructive: true);
        Dispatcher.UIThread.RunJobs();
        var dialog = owner.OwnedWindows.OfType<DialogWindow>().Single();
        dialog.KeyPress(key, RawInputModifiers.None, physical, null);
        // Return closes it at once, as Cancel; Space does nothing.
        if (!asking.IsCompleted)
        {
            dialog.KeyRelease(key, RawInputModifiers.None, physical, null);
            dialog.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        }
        Assert.False(await asking);
        owner.Close();
    }
}
