using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's M-01 – M-06, with its setup, on the workspace.</summary>
public class MultiRenameTests
{
    private static readonly string[] Setup = ["IMG_0007.JPG", "IMG_0012.JPG", "IMG_0003.JPG", "notes.txt", "photo-2.jpg"];

    private static Bench Make() => new(b =>
    {
        foreach (var name in Setup)
        {
            b.File("left/" + name, name);
        }
    });

    private static async Task<MultiRenameSession> Open(Bench bench)
    {
        var requests = new List<UiRequest>();
        bench.Workspace.Requested += requests.Add;
        await bench.Workspace.Execute(CommandId.MultiRename);
        Assert.Contains(UiRequest.MultiRename, requests);
        return bench.Workspace.MultiRenameSession!;
    }

    private static void MarkPhotos(Bench bench)
    {
        foreach (var name in new[] { "IMG_0003.JPG", "IMG_0007.JPG", "IMG_0012.JPG" })
        {
            bench.Left.SetCursor(name);
            bench.Left.ToggleMark(bench.Left.Cursor, 0);
        }
    }

    [AvaloniaFact]
    public async Task M01_the_marked_files_are_listed_with_their_names_unchanged_and_Rename_dimmed()
    {
        using var bench = Make();
        MarkPhotos(bench);
        var session = await Open(bench);
        Assert.Equal(["IMG_0003.JPG", "IMG_0007.JPG", "IMG_0012.JPG"], session.Plan.Select(p => p.Entry.Name));
        Assert.All(session.Plan, p => Assert.Equal(RenameStatus.Unchanged, p.Status));
        Assert.Equal(session.Plan.Select(p => p.Entry.Name), session.Plan.Select(p => p.NewName));
        Assert.False(session.CanRename);
    }

    [AvaloniaFact]
    public async Task M02_a_name_that_exists_is_a_conflict_and_dims_Rename()
    {
        using var bench = Make();
        MarkPhotos(bench);
        var session = await Open(bench);
        session.Options.NameMask = "photo-[C]";
        session.Edited();
        session.Options.LetterCase = RenameCase.Lower;
        session.Update();
        var conflict = session.Plan.Single(p => p.Entry.Name == "IMG_0007.JPG");
        Assert.Equal("photo-2.jpg", conflict.NewName);
        Assert.Equal(RenameStatus.Exists, conflict.Status);
        Assert.NotNull(MultiRenameSession.Problem(conflict.Status));
        Assert.Equal(1, session.Conflicts);
        Assert.False(session.CanRename);
        Assert.Equal(StatusTone.Bad, session.Tone);
        Assert.Contains(L("Conflitti: %@ (in rosso)", "1"), session.Status, StringComparison.Ordinal);
        Assert.False(session.Rename());
        Assert.True(File.Exists(bench.PathOf("left/IMG_0007.JPG")));
    }

    [AvaloniaFact]
    public async Task M03_rename_with_a_counter_of_two_digits_then_undo()
    {
        using var bench = Make();
        MarkPhotos(bench);
        var session = await Open(bench);
        session.Options.NameMask = "Holiday [C]";
        session.Options.CounterDigits = 2;
        session.Edited();
        Assert.True(session.CanRename);
        Assert.True(session.Rename());
        Assert.Equal(["Holiday 01.JPG", "Holiday 02.JPG", "Holiday 03.JPG", "notes.txt", "photo-2.jpg"],
            Bench.Names(bench.Left).Where(n => n != "..").Order(StringComparer.Ordinal));
        Assert.Equal(L("Rinominati: %@.", "3"), session.Status);
        Assert.True(session.HasRenamed);
        Assert.False(session.CanRename);
        Assert.True(session.CanUndo);

        // Undo gives back the old names, and the window can go.
        Assert.True(session.Undo());
        Assert.Equal(["IMG_0003.JPG", "IMG_0007.JPG", "IMG_0012.JPG", "notes.txt", "photo-2.jpg"],
            Bench.Names(bench.Left).Where(n => n != "..").Order(StringComparer.Ordinal));
        Assert.Equal("IMG_0007.JPG", File.ReadAllText(bench.PathOf("left/IMG_0007.JPG")));
    }

    [AvaloniaFact]
    public async Task M04_nothing_marked_lists_every_file_and_a_regular_expression_renames_the_photos()
    {
        using var bench = Make();
        var session = await Open(bench);
        Assert.Equal(5, session.Plan.Count);
        session.Options.Search = @"^IMG_0*(\d+)";
        session.Options.Replacement = "shot-$1";
        session.Options.UsesRegularExpression = true;
        session.Edited();
        Assert.Equal(["shot-3.JPG", "shot-7.JPG", "shot-12.JPG", "notes.txt", "photo-2.jpg"], session.Plan.Select(p => p.NewName));
        Assert.Equal(3, session.Changing);
        Assert.True(session.Rename());
        foreach (var name in new[] { "shot-3.JPG", "shot-7.JPG", "shot-12.JPG", "notes.txt", "photo-2.jpg" })
        {
            Assert.True(File.Exists(bench.PathOf("left/" + name)), name);
        }
    }

    [AvaloniaFact]
    public async Task M05_a_broken_expression_says_so_and_renames_nothing()
    {
        using var bench = Make();
        var session = await Open(bench);
        session.Options.Search = "(";
        session.Options.UsesRegularExpression = true;
        session.Edited();
        Assert.NotNull(session.RegexError);
        Assert.Equal(StatusTone.Bad, session.Tone);
        Assert.Contains(L("Espressione regolare non valida: %@", ""), session.Status, StringComparison.Ordinal);
        Assert.False(session.CanRename);
    }

    [AvaloniaFact]
    public async Task M06_in_a_results_list_each_file_is_renamed_in_its_own_folder()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/a/x.txt", "a");
            b.File("left/b/x.txt", "b");
            b.File("left/b/y.txt", "y");
        });
        bench.Left.ShowResults(bench.PathOf("left"), [bench.PathOf("left/a/x.txt"), bench.PathOf("left/b/x.txt"), bench.PathOf("left/b/y.txt")]);
        var session = await Open(bench);
        Assert.Equal(3, session.Plan.Count);

        // The same name in two folders is no conflict; twice in one folder it is.
        session.Options.NameMask = "z";
        session.Edited();
        Assert.Equal([RenameStatus.Rename, RenameStatus.Duplicate, RenameStatus.Duplicate], session.Plan.Select(p => p.Status));
        session.Options.NameMask = "[N]-[P]";
        session.Edited();
        Assert.True(session.CanRename);
        Assert.True(session.Rename());
        Assert.True(File.Exists(bench.PathOf("left/a/x-a.txt")));
        Assert.True(File.Exists(bench.PathOf("left/b/x-b.txt")));
        Assert.True(File.Exists(bench.PathOf("left/b/y-b.txt")));
        // The results list keeps the files under their new names.
        Assert.True(bench.Left.InResults);
        Assert.Contains(Path.Combine("a", "x-a.txt"), Bench.Names(bench.Left));
        Assert.Contains(Path.Combine("b", "y-b.txt"), Bench.Names(bench.Left));
    }

    [AvaloniaFact]
    public async Task Multi_rename_is_dimmed_in_an_archive_and_beeps_in_an_empty_folder()
    {
        using var bench = new Bench(b =>
        {
            b.File("make/a.txt", "a");
            ArchiveJob.Create(b.PathOf("left/a.zip"), b.PathOf("make"), ["a.txt"], null).Run();
        });
        bench.Right.Navigate(bench.PathOf("right"));
        await bench.Workspace.Execute(CommandId.SwitchPanel);
        await bench.Workspace.Execute(CommandId.MultiRename);
        Assert.Equal(1, bench.Dialogs.Beeps);
        Assert.Null(bench.Workspace.MultiRenameSession);

        await bench.Workspace.Execute(CommandId.SwitchPanel);
        bench.Left.Navigate(bench.PathOf("left/a.zip"));
        foreach (var id in new[] { CommandId.MultiRename, CommandId.Checksums, CommandId.ChangeAttributes, CommandId.MakeSymbolicLink, CommandId.ToggleExecutable, CommandId.DiskUsage, CommandId.CleanUpBuildFolders })
        {
            Assert.False(bench.Workspace.CanExecute(id), id.ToString());
        }
    }
}
