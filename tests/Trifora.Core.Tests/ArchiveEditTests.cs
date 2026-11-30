namespace Trifora.Core.Tests;

/// <summary>Changing what an archive holds: it is packed again in its own format. Ported from Bifora's ArchiveEditTests.</summary>
public class ArchiveEditTests
{
    private static List<string> Files(string archive) =>
        Archive.List(archive).Entries.Where(e => !e.IsDirectory).Select(e => e.Path).Order(StringComparer.Ordinal).ToList();

    [Theory]
    [InlineData("t.zip")]
    [InlineData("t.tar.gz")]
    [InlineData("t.tar")]
    [InlineData("t.tar.bz2")]
    [InlineData("t.tar.zst")]
    public void Adds_and_removes_members(string name)
    {
        using var box = new Sandbox();
        box.File("src/keep.txt", "k");
        box.File("src/gone.txt", "g");
        box.File("src/d/inner.txt", "i");
        box.File("new/Nuwa.Lindale.App/README.md", "r");
        box.File("new/però [1].txt", "nuovo");
        box.File("new/keep.txt", "replaced");
        var archive = box.PathOf(name);
        ArchiveJob.Create(archive, box.PathOf("src"), ["keep.txt", "gone.txt", "d"]).Run();

        new ArchiveEdit(archive, removing: ["gone.txt"], adding:
        [
            new(box.PathOf("new/Nuwa.Lindale.App"), "d/Nuwa.Lindale.App"),
            new(box.PathOf("new/però [1].txt"), "però [1].txt"),
            new(box.PathOf("new/keep.txt"), "keep.txt"),
        ]).Run();

        Assert.Equal(["d/Nuwa.Lindale.App/README.md", "d/inner.txt", "keep.txt", "però [1].txt"], Files(archive));
        box.Dir("out");
        ArchiveJob.Extract(archive, null, box.PathOf("out")).Run();
        Assert.Equal("replaced", box.Read("out/keep.txt"));
        Assert.Equal("nuovo", box.Read("out/però [1].txt"));
        // The scratch copy and the partial archive are gone.
        Assert.Equal(["new", "out", "src", name], box.Names().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Removing_everything_leaves_an_empty_archive()
    {
        using var box = new Sandbox();
        box.File("src/only.txt", "o");
        var archive = box.PathOf("e.zip");
        ArchiveJob.Create(archive, box.PathOf("src"), ["only.txt"]).Run();
        new ArchiveEdit(archive, removing: ["only.txt"]).Run();
        Assert.Empty(Archive.List(archive).Entries);
    }

    [Fact]
    public void Keeps_the_archive_when_something_fails()
    {
        using var box = new Sandbox();
        box.File("src/a.txt", "a");
        var archive = box.PathOf("k.zip");
        ArchiveJob.Create(archive, box.PathOf("src"), ["a.txt"]).Run();
        var before = File.ReadAllBytes(archive);

        var missing = Assert.Throws<ArchiveException>(() => new ArchiveEdit(archive, removing: ["missing.txt"]).Run());
        Assert.Equal(ArchiveException.Reason.NotFound, missing.Kind);
        var cancelled = new ArchiveEdit(archive, removing: ["a.txt"]);
        cancelled.Cancel();
        Assert.Equal(ArchiveException.Reason.Cancelled, Assert.Throws<ArchiveException>(cancelled.Run).Kind);
        Assert.Equal(before, File.ReadAllBytes(archive));
        Assert.Equal(["k.zip", "src"], box.Names().Order(StringComparer.Ordinal));

        // Formats Trifora reads but cannot write stay read-only.
        foreach (var readOnly in new[] { "r.rar", "r.7z", "r.tar.xz" })
        {
            box.File(readOnly, "x");
            Assert.False(ArchiveEdit.CanEdit(box.PathOf(readOnly)));
            Assert.Equal(ArchiveException.Reason.ReadOnly, Assert.Throws<ArchiveException>(() => new ArchiveEdit(box.PathOf(readOnly), removing: ["x"]).Run()).Kind);
        }
    }

    [Fact]
    public void A_protected_zip_stays_protected()
    {
        using var box = new Sandbox();
        box.File("src/secret.txt", "the key is 42");
        box.File("new/more.txt", "more secrets");
        var archive = box.PathOf("locked.zip");
        ArchiveJob.Create(archive, box.PathOf("src"), ["secret.txt"], "sesamo").Run();

        Assert.Equal(ArchiveException.Reason.NeedsPassphrase,
            Assert.Throws<ArchiveException>(() => new ArchiveEdit(archive, adding: [new(box.PathOf("new/more.txt"), "more.txt")]).Run()).Kind);
        new ArchiveEdit(archive, adding: [new(box.PathOf("new/more.txt"), "more.txt")], passphrase: "sesamo").Run();
        Assert.Equal(["more.txt", "secret.txt"], Files(archive));
        Assert.DoesNotContain("more secrets", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(archive)), StringComparison.Ordinal);
        box.Dir("none");
        Assert.Equal(ArchiveException.Reason.NeedsPassphrase,
            Assert.Throws<ArchiveException>(() => ArchiveJob.Extract(archive, null, box.PathOf("none")).Run()).Kind);
    }
}
