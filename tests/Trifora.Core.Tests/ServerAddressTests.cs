namespace Trifora.Core.Tests;

/// <summary>Bifora's 7 (locations dropdown): D-08, the addresses Connect to Server takes; as Bifora's PlacesTests.</summary>
public class ServerAddressTests
{
    [Theory]
    [InlineData("smb://server/share")]
    [InlineData("server/share")]
    [InlineData(@"\\server\share")]
    [InlineData("  SMB://server/share/  ")]
    [InlineData("cifs://server/share")]
    public void The_three_ways_of_writing_a_share_are_one(string typed)
    {
        var address = ServerAddress.Parse(typed);
        Assert.Equal(new ServerAddress("smb", "server", "share"), address);
        Assert.Equal("smb://server/share", address!.Url);
        Assert.Equal(@"\\server\share", address.Unc);
        Assert.Equal("share", address.Share);
        Assert.Equal("", address.Inside);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("smb://")]
    [InlineData("smb:///share")]
    [InlineData(@"\\")]
    [InlineData("not a server!")]
    [InlineData("server name/share")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript://x/y")]
    [InlineData("smb://-bad/share")]
    [InlineData("smb://a..b/share")]
    [InlineData("smb://nas/../etc")]
    [InlineData("smb://nas:99999/share")]
    [InlineData("smb://@nas/share")]
    public void Nonsense_is_refused(string typed) => Assert.Null(ServerAddress.Parse(typed));

    [Fact]
    public void Folders_users_ports_and_other_kinds_of_server_are_kept()
    {
        Assert.Equal("smb://nas.local/dati", ServerAddress.Parse(" smb://nas.local/dati ")!.Url);
        var photos = ServerAddress.Parse("nas.local/Foto 2024/estate")!;
        Assert.Equal("smb://nas.local/Foto%202024/estate", photos.Url);
        Assert.Equal(@"\\nas.local\Foto 2024\estate", photos.Unc);
        Assert.Equal(("Foto 2024", "estate"), (photos.Share, photos.Inside));
        Assert.Equal("Foto 2024", ServerAddress.Parse("smb://nas.local/Foto%202024")!.Share);
        var bob = ServerAddress.Parse("smb://bob@192.168.1.10:445/public")!;
        Assert.Equal(("bob", 445, "192.168.1.10"), (bob.User, bob.Port, bob.Host));
        Assert.Equal("smb://bob@192.168.1.10:445/public", bob.Url);
        Assert.Equal("afp", ServerAddress.Parse("afp://vecchio.local")!.Scheme);
        Assert.Equal("", ServerAddress.Parse("afp://vecchio.local")!.Share);
        Assert.Equal("[fe80::1]", ServerAddress.Parse("smb://[fe80::1]/share")!.Host);
        Assert.Equal("nas.local/dati", ServerAddress.Parse("smb://nas.local/dati")!.Title);
    }
}
