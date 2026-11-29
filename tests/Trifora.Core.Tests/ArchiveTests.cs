namespace Trifora.Core.Tests;

public class ArchiveNameTests
{
    [Fact]
    public void Recognises_archives_by_name()
    {
        Assert.True(Archive.IsArchiveName("foto.zip"));
        Assert.True(Archive.IsArchiveName("Backup.TAR.GZ"));
        Assert.True(Archive.IsArchiveName("a.7z"));
        Assert.False(Archive.IsArchiveName("note.txt"));
        Assert.False(Archive.IsArchiveName(".zip"));
        Assert.True(Archive.CanCreate("x.tgz"));
        Assert.False(Archive.CanCreate("x.rar"));
        Assert.False(Archive.CanCreate("x.txt"));
        // Read, but not written: no permissively licensed .NET library writes them.
        Assert.False(Archive.CanCreate("x.7z"));
        Assert.False(Archive.CanCreate("x.tar.xz"));
    }

    [Fact]
    public void Strips_the_whole_archive_extension()
    {
        Assert.Equal("progetto", Archive.BaseName("progetto.tar.gz"));
        Assert.Equal("progetto", Archive.BaseName("progetto.zip"));
        Assert.Equal("v1.2", Archive.BaseName("v1.2.tgz"));
        Assert.Equal("altro", Archive.BaseName("altro.docx"));
    }
}

public class ArchiveListingTests
{
    [Fact]
    public void Normalises_member_paths()
    {
        Assert.Equal("a/b", Archive.Normalise("./a/b/"));
        Assert.Equal("abs/file", Archive.Normalise("/abs/file"));
        Assert.Null(Archive.Normalise("a/../b"));
        Assert.Null(Archive.Normalise("./"));
        Assert.Equal("win/path", Archive.Normalise("win\\path"));
    }

    [Fact]
    public void Adds_the_directories_the_archive_leaves_out()
    {
        static ArchiveEntry File(string path, long size) => new(path, false, false, size, null);
        var listing = new ArchiveListing([File("a/b/c.txt", 3), File("a/d.txt", 4), File("top.txt", 1)]);
        Assert.Equal(["a", "top.txt"], listing.Children("").Select(e => e.Path).Order(StringComparer.Ordinal));
        Assert.Equal(["a/b", "a/d.txt"], listing.Children("a").Select(e => e.Path).Order(StringComparer.Ordinal));
        Assert.Equal(["a/b/c.txt"], listing.Children("a/b").Select(e => e.Path));
        Assert.True(listing.ContainsDirectory(""));
        Assert.True(listing.ContainsDirectory("a/b"));
        Assert.False(listing.ContainsDirectory("a/d.txt"));
        Assert.False(listing.ContainsDirectory("nope"));
        Assert.Equal(7, listing.TreeSize("a"));
        Assert.Equal(8, listing.TreeSize(""));
    }
}

public class ArchiveRoundTripTests
{
    /// <summary>A tree with names that need care: spaces, accents, glob characters.</summary>
    private static void MakeTree(Sandbox box)
    {
        box.File("src/però [1]*.txt".Replace("*", OperatingSystem.IsWindows() ? "+" : "*", StringComparison.Ordinal), "ciao");
        box.File("src/Cartella uno/a.txt", "abc");
        box.File("src/Cartella uno/sub/b.txt", "x");
        box.File("src/Cartella uno/.nascosto", "h");
        box.File("src/-trattino.txt", "t");
        box.File("src/.DS_Store", "junk");
    }

    private static string Odd => OperatingSystem.IsWindows() ? "però [1]+.txt" : "però [1]*.txt";

    [Theory]
    [InlineData("t.zip")]
    [InlineData("t.tar.gz")]
    [InlineData("t.tar")]
    [InlineData("t.tar.bz2")]
    [InlineData("t.tar.lz")]
    [InlineData("t.tar.zst")]
    public void Creates_lists_and_extracts(string name)
    {
        using var box = new Sandbox();
        MakeTree(box);
        var archive = box.PathOf(name);
        var added = new List<string>();
        var create = ArchiveJob.Create(archive, box.PathOf("src"), [Odd, "Cartella uno", "-trattino.txt", ".DS_Store"]);
        create.OnItem = added.Add;
        create.Run();
        Assert.True(added.Count >= 5);
        Assert.DoesNotContain(".DS_Store", added);

        // Browsing: the top, then a folder.
        var top = Archive.Items(new ArchiveLocation(archive, ""), showHidden: false);
        Assert.Equal(["-trattino.txt", "Cartella uno", Odd], top.Select(i => i.Name).Order(StringComparer.Ordinal));
        var folder = top.Single(i => i.Name == "Cartella uno");
        Assert.True(folder.IsDirectory);
        Assert.True(folder.InArchive);
        Assert.Equal(Path.Combine(archive, "Cartella uno"), folder.Path);
        var file = top.Single(i => i.Name == Odd);
        Assert.Equal(4, file.Size);
        Assert.NotNull(file.Modified);

        var inside = new ArchiveLocation(archive, "Cartella uno");
        Assert.Equal(["a.txt", "sub"], Archive.Items(inside, showHidden: false).Select(i => i.Name).Order(StringComparer.Ordinal));
        Assert.Equal([".nascosto", "a.txt", "sub"], Archive.Items(inside, showHidden: true).Select(i => i.Name).Order(StringComparer.Ordinal));
        Assert.Equal(5, Archive.List(archive).TreeSize("Cartella uno"));
        Assert.Equal(ArchiveException.Reason.NotFound,
            Assert.Throws<ArchiveException>(() => Archive.Items(new ArchiveLocation(archive, "nope"), showHidden: true)).Kind);

        // Extracting some members keeps their paths and leaves the rest.
        box.Dir("out");
        ArchiveJob.Extract(archive, ["Cartella uno/sub", Odd], box.PathOf("out")).Run();
        Assert.Equal("ciao", box.Read("out/" + Odd));
        Assert.Equal("x", box.Read("out/Cartella uno/sub/b.txt"));
        Assert.False(box.Exists("out/Cartella uno/a.txt"));

        // Extracting everything.
        box.Dir("all");
        ArchiveJob.Extract(archive, null, box.PathOf("all")).Run();
        Assert.Equal("abc", box.Read("all/Cartella uno/a.txt"));
        Assert.Equal("t", box.Read("all/-trattino.txt"));
        Assert.Equal("h", box.Read("all/Cartella uno/.nascosto"));
    }

    [Fact]
    public void Finds_the_archive_in_a_path()
    {
        using var box = new Sandbox();
        box.File("dir/a.zip", "not really a zip");
        box.Dir("dir/real");
        Assert.Equal(new ArchiveLocation(box.PathOf("dir/a.zip"), ""), Archive.Locate(box.PathOf("dir/a.zip")));
        Assert.Equal(new ArchiveLocation(box.PathOf("dir/a.zip"), "x/y"), Archive.Locate(box.PathOf("dir/a.zip/x/y")));
        Assert.Null(Archive.Locate(box.PathOf("dir/real")));
        Assert.Null(Archive.Locate(box.PathOf("dir")));
        Assert.Null(Archive.Locate(box.PathOf("dir/gone/deeper")));
    }

    [Fact]
    public void Reports_files_that_are_not_archives()
    {
        using var box = new Sandbox();
        box.File("fake.zip", "plain text");
        Assert.Equal(ArchiveException.Reason.Unreadable, Assert.Throws<ArchiveException>(() => Archive.List(box.PathOf("fake.zip"))).Kind);
    }

    [Fact]
    public void Notices_when_the_archive_changes()
    {
        using var box = new Sandbox();
        box.File("src/one.txt", "1");
        box.File("src/two.txt", "22");
        var archive = box.PathOf("c.zip");
        ArchiveJob.Create(archive, box.PathOf("src"), ["one.txt"]).Run();
        Assert.Equal(["one.txt"], Archive.List(archive).Entries.Select(e => e.Path));
        File.Delete(archive);
        ArchiveJob.Create(archive, box.PathOf("src"), ["one.txt", "two.txt"]).Run();
        Assert.Equal(["one.txt", "two.txt"], Archive.List(archive).Entries.Select(e => e.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Fails_on_missing_members_and_cancellation()
    {
        using var box = new Sandbox();
        box.File("src/one.txt", "1");
        var archive = box.PathOf("c.zip");
        ArchiveJob.Create(archive, box.PathOf("src"), ["one.txt"]).Run();
        box.Dir("out");
        Assert.Equal(ArchiveException.Reason.NotFound,
            Assert.Throws<ArchiveException>(() => ArchiveJob.Extract(archive, ["missing.txt"], box.PathOf("out")).Run()).Kind);
        var cancelled = ArchiveJob.Extract(archive, null, box.PathOf("out"));
        cancelled.Cancel();
        Assert.Equal(ArchiveException.Reason.Cancelled, Assert.Throws<ArchiveException>(cancelled.Run).Kind);
        Assert.False(box.Exists("out/one.txt"));
    }

    [Fact]
    public void A_cancelled_pack_leaves_no_archive()
    {
        using var box = new Sandbox();
        box.File("src/one.txt", "1");
        box.File("src/two.txt", "2");
        var job = ArchiveJob.Create(box.PathOf("c.tar.gz"), box.PathOf("src"), ["one.txt", "two.txt"]);
        job.OnItem = _ => job.Cancel();
        Assert.Equal(ArchiveException.Reason.Cancelled, Assert.Throws<ArchiveException>(job.Run).Kind);
        Assert.Equal(["src"], box.Names());
    }

    [Fact]
    public void Refuses_formats_it_cannot_write()
    {
        using var box = new Sandbox();
        box.File("src/a.txt");
        Assert.Equal(ArchiveException.Reason.UnsupportedFormat,
            Assert.Throws<ArchiveException>(() => ArchiveJob.Create(box.PathOf("a.7z"), box.PathOf("src"), ["a.txt"])).Kind);
        Assert.Equal(ArchiveException.Reason.UnsupportedFormat,
            Assert.Throws<ArchiveException>(() => ArchiveJob.Create(box.PathOf("a.rar"), box.PathOf("src"), ["a.txt"])).Kind);
    }

    [Fact]
    public void Protects_zips_with_a_password()
    {
        using var box = new Sandbox();
        box.File("src/secret.txt", "the key is 42");
        box.File("src/d/inner.txt", "inner");
        Assert.True(Archive.CanEncrypt("a.ZIP"));
        Assert.False(Archive.CanEncrypt("a.7z"));
        Assert.False(Archive.CanEncrypt(".zip"));
        Assert.Equal(ArchiveException.Reason.CannotEncrypt,
            Assert.Throws<ArchiveException>(() => ArchiveJob.Create(box.PathOf("a.tar.gz"), box.PathOf("src"), ["secret.txt"], "x")).Kind);

        var archive = box.PathOf("locked.zip");
        ArchiveJob.Create(archive, box.PathOf("src"), ["secret.txt", "d"], "sesamo").Run();
        // The names can be read without the password, not the contents.
        Assert.Equal(["d", "d/inner.txt", "secret.txt"], Archive.List(archive).Entries.Select(e => e.Path).Order(StringComparer.Ordinal));
        Assert.DoesNotContain("the key is 42", File.ReadAllText(archive), StringComparison.Ordinal);

        box.Dir("none");
        Assert.Equal(ArchiveException.Reason.NeedsPassphrase,
            Assert.Throws<ArchiveException>(() => ArchiveJob.Extract(archive, null, box.PathOf("none")).Run()).Kind);
        box.Dir("wrong");
        Assert.Equal(ArchiveException.Reason.NeedsPassphrase,
            Assert.Throws<ArchiveException>(() => ArchiveJob.Extract(archive, ["secret.txt"], box.PathOf("wrong"), "nope").Run()).Kind);
        // A wrong password leaves no file behind, full of zeros or half written.
        Assert.False(box.Exists("wrong/secret.txt"));
        box.Dir("right");
        ArchiveJob.Extract(archive, null, box.PathOf("right"), "sesamo").Run();
        Assert.Equal("the key is 42", box.Read("right/secret.txt"));
        Assert.True(box.Exists("right/d/inner.txt"));

        // A plain archive does not mind a password.
        var plain = box.PathOf("plain.zip");
        ArchiveJob.Create(plain, box.PathOf("src"), ["secret.txt"]).Run();
        box.Dir("plain");
        ArchiveJob.Extract(plain, null, box.PathOf("plain"), "anything").Run();
        Assert.True(box.Exists("plain/secret.txt"));
    }
}

/// <summary>Archives made by Bifora (macOS's tar): Trifora must read them.</summary>
public class BiforaArchiveTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    [Theory]
    [InlineData("bifora.7z")]
    [InlineData("bifora.tar.xz")]
    public void Reads_archives_it_cannot_write(string name)
    {
        using var box = new Sandbox();
        var archive = box.PathOf(name);
        File.Copy(Fixture(name), archive);
        Assert.Equal(["Cartella uno", "però.txt"], Archive.Items(new ArchiveLocation(archive, ""), false).Select(i => i.Name).Order(StringComparer.Ordinal));
        box.Dir("out");
        ArchiveJob.Extract(archive, null, box.PathOf("out")).Run();
        Assert.Equal("ciao", box.Read("out/però.txt"));
        Assert.Equal("abc", box.Read("out/Cartella uno/a.txt"));
    }

    [Fact]
    public void Reads_a_zip_Bifora_protected_with_AES()
    {
        using var box = new Sandbox();
        var archive = box.PathOf("bifora-aes.zip");
        File.Copy(Fixture("bifora-aes.zip"), archive);
        Assert.Contains("però.txt", Archive.List(archive).Entries.Select(e => e.Path));
        box.Dir("out");
        Assert.Equal(ArchiveException.Reason.NeedsPassphrase,
            Assert.Throws<ArchiveException>(() => ArchiveJob.Extract(archive, null, box.PathOf("out"), "wrong").Run()).Kind);
        ArchiveJob.Extract(archive, null, box.PathOf("out"), "sesamo").Run();
        Assert.Equal("ciao", box.Read("out/però.txt"));
    }
}
