using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Trifora.App.Views;
using Trifora.Platform;

namespace Trifora.App.Tests;

public class FileIconCacheTests
{
    /// <summary>Two kinds of file with the same picture, and folders with none.</summary>
    private sealed class FakeIcons : IFileIcons
    {
        public List<string> Loaded { get; } = [];

        public string Key(IconSubject subject) => subject.IsDirectory ? "dir" : "e:" + Path.GetExtension(subject.Name);

        public SystemIcon? Load(IconSubject subject, int pixels)
        {
            lock (Loaded)
            {
                Loaded.Add(Key(subject) + "@" + pixels);
            }
            return subject.IsDirectory ? null : new SystemIcon("text", Width: 2, Height: 2, Bgra: new byte[16]);
        }
    }

    private static void WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }

    [AvaloniaFact]
    public void Asks_the_system_once_per_kind_and_size_and_tells_when_icons_arrive()
    {
        var source = new FakeIcons();
        var cache = new FileIconCache(source);
        var changes = 0;
        cache.Changed += () => changes++;
        var notes = new IconSubject("/a/notes.txt", "notes.txt", false, true);
        var todo = new IconSubject("/a/todo.md", "todo.md", false, true);
        var folder = new IconSubject("/a/b", "b", true, true);

        // Not there yet: the row is drawn with Trifora's own icon meanwhile.
        Assert.Null(cache.Get(notes, 16));
        Assert.Null(cache.Get(new IconSubject("/a/other.txt", "other.txt", false, true), 16));
        Assert.Null(cache.Get(todo, 16));
        Assert.Null(cache.Get(folder, 16));
        Assert.Null(cache.Get(notes, 32));
        WaitFor(() => changes > 0 && cache.Get(notes, 32) is not null);

        Assert.True(changes > 0);
        var text = cache.Get(notes, 16);
        Assert.NotNull(text);
        // The same picture is held once for both kinds.
        Assert.Same(text, cache.Get(todo, 16));
        Assert.Null(cache.Get(folder, 16));
        lock (source.Loaded)
        {
            Assert.Equal(["e:.txt@16", "e:.md@16", "dir@16", "e:.txt@32"], source.Loaded);
        }
    }
}
