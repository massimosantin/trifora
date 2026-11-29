namespace Trifora.Core.Tests;

/// <summary>Ported from Bifora's <c>MultiRenameTests.swift</c>.</summary>
public class MultiRenameTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "nowhere", "Photos");

    private static List<RenameEntry> Entries(params string[] names) =>
        names.Select(n => new RenameEntry(Path.Combine(Folder, n))).ToList();

    private static List<string> Names(List<RenameEntry> entries, RenameOptions options) =>
        MultiRename.Plan(entries, options).Items.Select(i => i.NewName).ToList();

    private static List<RenameStatus> Statuses(List<RenameEntry> entries, RenameOptions options) =>
        MultiRename.Plan(entries, options).Items.Select(i => i.Status).ToList();

    [Fact]
    public void Fills_the_masks()
    {
        var options = new RenameOptions();
        Assert.Equal(["a.txt", "Notes.MD"], Names(Entries("a.txt", "Notes.MD"), options));
        options.NameMask = "[P]-[C]-[N]";
        options.CounterStart = 8;
        options.CounterStep = 2;
        options.CounterDigits = 3;
        Assert.Equal(["Photos-008-a.txt", "Photos-010-b.txt"], Names(Entries("a.txt", "b.txt"), options));

        options = new RenameOptions { NameMask = "[N2-4]_[N1]_[N5-]_[X]", ExtensionMask = "" };
        Assert.Equal(["bcd_a_efg_[X]"], Names(Entries("abcdefg.jpg"), options));
        options.NameMask = "[N9-12]";
        options.ExtensionMask = "[E]";
        Assert.Equal([".txt"], Names(Entries("abc.txt"), options));
        // A name without an extension keeps having none.
        options.NameMask = "x[N]";
        Assert.Equal(["xREADME", "x.gitignore"], Names(Entries("README", ".gitignore"), options));
        // An open bracket with no end is left as it is.
        options.NameMask = "[N] [open";
        Assert.Equal(["a [open.txt"], Names(Entries("a.txt"), options));
    }

    [Fact]
    public void Writes_the_date()
    {
        var date = new DateTime(2026, 3, 7, 9, 5, 2, DateTimeKind.Local);
        var options = new RenameOptions { NameMask = "[Y]-[M]-[D] [h].[m].[s] [N]" };
        Assert.Equal(["2026-03-07 09.05.02 p.jpg"], Names([new RenameEntry(Path.Combine(Folder, "p.jpg"), date)], options));
    }

    [Fact]
    public void Replaces_and_changes_case()
    {
        var options = new RenameOptions { Search = "IMG", Replacement = "photo" };
        Assert.Equal(["photo_001.JPG"], Names(Entries("img_001.JPG"), options));
        options.MatchesCase = true;
        Assert.Equal(["img_001.JPG"], Names(Entries("img_001.JPG"), options));

        options = new RenameOptions { UsesRegularExpression = true, Search = @"^(\w+)_(\d+)", Replacement = "$2-$1" };
        Assert.Equal(["001-img.jpg"], Names(Entries("img_001.jpg"), options));

        options = new RenameOptions { LetterCase = RenameCase.Lower };
        Assert.Equal(["my file.jpg"], Names(Entries("My File.JPG"), options));
        options.LetterCase = RenameCase.Upper;
        Assert.Equal(["MY FILE.JPG"], Names(Entries("My File.jpg"), options));
        options.LetterCase = RenameCase.FirstUpper;
        Assert.Equal(["My file.jpg"], Names(Entries("mY fILE.jpg"), options));
        options.LetterCase = RenameCase.Words;
        Assert.Equal(["My Old File.Txt"], Names(Entries("my old file.txt"), options));
    }

    [Fact]
    public void Finds_conflicts()
    {
        var options = new RenameOptions { NameMask = "same" };
        Assert.Equal([RenameStatus.Duplicate, RenameStatus.Duplicate], Statuses(Entries("a.txt", "b.txt"), options));

        options.NameMask = "";
        options.ExtensionMask = "";
        Assert.Equal([RenameStatus.Invalid], Statuses(Entries("a.txt"), options));
        options.NameMask = "a/b";
        options.ExtensionMask = "[E]";
        Assert.Equal([RenameStatus.Invalid], Statuses(Entries("a.txt"), options));

        options = new RenameOptions { UsesRegularExpression = true, Search = "(unclosed" };
        var broken = MultiRename.Plan(Entries("a.txt"), options);
        Assert.NotNull(broken.RegexError);
        Assert.Equal([RenameStatus.Unchanged], broken.Items.Select(i => i.Status));

        // A file on disk that is not renamed is in the way; one that is
        // renamed away, or the same file in other capitals, is not.
        using var box = new Sandbox();
        box.File("one.txt");
        box.File("two.txt");
        box.File("other.txt");
        List<RenameEntry> real = [new(box.PathOf("one.txt")), new(box.PathOf("two.txt"))];
        options = new RenameOptions { Search = "one", Replacement = "other" };
        Assert.Equal([RenameStatus.Exists, RenameStatus.Unchanged], Statuses(real, options));
        // Two names swapped: each target is renamed away.
        box.File("1.txt");
        box.File("2.txt");
        options = new RenameOptions { NameMask = "[C]" };
        List<RenameEntry> swapped = [new(box.PathOf("2.txt")), new(box.PathOf("1.txt"))];
        Assert.Equal([RenameStatus.Rename, RenameStatus.Rename], Statuses(swapped, options));
        options = new RenameOptions { LetterCase = RenameCase.Upper };
        Assert.Equal([RenameStatus.Rename, RenameStatus.Rename], Statuses(real, options));
    }

    [Fact]
    public void Renames_swaps_and_undoes()
    {
        using var box = new Sandbox();
        box.File("a.txt", "A");
        box.File("b.txt", "B");
        box.File("c.txt", "C");
        List<RenameEntry> all = [new(box.PathOf("a.txt")), new(box.PathOf("b.txt")), new(box.PathOf("c.txt"))];

        // a and b swap names; c gets capitals.
        RenamePlanItem[] plan =
        [
            new(all[0], "b.txt", RenameStatus.Rename),
            new(all[1], "a.txt", RenameStatus.Rename),
            new(all[2], "C.TXT", RenameStatus.Rename),
        ];
        var outcomes = MultiRename.Apply(plan);
        Assert.All(outcomes, o => Assert.Null(o.Error));
        Assert.Equal("B", box.Read("a.txt"));
        Assert.Equal("A", box.Read("b.txt"));
        Assert.Equal(["C.TXT", "a.txt", "b.txt"], box.Names());

        // And back.
        var undo = MultiRename.Apply(MultiRename.UndoPlan(outcomes));
        Assert.All(undo, o => Assert.Null(o.Error));
        Assert.Equal("A", box.Read("a.txt"));
        Assert.Equal("B", box.Read("b.txt"));
        Assert.Equal(["a.txt", "b.txt", "c.txt"], box.Names());

        // A file that went away meanwhile is reported, the others renamed.
        File.Delete(box.PathOf("c.txt"));
        var partial = MultiRename.Apply(
        [
            new RenamePlanItem(all[0], "first.txt", RenameStatus.Rename),
            new RenamePlanItem(all[2], "third.txt", RenameStatus.Rename),
        ]);
        Assert.NotNull(partial.First(o => o.From == all[2].Path).Error);
        Assert.Equal("A", box.Read("first.txt"));
    }
}
