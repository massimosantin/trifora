using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>Section 10 of Bifora's test plan, on the workspace.</summary>
public class ArchiveWorkspaceTests
{
    private static Bench WithArchive(string name = "sample.zip", string? password = null) => new(b =>
    {
        b.File("make/top.txt", "top");
        b.File("make/Docs/inner.txt", "inner");
        ArchiveJob.Create(b.PathOf("left/" + name), b.PathOf("make"), ["top.txt", "Docs"], password).Run();
    });

    [AvaloniaFact]
    public async Task Return_enters_an_archive_and_backspace_leaves_it()
    {
        using var bench = WithArchive();
        var panel = bench.Left;
        panel.SetCursor("sample.zip");
        await bench.Workspace.Open(panel.CursorItem!);
        Assert.True(panel.InArchive);
        Assert.Equal(bench.PathOf("left/sample.zip"), panel.Directory);
        Assert.Equal(["..", "Docs", "top.txt"], Bench.Names(panel));

        await bench.Workspace.Open(panel.Items.Single(i => i.Name == "Docs"));
        Assert.Equal(Path.Combine(bench.PathOf("left/sample.zip"), "Docs"), panel.Directory);
        Assert.Equal(["..", "inner.txt"], Bench.Names(panel));
        panel.GoUp();
        panel.GoUp();
        Assert.False(panel.InArchive);
        Assert.Equal(bench.PathOf("left"), panel.Directory);
        Assert.Equal("sample.zip", panel.CursorItem?.Name);
    }

    [AvaloniaFact]
    public async Task F5_extracts_to_the_other_panel_with_the_usual_questions()
    {
        using var bench = WithArchive();
        bench.File("right/top.txt", "old");
        bench.Left.Navigate(bench.PathOf("left/sample.zip"));
        bench.Left.MarkAll(true);
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory + Path.DirectorySeparatorChar);
        bench.Dialogs.Conflicts.Enqueue(FileOperation.ConflictChoice.Overwrite);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Contains("conflict:top.txt", bench.Dialogs.Asked);
        Assert.Equal("top", File.ReadAllText(bench.PathOf("right/top.txt")));
        Assert.Equal("inner", File.ReadAllText(bench.PathOf("right/Docs/inner.txt")));
        // The staging folder is gone.
        Assert.DoesNotContain(Directory.EnumerateDirectories(bench.Root), d => Path.GetFileName(d).StartsWith(".trifora-", StringComparison.Ordinal));
        Assert.Empty(bench.Left.Marked);
    }

    [AvaloniaFact]
    public async Task Archives_are_read_only()
    {
        using var bench = WithArchive();
        bench.Left.Navigate(bench.PathOf("left/sample.zip"));
        foreach (var id in new[] { CommandId.Move, CommandId.Rename, CommandId.NewFolder, CommandId.Trash, CommandId.Delete, CommandId.Edit, CommandId.PasteFiles, CommandId.Pack })
        {
            Assert.False(bench.Workspace.CanExecute(id), id.ToString());
        }
        await bench.Workspace.Execute(CommandId.NewFolder);
        Assert.Equal(1, bench.Dialogs.Beeps);

        // Copying into an archive shown in the other panel is refused too.
        await bench.Workspace.Execute(CommandId.SwitchPanel);
        bench.File("right/new.txt");
        bench.Right.Refresh();
        bench.Right.SetCursor("new.txt");
        bench.Dialogs.Texts.Enqueue(bench.Left.Directory + Path.DirectorySeparatorChar);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Single(bench.Dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task Alt_F5_packs_and_asks_before_replacing()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/a.txt", "a");
            b.File("left/sub/b.txt", "b");
        });
        bench.Left.MarkAll(true);
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory + Path.DirectorySeparatorChar + "out.tar.gz");
        await bench.Workspace.Execute(CommandId.Pack);
        var archive = bench.PathOf("right/out.tar.gz");
        Assert.Equal(["a.txt", "sub", "sub/b.txt"], Archive.List(archive).Entries.Select(e => e.Path).Order(StringComparer.Ordinal));
        Assert.Empty(bench.Left.Marked);

        bench.Left.SetCursor("a.txt");
        bench.Dialogs.Texts.Enqueue(archive);
        bench.Dialogs.Confirmations.Enqueue(false);
        await bench.Workspace.Execute(CommandId.Pack);
        Assert.Contains(bench.Dialogs.Asked, a => a.Contains("out.tar.gz", StringComparison.Ordinal) && !a.Contains('|', StringComparison.Ordinal));
        Assert.Equal(3, Archive.List(archive).Entries.Count);

        bench.Dialogs.Texts.Enqueue(bench.PathOf("right/x.rar"));
        await bench.Workspace.Execute(CommandId.Pack);
        Assert.Single(bench.Dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task A_protected_zip_asks_for_its_password_again_when_wrong_and_remembers_it()
    {
        using var bench = WithArchive("locked.zip", "sesamo");
        bench.Left.SetCursor("locked.zip");
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory);
        bench.Dialogs.Passwords.Enqueue("wrong");
        bench.Dialogs.Passwords.Enqueue("sesamo");
        await bench.Workspace.Execute(CommandId.Unpack);
        Assert.Equal(2, bench.Dialogs.Asked.Count(a => a.StartsWith("password:", StringComparison.Ordinal)));
        Assert.Equal("top", File.ReadAllText(bench.PathOf("right/top.txt")));

        // Remembered: inside the archive, F5 asks nothing more.
        bench.Left.Navigate(bench.PathOf("left/locked.zip/Docs"));
        bench.Left.SetCursor("inner.txt");
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory + Path.DirectorySeparatorChar);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Equal(2, bench.Dialogs.Asked.Count(a => a.StartsWith("password:", StringComparison.Ordinal)));
        Assert.Equal("inner", File.ReadAllText(bench.PathOf("right/inner.txt")));
    }

    [AvaloniaFact]
    public async Task Cancelling_the_password_extracts_nothing()
    {
        using var bench = WithArchive("locked.zip", "sesamo");
        bench.Left.SetCursor("locked.zip");
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory);
        bench.Dialogs.Passwords.Enqueue(null);
        await bench.Workspace.Execute(CommandId.Unpack);
        Assert.Empty(Directory.EnumerateFileSystemEntries(bench.PathOf("right")));
    }

    [AvaloniaFact]
    public async Task Pack_with_password_makes_an_AES_zip()
    {
        using var bench = new Bench(b => b.File("left/secret.txt", "the key is 42"));
        bench.Left.SetCursor("secret.txt");
        bench.Dialogs.Texts.Enqueue(bench.PathOf("right/s.zip"));
        bench.Dialogs.Passwords.Enqueue("sesamo");
        await bench.Workspace.Execute(CommandId.PackWithPassword);
        var archive = bench.PathOf("right/s.zip");
        Assert.True(File.Exists(archive));
        Assert.DoesNotContain("the key is 42", File.ReadAllText(archive), StringComparison.Ordinal);
        var outside = bench.Dir("check");
        ArchiveJob.Extract(archive, null, outside, "sesamo").Run();
        Assert.Equal("the key is 42", File.ReadAllText(Path.Combine(outside, "secret.txt")));

        // Only a zip can have a password.
        bench.Dialogs.Texts.Enqueue(bench.PathOf("right/s.tar.gz"));
        await bench.Workspace.Execute(CommandId.PackWithPassword);
        Assert.Single(bench.Dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task Ctrl_Page_Down_enters_a_zip_by_its_content_and_beeps_on_other_files()
    {
        using var bench = new Bench(b =>
        {
            b.File("make/word/document.xml", "<w/>");
            ArchiveJob.Create(b.PathOf("make.zip"), b.PathOf("make"), ["word"]).Run();
            File.Move(b.PathOf("make.zip"), b.PathOf("left/letter.docx"));
            b.File("left/plain.txt");
        });
        bench.Left.SetCursor("letter.docx");
        await bench.Workspace.Execute(CommandId.EnterArchive);
        Assert.True(bench.Left.InArchive);
        Assert.Contains("word", Bench.Names(bench.Left));
        bench.Left.GoUp();
        bench.Left.SetCursor("plain.txt");
        await bench.Workspace.Execute(CommandId.EnterArchive);
        Assert.Equal(1, bench.Dialogs.Beeps);
    }

    [AvaloniaFact]
    public void A_tab_inside_an_archive_comes_back_inside_it()
    {
        using var bench = WithArchive();
        bench.Left.Navigate(bench.PathOf("left/sample.zip/Docs"));
        var saved = bench.Left.Save();
        var reopened = new FilePanel(Side.Left, saved.Tabs.Select(t => new PanelTab(t.Path)), saved.Selected, a => a());
        reopened.ShowSelectedTab();
        Assert.True(reopened.InArchive);
        Assert.Equal(["..", "inner.txt"], Bench.Names(reopened));
        reopened.Dispose();
    }

    [AvaloniaFact]
    public async Task A_damaged_archive_says_so_and_the_panel_stays()
    {
        using var bench = new Bench(b => b.File("left/fake.zip", "not a zip"));
        bench.Left.SetCursor("fake.zip");
        await bench.Workspace.Open(bench.Left.CursorItem!);
        Assert.Single(bench.Dialogs.Errors);
        Assert.Equal(bench.PathOf("left"), bench.Left.Directory);
    }
}
