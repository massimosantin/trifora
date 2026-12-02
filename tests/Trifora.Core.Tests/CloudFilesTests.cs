namespace Trifora.Core.Tests;

/// <summary>Bifora's <c>CloudFilesTests</c>, and the attributes of Windows.</summary>
public class CloudFilesTests
{
    private const int File = 0x8000 | 0x1A4;
    private const int Folder = 0x4000 | 0x1ED;
    private const int Link = 0xA000 | 0x1ED;
    private const uint Hidden = 0x8000;

    [Fact]
    public void Tells_files_only_in_the_cloud_from_those_here()
    {
        Assert.Equal(CloudState.OnlineOnly, CloudFiles.State(File, CloudFiles.Dataless, inCloudFolder: true));
        Assert.Equal(CloudState.OnlineOnly, CloudFiles.State(File, CloudFiles.Dataless | Hidden, inCloudFolder: true));
        Assert.Equal(CloudState.Local, CloudFiles.State(File, 0, inCloudFolder: true));
        Assert.Null(CloudFiles.State(File, 0, inCloudFolder: false));
    }

    [Fact]
    public void Says_nothing_of_folders_and_links_on_this_computer()
    {
        Assert.Equal(CloudState.OnlineOnly, CloudFiles.State(Folder, CloudFiles.Dataless, inCloudFolder: true));
        Assert.Null(CloudFiles.State(Folder, 0, inCloudFolder: true));
        Assert.Null(CloudFiles.State(Link, 0, inCloudFolder: true));
    }

    [Theory]
    [InlineData(0x400020, false, true, CloudState.OnlineOnly)] // RECALL_ON_DATA_ACCESS
    [InlineData(0x040020, false, true, CloudState.OnlineOnly)] // RECALL_ON_OPEN
    [InlineData(0x400010, false, true, CloudState.OnlineOnly)] // a folder not read yet
    [InlineData(0x000020, false, true, CloudState.Local)]
    [InlineData(0x080020, false, true, CloudState.Local)] // PINNED: always kept on this device
    [InlineData(0x000010, false, true, null)]
    [InlineData(0x000420, true, true, null)]
    [InlineData(0x400020, false, false, null)]
    [InlineData(0x000020, false, false, null)]
    public void Reads_the_attributes_of_Windows(int attributes, bool isLink, bool inCloudFolder, CloudState? expected) =>
        Assert.Equal(expected, CloudFiles.State((FileAttributes)attributes, isLink, inCloudFolder));

    [Fact]
    public void Reads_the_state_of_a_file_on_disk()
    {
        using var box = new Sandbox();
        box.File("a.txt");
        // Linux tells nothing of the files of a cloud.
        CloudState? here = OperatingSystem.IsLinux() ? null : CloudState.Local;
        Assert.Equal(here, CloudFiles.State(box.PathOf("a.txt"), inCloudFolder: true));
        Assert.Null(CloudFiles.State(box.PathOf("a.txt"), inCloudFolder: false));
        Assert.Null(CloudFiles.State(box.PathOf("missing"), inCloudFolder: true));
    }
}
