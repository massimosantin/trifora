using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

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
    public async Task Inside_an_archive_only_what_changes_its_files_is_possible()
    {
        using var bench = WithArchive();
        bench.Left.Navigate(bench.PathOf("left/sample.zip"));
        foreach (var id in new[] { CommandId.Move, CommandId.Trash, CommandId.Delete, CommandId.PasteFiles })
        {
            Assert.True(bench.Workspace.CanExecute(id), id.ToString());
        }
        // Renaming, new folders and files, editing and packing are not.
        foreach (var id in new[] { CommandId.Rename, CommandId.NewFolder, CommandId.NewFile, CommandId.Edit, CommandId.Pack })
        {
            Assert.False(bench.Workspace.CanExecute(id), id.ToString());
        }
        await bench.Workspace.Execute(CommandId.NewFolder);
        Assert.Equal(1, bench.Dialogs.Beeps);
    }

    [AvaloniaFact]
    public async Task A07_F5_adds_files_to_an_archive_in_the_other_panel_and_asks_before_replacing()
    {
        using var bench = WithArchive("box.zip");
        bench.File("right/new.txt", "new");
        bench.File("right/Folder/deep.txt", "deep");
        bench.File("right/top.txt", "newer top");
        bench.Left.Navigate(bench.PathOf("left/box.zip"));
        await bench.Workspace.Execute(CommandId.SwitchPanel);
        bench.Right.Refresh();
        bench.Right.SetMarks(["new.txt", "Folder"]);

        // The archive in the other panel is what is proposed.
        bench.Dialogs.Texts.Enqueue(bench.Left.Directory + Path.DirectorySeparatorChar);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Contains(bench.Dialogs.Asked, a => a.EndsWith("|" + bench.PathOf("left/box.zip") + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        Assert.Empty(bench.Dialogs.Errors);
        Assert.Equal(["..", "Docs", "Folder", "new.txt", "top.txt"], Bench.Names(bench.Left));
        Assert.True(File.Exists(bench.PathOf("right/new.txt")));

        // The second time it asks before replacing, and the file is there once.
        bench.Right.SetCursor("top.txt");
        bench.Dialogs.Texts.Enqueue(bench.Left.Directory + Path.DirectorySeparatorChar);
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Contains("«top.txt» è già nell'archivio", bench.Dialogs.Asked);
        var files = Archive.List(bench.PathOf("left/box.zip")).Entries.Where(e => !e.IsDirectory).Select(e => e.Path).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["Docs/inner.txt", "Folder/deep.txt", "new.txt", "top.txt"], files);
        Assert.Equal("newer top", ReadMember(bench, "left/box.zip", "top.txt"));
    }

    [AvaloniaFact]
    public async Task A07_F6_and_paste_into_an_archive()
    {
        using var bench = WithArchive("box.tar.gz");
        bench.File("right/moved.txt", "m");
        bench.File("clip/pasted.txt", "p");
        bench.Right.Refresh();
        bench.Left.Navigate(bench.PathOf("left/box.tar.gz/Docs"));
        await bench.Workspace.Execute(CommandId.SwitchPanel);
        bench.Right.SetCursor("moved.txt");
        bench.Dialogs.Texts.Enqueue(bench.Left.Directory + Path.DirectorySeparatorChar);
        await bench.Workspace.Execute(CommandId.Move);
        Assert.Empty(bench.Dialogs.Errors);
        // Out of its folder only once it is in the archive.
        Assert.False(File.Exists(bench.PathOf("right/moved.txt")));
        Assert.Equal(["..", "inner.txt", "moved.txt"], Bench.Names(bench.Left));

        await bench.Workspace.Execute(CommandId.SwitchPanel);
        bench.Workspace.ReadClipboardFiles = () => Task.FromResult<IReadOnlyList<string>>([bench.PathOf("clip/pasted.txt")]);
        await bench.Workspace.Execute(CommandId.PasteFiles);
        Assert.Equal(["..", "inner.txt", "moved.txt", "pasted.txt"], Bench.Names(bench.Left));
        Assert.True(File.Exists(bench.PathOf("clip/pasted.txt")));

        // Dropped files go in too, but not those dragged out of the same archive.
        bench.File("clip/dropped.txt", "d");
        Assert.Equal(bench.Left.Directory, Workspace.DropDirectory(bench.Left, null));
        Assert.Empty(Workspace.DroppableSources([Path.Combine(bench.Left.Directory, "inner.txt")], bench.Left.Directory));
        await bench.Workspace.DropFiles([bench.PathOf("clip/dropped.txt")], bench.Left.Directory, move: false);
        Assert.Equal(["..", "dropped.txt", "inner.txt", "moved.txt", "pasted.txt"], Bench.Names(bench.Left));
    }

    [AvaloniaFact]
    public async Task A08_F8_deletes_in_the_archive_for_good_and_F6_moves_out()
    {
        using var bench = WithArchive();
        bench.Left.Navigate(bench.PathOf("left/sample.zip"));
        bench.Left.SetCursor("top.txt");
        bench.Dialogs.Confirmations.Enqueue(true);
        await bench.Workspace.Execute(CommandId.Delete);
        Assert.Contains("Eliminare definitivamente «top.txt» dall'archivio?", bench.Dialogs.Asked);
        Assert.Equal(["..", "Docs"], Bench.Names(bench.Left));

        // F8 is the same: there is no Trash inside an archive.
        bench.Left.SetCursor("Docs");
        bench.Dialogs.Confirmations.Enqueue(false);
        await bench.Workspace.Execute(CommandId.Trash);
        Assert.Equal(["..", "Docs"], Bench.Names(bench.Left));

        bench.Dialogs.Texts.Enqueue(bench.Right.Directory + Path.DirectorySeparatorChar);
        await bench.Workspace.Execute(CommandId.Move);
        Assert.Empty(bench.Dialogs.Errors);
        Assert.Equal("inner", File.ReadAllText(bench.PathOf("right/Docs/inner.txt")));
        Assert.Equal([".."], Bench.Names(bench.Left));
        Assert.Empty(Archive.List(bench.PathOf("left/sample.zip")).Entries);
        // Nothing left behind next to the archive.
        Assert.Equal(["sample.zip"], Directory.EnumerateFileSystemEntries(bench.PathOf("left")).Select(Path.GetFileName));
    }

    [AvaloniaFact]
    public async Task A08_F6_out_keeps_in_the_archive_what_was_skipped()
    {
        using var bench = WithArchive();
        bench.File("right/top.txt", "already here");
        bench.Right.Refresh();
        bench.Left.Navigate(bench.PathOf("left/sample.zip"));
        bench.Left.MarkAll(true);
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory + Path.DirectorySeparatorChar);
        bench.Dialogs.Conflicts.Enqueue(FileOperation.ConflictChoice.Skip);
        await bench.Workspace.Execute(CommandId.Move);
        Assert.Equal("already here", File.ReadAllText(bench.PathOf("right/top.txt")));
        Assert.Equal(["..", "top.txt"], Bench.Names(bench.Left));
    }

    [AvaloniaFact]
    public async Task A09_an_archive_Trifora_cannot_write_is_refused()
    {
        using var bench = new Bench(b => File.Copy(Fixture("bifora.tar.xz"), b.PathOf("left/old.tar.xz")));
        bench.File("right/new.txt");
        bench.Right.Refresh();
        bench.Left.Navigate(bench.PathOf("left/old.tar.xz"));
        Assert.True(bench.Left.InArchive);
        foreach (var id in new[] { CommandId.Move, CommandId.Trash, CommandId.Delete, CommandId.PasteFiles, CommandId.Rename })
        {
            Assert.False(bench.Workspace.CanExecute(id), id.ToString());
        }
        Assert.Null(Workspace.DropDirectory(bench.Left, null));

        await bench.Workspace.Execute(CommandId.SwitchPanel);
        bench.Right.SetCursor("new.txt");
        bench.Dialogs.Texts.Enqueue(bench.Left.Directory + Path.DirectorySeparatorChar);
        await bench.Workspace.Execute(CommandId.Copy);
        Assert.Single(bench.Dialogs.Errors);
        Assert.StartsWith("Questo archivio si può solo leggere", bench.Dialogs.Errors[0], StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Leaving_an_archive_found_in_an_archive_goes_back_into_that_one_and_the_copy_goes()
    {
        using var bench = new Bench(b =>
        {
            b.File("make/inner/a.txt", "a");
            b.File("make/inner/Sub/b.txt", "b");
            Directory.CreateDirectory(b.PathOf("make/outer"));
            ArchiveJob.Create(b.PathOf("make/outer/inner.zip"), b.PathOf("make/inner"), ["a.txt", "Sub"]).Run();
            b.File("make/outer/Docs/readme.txt", "r");
            ArchiveJob.Create(b.PathOf("left/outer.zip"), b.PathOf("make/outer"), ["inner.zip", "Docs"]).Run();
        });
        var panel = bench.Left;
        panel.Navigate(bench.PathOf("left/outer.zip"));
        panel.SetCursor("inner.zip");
        await bench.Workspace.Open(panel.CursorItem!);
        Assert.True(panel.InArchive);
        Assert.Equal(["..", "Sub", "a.txt"], Bench.Names(panel));
        var copy = panel.Archive!.Archive;
        Assert.StartsWith(NestedArchives.Root, copy, StringComparison.Ordinal);
        // A copy: changing it would change nothing.
        Assert.False(bench.Workspace.CanExecute(CommandId.Delete));

        await bench.Workspace.Open(panel.Items.Single(i => i.Name == "Sub"));
        panel.GoUp();
        panel.GoUp();
        Assert.Equal(bench.PathOf("left/outer.zip"), panel.Directory);
        Assert.Equal("inner.zip", panel.CursorItem?.Name);
        Assert.False(Directory.Exists(Path.GetDirectoryName(copy)));

        // Back into it, once the copy has gone, stays in the outer archive.
        panel.GoBack();
        Assert.Equal(bench.PathOf("left/outer.zip"), panel.Directory);
        panel.GoUp();
        Assert.Equal(bench.PathOf("left"), panel.Directory);
        Assert.Equal("outer.zip", panel.CursorItem?.Name);
    }

    [AvaloniaFact]
    public async Task A_tab_inside_an_archive_found_in_an_archive_is_saved_as_the_outer_one()
    {
        using var bench = new Bench(b =>
        {
            b.File("make/inner/a.txt", "a");
            Directory.CreateDirectory(b.PathOf("make/outer"));
            ArchiveJob.Create(b.PathOf("make/outer/inner.zip"), b.PathOf("make/inner"), ["a.txt"]).Run();
            ArchiveJob.Create(b.PathOf("left/outer.zip"), b.PathOf("make/outer"), ["inner.zip"]).Run();
        });
        bench.Left.Navigate(bench.PathOf("left/outer.zip"));
        bench.Left.SetCursor("inner.zip");
        await bench.Workspace.Open(bench.Left.CursorItem!);
        var copy = Path.GetDirectoryName(bench.Left.Archive!.Archive)!;
        Assert.Equal(bench.PathOf("left/outer.zip"), bench.Left.Save().Tabs[bench.Left.SelectedIndex].Path);
        bench.Workspace.Dispose();
        Assert.False(Directory.Exists(copy));
    }

    private static string ReadMember(Bench bench, string archive, string member)
    {
        var folder = Directory.CreateTempSubdirectory("TriforaMember-").FullName;
        try
        {
            ArchiveJob.Extract(bench.PathOf(archive), [member], folder).Run();
            return File.ReadAllText(Path.Combine(folder, member));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>An archive of the core tests' fixtures, made by Bifora's tools.</summary>
    private static string Fixture(string name)
    {
        for (var folder = AppContext.BaseDirectory; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            var candidate = Path.Combine(folder, "tests", "Trifora.Core.Tests", "Fixtures", name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new FileNotFoundException(name);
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

    /// <summary>A-10 (Bifora e4d0e84): File → Open as Archive enters any file that is one, whatever its name, and says so of one that is not.</summary>
    [AvaloniaFact]
    public async Task Open_as_Archive_enters_a_file_by_its_content_and_says_so_of_other_files()
    {
        using var bench = new Bench(b =>
        {
            b.File("make/word/document.xml", "<w/>");
            ArchiveJob.Create(b.PathOf("make.zip"), b.PathOf("make"), ["word"]).Run();
            File.Move(b.PathOf("make.zip"), b.PathOf("left/letter.docx"));
            ArchiveJob.Create(b.PathOf("data.tar"), b.PathOf("make"), ["word"]).Run();
            File.Move(b.PathOf("data.tar"), b.PathOf("left/game.pak"));
            b.File("left/notes.dat", "plain text, not an archive");
        });
        Assert.Contains(Commands.Menus().Single(m => m.Title == L("File")).Items.OfType<CommandEntry>(), e => e.Id == CommandId.EnterArchive);
        Assert.Equal(L("Apri come archivio"), Commands.Info(CommandId.EnterArchive).Title);
        bench.Left.SetCursor("letter.docx");
        await bench.Workspace.Execute(CommandId.EnterArchive);
        Assert.True(bench.Left.InArchive);
        Assert.Contains("word", Bench.Names(bench.Left));
        bench.Left.GoUp();
        bench.Left.SetCursor("game.pak");
        await bench.Workspace.Execute(CommandId.EnterArchive);
        Assert.True(bench.Left.InArchive);
        Assert.Contains("word", Bench.Names(bench.Left));
        bench.Left.GoUp();
        bench.Left.SetCursor("notes.dat");
        await bench.Workspace.Execute(CommandId.EnterArchive);
        Assert.Contains(L("«%@» non si apre come archivio", "notes.dat"), bench.Dialogs.Told);
        Assert.Equal(bench.PathOf("left"), bench.Left.Directory);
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
