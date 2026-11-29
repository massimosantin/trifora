using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>Bifora's D-01 – D-06, with its setup (without git: Trifora does not look for files Git keeps).</summary>
public class DiskSpaceTests
{
    private static Bench Make() => new(b =>
    {
        b.File("left/web/package.json", "{}");
        b.File("left/web/node_modules/lib/index.js", new string('n', 40_000));
        b.File("left/tool/Package.swift", "// swift");
        b.File("left/tool/.build/debug/tool", new string('t', 20_000));
        b.File("left/notes/target/out.txt", "not a build folder");
        b.File("left/repo/Cargo.toml", "[package]");
        b.File("left/repo/target/debug/repo", new string('r', 8_000));
        b.File("left/other/large.bin", new string('x', 400_000));
    });

    private static void Delete(string path) => FileOperation.DeleteItem(path);

    [AvaloniaFact]
    public async Task D01_calculate_folder_sizes_measures_every_folder()
    {
        using var bench = Make();
        bench.Left.SortBy(SortKey.Size);
        await bench.Workspace.Execute(CommandId.CalculateFolderSizes);
        await Bench.WaitFor(() => bench.Left.Tab.FolderSizes.Count == 5);
        Assert.True(bench.Left.Tab.FolderSizes["other"] >= 400_000);
    }

    [AvaloniaFact]
    public async Task D02_D03_what_takes_space_largest_first_into_folders_and_back()
    {
        using var bench = Make();
        await bench.Workspace.Execute(CommandId.DiskUsage);
        var session = bench.Workspace.DiskUsageSession!;
        await Bench.WaitFor(() => session.Ready.IsCompleted);
        Assert.Equal(bench.PathOf("left"), session.Root);
        Assert.Equal("other", session.Entries[0].Name);
        Assert.Equal(session.Entries.OrderByDescending(e => e.Size).Select(e => e.Size), session.Entries.Select(e => e.Size));
        Assert.All(session.Entries, e => Assert.InRange(session.Share(e), 0, 1));
        Assert.True(session.Tree!.Folders >= 10);
        Assert.False(session.CanGoUp);

        session.Selected = session.Entries.ToList().FindIndex(e => e.Name == "web");
        session.Open();
        Assert.Equal(bench.PathOf("left/web"), session.Folder);
        Assert.Equal(["node_modules", "package.json"], session.Entries.Select(e => e.Name));
        Assert.True(session.GoUp());
        Assert.Equal(bench.PathOf("left"), session.Folder);
        Assert.Equal("web", session.Entries[session.Selected].Name);
        Assert.False(session.GoUp());
    }

    [AvaloniaFact]
    public async Task D04_move_to_trash_shrinks_the_sizes_and_show_in_panel_goes_there()
    {
        using var bench = Make();
        await bench.Workspace.Execute(CommandId.DiskUsage);
        var session = bench.Workspace.DiskUsageSession!;
        session.MoveToTrash = Delete;
        await Bench.WaitFor(() => session.Ready.IsCompleted);
        var total = session.Tree!.Total;
        session.Selected = 0;
        var other = session.Entries[0];
        bench.Dialogs.Confirmations.Enqueue(true);
        Assert.True(await session.Trash());
        Assert.False(Directory.Exists(bench.PathOf("left/other")));
        Assert.DoesNotContain(session.Entries, e => e.Name == "other");
        Assert.Equal(total - other.Size, session.Tree.Total);
        Assert.Equal(0, session.Selected);

        // Not confirmed: nothing goes.
        bench.Dialogs.Confirmations.Enqueue(false);
        Assert.False(await session.Trash());
        Assert.Equal(4, session.Entries.Count);

        bench.Left.Navigate(bench.PathOf("right"));
        session.Show(bench.PathOf("left/tool"));
        session.Selected = session.Entries.ToList().FindIndex(e => e.Name == "Package.swift");
        session.Reveal();
        Assert.Equal(bench.PathOf("left/tool"), bench.Left.Directory);
        Assert.Equal("Package.swift", bench.Left.CursorItem?.Name);
    }

    [AvaloniaFact]
    public async Task D05_D06_build_folders_ticked_largest_first_and_only_the_ticked_ones_go()
    {
        using var bench = Make();
        await bench.Workspace.Execute(CommandId.CleanUpBuildFolders);
        var session = bench.Workspace.CleanupSession!;
        session.MoveToTrash = Delete;
        await Bench.WaitFor(() => session.Ready.IsCompleted);
        Assert.Equal(["node_modules", ".build", "target"], session.Rows.Select(r => Path.GetFileName(r.Folder.Path)));
        Assert.Equal(["Node.js", "Swift Package Manager", "Cargo"], session.Rows.Select(r => r.Folder.Tool));
        Assert.Equal(["web", "tool", "repo"], session.Rows.Select(session.ProjectName));
        Assert.All(session.Rows, r => Assert.True(r.Chosen && r.Size > 0 && r.Modified is not null));
        Assert.DoesNotContain(session.Rows, r => r.Folder.Path.Contains("notes", StringComparison.Ordinal));
        Assert.True(session.CanTrash);

        session.Rows[1].Chosen = false;
        session.Rows[2].Chosen = false;
        Assert.Single(session.ChosenRows);
        bench.Dialogs.Confirmations.Enqueue(true);
        Assert.True(await session.Trash());
        Assert.False(Directory.Exists(bench.PathOf("left/web/node_modules")));
        Assert.True(Directory.Exists(bench.PathOf("left/tool/.build")));
        Assert.True(Directory.Exists(bench.PathOf("left/repo/target")));
        Assert.Equal(2, session.Rows.Count);
        Assert.False(session.CanTrash);
    }

    [AvaloniaFact]
    public async Task No_build_folders_says_so()
    {
        using var bench = new Bench(b => b.File("left/a.txt"));
        await bench.Workspace.Execute(CommandId.CleanUpBuildFolders);
        var session = bench.Workspace.CleanupSession!;
        await Bench.WaitFor(() => session.Ready.IsCompleted);
        Assert.Empty(session.Rows);
        Assert.Equal(Texts.L("Nessuna cartella di build."), session.Status);
    }
}
