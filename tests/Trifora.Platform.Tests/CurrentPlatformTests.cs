using Trifora.Core;

namespace Trifora.Platform.Tests;

public class CurrentPlatformTests
{
    [Fact]
    public void Detects_the_running_system()
    {
        var expected =
            OperatingSystem.IsWindows() ? PlatformKind.Windows :
            OperatingSystem.IsMacOS() ? PlatformKind.MacOS :
            PlatformKind.Linux;

        Assert.Equal(expected, CurrentPlatform.Instance.Kind);
    }

    [Fact]
    public void Shell_exists()
    {
        var shell = CurrentPlatform.Instance.Shell;
        Assert.True(File.Exists(shell.Executable), $"Shell not found: {shell.Executable}");
    }

    [Fact]
    public void Lists_the_disk_of_the_home_folder_and_the_favourites()
    {
        var volumes = CurrentPlatform.Instance.Volumes();
        Assert.NotEmpty(volumes);
        Assert.Contains(volumes, v => Paths.IsInside(Paths.Home, v.Path));
        Assert.All(volumes, v => Assert.False(string.IsNullOrWhiteSpace(v.Title)));

        var favourites = CurrentPlatform.Instance.Favourites();
        Assert.Equal(Paths.Home, favourites[0].Path);
    }
}

public class TrashTests
{
    [Fact]
    public void Moves_a_file_and_a_folder_to_the_trash()
    {
        // CI machines may have no usable trash (no Finder session, no desktop).
        Assert.SkipUnless(Environment.GetEnvironmentVariable("TRIFORA_TEST_TRASH") == "1" || OperatingSystem.IsLinux(),
            "Set TRIFORA_TEST_TRASH=1 to try the real trash of this system.");
        var folder = Directory.CreateTempSubdirectory("TriforaTrash-").FullName;
        // Linux: a trash of its own, so the test does not fill the user's.
        var homeTrash = Path.Combine(folder, "Trash");
        try
        {
            var file = Path.Combine(folder, "to trash.txt");
            File.WriteAllText(file, "x");
            var sub = Directory.CreateDirectory(Path.Combine(folder, "sub folder")).FullName;
            File.WriteAllText(Path.Combine(sub, "inner.txt"), "y");

            if (OperatingSystem.IsLinux())
            {
                Linux.FreedesktopTrash.MoveToTrash(file, homeTrash);
                Linux.FreedesktopTrash.MoveToTrash(sub, homeTrash);
                Assert.True(File.Exists(Path.Combine(homeTrash, "files", "to trash.txt")));
                Assert.True(Directory.Exists(Path.Combine(homeTrash, "files", "sub folder")));
                var info = File.ReadAllText(Path.Combine(homeTrash, "info", "to trash.txt.trashinfo"));
                Assert.Contains("Path=" + Linux.FreedesktopTrash.Encode(Paths.Standardize(file)), info, StringComparison.Ordinal);
                Assert.Contains("DeletionDate=", info, StringComparison.Ordinal);

                // The same name again gets a new one.
                File.WriteAllText(file, "again");
                Linux.FreedesktopTrash.MoveToTrash(file, homeTrash);
                Assert.True(File.Exists(Path.Combine(homeTrash, "files", "to trash.2.txt")));
            }
            else
            {
                CurrentPlatform.Instance.MoveToTrash(file);
                CurrentPlatform.Instance.MoveToTrash(sub);
            }
            Assert.False(File.Exists(file));
            Assert.False(Directory.Exists(sub));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Encodes_paths_for_the_trash_info()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        if (!OperatingSystem.IsLinux())
        {
            return;
        }
        Assert.Equal("/home/a/My%20File%25.txt", Linux.FreedesktopTrash.Encode("/home/a/My File%.txt"));
        Assert.Equal("/tmp/per%C3%B2", Linux.FreedesktopTrash.Encode("/tmp/però"));
    }
}
