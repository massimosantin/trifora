using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Trifora.App.Views;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>A folder of tens of thousands of files, made once for the tests of a class.</summary>
public sealed class LargeFolder : IDisposable
{
    public const int Count = 30_000;

    public LargeFolder()
    {
        Root = Paths.Standardize(Directory.CreateTempSubdirectory("TriforaLarge-").FullName);
        Folder = Path.Combine(Root, "big");
        Directory.CreateDirectory(Folder);
        for (var i = 0; i < Count; i++)
        {
            if (i % 100 == 0)
            {
                Directory.CreateDirectory(Path.Combine(Folder, "folder" + i));
                continue;
            }
            // Names as in a node_modules: numbers, cases, accents and extensions mixed.
            var name = (i % 4) switch
            {
                0 => $"file{i}.txt",
                1 => $"Report {i % 97} v{i}.md",
                2 => $"modulo-è-{(i * 7919) % 100_000}.js",
                _ => $"IMG_{i:D6}.png",
            };
            File.WriteAllBytes(Path.Combine(Folder, name), new byte[i % 7]);
        }
    }

    public string Root { get; }
    public string Folder { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>
/// Bifora's TESTING.md, 16. Robustness, R-01: a folder of tens of thousands
/// of files lists in a reasonable time, and moving, sorting and filtering
/// stay fluid. The limits are generous (a debug build, a busy machine, the
/// virtual machines): they catch what grows with the number of files, not a
/// few milliseconds.
/// </summary>
public class LargeFolderTests(LargeFolder large) : IClassFixture<LargeFolder>
{
    private const int Count = LargeFolder.Count;

    private static TimeSpan Time(Action action)
    {
        var watch = Stopwatch.StartNew();
        action();
        return watch.Elapsed;
    }

    [AvaloniaFact]
    public void A_folder_of_tens_of_thousands_of_files_lists_sorts_and_filters_in_reasonable_time()
    {
        using var bench = new Bench();
        var panel = bench.Left;

        var listing = Time(() => panel.Navigate(large.Folder));
        Assert.Equal(Count + 1, panel.Items.Count);
        Assert.True(listing < TimeSpan.FromSeconds(5), $"Listing took {listing}");
        Assert.Equal("..", panel.Items[0].Name);
        Assert.True(panel.Items[1].IsDirectory);
        Assert.Equal("file4.txt", panel.Items.First(i => !i.IsDirectory).Name);

        foreach (var key in new[] { SortKey.Extension, SortKey.Size, SortKey.Date, SortKey.Name })
        {
            var sorting = Time(() => panel.SetSort(new FileSortOrder(key, Descending: true)));
            Assert.True(sorting < TimeSpan.FromSeconds(3), $"Sorting by {key} took {sorting}");
        }
        // Still in natural order: file8 before file12 when ascending.
        panel.SetSort(new FileSortOrder());
        var names = panel.Items.Select(i => i.Name).ToList();
        Assert.True(names.IndexOf("file8.txt") < names.IndexOf("file12.txt"));

        panel.SetFilterOpen(true);
        var filtering = Time(() =>
        {
            panel.SetFilter("1");
            panel.SetFilter("12");
            panel.SetFilter("123");
        });
        Assert.True(filtering < TimeSpan.FromSeconds(2), $"Filtering took {filtering}");
        Assert.All(panel.Items.Skip(1), i => Assert.Contains("123", i.Name, StringComparison.Ordinal));
        panel.SetFilterOpen(false);

        var marking = Time(() =>
        {
            panel.MarkAll(true);
            panel.InvertMarks();
            panel.MarkAll(false);
        });
        Assert.True(marking < TimeSpan.FromSeconds(2), $"Marking took {marking}");
    }

    [AvaloniaFact]
    public void Moving_the_cursor_does_not_count_the_files_again()
    {
        using var bench = new Bench();
        var window = new MainWindow(bench.Workspace);
        window.Show();
        bench.Left.Navigate(large.Folder);
        Dispatcher.UIThread.RunJobs();
        var summary = bench.Left.Summary;
        Assert.Equal(Count - Count / 100, summary.Files);
        Assert.Equal(Count / 100, summary.Folders);

        var moving = Time(() =>
        {
            for (var row = 0; row < 2_000; row++)
            {
                bench.Left.SetCursor(row);
                Dispatcher.UIThread.RunJobs();
            }
        });
        // The status line keeps the counts it made: they are made again only when the rows or the marks change.
        Assert.Same(summary, bench.Left.Summary);
        Assert.True(moving < TimeSpan.FromSeconds(10), $"2,000 moves took {moving}");

        bench.Left.ToggleMark(5, 1);
        Assert.Equal(1, bench.Left.Summary.Marked);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_change_in_a_large_folder_shows_and_the_cursor_stays()
    {
        using var bench = new Bench();
        var panel = bench.Left;
        panel.Navigate(large.Folder);
        panel.SetCursor("file4.txt");
        var refreshed = 0;
        panel.Refreshed += () => refreshed++;
        var added = new List<string>();
        try
        {
            // The watcher starts in the background: a file a second until it has seen one.
            for (var n = 0; refreshed == 0 && n < 20; n++)
            {
                var path = Path.Combine(large.Folder, $"new{n}.txt");
                File.WriteAllText(path, "x");
                added.Add(path);
                var until = DateTime.UtcNow.AddSeconds(1);
                while (refreshed == 0 && DateTime.UtcNow < until)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(20);
                }
            }
            Assert.True(refreshed > 0, "The watcher saw nothing");
            await Bench.WaitFor(() => panel.Items.Any(i => i.Name == "new0.txt"));
            Assert.Equal("file4.txt", panel.CursorItem?.Name);
        }
        finally
        {
            added.ForEach(File.Delete);
        }
    }
}
