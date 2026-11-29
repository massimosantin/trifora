using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>Bifora's S-10 – S-13: the results of a search as the list of a panel.</summary>
public class ResultsPanelTests
{
    private static Bench Make() => new(b =>
    {
        b.File("left/Docs/a.txt", "a");
        b.File("left/Docs/sub/b.txt", "b");
        b.File("left/other.md", "m");
    });

    private static void ShowFound(Bench bench)
    {
        var found = new List<FileItem>();
        var search = new FileSearch(new SearchCriteria(bench.PathOf("left")) { Name = "*.txt" }) { OnMatches = found.AddRange };
        search.Run();
        bench.Left.ShowResults(bench.PathOf("left"), found.Select(f => f.Path));
    }

    [AvaloniaFact]
    public void Results_show_their_folder_and_parent_goes_back()
    {
        using var bench = Make();
        ShowFound(bench);
        var panel = bench.Left;
        Assert.True(panel.InResults);
        Assert.Equal("..", panel.Items[0].Name);
        Assert.Equal([Path.Combine("Docs", "a.txt"), Path.Combine("Docs", "sub", "b.txt")], panel.Items.Skip(1).Select(i => i.Name).Order(StringComparer.Ordinal));
        Assert.Equal(Commands_Title(panel), panel.Tab.Title);

        panel.GoUp();
        Assert.False(panel.InResults);
        Assert.Equal(bench.PathOf("left"), panel.Directory);
        Assert.Contains("other.md", Bench.Names(panel));
    }

    private static string Commands_Title(FilePanel panel) => Texts.L("Risultati");

    [AvaloniaFact]
    public async Task Marked_results_are_copied_as_the_real_files()
    {
        using var bench = Make();
        ShowFound(bench);
        bench.Left.MarkAll(true);
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory + Path.DirectorySeparatorChar);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Equal("a", File.ReadAllText(bench.PathOf("right/a.txt")));
        Assert.Equal("b", File.ReadAllText(bench.PathOf("right/b.txt")));
    }

    [AvaloniaFact]
    public async Task Renaming_keeps_the_file_in_the_list_and_in_its_folder()
    {
        using var bench = Make();
        ShowFound(bench);
        bench.Left.SetCursor(Path.Combine("Docs", "sub", "b.txt"));
        bench.Dialogs.Texts.Enqueue("renamed.txt");
        await bench.Workspace.Execute(CommandId.Rename);
        Assert.True(File.Exists(bench.PathOf("left/Docs/sub/renamed.txt")));
        Assert.True(bench.Left.InResults);
        Assert.Equal(Path.Combine("Docs", "sub", "renamed.txt"), bench.Left.CursorItem?.Name);
    }

    [AvaloniaFact]
    public async Task Packing_results_keeps_their_folders()
    {
        using var bench = Make();
        ShowFound(bench);
        bench.Left.MarkAll(true);
        bench.Dialogs.Texts.Enqueue(bench.PathOf("right/found.zip"));
        await bench.Workspace.Execute(CommandId.Pack);
        Assert.Contains("Docs/sub/b.txt", Archive.List(bench.PathOf("right/found.zip")).Entries.Select(e => e.Path));
    }

    [AvaloniaFact]
    public async Task Deleted_results_leave_the_list()
    {
        using var bench = Make();
        ShowFound(bench);
        bench.Left.SetCursor(Path.Combine("Docs", "a.txt"));
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Delete);
        Assert.False(File.Exists(bench.PathOf("left/Docs/a.txt")));
        Assert.Equal(["..", Path.Combine("Docs", "sub", "b.txt")], Bench.Names(bench.Left));
    }
}
