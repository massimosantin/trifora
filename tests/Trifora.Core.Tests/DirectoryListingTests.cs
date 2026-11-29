namespace Trifora.Core.Tests;

public class DirectoryListingTests
{
    [Fact]
    public void Loads_files_and_directories_with_their_sizes()
    {
        using var box = new Sandbox();
        box.File("a.txt", "hello");
        box.Dir("folder");

        var items = DirectoryListing.Load(box.Root, showHidden: false);

        var file = Assert.Single(items, i => i.Name == "a.txt");
        Assert.False(file.IsDirectory);
        Assert.Equal(5, file.Size);
        var folder = Assert.Single(items, i => i.Name == "folder");
        Assert.True(folder.IsDirectory);
        Assert.Equal(0, folder.Size);
    }

    [Fact]
    public void Hides_dotfiles_unless_asked()
    {
        using var box = new Sandbox();
        box.File(".hidden");
        box.File("visible");

        Assert.Equal(["visible"], DirectoryListing.Load(box.Root, showHidden: false).Select(i => i.Name));
        Assert.Equal(2, DirectoryListing.Load(box.Root, showHidden: true).Count);
    }

    [Fact]
    public void Follows_symlinks_to_directories()
    {
        using var box = new Sandbox();
        var target = box.Dir("target");
        try
        {
            Directory.CreateSymbolicLink(box.PathOf("link"), target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Windows without Developer Mode cannot create symlinks.
            Assert.Skip("Symlinks are not available here: " + e.Message);
        }

        var link = Assert.Single(DirectoryListing.Load(box.Root, showHidden: false), i => i.Name == "link");
        Assert.True(link.IsSymlink);
        Assert.True(link.IsDirectory);
    }

    [Fact]
    public void Sorts_directories_first_then_names_in_natural_order()
    {
        FileItem[] items =
        [
            new() { Path = "file10", Name = "file10", IsDirectory = false },
            new() { Path = "Zeta", Name = "Zeta", IsDirectory = true },
            new() { Path = "file2", Name = "file2", IsDirectory = false },
            new() { Path = "alpha", Name = "alpha", IsDirectory = true },
            new() { Path = "File1", Name = "File1", IsDirectory = false },
        ];

        var sorted = DirectoryListing.Sort(items, new FileSortOrder());

        Assert.Equal(["alpha", "Zeta", "File1", "file2", "file10"], sorted.Select(i => i.Name));
    }

    [Fact]
    public void Sorting_by_size_keeps_directories_by_name()
    {
        FileItem[] items =
        [
            new() { Path = "big", Name = "big", IsDirectory = false, Size = 300 },
            new() { Path = "b-dir", Name = "b-dir", IsDirectory = true },
            new() { Path = "small", Name = "small", IsDirectory = false, Size = 1 },
            new() { Path = "a-dir", Name = "a-dir", IsDirectory = true },
        ];

        var descending = DirectoryListing.Sort(items, new FileSortOrder(SortKey.Size, Descending: true));

        Assert.Equal(["a-dir", "b-dir", "big", "small"], descending.Select(i => i.Name));
    }

    [Fact]
    public void Sorting_by_collation_keys_gives_the_order_of_the_names_compared()
    {
        string[] names =
        [
            "file10.txt", "File2.txt", "file2.TXT", "èlite.md", "elite.md", "Élite.md", "zeta", "Zeta.b", "a1b2", "a1b10",
            "x.tar.gz", "x.tar.bz2", ".env", "_under", "-dash", "100", "20", "Ä.txt", "a.txt", "ß", "ss",
        ];
        var items = names.Select((name, i) => new FileItem { Path = name, Name = name, IsDirectory = i % 5 == 0, Size = i * 7 % 3 }).ToList();
        foreach (var key in new[] { SortKey.Name, SortKey.Extension, SortKey.Size })
        {
            var sorted = DirectoryListing.Sort(items, new FileSortOrder(key)).ToList();
            for (var i = 1; i < sorted.Count; i++)
            {
                var (a, b) = (sorted[i - 1], sorted[i]);
                if (a.IsDirectory != b.IsDirectory)
                {
                    Assert.True(a.IsDirectory);
                    continue;
                }
                var primary = key switch
                {
                    SortKey.Extension when !a.IsDirectory => DirectoryListing.CompareNames(a.Extension, b.Extension),
                    SortKey.Size when !a.IsDirectory => a.Size.CompareTo(b.Size),
                    _ => 0,
                };
                Assert.True(primary < 0 || (primary == 0 && DirectoryListing.CompareNames(a.Name, b.Name) <= 0), $"{a.Name} before {b.Name} by {key}");
            }
        }
    }
}
