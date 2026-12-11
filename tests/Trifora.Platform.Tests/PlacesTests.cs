using Trifora.Core;

namespace Trifora.Platform.Tests;

/// <summary>A folder for one test, removed at its end.</summary>
internal sealed class Scratch : IDisposable
{
    public string Root { get; } = Paths.Standardize(Directory.CreateTempSubdirectory("TriforaPlaces-").FullName);

    public string Dir(string relative) => Directory.CreateDirectory(Path.Combine(Root, relative)).FullName;

    public string File(string relative, string content)
    {
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Bifora's 7 (locations dropdown): D-04, the cloud drives of each system, found in a home of the test's own.</summary>
public class CloudDrivesTests
{
    [Fact]
    public void Finds_the_folders_of_the_cloud_on_macOS_through_links_too()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symbolic links need rights on Windows.");
        using var home = new Scratch();
        home.Dir("Library/Mobile Documents/com~apple~CloudDocs/Lavoro");
        home.Dir("Library/CloudStorage/OneDrive-Personal/Foto");
        home.Dir("Library/CloudStorageOld/a");
        home.Dir("Altro");
        Directory.CreateSymbolicLink(Path.Combine(home.Root, "OneDrive"), Path.Combine(home.Root, "Library/CloudStorage/OneDrive-Personal"));
        bool IsCloud(string path) => CloudDrives.IsCloudFolderOnMac(Path.Combine(home.Root, path), home.Root);
        Assert.True(IsCloud("Library/Mobile Documents/com~apple~CloudDocs"));
        Assert.True(IsCloud("Library/Mobile Documents/com~apple~CloudDocs/Lavoro"));
        Assert.True(IsCloud("Library/CloudStorage/OneDrive-Personal/Foto"));
        Assert.True(IsCloud("OneDrive/Foto"));
        Assert.False(IsCloud("Library/CloudStorage"));
        Assert.False(IsCloud("Library/CloudStorageOld/a"));
        Assert.False(IsCloud("Altro"));
    }

    [Fact]
    public void Finds_the_folders_inside_the_sync_roots_of_Windows()
    {
        using var home = new Scratch();
        var root = home.Dir("OneDrive");
        var inside = home.Dir("OneDrive/Foto");
        var other = home.Dir("OneDriveOld");
        Assert.True(CloudDrives.IsInside(root, [root]));
        Assert.True(CloudDrives.IsInside(inside, [root]));
        Assert.False(CloudDrives.IsInside(other, [root]));
        Assert.False(CloudDrives.IsInside(inside, []));
        Assert.False(CloudDrives.IsInside("sftp://host/home", [root]));
    }

    [Fact]
    public void An_ordinary_folder_is_not_of_the_cloud()
    {
        using var home = new Scratch();
        Assert.False(CurrentPlatform.Instance.IsCloudFolder(home.Dir("plain")));
        Assert.False(CurrentPlatform.Instance.IsCloudFolder(Path.Combine(home.Root, "missing")));
    }

    [Theory]
    [InlineData("OneDrive-Personal", "OneDrive – Personal")]
    [InlineData("ProtonDrive-anna@example.com-folder", "Proton Drive – anna@example.com")]
    [InlineData("GoogleDrive-anna@example.com", "Google Drive – anna@example.com")]
    [InlineData("Dropbox", "Dropbox")]
    [InlineData("AltroServizio-Lavoro", "AltroServizio – Lavoro")]
    public void Names_the_folders_of_macOS_cloud_storage_as_Bifora(string folder, string title) =>
        Assert.Equal(title, CloudDrives.TitleOfCloudStorage(folder));

    [Fact]
    public void Finds_iCloud_Drive_first_then_the_others_by_name_on_macOS()
    {
        using var home = new Scratch();
        var iCloud = home.Dir("Library/Mobile Documents/com~apple~CloudDocs");
        var oneDrive = home.Dir("Library/CloudStorage/OneDrive-Personal");
        home.Dir("Library/CloudStorage/Dropbox");
        home.Dir("Library/CloudStorage/.hidden");
        var drives = CloudDrives.ForMac(home.Root);
        Assert.Equal(["iCloud Drive", "Dropbox", "OneDrive"], drives.Select(d => d.Title));
        Assert.Equal(iCloud, drives[0].Path);
        Assert.Equal(oneDrive, drives[2].Path);
        using var empty = new Scratch();
        Assert.Empty(CloudDrives.ForMac(empty.Root));
    }

    [Fact]
    public void Names_the_accounts_of_a_service_only_when_it_has_more_than_one()
    {
        using var home = new Scratch();
        home.Dir("Library/CloudStorage/OneDrive-Personal");
        home.Dir("Library/CloudStorage/OneDrive-Lavoro");
        home.Dir("Library/CloudStorage/ProtonDrive-anna@example.com-folder");
        Assert.Equal(["OneDrive – Lavoro", "OneDrive – Personal", "Proton Drive"], CloudDrives.ForMac(home.Root).Select(d => d.Title));

        using var windows = new Scratch();
        var work = windows.Dir("OneDrive - Contoso");
        CloudDrives.WindowsSources Sources(Func<string, string?> environment) =>
            new(environment, windows.Root, Path.Combine(windows.Root, "Local"), Path.Combine(windows.Root, "Roaming"), []);
        Assert.Equal([new Place("OneDrive", work)], CloudDrives.ForWindows(Sources(v => v == "OneDriveCommercial" ? work : null)));
    }

    [Fact]
    public void Names_the_accounts_of_gvfs_when_there_are_more()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The names of gvfs folders have colons, which Windows refuses.");
        using var home = new Scratch();
        home.Dir("run/gvfs/google-drive:host=gmail.com,user=anna");
        home.Dir("run/gvfs/google-drive:host=example.com,user=ugo");
        Assert.Equal(["Google Drive – anna@gmail.com", "Google Drive – ugo@example.com"],
            CloudDrives.ForLinux(home.Root, Path.Combine(home.Root, "run/gvfs"), null).Select(d => d.Title));
    }

    [Fact]
    public void Lists_each_drive_once_when_a_link_to_it_is_beside_it()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symbolic links need rights on Windows.");
        using var home = new Scratch();
        var oneDrive = home.Dir("Library/CloudStorage/OneDrive-Personal");
        Directory.CreateSymbolicLink(Path.Combine(home.Root, "Library/CloudStorage/OneDrive"), oneDrive);
        // A link to a folder elsewhere is a drive.
        Directory.CreateSymbolicLink(Path.Combine(home.Root, "Library/CloudStorage/pCloud"), home.Dir("elsewhere"));
        var drives = CloudDrives.ForMac(home.Root);
        Assert.Equal(["OneDrive", "pCloud"], drives.Select(d => d.Title));
        Assert.Equal(oneDrive, drives[0].Path);
        Assert.Equal(drives[0], CloudDrives.Containing(Path.Combine(home.Root, "Library/CloudStorage/OneDrive"), drives));
    }

    [Fact]
    public void Finds_OneDrive_iCloud_Dropbox_and_Google_Drive_on_Windows()
    {
        using var home = new Scratch();
        var personal = home.Dir("OneDrive");
        var work = home.Dir("OneDrive - Contoso");
        var iCloud = home.Dir("iCloudDrive");
        var dropbox = home.Dir("Dropbox");
        var team = home.Dir("Dropbox (Contoso)");
        home.File("Local/Dropbox/info.json",
            "{\"personal\": {\"path\": " + System.Text.Json.JsonSerializer.Serialize(dropbox) + ", \"host\": 1}, \"business\": {\"path\": " + System.Text.Json.JsonSerializer.Serialize(team) + "}}");
        var environment = new Dictionary<string, string>
        {
            ["OneDrive"] = personal, ["OneDriveConsumer"] = personal, ["OneDriveCommercial"] = work,
        };
        var google = home.Dir("G");
        var drives = CloudDrives.ForWindows(new CloudDrives.WindowsSources(
            environment.GetValueOrDefault, home.Root, Path.Combine(home.Root, "Local"), Path.Combine(home.Root, "Roaming"),
            [(google, "Google Drive"), (home.Root, "Windows")]));
        Assert.Equal(["iCloud Drive", "Dropbox", "Dropbox – Business", "Google Drive", "OneDrive", "OneDrive – Contoso"], drives.Select(d => d.Title));
        Assert.Equal([iCloud, dropbox, team, google, personal, work], drives.Select(d => d.Path));
        Assert.Equal("OneDrive – Personal", CloudDrives.OneDriveTitle("OneDrive - Personal"));
    }

    [Fact]
    public void Finds_Dropbox_gvfs_accounts_and_rclone_remotes_on_Linux()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The names of gvfs folders have colons, which Windows refuses.");
        using var home = new Scratch();
        home.Dir("Dropbox");
        var gvfs = home.Dir("run/gvfs");
        var google = home.Dir("run/gvfs/google-drive:host=gmail.com,user=anna");
        var oneDrive = home.Dir("run/gvfs/onedrive:host=example.com,user=anna%40example.com");
        home.Dir("run/gvfs/smb-share:server=nas,share=photos");
        var mounts = "/dev/sda1 / ext4 rw 0 0\nwork: /home/anna/My\\040Work fuse.rclone rw,nosuid 0 0\ngvfsd-fuse /run/user/1000/gvfs fuse.gvfsd-fuse rw 0 0\n";
        var drives = CloudDrives.ForLinux(home.Root, gvfs, mounts);
        Assert.Equal(["Dropbox", "Google Drive", "OneDrive", "rclone – work"], drives.Select(d => d.Title));
        Assert.Equal(google, drives[1].Path);
        Assert.Equal(oneDrive, drives[2].Path);
        Assert.Equal("/home/anna/My Work", drives[3].Path);

        // Dropbox's own file says where its folder is.
        var elsewhere = home.Dir("data/Box of Drops");
        home.File(".dropbox/info.json", "{\"personal\": {\"path\": " + System.Text.Json.JsonSerializer.Serialize(elsewhere) + "}}");
        Assert.Equal(elsewhere, CloudDrives.ForLinux(home.Root, null, null).Single().Path);
    }

    [Fact]
    public void A_folder_belongs_to_the_innermost_drive_it_is_in_through_links_too()
    {
        using var home = new Scratch();
        var cloud = new Place("iCloud Drive", home.Dir("Library/Mobile Documents/com~apple~CloudDocs"));
        var inner = new Place("Inner", home.Dir("Library/Mobile Documents/com~apple~CloudDocs/inner"));
        home.Dir("Library/Mobile Documents/com~apple~CloudDocs/inner/deep");
        Assert.Equal(inner, CloudDrives.Containing(Path.Combine(inner.Path, "deep"), [cloud, inner]));
        Assert.Equal(cloud, CloudDrives.Containing(cloud.Path, [cloud, inner]));
        Assert.Null(CloudDrives.Containing(home.Root, [cloud, inner]));
        Assert.Null(CloudDrives.Containing("sftp://host/home", [cloud]));
        if (!OperatingSystem.IsWindows())
        {
            // ~/OneDrive, a link to the folder of CloudStorage, counts as OneDrive.
            var link = Path.Combine(home.Root, "iCloud");
            Directory.CreateSymbolicLink(link, cloud.Path);
            Assert.Equal(cloud, CloudDrives.Containing(Path.Combine(link, "inner"), [cloud]));
        }
    }
}

/// <summary>Bifora's 7: D-06 – D-08, what the systems say about servers, and connecting without mounting anything.</summary>
public class NetworkTests
{
    [Fact]
    public void Reads_the_names_of_gvfs_folders()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The names of gvfs folders have colons, which Windows refuses.");
        var mount = Gvfs.Parse("smb-share:domain=WORK,server=nas.local,share=my%20photos,user=anna")!;
        Assert.Equal("smb-share", mount.Kind);
        Assert.Equal(("nas.local", "my photos", "anna", "WORK"), (mount.Get("server"), mount.Get("share"), mount.Get("user"), mount.Get("domain")));
        Assert.Null(Gvfs.Parse("plain folder"));
        Assert.Null(Gvfs.Parse("smb-share:nonsense"));

        using var run = new Scratch();
        var photos = run.Dir("smb-share:server=nas.local,share=my%20photos");
        run.Dir("google-drive:host=gmail.com,user=anna");
        Assert.Equal(photos, Gvfs.FindShare(run.Root, ServerAddress.Parse("smb://NAS.local/My Photos")!));
        Assert.Null(Gvfs.FindShare(run.Root, ServerAddress.Parse("smb://nas.local/music")!));
        Assert.Equal([Texts.L("%1$@ su %2$@", "my photos", "nas.local")], Gvfs.Shares(run.Root).Select(s => s.Title));
    }

    [Fact]
    public void Finds_a_share_in_the_mounts_of_macOS()
    {
        var output = "/dev/disk3s1s1 on / (apfs, sealed, local, read-only, journaled)\n"
            + "//anna@nas.local/Foto%202024 on /Volumes/Foto 2024 (smbfs, nodev, nosuid, mounted by anna)\n"
            + "//GUEST:@printer._smb._tcp.local/public on /Volumes/public-1 (smbfs, nodev, nosuid, mounted by anna)\n";
        Assert.Equal("/Volumes/Foto 2024", NetworkTexts.MountPointOf(output, ServerAddress.Parse("nas.local/foto 2024")!));
        Assert.Equal("/Volumes/public-1", NetworkTexts.MountPointOf(output, ServerAddress.Parse("smb://printer._smb._tcp.local/public")!));
        Assert.Null(NetworkTexts.MountPointOf(output, ServerAddress.Parse("nas.local/other")!));
    }

    [Fact]
    public void Lists_the_servers_Bonjour_and_gvfs_find_without_this_computer()
    {
        var browse = """
            Browsing for _smb._tcp.local.
            DATE: ---Sun 29 Nov 2026---
            10:00:00.000  ...STARTING...
            Timestamp     A/R    Flags  if Domain               Service Type         Instance Name
            10:00:00.123  Add        3   6 local.               _smb._tcp.           Mac di Anna
            10:00:00.124  Add        3  14 local.               _smb._tcp.           Mac di Anna
            10:00:00.125  Add        3   6 local.               _smb._tcp.           nas
            10:00:00.126  Add        2   6 local.               _smb._tcp.           This Mac
            10:00:01.000  Rmv        0   6 local.               _smb._tcp.           Gone
            """;
        var servers = NetworkTexts.DnsSdServers(browse, "This Mac");
        Assert.Equal(["Mac di Anna", "nas"], servers.Select(s => s.Title));
        Assert.Equal("smb://Mac%20di%20Anna._smb._tcp.local", servers[0].Address);
        Assert.Equal("printer._smb._tcp.local", ServerAddress.Parse(NetworkTexts.BonjourAddress("printer"))!.Host);

        var gio = "smb-root\t0\t(directory)\tstandard::target-uri=smb:///\n"
            + "dnssd-domain-nas._smb._tcp\t0\t(shortcut)\tstandard::display-name=NAS di casa standard::target-uri=smb://nas.local:445/\n"
            + "dnssd-domain-pc._smb._tcp\t0\t(shortcut)\tstandard::target-uri=smb://pc.local/ standard::display-name=pc\n"
            + "dnssd-domain-printer._ipp._tcp\t0\t(shortcut)\tstandard::display-name=Printer standard::target-uri=ipp://printer.local/\n";
        var found = NetworkTexts.GioServers(gio);
        Assert.Equal(["NAS di casa", "pc"], found.Select(s => s.Title));
        Assert.Equal(["smb://nas.local:445/", "smb://pc.local/"], found.Select(s => s.Address));
    }

    [Fact]
    public void Reads_the_share_of_a_Windows_path()
    {
        Assert.Equal(@"\\nas\photos", NetworkTexts.ShareOf(@"\\nas\photos\2024\summer"));
        Assert.Null(NetworkTexts.ShareOf(@"\\nas"));
        Assert.Null(NetworkTexts.ShareOf(@"C:\Users"));
        Assert.Null(NetworkTexts.ShareOf(@"\\?\C:\long"));
        Assert.Equal(Texts.L("%1$@ su %2$@", "photos", "nas"), NetworkTexts.ShareTitle(@"\\nas\photos"));
    }
}

/// <summary>Runs nothing: answers as the test says, and remembers what it was asked.</summary>
public class ServerSharesTests
{
    [Fact]
    public void Reads_the_disk_shares_smbutil_and_gio_list()
    {
        const string smbutil = """
            Share                                           Type    Comments
            -------------------------------
            [OneDrive] Windows 11                           Disk
            IPC$                                            Pipe    Remote IPC
            C$                                              Disk    Default share
            Foto 2024                                       Disk    Le foto
            Stampante                                       Printer

            3 shares listed
            """;
        Assert.Equal(["[OneDrive] Windows 11", "Foto 2024"], NetworkTexts.SmbutilShares(smbutil));
        Assert.Equal(["photos", "Foto 2024"], NetworkTexts.GioShares("photos\nIPC$\nFoto 2024\r\n\n"));
        Assert.Equal("smb://Mac%20di%20Anna._smb._tcp.local/Foto%202024",
            (ServerAddress.Parse(NetworkTexts.BonjourAddress("Mac di Anna"))! with { Path = "Foto 2024" }).Url);
    }
}

internal sealed class ScriptedRunner
{
    public List<string> Ran { get; } = [];
    public Func<string, IReadOnlyList<string>, ProcessResult> Answer { get; set; } = (_, _) => new ProcessResult(0, "", "");
    public Action<string>? Then { get; set; }

    public Task<ProcessResult> Run(string program, IReadOnlyList<string> arguments, TimeSpan limit, CancellationToken cancel)
    {
        var line = string.Join(' ', [program, .. arguments]);
        Ran.Add(line);
        var result = Answer(program, arguments);
        Then?.Invoke(line);
        return Task.FromResult(result);
    }
}

public class ServerConnectorTests
{
    private static ServerConnector Connector(ScriptedRunner runner, Func<IReadOnlyList<string>>? mounts = null, string gvfs = "/nowhere",
        Func<string, ConnectionAnswer>? add = null, Func<string, bool>? exists = null) => new()
    {
        Run = runner.Run,
        MountPoints = mounts ?? (() => []),
        GvfsFolder = () => gvfs,
        AddConnection = add ?? (_ => new ConnectionAnswer.Failed("not asked")),
        DirectoryExists = exists ?? Directory.Exists,
        Delay = (_, _) => Task.CompletedTask,
        Patience = TimeSpan.FromSeconds(3),
    };

    [Fact]
    public async Task macOS_gives_the_address_to_the_system_and_shows_the_volume_that_mounts()
    {
        var runner = new ScriptedRunner();
        var volumes = new List<string> { "/", "/Volumes/Data" };
        runner.Then = line =>
        {
            if (line.StartsWith("/usr/bin/open", StringComparison.Ordinal))
            {
                volumes.Add("/Volumes/share");
            }
        };
        var connector = Connector(runner, () => [.. volumes]);
        Assert.Equal("/Volumes/share", await connector.Connect(PlatformKind.MacOS, ServerAddress.Parse("server/share")!, TestContext.Current.CancellationToken));
        Assert.Equal(["/sbin/mount", "/usr/bin/open smb://server/share"], runner.Ran);

        // Mounted already: no new window, the folder at once.
        runner.Ran.Clear();
        runner.Answer = (program, _) => new ProcessResult(0, program == "/sbin/mount" ? "//anna@server/share on /Volumes/share (smbfs, nodev)\n" : "", "");
        Assert.Equal("/Volumes/share", await connector.Connect(PlatformKind.MacOS, ServerAddress.Parse(@"\\server\share")!, TestContext.Current.CancellationToken));
        Assert.Equal(["/sbin/mount"], runner.Ran);

        // The password window cancelled: nothing mounts, nothing to show.
        runner.Answer = (_, _) => new ProcessResult(0, "", "");
        runner.Then = null;
        Assert.Null(await connector.Connect(PlatformKind.MacOS, ServerAddress.Parse("smb://other/share")!, TestContext.Current.CancellationToken));

        runner.Answer = (_, _) => new ProcessResult(1, "", "The application cannot be opened.");
        var error = await Assert.ThrowsAsync<IOException>(() => connector.Connect(PlatformKind.MacOS, ServerAddress.Parse("afp://old")!, TestContext.Current.CancellationToken));
        Assert.Equal("The application cannot be opened.", error.Message);
    }

    [Fact]
    public async Task Linux_mounts_with_gio_or_lets_the_file_manager_ask_for_the_password()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The names of gvfs folders have colons, which Windows refuses.");
        using var run = new Scratch();
        var runner = new ScriptedRunner();
        runner.Then = line =>
        {
            if (line.Contains("gio mount", StringComparison.Ordinal))
            {
                run.Dir("smb-share:server=nas,share=photos");
            }
        };
        var connector = Connector(runner, gvfs: run.Root);
        var folder = await connector.Connect(PlatformKind.Linux, ServerAddress.Parse("smb://nas/photos")!, TestContext.Current.CancellationToken);
        Assert.Equal(Path.Combine(run.Root, "smb-share:server=nas,share=photos"), folder);
        Assert.Equal(["env LC_ALL=C gio mount smb://nas/photos"], runner.Ran);

        // Mounted already, with a folder inside asked for.
        run.Dir("smb-share:server=nas,share=photos/2024");
        runner.Ran.Clear();
        Assert.Equal(Path.Combine(folder!, "2024"), await connector.Connect(PlatformKind.Linux, ServerAddress.Parse(@"\\nas\photos\2024")!, TestContext.Current.CancellationToken));
        Assert.Empty(runner.Ran);

        // A password is wanted: the file manager asks for it and mounts.
        runner.Answer = (program, arguments) => arguments.Contains("mount")
            ? new ProcessResult(2, "Authentication Required\nUser [anna]: Password: \n", "gio: smb://nas/music/: Password dialog cancelled\n")
            : new ProcessResult(0, "", "");
        runner.Then = line =>
        {
            if (line.StartsWith("xdg-open", StringComparison.Ordinal))
            {
                run.Dir("smb-share:server=nas,share=music,user=anna");
            }
        };
        Assert.Equal(Path.Combine(run.Root, "smb-share:server=nas,share=music,user=anna"),
            await connector.Connect(PlatformKind.Linux, ServerAddress.Parse("nas/music")!, TestContext.Current.CancellationToken));
        Assert.Equal("xdg-open smb://nas/music", runner.Ran[^1]);

        // Another error: gio's words, without its prefix.
        runner.Answer = (_, _) => new ProcessResult(2, "", "gio: smb://nobody/x/: Failed to retrieve share list from server: No such file or directory\n");
        var error = await Assert.ThrowsAsync<IOException>(() => connector.Connect(PlatformKind.Linux, ServerAddress.Parse("nobody/x")!, TestContext.Current.CancellationToken));
        Assert.Equal("Failed to retrieve share list from server: No such file or directory", error.Message);

        // Without a share, or not SMB: said so.
        await Assert.ThrowsAsync<IOException>(() => connector.Connect(PlatformKind.Linux, ServerAddress.Parse("smb://nas")!, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<IOException>(() => connector.Connect(PlatformKind.Linux, ServerAddress.Parse("ftp://nas/x")!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Windows_goes_to_the_share_itself_and_lets_Windows_ask_for_the_password()
    {
        var runner = new ScriptedRunner();
        var asked = new List<string>();
        var reachable = new HashSet<string>();
        ConnectionAnswer answer = new ConnectionAnswer.Connected();
        var connector = Connector(runner, add: share =>
        {
            asked.Add(share);
            if (answer is ConnectionAnswer.Connected)
            {
                reachable.Add(@"\\nas\photos\2024");
            }
            return answer;
        }, exists: reachable.Contains);
        Assert.Equal(@"\\nas\photos\2024", await connector.Connect(PlatformKind.Windows, ServerAddress.Parse("smb://nas/photos/2024")!, TestContext.Current.CancellationToken));
        Assert.Equal([@"\\nas\photos"], asked);
        // Reachable already: nothing asked.
        Assert.Equal(@"\\nas\photos\2024", await connector.Connect(PlatformKind.Windows, ServerAddress.Parse(@"\\nas\photos\2024")!, TestContext.Current.CancellationToken));
        Assert.Single(asked);

        answer = new ConnectionAnswer.Cancelled();
        Assert.Null(await connector.Connect(PlatformKind.Windows, ServerAddress.Parse(@"\\nas\music")!, TestContext.Current.CancellationToken));
        answer = new ConnectionAnswer.Failed("The network path was not found.");
        var error = await Assert.ThrowsAsync<IOException>(() => connector.Connect(PlatformKind.Windows, ServerAddress.Parse(@"\\gone\x")!, TestContext.Current.CancellationToken));
        Assert.Equal("The network path was not found.", error.Message);
        Assert.Empty(runner.Ran);
    }

    [Fact]
    public async Task WebDAV_folders_are_mounted_never_opened_in_the_browser()
    {
        var cancel = TestContext.Current.CancellationToken;
        var dav = ServerAddress.Parse("davs://nas.local/Foto 2024")!;

        // macOS: AppleScript's mount volume, the address as an argument.
        var runner = new ScriptedRunner();
        var mounted = false;
        runner.Answer = (program, _) => new ProcessResult(0, program == "/sbin/mount" && mounted
            ? "https://nas.local/Foto%202024/ on /Volumes/Foto 2024 (webdav, nodev, noexec, nosuid, mounted by anna)\n" : "", "");
        runner.Then = line => mounted |= line.StartsWith("/usr/bin/osascript", StringComparison.Ordinal);
        var connector = Connector(runner);
        Assert.Equal("/Volumes/Foto 2024", await connector.Connect(PlatformKind.MacOS, dav, cancel));
        Assert.Equal(["/sbin/mount", "/usr/bin/osascript -e on run argv -e mount volume (item 1 of argv) -e end run https://nas.local/Foto%202024", "/sbin/mount"], runner.Ran);
        runner.Ran.Clear();
        Assert.Equal("/Volumes/Foto 2024", await connector.Connect(PlatformKind.MacOS, dav, cancel));
        Assert.Equal(["/sbin/mount"], runner.Ran);
        mounted = false;
        runner.Then = null;
        runner.Answer = (program, _) => program == "/usr/bin/osascript" ? new ProcessResult(1, "", "0:30: execution error: User canceled. (-128)\n") : new ProcessResult(0, "", "");
        Assert.Null(await connector.Connect(PlatformKind.MacOS, dav, cancel));
        runner.Answer = (program, _) => program == "/usr/bin/osascript" ? new ProcessResult(1, "", "0:30: execution error: The server could not be found. (-5014)\n") : new ProcessResult(0, "", "");
        Assert.Equal("The server could not be found. (-5014)", (await Assert.ThrowsAsync<IOException>(() => connector.Connect(PlatformKind.MacOS, dav, cancel))).Message);

        // Windows: the redirector's path, Windows asking for the login.
        var asked = new List<string>();
        var windows = Connector(new ScriptedRunner(), add: url => { asked.Add(url); return new ConnectionAnswer.Connected(); }, exists: _ => false);
        Assert.Equal(@"\\nas.local@SSL\Foto 2024", await windows.Connect(PlatformKind.Windows, dav, cancel));
        Assert.Equal(["https://nas.local/Foto%202024"], asked);
    }

    [Fact]
    public async Task Linux_mounts_a_WebDAV_folder_with_gio()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The names of gvfs folders have colons, which Windows refuses.");
        using var run = new Scratch();
        var runner = new ScriptedRunner();
        runner.Then = line =>
        {
            if (line.Contains("gio mount", StringComparison.Ordinal))
            {
                run.Dir("dav:host=nas.local,ssl=true,port=5006,prefix=%2Fremote.php%2Fdav");
            }
        };
        var connector = Connector(runner, gvfs: run.Root);
        var folder = await connector.Connect(PlatformKind.Linux, ServerAddress.Parse("https://nas.local:5006/remote.php/dav?x=1")!, TestContext.Current.CancellationToken);
        Assert.Equal(Path.Combine(run.Root, "dav:host=nas.local,ssl=true,port=5006,prefix=%2Fremote.php%2Fdav"), folder);
        Assert.Equal(["env LC_ALL=C gio mount davs://nas.local:5006/remote.php/dav"], runner.Ran);
        // Plain http is another mount.
        runner.Ran.Clear();
        runner.Then = null;
        runner.Answer = (_, _) => new ProcessResult(2, "", "gio: dav://nas.local:5006/remote.php/dav/: Connection refused\n");
        Assert.Equal("Connection refused", (await Assert.ThrowsAsync<IOException>(() =>
            connector.Connect(PlatformKind.Linux, ServerAddress.Parse("webdav://nas.local:5006/remote.php/dav")!, TestContext.Current.CancellationToken))).Message);
    }
}

/// <summary>Bifora's 12x (change attributes): A-08, the command that asks for an administrator's password, and what its end means.</summary>
public class AdministratorTests
{
    [Fact]
    public void macOS_runs_chown_through_osascript_with_everything_quoted()
    {
        var (program, arguments) = Administrator.ChownCommand(PlatformKind.MacOS, ["-h", "0:20", "--", "/tmp/it's \"odd\" \\ name"], "Trifora needs \"this\"")!.Value;
        Assert.Equal("/usr/bin/osascript", program);
        Assert.Equal("-e", arguments[0]);
        Assert.Equal("do shell script \"/usr/sbin/chown -h 0:20 -- '/tmp/it'\\\\''s \\\"odd\\\" \\\\ name'\" with prompt \"Trifora needs \\\"this\\\"\" with administrator privileges",
            arguments[1]);
    }

    [Fact]
    public void Linux_runs_chown_through_pkexec_and_Windows_offers_no_owner()
    {
        var (program, arguments) = Administrator.ChownCommand(PlatformKind.Linux, ["-R", "-P", "0", "--", "/tmp/a b"], "ignored")!.Value;
        Assert.Equal("pkexec", program);
        Assert.EndsWith("/chown", arguments[0], StringComparison.Ordinal);
        Assert.Equal(["-R", "-P", "0", "--", "/tmp/a b"], arguments.Skip(1));
        Assert.Null(Administrator.ChownCommand(PlatformKind.Windows, ["0", "--", "x"], ""));
    }

    [Fact]
    public void Tells_a_cancelled_password_from_a_failure()
    {
        Assert.IsType<AdministratorOutcome.Done>(Administrator.Outcome(PlatformKind.MacOS, new ProcessResult(0, "", "")));
        Assert.IsType<AdministratorOutcome.Cancelled>(Administrator.Outcome(PlatformKind.MacOS, new ProcessResult(1, "", "0:120: execution error: User canceled. (-128)\n")));
        Assert.Equal("chown: /x: Operation not permitted (1)",
            Assert.IsType<AdministratorOutcome.Failed>(Administrator.Outcome(PlatformKind.MacOS, new ProcessResult(1, "", "0:42: execution error: chown: /x: Operation not permitted (1)\n"))).Message);
        Assert.IsType<AdministratorOutcome.Cancelled>(Administrator.Outcome(PlatformKind.Linux, new ProcessResult(126, "", "Error executing command as another user: Request dismissed\n")));
        Assert.IsType<AdministratorOutcome.Failed>(Administrator.Outcome(PlatformKind.Linux, new ProcessResult(127, "", "")));
    }
}
