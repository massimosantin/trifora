using System.Text;

namespace Trifora.Core.Tests;

/// <summary>Ported from Bifora's <c>FileSearchTests.swift</c>.</summary>
public class FileSearchTests
{
    private static void MakeTree(Sandbox box)
    {
        box.File("relazione finale.txt", "Il bilancio è in ordine.");
        box.File("Note.TXT", "niente di utile");
        box.File("foto.jpg", "binario");
        box.File("docs/relazione-bozza.md", "BILANCIO provvisorio");
        box.File("docs/sub/appunti.txt", "bilancio dettagliato");
        box.File("docs/.segreto.txt", "bilancio nascosto");
        box.File(".nascosta/dentro.txt", "bilancio");
        box.Dir("relazioni vecchie");
        if (OperatingSystem.IsWindows())
        {
            // Hidden on Windows is an attribute, not the dot.
            File.SetAttributes(box.PathOf("docs/.segreto.txt"), FileAttributes.Hidden);
            File.SetAttributes(box.PathOf(".nascosta"), FileAttributes.Directory | FileAttributes.Hidden);
        }
    }

    private static List<string> Search(Sandbox box, Func<SearchCriteria, SearchCriteria>? adjust = null)
    {
        var criteria = new SearchCriteria(box.Root);
        if (adjust is not null)
        {
            criteria = adjust(criteria);
        }
        var search = new FileSearch(criteria);
        var found = new List<FileItem>();
        search.OnMatches = found.AddRange;
        var summary = search.Run();
        Assert.Equal(found.Count, summary.Found);
        return found.Select(f => Path.GetRelativePath(box.Root, f.Path).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
    }

    [Fact]
    public void Reads_the_name_field()
    {
        Assert.Equal("*", FileSearch.PatternFromTyped(""));
        Assert.Equal("*", FileSearch.PatternFromTyped("  "));
        Assert.Equal("*rel*", FileSearch.PatternFromTyped("rel"));
        Assert.Equal("*.txt;*rel*;a?.md", FileSearch.PatternFromTyped("*.txt; rel ;a?.md"));
    }

    [Fact]
    public void Finds_by_name_in_the_whole_tree()
    {
        using var box = new Sandbox();
        MakeTree(box);
        Assert.Equal(["Note.TXT", "docs/sub/appunti.txt", "relazione finale.txt"], Search(box, c => c with { Name = "*.txt" }));
        // Without wildcards the text may be anywhere in the name; folders match too.
        Assert.Equal(["docs/relazione-bozza.md", "relazione finale.txt", "relazioni vecchie"], Search(box, c => c with { Name = "relazion" }));
        Assert.Equal(["docs/relazione-bozza.md", "foto.jpg"], Search(box, c => c with { Name = "*.jpg; *.md" }));
        Assert.Empty(Search(box, c => c with { Name = "nessuno" }));
    }

    [Fact]
    public void Respects_subfolders_and_hidden_files()
    {
        using var box = new Sandbox();
        MakeTree(box);
        Assert.Equal(["Note.TXT", "relazione finale.txt"], Search(box, c => c with { Name = "*.txt", IncludeSubfolders = false }));
        Assert.Equal([
            ".nascosta/dentro.txt", "Note.TXT", "docs/.segreto.txt", "docs/sub/appunti.txt", "relazione finale.txt",
        ], Search(box, c => c with { Name = "*.txt", IncludeHidden = true }));
        // No criteria: every visible file and folder.
        Assert.Equal(8, Search(box).Count);
    }

    [Fact]
    public void Finds_by_content()
    {
        using var box = new Sandbox();
        MakeTree(box);
        Assert.Equal(["docs/relazione-bozza.md", "docs/sub/appunti.txt", "relazione finale.txt"], Search(box, c => c with { Text = "bilancio" }));
        Assert.Equal(["docs/sub/appunti.txt", "relazione finale.txt"], Search(box, c => c with { Text = "bilancio", CaseSensitive = true }));
        Assert.Equal(["docs/sub/appunti.txt", "relazione finale.txt"], Search(box, c => c with { Text = "bilancio", Name = "*.txt" }));
        Assert.Equal(["relazione finale.txt"], Search(box, c => c with { Text = "È IN ORDINE" }));
    }

    [Fact]
    public void Finds_text_across_read_boundaries_and_in_UTF16()
    {
        using var box = new Sandbox();
        // The text straddles the first megabyte.
        var big = box.File("grande.txt", new string('x', (1 << 20) - 4) + "cercami qui" + new string('y', 2000));
        Assert.True(FileSearch.FileContains(big, "cercami qui", caseSensitive: true));
        Assert.True(FileSearch.FileContains(big, "CERCAMI QUI", caseSensitive: false));
        Assert.False(FileSearch.FileContains(big, "non c'è", caseSensitive: false));

        var windows = box.PathOf("windows.txt");
        File.WriteAllText(windows, "Testo salvato da Blocco note: perché", Encoding.Unicode);
        Assert.True(FileSearch.FileContains(windows, "blocco NOTE", caseSensitive: false));
        Assert.True(FileSearch.FileContains(windows, "perché", caseSensitive: true));
        Assert.False(FileSearch.FileContains(windows, "assente", caseSensitive: false));
        Assert.False(FileSearch.FileContains(box.PathOf("non-esiste.txt"), "x", caseSensitive: false));

        // Not in Bifora: the same across the cut in UTF-16 big-endian.
        var bigEndian = box.PathOf("big-endian.txt");
        File.WriteAllText(bigEndian, new string('x', (1 << 19) - 3) + "cercami qui", Encoding.BigEndianUnicode);
        Assert.True(FileSearch.FileContains(bigEndian, "Cercami Qui", caseSensitive: false));
    }

    [Fact]
    public void Filters_by_size()
    {
        using var box = new Sandbox();
        box.File("piccolo.txt", new string('a', 10));
        box.File("medio.txt", new string('a', 1500));
        box.File("dir/grande.txt", new string('a', 50_000));
        Assert.Equal(["dir/grande.txt", "medio.txt"], Search(box, c => c with { MinimumSize = 1500 }));
        Assert.Equal(["medio.txt", "piccolo.txt"], Search(box, c => c with { MaximumSize = 1500 }));
        Assert.Equal(["medio.txt"], Search(box, c => c with { MinimumSize = 11, MaximumSize = 49_999 }));
        // With a size limit folders are left out, even a limit they would pass.
        Assert.Equal(["dir/grande.txt", "medio.txt", "piccolo.txt"], Search(box, c => c with { MinimumSize = 0 }));
        Assert.Equal(["medio.txt"], Search(box, c => c with { MinimumSize = 1500, Name = "medio" }));
    }

    [Fact]
    public void Filters_by_date()
    {
        using var box = new Sandbox();
        var now = DateTime.Now;
        void FileOf(string name, double daysAgo) => File.SetLastWriteTime(box.File(name), now.AddDays(-daysAgo));
        FileOf("oggi.txt", 0);
        FileOf("settimana.txt", 5);
        FileOf("vecchio.txt", 400);
        Assert.Equal(["oggi.txt", "settimana.txt"], Search(box, c => c with { ModifiedFrom = now.AddDays(-7) }));
        Assert.Equal(["vecchio.txt"], Search(box, c => c with { ModifiedTo = now.AddDays(-30) }));
        Assert.Equal(["settimana.txt"], Search(box, c => c with { ModifiedFrom = now.AddDays(-10), ModifiedTo = now.AddDays(-1) }));
        Assert.Empty(Search(box, c => c with { ModifiedFrom = now.AddDays(1) }));
    }

    /// <summary>Not in Bifora: a link to a folder is found, never followed.</summary>
    [Fact]
    public void Does_not_follow_links_to_folders()
    {
        using var box = new Sandbox();
        box.File("real/inside.txt");
        box.Link("alias", box.PathOf("real"));
        Assert.Equal(["alias", "real", "real/inside.txt"], Search(box));
    }

    [Fact]
    public void Stops_when_cancelled()
    {
        using var box = new Sandbox();
        MakeTree(box);
        var search = new FileSearch(new SearchCriteria(box.Root));
        search.Cancel();
        var summary = search.Run();
        Assert.True(summary.Cancelled);
        Assert.Equal(0, summary.Found);
    }
}
