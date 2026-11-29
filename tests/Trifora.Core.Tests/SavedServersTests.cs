namespace Trifora.Core.Tests;

/// <summary>Bifora's <c>SavedServersTests</c>: servers kept by name, their checks, groups and JSON.</summary>
public class SavedServersTests
{
    [Fact]
    public void Describes_a_server()
    {
        var server = new SavedServer { Name = " NAS ", Host = "nas.local", User = "admin", Port = 2222, Folder = "/volume1", KeyFile = "~/.ssh/nas" };
        Assert.Equal(new RemoteLocation { User = "admin", Host = "nas.local", Port = 2222, Path = "/volume1" }, server.Location);
        Assert.Equal("NAS", server.Title);
        Assert.Equal("admin@nas.local:2222:/volume1", server.Address);
        Assert.Equal(Path.Combine(Paths.Home, ".ssh", "nas"), server.IdentityFile);
        Assert.Equal("box", new SavedServer { Host = "box" }.Title);
        Assert.Null(new SavedServer { Host = "box" }.IdentityFile);
        Assert.Equal("/srv", SavedServer.From(new RemoteLocation { User = "me", Host = "h", Port = 22, Path = "/srv" }).Folder);

        // The same server whatever the folder; not another user or port.
        Assert.True(server.Matches(new RemoteLocation { User = "admin", Host = "nas.local", Port = 2222, Path = "/other" }));
        Assert.False(server.Matches(new RemoteLocation { User = "root", Host = "nas.local", Port = 2222 }));
        Assert.False(server.Matches(new RemoteLocation { User = "admin", Host = "nas.local" }));
        Assert.False(server.Matches(RemoteLocation.Container("nas.local")));
    }

    [Fact]
    public void Says_what_is_wrong()
    {
        Assert.Null(new SavedServer { Host = "ok.example.com", User = "me", Port = 22, Folder = "/srv" }.Problem);
        Assert.NotNull(new SavedServer { Host = " " }.Problem);
        Assert.NotNull(new SavedServer { Host = "two words" }.Problem);
        Assert.NotNull(new SavedServer { Host = "me@host" }.Problem);
        Assert.NotNull(new SavedServer { Host = "h", User = "a b" }.Problem);
        Assert.Equal(Texts.L("La porta va da 1 a 65535."), new SavedServer { Host = "h", Port = 70_000 }.Problem);
        Assert.NotNull(new SavedServer { Host = "h", Port = -1 }.Problem);
        Assert.NotNull(new SavedServer { Host = "h", Folder = "relative" }.Problem);
    }

    [Fact]
    public void Groups_and_keeps()
    {
        SavedServer[] servers =
        [
            new() { Name = "web", Group = "Lavoro", Host = "w" },
            new() { Name = "NAS", Host = "n" },
            new() { Name = "api", Group = "Lavoro", Host = "a" },
            new() { Name = "router", Group = "Casa", Host = "r" },
        ];
        var grouped = ServerLibrary.Grouped(servers);
        Assert.Equal(["", "Casa", "Lavoro"], grouped.Select(g => g.Group));
        Assert.Equal(["api", "web"], grouped[2].Servers.Select(s => s.Name));
        Assert.Equal(["Casa", "Lavoro"], ServerLibrary.Groups(servers));
        Assert.Equal("router", ServerLibrary.Server(new RemoteLocation { Host = "r", Path = "/x" }, servers)?.Name);
        Assert.Equal("NAS 2", ServerLibrary.UniqueName("NAS", servers));
        Assert.Equal("new", ServerLibrary.UniqueName("new", servers));

        Assert.Equal(servers, ServerLibrary.Decode(ServerLibrary.Encode(servers)));
        // What an older Bifora wrote, with fields missing, still reads.
        Assert.Equal([new SavedServer { Id = "1", Name = "x", Host = "h" }], ServerLibrary.Decode("""[{"id":"1","name":"x","host":"h"}]"""));
        Assert.Empty(ServerLibrary.Decode("nonsense"));
        // Bifora's own shape: its keys, in order.
        Assert.Contains("\"keyFile\": \"\"", ServerLibrary.Encode([new SavedServer { Id = "1", Host = "h", Port = 22 }]), StringComparison.Ordinal);
        Assert.Contains("\"port\": 22", ServerLibrary.Encode([new SavedServer { Id = "1", Host = "h", Port = 22 }]), StringComparison.Ordinal);
    }

    [Fact]
    public void Keeps_them_in_a_file()
    {
        using var box = new Sandbox();
        var file = box.PathOf("settings/servers.json");
        var store = new ServerStore(file);
        Assert.Empty(store.List);
        var changes = 0;
        store.Changed += () => changes++;
        var nas = new SavedServer { Name = "NAS", Host = "nas.local", User = "admin" };
        store.Save(nas);
        store.Save(nas with { Notes = "in the attic" });
        Assert.Equal(2, changes);
        Assert.Equal("in the attic", new ServerStore(file).List.Single().Notes);
        Assert.Equal("NAS", store.Server(new RemoteLocation { User = "admin", Host = "nas.local", Path = "/x" })?.Name);
        store.Delete(nas.Id);
        Assert.Empty(new ServerStore(file).List);
    }
}
