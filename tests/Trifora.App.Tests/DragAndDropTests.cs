using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>Bifora's G-01 – G-03 and G-06: what a drop does, and where it is refused.</summary>
public class DragAndDropTests
{
    [AvaloniaFact]
    public async Task A_drop_copies_into_the_folder_shown_or_into_a_folder_row_and_moves_when_asked()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/a.txt", "a");
            b.File("left/b.txt", "b");
            b.Dir("right/inside");
        });
        var target = Workspace.DropDirectory(bench.Right, null)!;
        await bench.Workspace.DropFiles([bench.PathOf("left/a.txt")], target, move: false);
        Assert.True(File.Exists(bench.PathOf("right/a.txt")));
        Assert.True(File.Exists(bench.PathOf("left/a.txt")));

        var row = bench.Right.Items.Single(i => i.Name == "inside");
        await bench.Workspace.DropFiles([bench.PathOf("left/b.txt")], Workspace.DropDirectory(bench.Right, row)!, move: true);
        Assert.True(File.Exists(bench.PathOf("right/inside/b.txt")));
        Assert.False(File.Exists(bench.PathOf("left/b.txt")));
    }

    [AvaloniaFact]
    public void Drops_that_make_no_sense_are_refused()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/a.txt");
            b.Dir("left/folder");
            ArchiveJob.Create(b.PathOf("right/x.zip"), b.PathOf("left"), ["a.txt"]).Run();
        });
        // A file into the folder it is already in, a folder into itself.
        Assert.Empty(Workspace.DroppableSources([bench.PathOf("left/a.txt")], bench.PathOf("left")));
        Assert.Empty(Workspace.DroppableSources([bench.PathOf("left/folder")], bench.PathOf("left/folder")));
        Assert.Single(Workspace.DroppableSources([bench.PathOf("left/a.txt")], bench.PathOf("left/folder")));
        // Into a zip, which Trifora can write again;
        // out of an archive into that same archive, no.
        bench.Right.Navigate(bench.PathOf("right/x.zip"));
        Assert.Equal(bench.PathOf("right/x.zip"), Workspace.DropDirectory(bench.Right, null));
        Assert.Empty(Workspace.DroppableSources([bench.PathOf("right/x.zip/a.txt")], bench.PathOf("right/x.zip")));
        // Into a results list: nowhere to go.
        bench.Left.ShowResults(bench.PathOf("left"), [bench.PathOf("left/a.txt")]);
        Assert.Null(Workspace.DropDirectory(bench.Left, null));
    }
}
