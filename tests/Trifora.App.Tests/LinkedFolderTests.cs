using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>Bifora's 2 N-18: a link to a folder opens under its own path.</summary>
public class LinkedFolderTests
{
    private static Bench Linked() => new(b =>
    {
        b.File("elsewhere/real/a.txt");
        b.File("elsewhere/real/sub/b.txt");
        b.File("left/aaa.txt");
        Link(b, "left/link", "../elsewhere/real");
        Link(b, "left/zchain", "link");
    });

    private static void Link(Bench bench, string relative, string target)
    {
        try
        {
            // Windows does not follow a link whose target is written with "/".
            Directory.CreateSymbolicLink(bench.PathOf(relative), target.Replace('/', Path.DirectorySeparatorChar));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Symlinks are not available here: " + e.Message);
        }
    }

    private static async Task Enter(Bench bench, string name)
    {
        bench.Left.SetCursor(name);
        await bench.Workspace.Execute(CommandId.Open);
    }

    [AvaloniaFact]
    public async Task N18_Return_enters_a_link_and_Backspace_goes_back_to_it()
    {
        using var bench = Linked();
        foreach (var name in new[] { "link", "zchain" })
        {
            await Enter(bench, name);
            Assert.Equal(bench.PathOf("left/" + name), bench.Left.Directory);
            Assert.Equal(["..", "sub", "a.txt"], Bench.Names(bench.Left));
            Assert.Equal(name, bench.Workspace.TabTitle(bench.Left, bench.Left.Tab));
            await Enter(bench, "sub");
            Assert.Equal(bench.PathOf($"left/{name}/sub"), bench.Left.Directory);
            bench.Left.GoUp();
            Assert.Equal("sub", bench.Left.CursorItem?.Name);
            bench.Left.GoUp();
            Assert.Equal(bench.PathOf("left"), bench.Left.Directory);
            Assert.Equal(name, bench.Left.CursorItem?.Name);
        }
        Assert.Empty(bench.Dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task N18_the_folder_of_a_link_follows_changes_and_takes_files()
    {
        using var bench = Linked();
        await Enter(bench, "link");
        // The watch starts in the background.
        await Task.Delay(500);
        bench.File("elsewhere/real/made.txt");
        await Bench.WaitFor(() => Bench.Names(bench.Left).Contains("made.txt"));

        bench.Dialogs.Texts.Enqueue("new");
        await bench.Workspace.Execute(CommandId.NewFolder);
        Assert.True(Directory.Exists(bench.PathOf("elsewhere/real/new")));

        bench.Left.SetCursor("a.txt");
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory + Path.DirectorySeparatorChar);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.True(File.Exists(bench.PathOf("right/a.txt")));

        bench.File("right/back.txt");
        bench.Right.Refresh();
        bench.Workspace.SetActive(Side.Right);
        bench.Right.SetCursor("back.txt");
        bench.Dialogs.Texts.Enqueue(bench.Left.Directory + Path.DirectorySeparatorChar);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.True(File.Exists(bench.PathOf("elsewhere/real/back.txt")));
        Assert.Empty(bench.Dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task N18_a_link_to_a_folder_among_results_is_entered()
    {
        using var bench = Linked();
        bench.Left.ShowResults(bench.PathOf("left"), [bench.PathOf("left/link")]);
        Assert.True(bench.Left.Items.Single(i => !i.IsParentEntry).IsNavigable);
        await Enter(bench, bench.Left.Items.Single(i => !i.IsParentEntry).Name);
        Assert.Equal(bench.PathOf("left/link"), bench.Left.Directory);
    }
}
