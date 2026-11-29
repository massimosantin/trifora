namespace Trifora.Core.Tests;

public class BookmarksTests
{
    private static readonly string Root = Path.GetPathRoot(Path.GetTempPath())!;

    /// <summary>An absolute path on this system: P("a", "b") is /a/b or C:\a\b.</summary>
    private static string P(params string[] parts) => Path.Combine([Root, .. parts]);

    [Fact]
    public void Names_a_bookmark_after_its_folder()
    {
        Assert.Equal(new Bookmark("Progetti", P("Users", "anna", "Progetti")), Bookmark.For(P("Users", "anna", "Progetti") + Path.DirectorySeparatorChar));
        Assert.Equal(new Bookmark(Root, Root), Bookmark.For(Root));
        Assert.Equal(P("a", "c"), Bookmark.For(P("a", "b", "..", "c")).Path);
    }

    [Fact]
    public void Adds_each_folder_once()
    {
        var list = new BookmarkList();
        bool[] added =
        [
            list.Add(P("a", "Progetti")), list.Add(P("a", "Foto"), "  Le mie foto "),
            list.Add(P("a", "Progetti") + Path.DirectorySeparatorChar), list.Add(P("a", "x", "..", "Progetti")),
        ];
        Assert.Equal([true, true, false, false], added);
        Assert.Equal([new Bookmark("Progetti", P("a", "Progetti")), new Bookmark("Le mie foto", P("a", "Foto"))], list.Items);
        Assert.Equal(1, list.IndexOf(P("a", "Foto") + Path.DirectorySeparatorChar));
        Assert.Null(list.IndexOf(P("a", "Altro")));
    }

    [Fact]
    public void Moves_renames_and_removes()
    {
        var list = new BookmarkList([new("Uno", P("1")), new("Due", P("2")), new("Tre", P("3"))]);
        Assert.Equal(1, list.Move(0, 1));
        Assert.Equal(["Due", "Uno", "Tre"], list.Items.Select(b => b.Title));
        Assert.Null(list.Move(2, 1));
        Assert.Null(list.Move(0, -1));
        Assert.Equal(1, list.Move(2, -1));
        Assert.Equal(["Due", "Tre", "Uno"], list.Items.Select(b => b.Title));

        list.Rename(0, " Secondo ");
        list.Rename(1, "   ");
        Assert.Equal(["Secondo", "3", "Uno"], list.Items.Select(b => b.Title));

        list.SetPath(2, P("nuovo", "posto") + Path.DirectorySeparatorChar);
        list.SetPath(1, "relativo");
        list.SetPath(0, "");
        Assert.Equal([P("2"), P("3"), P("nuovo", "posto")], list.Items.Select(b => b.Path));
        list.SetPath(0, "~/Documenti");
        Assert.Equal(Path.Combine(Paths.Home, "Documenti"), list.Items[0].Path);

        list.RemoveAt(1);
        list.RemoveAt(9);
        Assert.Equal(["Secondo", "Uno"], list.Items.Select(b => b.Title));
    }

    [Fact]
    public void Survives_being_saved()
    {
        var list = new BookmarkList();
        list.Add(P("a", "Progetti"));
        list.Add(P("a", "Foto"), "Le mie foto");
        Assert.Equal(list.Items, BookmarkList.Decode(list.Encode()).Items);
        Assert.Empty(BookmarkList.Decode(null).Items);
        // Damaged entries: no path is dropped, no title is rebuilt.
        var damaged = BookmarkList.Decode(
        [
            new Dictionary<string, string> { ["title"] = "Senza percorso" },
            new Dictionary<string, string> { ["path"] = P("a", "b") },
            new Dictionary<string, string> { ["title"] = "", ["path"] = P("c") },
        ]);
        Assert.Equal([new Bookmark("b", P("a", "b")), new Bookmark("c", P("c"))], damaged.Items);
    }

    [Fact]
    public void Folder_history_keeps_the_latest_first_and_once()
    {
        var history = new FolderHistory(limit: 3);
        history.Add(P("a"));
        history.Add(P("b") + Path.DirectorySeparatorChar);
        history.Add("sftp://me@host/srv");
        history.Add(P("a", "x", ".."));
        Assert.Equal([P("a"), "sftp://me@host/srv", P("b")], history.Entries);
        history.Add(P("c"));
        Assert.Equal([P("c"), P("a"), "sftp://me@host/srv"], history.Entries);
        history.Clear();
        Assert.Empty(history.Entries);
        Assert.Equal(["1", "2"], new FolderHistory(["1", "2", "3", "4"], limit: 2).Entries);
    }
}
