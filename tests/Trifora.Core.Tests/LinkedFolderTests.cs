namespace Trifora.Core.Tests;

/// <summary>Bifora's <c>LinkedFolderTests</c> (2 N-18): a folder reached through a link is read as any other, under the path of the link.</summary>
public class LinkedFolderTests
{
    private static Sandbox Tree()
    {
        var box = new Sandbox();
        box.File("real/a.txt", "needle");
        box.File("real/sub/b.txt", "needle");
        box.File("real/.hidden");
        box.Link("link", "real");
        box.Link("chain", "link");
        box.Link("broken", "nowhere");
        return box;
    }

    private static IEnumerable<string> Relative(Sandbox box, IEnumerable<string> paths) =>
        paths.Select(p => Path.GetRelativePath(box.Root, p).Replace('\\', '/')).Order(StringComparer.Ordinal);

    [Theory]
    [InlineData("link")]
    [InlineData("chain")]
    public void Lists_the_folder_under_the_path_of_the_link(string link)
    {
        using var box = Tree();
        var items = DirectoryListing.Load(box.PathOf(link), showHidden: false).Where(i => !i.IsParentEntry).ToList();
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal([link + "/a.txt", link + "/sub"], Relative(box, items.Select(i => i.Path)));
            Assert.Equal(3, DirectoryListing.Load(box.PathOf(link), showHidden: true).Count(i => !i.IsParentEntry));
        }
        Assert.Equal(["b.txt"], DirectoryListing.Load(box.PathOf(link + "/sub"), false).Where(i => !i.IsParentEntry).Select(i => i.Name));
        Assert.ThrowsAny<IOException>(() => DirectoryListing.Load(box.PathOf("broken"), false));
        Assert.ThrowsAny<IOException>(() => DirectoryListing.Load(box.PathOf("real/a.txt"), false));
    }

    [Fact]
    public void Searches_in_it_and_finds_links_to_folders_as_folders()
    {
        using var box = Tree();
        List<FileItem> Find(string folder, string name)
        {
            var found = new List<FileItem>();
            new FileSearch(new SearchCriteria(box.PathOf(folder)) { Name = name }) { OnMatches = found.AddRange }.Run();
            return found;
        }
        Assert.Equal(["link/a.txt", "link/sub/b.txt"], Relative(box, Find("link", "*.txt").Select(f => f.Path)));
        Assert.True(Find("", "link").Single().IsNavigable);
        Assert.False(Find("", "broken").Single().IsNavigable);

        var matches = new List<TextMatch>();
        new TextSearch(box.PathOf("link"), new TextSearchQuery("needle")) { OnMatches = matches.AddRange }.Run();
        Assert.Equal(["a.txt", "sub/b.txt"], matches.Select(m => m.Path.Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Equal(["link/a.txt", "link/sub/b.txt"], Relative(box, matches.Select(m => m.File)));

        Assert.Equal(["a.txt", "sub/b.txt"], ProjectFiles.List(box.PathOf("link"), cancel: TestContext.Current.CancellationToken).Where(f => !f.StartsWith('.')).Select(f => f.Replace('\\', '/')));
    }

    [Fact]
    public void Compares_measures_collects_scans_and_uploads_it()
    {
        using var box = Tree();
        var rows = new DirectoryComparison(box.PathOf("real"), box.PathOf("link"), new ComparisonOptions()).Run();
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.True(r.Left is not null && r.Right is not null));

        Assert.Equal(2, DiskUsage.Scan(box.PathOf("link")).Folders);
        Assert.Equal(["a.txt", "b.txt"], ContextExport.Collect([box.PathOf("link")], box.Root, null).Select(f => Path.GetFileName(f.FullPath)).Where(n => n[0] != '.').Order());

        box.File("real/.env", "API_KEY=1234567890abcdef1234567890");
        Assert.Contains(Secrets.Scan([box.PathOf("link")], cancel: TestContext.Current.CancellationToken), s => Path.GetFileName(s.Path) == ".env");
        Assert.Contains("/srv/link/sub/b.txt", RemoteTransfer.UploadSteps([box.PathOf("link")], "/srv").Select(s => s.Target));
    }

    /// <summary>Git lists a link as one file: what it leads to, out of the repository, is read itself, and not the whole repository.</summary>
    [Fact]
    public void In_a_repository_reads_where_a_link_leads()
    {
        GitTesting.Require();
        using var box = new Sandbox();
        box.File("repo/own.txt", "needle");
        box.File("repo/inner/here.txt", "needle");
        box.File("repo/inner/skipped.log", "needle");
        box.File("repo/.gitignore", "*.log");
        box.File("outside/sub/far.txt", "needle");
        box.Link("repo/away", "../outside");
        box.Link("repo/near", "inner");
        box.Link("top", "repo");
        GitTesting.Run(box.PathOf("repo"), "init", "-q");
        List<string> Found(string folder)
        {
            var matches = new List<TextMatch>();
            new TextSearch(box.PathOf(folder), new TextSearchQuery("needle")) { OnMatches = matches.AddRange, ListRepositoryFiles = Git.RepositoryFiles }.Run();
            return matches.Select(m => m.Path.Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        }
        Assert.Equal(["sub/far.txt"], Found("repo/away"));
        Assert.Equal(["far.txt"], Found("repo/away/sub"));
        // In the repository, what git ignores stays out through a link too.
        Assert.Equal(["here.txt"], Found("repo/near"));
        // The repository itself through a link: git lists it.
        Assert.Equal(["inner/here.txt", "own.txt"], Found("top"));
        Assert.All(Git.RepositoryFiles(box.PathOf("repo/near"))!, f => Assert.StartsWith(box.PathOf("repo/near"), f, StringComparison.Ordinal));

        List<string> Collected(string item, string root) =>
            ContextExport.Collect([box.PathOf(item)], box.PathOf(root), box.PathOf(root)).Select(f => Path.GetFileName(f.FullPath)).ToList();
        Assert.Equal(["far.txt"], Collected("repo/away", "repo"));
        Assert.Equal(["far.txt"], Collected("repo/away/sub", "repo"));
        Assert.Equal(["here.txt"], Collected("repo/near", "repo"));
        Assert.Equal(["here.txt"], Collected("top/inner", "top"));
    }
}
