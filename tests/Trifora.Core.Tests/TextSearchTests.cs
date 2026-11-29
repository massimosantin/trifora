namespace Trifora.Core.Tests;

/// <summary>Ported from Bifora's <c>TextSearchTests.swift</c>.</summary>
public class TextSearchTests
{
    private static readonly string[] Tracked = [".hidden/h.txt", "node_modules/x.js", "src/a.swift", ".gitignore"];

    private static (TextSearch.Summary Summary, List<TextMatch> Found) Run(
        string root, Func<TextSearchQuery, TextSearchQuery> configure, Func<string, IReadOnlyList<string>?>? repository = null)
    {
        var search = new TextSearch(root, configure(new TextSearchQuery(""))) { ListRepositoryFiles = repository };
        var found = new List<TextMatch>();
        search.OnMatches = found.AddRange;
        return (search.Run(), found);
    }

    private static List<string> PathsOf(IEnumerable<TextMatch> found) => found.Select(m => m.Path.Replace('\\', '/')).ToList();

    [Fact]
    public void Finds_lines_with_context()
    {
        using var box = new Sandbox();
        box.File("src/a.swift", "import Foundation\nlet count = 1\n// count again\nprint(count)\n");
        box.File("src/b.cs", "var Count = 2;\n");
        box.File("notes.txt", "nothing here\n");
        File.WriteAllBytes(box.PathOf("blob.bin"), [0, 1, 2, 0x63, 0x6F, 0x75, 0x6E, 0x74]);

        var (summary, found) = Run(box.Root, q => q with { Text = "count", ContextLines = 1 });
        Assert.Equal(3, summary.Files);
        Assert.Equal(4, summary.Matches);
        Assert.Equal(2, summary.FilesWithMatches);
        Assert.Equal(["src/a.swift:2", "src/a.swift:3", "src/a.swift:4", "src/b.cs:1"],
            found.Select(m => $"{m.Path.Replace('\\', '/')}:{m.Line}"));
        var first = found[0];
        Assert.Equal("let count = 1", first.Text);
        Assert.Equal(4..9, first.Range);
        Assert.Equal(["import Foundation"], first.Before);
        Assert.Equal(["// count again"], first.After);
        Assert.Empty(found[3].Before);
        Assert.Empty(found[3].After);
    }

    [Fact]
    public void Honours_the_options()
    {
        using var box = new Sandbox();
        box.File("a.swift", "let count = 1\nlet counter = 2\nCOUNT\n");
        box.File("b.cs", "count\n");

        Assert.Equal([1, 2, 1], Run(box.Root, q => q with { Text = "count", MatchesCase = true }).Found.Select(m => m.Line));
        Assert.Equal([1, 3, 1], Run(box.Root, q => q with { Text = "count", WholeWord = true }).Found.Select(m => m.Line));
        Assert.Equal(["b.cs"], PathsOf(Run(box.Root, q => q with { Text = "count", Files = "*.cs" }).Found));
        Assert.Equal([1, 2], Run(box.Root, q => q with { Text = @"count(er)? = \d", IsRegularExpression = true }).Found.Select(m => m.Line));
        // Plain text is taken literally.
        Assert.Single(Run(box.Root, q => q with { Text = "count = 1" }).Found);
        Assert.Null(Run(box.Root, q => q with { Text = "(" }).Summary.Error);
        Assert.NotNull(Run(box.Root, q => q with { Text = "(", IsRegularExpression = true }).Summary.Error);
        Assert.Equal(0, Run(box.Root, q => q with { Text = "" }).Summary.Files);
    }

    [Fact]
    public void Leaves_out_what_is_ignored()
    {
        using var box = new Sandbox();
        box.File(".gitignore", "*.log\nbuild/\n");
        box.File("src/a.swift", "needle\n");
        box.File("src/debug.log", "needle\n");
        box.File("build/out.txt", "needle\n");
        box.File("node_modules/x.js", "needle\n");
        box.File(".hidden/h.txt", "needle\n");

        // Outside git: hidden files and the folders of dependencies and builds.
        Assert.Equal(["src/a.swift", "src/debug.log"], PathsOf(Run(box.Root, q => q with { Text = "needle" }).Found));
        // Everything when asked.
        Assert.Equal(5, Run(box.Root, q => q with { Text = "needle", SkipsIgnored = false }).Found.Count);

        // In a repository: what git lists. Bifora asks git; here the list is
        // given, as the Git layer will give it.
        IReadOnlyList<string>? Listed(string folder) =>
            Tracked.Select(box.PathOf).Where(p => Paths.IsInside(p, folder)).ToList();
        Assert.Equal([".hidden/h.txt", "node_modules/x.js", "src/a.swift"],
            PathsOf(Run(box.Root, q => q with { Text = "needle" }, Listed).Found));
        // Searching a subfolder: paths from there.
        Assert.Equal(["a.swift"], PathsOf(Run(box.PathOf("src"), q => q with { Text = "needle" }, Listed).Found));
        // Not asked to leave anything out: the list is not used.
        Assert.Equal(5, Run(box.Root, q => q with { Text = "needle", SkipsIgnored = false }, Listed).Found.Count);
    }

    /// <summary>Not in Bifora's tests: the encodings and line ends a file may have.</summary>
    [Fact]
    public void Reads_the_usual_encodings_and_line_ends()
    {
        using var box = new Sandbox();
        File.WriteAllText(box.PathOf("utf16.txt"), "uno\r\ndue perché\r\ntre", System.Text.Encoding.Unicode);
        File.WriteAllBytes(box.PathOf("latin.txt"), [0x63, 0x61, 0x66, 0x66, 0xE8, 0x0D, 0x80]); // "caffè\r€" in Windows Latin 1
        Assert.Equal(["uno", "due perché", "tre"], TextSearch.Lines(box.PathOf("utf16.txt")));
        Assert.Equal(["caffè", "€"], TextSearch.Lines(box.PathOf("latin.txt")));
        Assert.Equal(["", "b"], TextSearch.Lines(box.File("empty-first.txt", "\nb\n")));
        Assert.Empty(TextSearch.Lines(box.File("empty.txt", ""))!);
    }

    [Fact]
    public void Stops_at_the_limit_and_when_cancelled()
    {
        using var box = new Sandbox();
        box.File("a.txt", string.Concat(Enumerable.Repeat("x\n", TextSearch.MatchLimit + 5)));
        var (summary, found) = Run(box.Root, q => q with { Text = "x" });
        Assert.True(summary.Truncated);
        Assert.Equal(TextSearch.MatchLimit, found.Count);

        var search = new TextSearch(box.Root, new TextSearchQuery("x"));
        search.Cancel();
        Assert.True(search.Run().Cancelled);
    }
}
