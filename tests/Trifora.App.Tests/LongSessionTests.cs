using Trifora.Core;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.App.Views;

namespace Trifora.App.Tests;

/// <summary>
/// Bifora's TESTING.md, 16. Robustness, R-07: a long session with tabs on
/// changing folders keeps its memory. What a closed tab or window held
/// (watchers, monitors of git, handlers of the panels and of the viewer's
/// style) goes with it: the tests open and close many, then count what is
/// left and check that the closed ones can be collected.
/// </summary>
[Collection(nameof(LongSession))]
public class LongSessionTests
{
    /// <summary>Lets the dispatcher, the renderer and the timers of the closed windows finish, then collects.</summary>
    private static async Task Collect()
    {
        for (var i = 0; i < 5; i++)
        {
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(100);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        GC.Collect();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference OpenAndCloseTab(FilePanel panel, string directory)
    {
        panel.NewTab(directory);
        var tab = panel.Tab;
        panel.CloseTab(panel.SelectedIndex);
        return new WeakReference(tab);
    }

    [AvaloniaFact]
    public async Task Closed_tabs_are_kept_twenty_at_most_however_they_were_closed()
    {
        using var bench = new Bench(b =>
        {
            for (var i = 0; i < 10; i++)
            {
                b.Dir($"left/d{i}");
            }
        });
        var panel = bench.Left;
        var first = OpenAndCloseTab(panel, bench.PathOf("left/d0"));
        for (var i = 0; i < 200; i++)
        {
            panel.NewTab(bench.PathOf($"left/d{i % 10}"));
            if (i % 3 == 0)
            {
                panel.CloseTab(panel.SelectedIndex);
            }
            else if (i % 3 == 1)
            {
                panel.CloseOtherTabs(panel.SelectedIndex);
            }
            else
            {
                panel.SelectTab(0);
                panel.CloseTabsToTheRight(0);
            }
            Assert.True(panel.ClosedTabs.Count <= FilePanel.MaximumClosedTabs, $"{panel.ClosedTabs.Count} closed tabs kept");
        }
        Assert.True(panel.ReopenClosedTab());
        await Collect();
        Assert.False(first.IsAlive, "A tab closed long ago is still held");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference? Watcher(FilePanel panel) =>
        typeof(FilePanel).GetField("_watcher", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(panel) is { } watcher
            ? new WeakReference(watcher)
            : null;

    [AvaloniaFact]
    public async Task Each_folder_left_lets_its_watcher_go()
    {
        using var bench = new Bench(b =>
        {
            for (var i = 0; i < 10; i++)
            {
                b.Dir($"left/d{i}");
            }
        });
        var panel = bench.Left;
        var watchers = new List<WeakReference>();
        var open = InotifyInstances();
        for (var i = 0; i < 40; i++)
        {
            if (i % 2 == 0)
            {
                panel.Navigate(bench.PathOf($"left/d{i % 10}"));
            }
            else
            {
                panel.NewTab(bench.PathOf($"left/d{(i + 3) % 10}"));
            }
            // The watcher starts in the background.
            try
            {
                await Bench.WaitFor(() => Watcher(panel)?.Target is FolderWatcher { Path: var path } && path == panel.Directory);
            }
            catch (Exception e) when (e is not Xunit.Sdk.XunitException || OperatingSystem.IsLinux())
            {
                throw new InvalidOperationException($"No watcher at step {i}; inotify instances open at the start: {open}, now: {InotifyInstances()}; panel watchers alive: {FolderWatcher.Live}; {InotifyDetails()}", e);
            }
            watchers.Add(Watcher(panel)!);
        }
        var last = watchers[^1];
        watchers.RemoveAt(watchers.Count - 1);
        await Collect();
        Assert.All(watchers, w => Assert.False(w.IsAlive, "The watcher of a folder left is still there"));
        Assert.True(last.IsAlive);
    }

    [AvaloniaFact]
    public async Task Folders_deleted_while_shown_leave_no_inotify_instance_behind()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("inotify is Linux's.");
        }
        using var bench = new Bench(b => b.Dir("left/keep"));
        var panel = bench.Left;
        await Task.Delay(500);
        var before = InotifyInstances();
        for (var i = 0; i < 10; i++)
        {
            var folder = bench.Dir($"left/gone{i}");
            panel.Navigate(folder);
            await Bench.WaitFor(() => Watcher(panel)?.Target is FolderWatcher { Path: var path } && path == folder);
            Directory.Delete(folder);
            await Task.Delay(300);
            panel.Navigate(bench.PathOf("left/keep"));
            await Task.Delay(300);
        }
        await Task.Delay(1000);
        Assert.True(InotifyInstances() <= before + 1, $"before {before}, after {InotifyInstances()}; {InotifyDetails()}");
    }

    [AvaloniaFact]
    public async Task Panels_of_closed_windows_leave_no_handlers_behind()
    {
        using var bench = new Bench(b => b.File("left/notes.txt", "one\ntwo\n"));
        var workspace = bench.Workspace;
        var baseline = Handlers(workspace);
        var styleBaseline = StyleHandlers();
        var windows = new List<WeakReference>();
        var main = new MainWindow(workspace);
        main.Show();
        Dispatcher.UIThread.RunJobs();
        var withMain = Handlers(workspace);
        for (var i = 0; i < 10; i++)
        {
            windows.Add(OpenAndClose(() => ViewerWindow.Show(workspace, main, new ViewRequest(bench.PathOf("left/notes.txt"), "notes.txt"))));
            windows.Add(OpenAndClose(() => CompareWindow.Show(workspace, main, new CompareRequest(bench.PathOf("left/notes.txt"), bench.PathOf("left/notes.txt"), "a", "b"))));
            windows.Add(OpenAndClose(() =>
            {
                var settings = new SettingsWindow(workspace, () => { });
                settings.Show(main);
                return settings;
            }));
            windows.Add(OpenAndClose(() =>
            {
                var customize = new CustomizeToolbarWindow(main.Toolbar);
                customize.Show(main);
                return customize;
            }));
        }
        // The keyboard back where it was: the last window closed is no longer its focus.
        main.Activate();
        main.FocusActivePanel();
        Assert.Equal(withMain, Handlers(workspace));
        Assert.Equal(styleBaseline, StyleHandlers());
        main.Close();
        // A window may still be held for a while by work of its own in the
        // background (the fonts, the check of updates): let it end, up to 5 s.
        for (var round = 0; round < 10 && windows.Any(w => w.IsAlive); round++)
        {
            await Collect();
        }
        Assert.All(windows, w => Assert.False(w.IsAlive, (w.Target as Window)?.GetType().Name + " is still held"));
        Assert.True(baseline <= Handlers(workspace));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference OpenAndClose(Func<Window> open)
    {
        var window = open();
        Dispatcher.UIThread.RunJobs();
        window.Close();
        Dispatcher.UIThread.RunJobs();
        return new WeakReference(window);
    }

    /// <summary>How many handlers the workspace's Changed and its panels' have.</summary>
    private static int Handlers(Workspace workspace) =>
        Count(workspace, "Changed") + Count(workspace.Left, "Changed") + Count(workspace.Right, "Changed");

    private static int StyleHandlers() =>
        (typeof(SourceStyle).GetField("Changed", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)?.GetValue(null) as Delegate)?.GetInvocationList().Length ?? 0;

    private static int Count(object owner, string name) =>
        (owner.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(owner) as Delegate)?.GetInvocationList().Length ?? 0;

    [AvaloniaFact]
    public async Task Git_is_followed_only_for_the_repositories_shown()
    {
        using var bench = new Bench(b =>
        {
            GitBench.Require();
            for (var i = 0; i < 8; i++)
            {
                b.File($"left/repo{i}/file.txt", "x");
                b.G($"left/repo{i}", "init", "-q");
            }
        });
        var workspace = bench.Workspace;
        var panel = bench.Left;
        for (var round = 0; round < 3; round++)
        {
            for (var i = 0; i < 8; i++)
            {
                panel.Navigate(bench.PathOf($"left/repo{i}"));
                await GitBench.Ready(bench, panel);
                Assert.Equal(1, workspace.GitMonitorCount);
            }
        }
        // The same repository in both panels: one monitor.
        bench.Right.Navigate(bench.PathOf("left/repo7"));
        Assert.Equal(1, workspace.GitMonitorCount);

        var main = new MainWindow(workspace);
        main.Show();
        for (var i = 0; i < 5; i++)
        {
            await workspace.Execute(CommandId.GitStatus);
            Dispatcher.UIThread.RunJobs();
            foreach (var owned in main.OwnedWindows.ToList())
            {
                owned.Close();
            }
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Equal(1, workspace.GitMonitorCount);

        panel.Navigate(bench.PathOf("left"));
        bench.Right.Navigate(bench.PathOf("right"));
        // The status window's session ends with the window, so nothing follows git any more.
        Assert.Equal(0, workspace.GitMonitorCount);
        main.Close();
    }

    private static string InotifyDetails()
    {
        if (!OperatingSystem.IsLinux())
        {
            return "";
        }
        var empty = 0;
        var paths = new Dictionary<string, int>();
        foreach (var fd in Directory.EnumerateFileSystemEntries("/proc/self/fd"))
        {
            try
            {
                if (new FileInfo(fd).LinkTarget != "anon_inode:inotify")
                {
                    continue;
                }
                var info = File.ReadAllLines("/proc/self/fdinfo/" + Path.GetFileName(fd)).Where(l => l.StartsWith("inotify", StringComparison.Ordinal)).ToList();
                if (info.Count == 0)
                {
                    empty++;
                }
                var key = info.Count + " watches";
                paths[key] = paths.GetValueOrDefault(key) + 1;
            }
            catch (IOException)
            {
            }
        }
        return "without watches: " + empty + "; " + string.Join(", ", paths.Select(p => p.Value + "×" + p.Key));
    }

    /// <summary>On Linux, the inotify instances this process holds (one a watcher; 128 a user by default); -1 elsewhere.</summary>
    private static int InotifyInstances()
    {
        if (!OperatingSystem.IsLinux())
        {
            return -1;
        }
        var count = 0;
        foreach (var fd in Directory.EnumerateFileSystemEntries("/proc/self/fd"))
        {
            try
            {
                if (new FileInfo(fd).LinkTarget == "anon_inode:inotify")
                {
                    count++;
                }
            }
            catch (IOException)
            {
            }
        }
        return count;
    }
}

/// <summary>Tests that count handlers and collect garbage run alone.</summary>
[CollectionDefinition(nameof(LongSession), DisableParallelization = true)]
public class LongSession;
