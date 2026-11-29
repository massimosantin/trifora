namespace Trifora.Core.Tests;

/// <summary>Ported from Bifora's <c>DiskUsageTests.swift</c>.</summary>
public class DiskUsageTests
{
    [Fact]
    public void Measures_every_folder_once()
    {
        using var box = new Sandbox();
        box.File("a/big.bin", new string('x', 100_000));
        box.File("a/b/small.txt", "s");
        box.File("c.txt", new string('y', 20_000));
        var tree = DiskUsage.Scan(box.Root);
        var a = tree.Sizes[box.PathOf("a")];
        var b = tree.Sizes[box.PathOf("a/b")];
        Assert.True(a > b && b > 0);
        Assert.True(a >= 100_000);
        Assert.True(tree.Total > a);
        Assert.Equal(3, tree.Folders);

        // A level at a time, largest first, the folders measured by the tree.
        var entries = DiskUsage.Entries(box.Root, tree);
        Assert.Equal(["a", "c.txt"], entries.Select(e => e.Name));
        Assert.Equal(a, entries[0].Size);
        Assert.True(entries[0].IsDirectory);
        Assert.Equal(a, DiskUsage.SizeOf(box.PathOf("a")));

        // What goes to the Trash comes off the folders that held it.
        var after = tree.Clone();
        after.Remove(box.PathOf("a/b"), b);
        Assert.False(after.Sizes.ContainsKey(box.PathOf("a/b")));
        Assert.Equal(a - b, after.Sizes[box.PathOf("a")]);
        Assert.Equal(tree.Total - b, after.Total);
        Assert.Equal(b, tree.Sizes[box.PathOf("a/b")]);
    }

    [Fact]
    public void Finds_build_folders_by_their_projects()
    {
        using var box = new Sandbox();
        box.File("web/package.json", "{}");
        box.File("web/node_modules/left-pad/package.json", "{}");
        box.File("web/node_modules/left-pad/node_modules/x/i.js", "");
        box.File("web/.next/cache/a", "");
        box.File("tool/Package.swift", "");
        box.File("tool/.build/debug/tool", "");
        box.File("rust/Cargo.toml", "");
        box.File("rust/target/debug/r", "");
        box.File("app/App.csproj", "");
        box.File("app/bin/Debug/a.dll", "");
        box.File("app/obj/project.assets.json", "");
        box.File("py/main.py", "");
        box.File("py/__pycache__/main.pyc", "");
        box.File("py/.venv/pyvenv.cfg", "");
        // Without the file of their project they are left alone.
        box.File("notes/target/keep.txt", "");
        box.File("notes/bin/script.sh", "");
        box.File("notes/build/report.pdf", "");
        box.File("notes/venv/readme.txt", "");
        box.File("repo/.git/objects/x", "");

        var found = BuildFolders.Find(box.Root);
        var relative = found.ToDictionary(f => Path.GetRelativePath(box.Root, f.Path).Replace('\\', '/'), f => f.Tool);
        Assert.Equal(new Dictionary<string, string>
        {
            ["web/node_modules"] = "Node.js", ["web/.next"] = "Next.js", ["tool/.build"] = "Swift Package Manager",
            ["rust/target"] = "Cargo", ["app/bin"] = ".NET", ["app/obj"] = ".NET", ["py/__pycache__"] = "Python", ["py/.venv"] = "Python",
        }, relative);
        Assert.Equal("rust", Path.GetFileName(found.First(f => f.Tool == "Cargo").Project));

        // A build folder chosen directly counts too.
        Assert.Equal(["Cargo"], BuildFolders.Find(box.PathOf("rust/target")).Select(f => f.Tool));
        box.File("home/Library/Developer/Xcode/DerivedData/Bifora-dkqfxzbwgcbrkhgqpgnmcvqzgsgy/Build/x", "");
        box.File("home/Library/Developer/Xcode/DerivedData/ModuleCache.noindex/y", "");
        box.File("home/Library/Developer/Xcode/DerivedData/.DS_Store", "");
        Assert.Equal(["Bifora-dkqfxzbwgcbrkhgqpgnmcvqzgsgy", "ModuleCache.noindex"],
            BuildFolders.XcodeDerivedData(box.PathOf("home")).Select(f => Path.GetFileName(f.Path)));
        Assert.Empty(BuildFolders.XcodeDerivedData(box.PathOf("nobody")));
        Assert.Equal("Bifora", BuildFolders.DerivedDataProject("Bifora-dkqfxzbwgcbrkhgqpgnmcvqzgsgy"));
        Assert.Equal("ModuleCache.noindex", BuildFolders.DerivedDataProject("ModuleCache.noindex"));

        // Bifora's last check, that a folder git keeps files in is not made
        // only by a tool (BuildFolders.holdsTrackedFiles), needs Git: wave 3.
    }
}
