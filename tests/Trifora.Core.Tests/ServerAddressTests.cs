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

    [Fact]
    public void WebDAV_addresses_in_every_spelling_and_SharePoint_pages()
    {
        string? Typed(string text) => ServerAddress.Parse(text)?.Url;
        Assert.Equal("https://dav.example.com/remote.php/dav/files/anna", Typed("https://dav.example.com/remote.php/dav/files/anna"));
        Assert.Equal("http://nas.local:5005/dati", Typed("webdav://nas.local:5005/dati"));
        Assert.Equal("https://nas.local/Foto%202024", Typed("davs://nas.local/Foto 2024"));
        // Pasted from a browser, already encoded: not encoded twice.
        Assert.Equal("https://nas.local/Foto%202024?a=b", Typed("https://nas.local/Foto%202024?a=b"));
        Assert.Equal("smb://nas.local/Foto%202024", Typed("smb://nas.local/Foto%202024"));
        // A SharePoint library as the browser shows it, then a folder in it.
        Assert.Equal("https://intranet.example.com/sites/Team/Shared%20Documents",
            Typed("https://intranet.example.com/sites/Team/Shared%20Documents/Forms/AllItems.aspx"));
        Assert.Equal("https://contoso.sharepoint.com/sites/Team/Shared%20Documents/A%20%26%20B",
            Typed("https://contoso.sharepoint.com/sites/Team/Shared%20Documents/Forms/AllItems.aspx?id=%2Fsites%2FTeam%2FShared%20Documents%2FA%20%26%20B&viewid=1c2d"));
        Assert.Equal("http://sp/Docs/2026", Typed("http://sp/Docs/Forms/AllItems.aspx?RootFolder=%2FDocs%2F2026&View=%7B1%7D"));
        Assert.Equal("http://sp/Docs", Typed("http://sp/Docs/Forms/AllItems.aspx?id=%2FDocs%2F..%2F..%2Fetc"));
        // Any other page is left alone.
        Assert.Equal("https://example.com/Forms/guida.html?id=/x", Typed("https://example.com/Forms/guida.html?id=/x#top"));
        Assert.True(ServerAddress.Parse("https://contoso.sharepoint.com/sites/Team")!.IsSharePointOnline);
        Assert.False(ServerAddress.Parse("https://sharepoint.example.com/sites/Team")!.IsSharePointOnline);
        // Windows reaches them through its WebDAV redirector.
        Assert.Equal(@"\\nas.local@SSL\Foto 2024", ServerAddress.Parse("davs://nas.local/Foto 2024")!.WebDavUnc);
        Assert.Equal(@"\\nas.local@5005\DavWWWRoot", ServerAddress.Parse("webdav://nas.local:5005")!.WebDavUnc);
    }

    [Fact]
    public void A_Bonjour_name_keeps_its_encoded_bytes()
    {
        var address = ServerAddress.Parse("smb://Mac%20di%20Anna._smb._tcp.local/Foto%202024")!;
        Assert.Equal(("Mac%20di%20Anna._smb._tcp.local", "Foto 2024"), (address.Host, address.Share));
        Assert.Equal("smb://Mac%20di%20Anna._smb._tcp.local/Foto%202024", address.Url);
    }
}
