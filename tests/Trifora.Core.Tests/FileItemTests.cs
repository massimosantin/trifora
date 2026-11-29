namespace Trifora.Core.Tests;

public class FileItemTests
{
    private static FileItem File(string name) => new() { Path = "/x/" + name, Name = name, IsDirectory = false };

    [Theory]
    [InlineData("report.pdf", "report", "pdf")]
    [InlineData("archive.tar.gz", "archive.tar", "gz")]
    [InlineData(".zshrc", ".zshrc", "")]
    [InlineData("README", "README", "")]
    [InlineData("trailing.", "trailing.", "")]
    public void Splits_name_and_extension(string name, string baseName, string extension)
    {
        var item = File(name);
        Assert.Equal(baseName, item.BaseName);
        Assert.Equal(extension, item.Extension);
    }

    [Fact]
    public void Directories_have_no_extension()
    {
        var item = new FileItem { Path = "/x/photos.2024", Name = "photos.2024", IsDirectory = true };
        Assert.Equal("photos.2024", item.BaseName);
        Assert.Equal("", item.Extension);
    }

    [Fact]
    public void Parent_entry_points_to_the_parent_directory()
    {
        var root = Path.GetTempPath();
        var child = Path.Combine(root, "child");
        var parent = FileItem.ParentEntry(child);

        Assert.True(parent.IsParentEntry);
        Assert.True(parent.IsNavigable);
        Assert.Equal("..", parent.Name);
        Assert.Equal(Path.TrimEndingDirectorySeparator(root), parent.Path);
    }
}
