using Trifora.Core;

namespace Trifora.Core.Tests;

public class FolderWatcherTests
{
    [Fact]
    public async Task Says_when_a_file_comes_and_stops_when_disposed()
    {
        var folder = Directory.CreateTempSubdirectory("trifora-watch").FullName;
        try
        {
            var live = FolderWatcher.Live;
            var changes = 0;
            var watcher = FolderWatcher.Start(folder);
            watcher.Changed += _ => Interlocked.Increment(ref changes);
            Assert.Equal(folder, watcher.Path);
            Assert.Equal(live + 1, FolderWatcher.Live);
            await File.WriteAllTextAsync(Path.Combine(folder, "new.txt"), "x", TestContext.Current.CancellationToken);
            for (var i = 0; i < 100 && Volatile.Read(ref changes) == 0; i++)
            {
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }
            Assert.True(Volatile.Read(ref changes) > 0, "No change was seen");

            watcher.Dispose();
            watcher.Dispose();
            Assert.Equal(live, FolderWatcher.Live);
            var seen = Volatile.Read(ref changes);
            await File.WriteAllTextAsync(Path.Combine(folder, "later.txt"), "x", TestContext.Current.CancellationToken);
            await Task.Delay(300, TestContext.Current.CancellationToken);
            Assert.Equal(seen, Volatile.Read(ref changes));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_folder_that_is_not_there_is_refused()
    {
        Assert.ThrowsAny<Exception>(() => FolderWatcher.Start(Path.Combine(Path.GetTempPath(), "trifora-no-such-" + Guid.NewGuid())));
    }
}
