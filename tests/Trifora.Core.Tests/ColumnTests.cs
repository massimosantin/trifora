namespace Trifora.Core.Tests;

/// <summary>Ported from Bifora's <c>ColumnTests.swift</c> (<c>FileDetailsTests</c>).</summary>
public class FileDetailsTests
{
    private static int Octal(string digits) => Convert.ToInt32(digits, 8);

    private const int Directory = 0x4000;
    private const int Regular = 0x8000;
    private const int Link = 0xA000;

    [Fact]
    public void Writes_permissions_as_ls_does()
    {
        Assert.Equal("drwxr-xr-x", new FileDetails { Mode = Directory | Octal("755") }.SymbolicPermissions);
        Assert.Equal("-rw-r--r--", new FileDetails { Mode = Regular | Octal("644") }.SymbolicPermissions);
        Assert.Equal("lrwxr-xr-x", new FileDetails { Mode = Link | Octal("755") }.SymbolicPermissions);
        Assert.Equal("-rwsr-xr-x", new FileDetails { Mode = Regular | Octal("4755") }.SymbolicPermissions);
        Assert.Equal("-rw-r-Sr--", new FileDetails { Mode = Regular | Octal("2644") }.SymbolicPermissions);
        Assert.Equal("drwxrwxrwt", new FileDetails { Mode = Directory | Octal("1777") }.SymbolicPermissions);
        Assert.Equal("-rw-------@", new FileDetails { Mode = Regular | Octal("600"), HasExtendedAttributes = true }.SymbolicPermissions);
        Assert.Equal("-rw-------+", new FileDetails { Mode = Regular | Octal("600"), HasAcl = true }.SymbolicPermissions);
    }

    [Fact]
    public void Writes_permissions_as_a_number()
    {
        Assert.Equal("755", new FileDetails { Mode = Directory | Octal("755") }.OctalPermissions);
        Assert.Equal("4755", new FileDetails { Mode = Regular | Octal("4755") }.OctalPermissions);
        Assert.Equal("007", new FileDetails { Mode = Regular | Octal("7") }.OctalPermissions);
    }

    [Fact]
    public void Writes_the_attributes_of_Windows()
    {
        var details = new FileDetails { Mode = Regular, WindowsAttributes = FileAttributes.ReadOnly | FileAttributes.Archive };
        Assert.Equal("ra--", details.Permissions(PermissionsStyle.Symbolic));
        Assert.Equal("ra--", details.Permissions(PermissionsStyle.Octal));
        Assert.Equal("--hs", FileDetails.AttributeLetters(FileAttributes.Hidden | FileAttributes.System | FileAttributes.Directory));
        Assert.Equal("644", new FileDetails { Mode = Regular | Octal("644") }.Permissions(PermissionsStyle.Octal));
    }

    [Fact]
    public void Names_the_flags()
    {
        Assert.Equal("", new FileDetails().FlagNames);
        // UF_IMMUTABLE and UF_HIDDEN.
        Assert.Equal("uchg,hidden", new FileDetails { Flags = 0x2 | 0x8000 }.FlagNames);
    }

    [Fact]
    public void Reads_a_file()
    {
        using var box = new Sandbox();
        var file = box.File("a.txt", "hello");
        var details = FileDetails.Read(file, new HashSet<SortKey> { SortKey.Permissions, SortKey.Owner, SortKey.Kind });
        Assert.NotNull(details);
        Assert.Equal(1, details.Links);
        Assert.True(details.Allocated > 0);
        Assert.NotNull(details.Changed);
        Assert.False(details.IsSymlink);
        if (!OperatingSystem.IsLinux())
        {
            // Linux keeps the date of creation only on some file systems.
            Assert.NotNull(details.Created);
        }
        if (OperatingSystem.IsWindows())
        {
            Assert.NotNull(details.WindowsAttributes);
            Assert.NotNull(details.OwnerName);
            return;
        }
        File.SetUnixFileMode(file, (UnixFileMode)Octal("640"));
        details = FileDetails.Read(file, new HashSet<SortKey> { SortKey.Permissions, SortKey.Owner })!;
        Assert.Equal("640", details.OctalPermissions);
        Assert.StartsWith("-rw-r-----", details.SymbolicPermissions, StringComparison.Ordinal);
        Assert.Equal(UnixNative.GetUid(), details.Owner);
        Assert.Equal(Environment.UserName, AccountNames.User(details.Owner));
        Assert.Equal(Environment.UserName, details.OwnerText(OwnerStyle.Name));
        Assert.Equal(details.Owner.ToString(System.Globalization.CultureInfo.InvariantCulture), details.OwnerText(OwnerStyle.Number));
    }

    [Fact]
    public void Reads_where_a_link_points()
    {
        using var box = new Sandbox();
        box.File("target.txt");
        box.Link("good", "target.txt");
        box.Link("bad", "missing.txt");
        var columns = new HashSet<SortKey> { SortKey.LinkTarget };
        var good = FileDetails.Read(box.PathOf("good"), columns);
        Assert.NotNull(good);
        Assert.True(good.IsSymlink);
        Assert.Equal("target.txt", good.LinkTarget);
        Assert.False(good.LinkIsBroken);
        var bad = FileDetails.Read(box.PathOf("bad"), columns);
        Assert.NotNull(bad);
        Assert.Equal("missing.txt", bad.LinkTarget);
        Assert.True(bad.LinkIsBroken);
        // Without the column the target is not read.
        Assert.Null(FileDetails.Read(box.PathOf("good"), new HashSet<SortKey>())?.LinkTarget);
    }

    [Fact]
    public void Loads_and_sorts_by_details()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no permission bits.");
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        using var box = new Sandbox();
        foreach (var (name, mode) in new[] { ("a", "600"), ("b", "644"), ("c", "400") })
        {
            File.SetUnixFileMode(box.File(name), (UnixFileMode)Octal(mode));
        }
        var plain = DirectoryListing.Load(box.Root, showHidden: false);
        Assert.All(plain, i => Assert.Null(i.Details));
        var items = DirectoryListing.Load(box.Root, showHidden: false, new HashSet<SortKey> { SortKey.Permissions });
        var sorted = DirectoryListing.Sort(items, new FileSortOrder(SortKey.Permissions));
        Assert.Equal(["c", "a", "b"], sorted.Select(i => i.Name));
        var descending = DirectoryListing.Sort(items, new FileSortOrder(SortKey.Permissions, Descending: true));
        Assert.Equal(["b", "a", "c"], descending.Select(i => i.Name));
    }

    [Fact]
    public void Sorts_by_size_on_disk_and_links()
    {
        FileItem Item(string name, long allocated, long links) => new()
        {
            Path = name, Name = name, IsDirectory = false,
            Details = new FileDetails { Mode = Regular, Allocated = allocated, Links = links },
        };
        FileItem[] items = [Item("a", 8192, 1), Item("b", 4096, 3), Item("c", 4096, 2)];
        Assert.Equal(["b", "c", "a"], DirectoryListing.Sort(items, new FileSortOrder(SortKey.Allocated)).Select(i => i.Name));
        Assert.Equal(["a", "c", "b"], DirectoryListing.Sort(items, new FileSortOrder(SortKey.Links)).Select(i => i.Name));
        // Rows without details come first.
        FileItem bare = new() { Path = "z", Name = "z", IsDirectory = false };
        Assert.Equal("z", DirectoryListing.Sort([.. items, bare], new FileSortOrder(SortKey.Links))[0].Name);
    }
}

/// <summary>The kinds Trifora writes, which Bifora takes from macOS.</summary>
[Collection(nameof(SharedLanguage))]
public class FileKindTests
{
    [Fact]
    public void Describes_the_kind()
    {
        Localization.Use("en");
        try
        {
            Assert.Equal("PDF document", FileDetails.KindOf("a.pdf", isDirectory: false, isSymlink: false));
            Assert.Equal("Document", FileDetails.KindOf("README", isDirectory: false, isSymlink: false));
            Assert.Equal("Folder", FileDetails.KindOf("x.app", isDirectory: true, isSymlink: false));
            Assert.Equal("Symbolic link", FileDetails.KindOf("l", isDirectory: false, isSymlink: true));
        }
        finally
        {
            Localization.Use("it");
        }
    }
}

/// <summary>Ported from Bifora's <c>ColumnTests.swift</c> (<c>ColumnLayoutTests</c>).</summary>
public class ColumnLayoutTests
{
    [Fact]
    public void Starts_with_the_standard_columns()
    {
        Assert.Equal(ColumnLayout.Standard, ColumnLayout.Decode(null));
        Assert.Equal([SortKey.Extension, SortKey.Size, SortKey.Date], ColumnLayout.Standard.Keys);
        // Saved empty: only the name.
        Assert.Empty(ColumnLayout.Decode([]).Keys);
        Assert.True(ColumnLayout.Standard.Contains(SortKey.Name));
    }

    [Fact]
    public void Saves_order_and_widths()
    {
        var layout = ColumnLayout.Standard;
        layout.Toggle(SortKey.Owner);
        layout.SetWidth(140.4, SortKey.Date);
        layout.SetWidth(1, SortKey.Size);
        Assert.Equal(["ext:56", "size:60", "date:140", "owner:80"], layout.Encoded);
        Assert.Equal(layout, ColumnLayout.Decode(layout.Encoded));
        // Unknown columns and the name are dropped, duplicates kept once.
        var read = ColumnLayout.Decode(["name:300", "bogus:10", "size", "size:99", "link:abc"]);
        Assert.Equal([SortKey.Size, SortKey.LinkTarget], read.Keys);
        Assert.Equal(SortKey.Size.DefaultWidth(), read.WidthOf(SortKey.Size));
        // The standard layout is a new one each time.
        Assert.NotEqual(layout, ColumnLayout.Standard);
    }

    [Fact]
    public void Shows_hides_and_moves_columns()
    {
        var layout = ColumnLayout.Standard;
        layout.Toggle(SortKey.Name);
        Assert.Equal(ColumnLayout.Standard, layout);
        layout.Toggle(SortKey.Permissions);
        layout.Toggle(SortKey.Extension);
        Assert.Equal([SortKey.Size, SortKey.Date, SortKey.Permissions], layout.Keys);
        Assert.Equal(new HashSet<SortKey> { SortKey.Permissions }, layout.DetailColumns);
        layout.Move(2, 0);
        Assert.Equal([SortKey.Permissions, SortKey.Size, SortKey.Date], layout.Keys);
        layout.Reorder([SortKey.Date, SortKey.Name, SortKey.Size]);
        Assert.Equal([SortKey.Date, SortKey.Size, SortKey.Permissions], layout.Keys);
    }

    [Fact]
    public void Every_column_is_in_the_menus()
    {
        var grouped = SortKeys.Groups.SelectMany(g => g).ToList();
        Assert.Equal(SortKeys.All.ToHashSet(), grouped.ToHashSet());
        Assert.Equal(SortKeys.All.Count, grouped.Count);
    }

    [Fact]
    public void Saves_the_keys_as_Bifora_does()
    {
        Assert.Equal("ext", SortKey.Extension.RawValue());
        Assert.Equal("link", SortKey.LinkTarget.RawValue());
        Assert.Equal("allocated", SortKey.Allocated.RawValue());
        Assert.All(SortKeys.All, k => Assert.Equal(k, SortKeys.FromRawValue(k.RawValue())));
        Assert.Null(SortKeys.FromRawValue("Name"));
    }
}
