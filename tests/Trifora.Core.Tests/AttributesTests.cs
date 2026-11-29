namespace Trifora.Core.Tests;

/// <summary>
/// Ported from Bifora's <c>AttributesTests.swift</c>. Its checks of Finder
/// tags on disk are left out: Trifora does not write them.
/// </summary>
public class AttributesTests
{
    private static int Octal(string digits) => Convert.ToInt32(digits, 8);

    [Fact]
    public void Changes_only_what_is_asked()
    {
        var change = new AttributeChange { SetBits = Octal("111"), ClearBits = Octal("022") };
        Assert.Equal(Octal("755"), change.Mode(Octal("666")));
        Assert.Equal(Octal("751"), change.Mode(Octal("640")));
        Assert.True(new AttributeChange().IsEmpty);
        Assert.False(change.IsEmpty);
        var tags = new AttributeChange { AddTags = ["Red", "Work"], RemoveTags = ["Old"] };
        Assert.Equal(["Work", "Home", "Red"], tags.Tags(["Old", "Work", "Home"]));
        var windows = new AttributeChange { SetAttributes = FileAttributes.Hidden, ClearAttributes = FileAttributes.ReadOnly };
        Assert.False(windows.IsEmpty);
        Assert.Equal(FileAttributes.Hidden | FileAttributes.Archive, windows.Attributes(FileAttributes.ReadOnly | FileAttributes.Archive));
    }

    [Fact]
    public void Reads_what_files_share_and_changes_them()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has attributes instead of permission bits.");
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        using var box = new Sandbox();
        var a = box.File("a.txt");
        var b = box.File("b.txt");
        var folder = box.Dir("f");
        var inner = box.File("f/inner.txt");
        File.SetUnixFileMode(a, (UnixFileMode)Octal("644"));
        File.SetUnixFileMode(b, (UnixFileMode)Octal("600"));

        var shared = ChangeAttributes.Shared([a, b]);
        Assert.True(shared.Bits[Octal("400")]);
        Assert.Null(shared.Bits[Octal("040")]);
        Assert.False(shared.Bits[Octal("100")]);

        var date = DateTime.UnixEpoch.AddSeconds(1_700_000_000);
        var count = ChangeAttributes.Apply(new AttributeChange { Modified = date, SetBits = Octal("100") }, [a, b]);
        Assert.Equal(2, count);
        var after = ChangeAttributes.Shared([a, b]);
        Assert.Equal(date, after.Modified);
        Assert.True(after.Bits[Octal("100")]);
        Assert.Null(after.Bits[Octal("040")]);

        // Into folders only when asked.
        ChangeAttributes.Apply(new AttributeChange { ClearBits = Octal("004") }, [folder]);
        Assert.True(ChangeAttributes.Shared([inner]).Bits[Octal("004")]);
        Assert.Equal(2, ChangeAttributes.Apply(new AttributeChange { ClearBits = Octal("004"), Recursive = true }, [folder]));
        Assert.False(ChangeAttributes.Shared([inner]).Bits[Octal("004")]);
    }

    [Fact]
    public void Reads_and_changes_the_attributes_of_Windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these attributes.");
        using var box = new Sandbox();
        var a = box.File("a.txt");
        var b = box.File("b.txt");
        File.SetAttributes(a, FileAttributes.ReadOnly | FileAttributes.Archive);
        File.SetAttributes(b, FileAttributes.Archive);

        var shared = ChangeAttributes.Shared([a, b]);
        Assert.Empty(shared.Bits);
        Assert.True(shared.Attributes[FileAttributes.Archive]);
        Assert.Null(shared.Attributes[FileAttributes.ReadOnly]);
        Assert.False(shared.Attributes[FileAttributes.Hidden]);

        var date = DateTime.UnixEpoch.AddSeconds(1_700_000_000);
        var change = new AttributeChange { Modified = date, SetAttributes = FileAttributes.Hidden, ClearAttributes = FileAttributes.ReadOnly };
        Assert.Equal(2, ChangeAttributes.Apply(change, [a, b]));
        var after = ChangeAttributes.Shared([a, b]);
        Assert.Equal(date, after.Modified);
        Assert.True(after.Attributes[FileAttributes.Hidden]);
        Assert.False(after.Attributes[FileAttributes.ReadOnly]);
    }

    [Fact]
    public void Changes_the_owner_and_the_group()
    {
        Assert.False(new AttributeChange { Group = 20 }.IsEmpty);
        Assert.True(new AttributeChange { Owner = 501, Group = 20 }.WithoutOwnership.IsEmpty);
        var a = "/tmp/a b";
        var b = "/tmp/-c";
        Assert.Equal(["-h", "0:80", "--", "/tmp/a b", "/tmp/-c"], ChangeAttributes.ChownArguments(new AttributeChange { Owner = 0, Group = 80 }, [a, b]));
        Assert.Equal(["-R", "-P", ":20", "--", "/tmp/a b"], ChangeAttributes.ChownArguments(new AttributeChange { Group = 20, Recursive = true }, [a]));
        Assert.Equal(["-h", "501", "--", "/tmp/a b"], ChangeAttributes.ChownArguments(new AttributeChange { Owner = 501 }, [a]));
        Assert.Null(ChangeAttributes.ChownArguments(new AttributeChange { SetBits = Octal("100") }, [a]));

        if (OperatingSystem.IsWindows())
        {
            Assert.Null(Account.CurrentUserId);
            Assert.Empty(Account.Users());
            Assert.Skip("Windows has no user and group numbers.");
        }
        using var box = new Sandbox();
        var file = box.File("mine.txt");
        var shared = ChangeAttributes.Shared([file]);
        var me = Account.CurrentUserId;
        Assert.NotNull(me);
        Assert.Equal(me, shared.Owner);
        // Another group of mine: allowed without an administrator.
        if (Account.CurrentGroupIds().Where(g => g != shared.Group).Select(g => (uint?)g).FirstOrDefault() is { } other)
        {
            ChangeAttributes.Apply(new AttributeChange { Group = other }, [file]);
            Assert.Equal(other, ChangeAttributes.Shared([file]).Group);
        }
        // To root: only an administrator may.
        if (me != 0)
        {
            var error = Assert.ThrowsAny<Exception>(() => ChangeAttributes.Apply(new AttributeChange { Owner = 0 }, [file]));
            Assert.True(ChangeAttributes.NeedsAdministrator(error));
        }
        Assert.Contains(Account.Users(), u => u.Id == me);
        Assert.Contains(Account.Users(), u => u.Id == 0);
        Assert.Equal(0u, Account.Users()[^1].Id);
        Assert.DoesNotContain(Account.Groups(), g => g.Name.StartsWith('_'));
        Assert.Equal("root", Account.UserName(0));
        Assert.Equal(Environment.UserName, Account.UserName(me.Value));
        if (OperatingSystem.IsMacOS())
        {
            Assert.Contains(Account.Groups(), g => g.Name == "staff");
            Assert.Equal("staff", Account.GroupName(20));
        }
        else
        {
            Assert.Equal("root", Account.GroupName(0));
        }
        Assert.Null(Account.UserName(4_000_000_000));
    }
}
