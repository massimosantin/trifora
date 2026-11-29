using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's K-01 – K-05, with its setup, on the workspace.</summary>
public class ChecksumToolsTests
{
    private const string AbcSha256 = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    private static Bench Make() => new(b =>
    {
        b.File("left/abc.txt", "abc");
        b.File("left/b.txt", "b");
        b.File("left/run.sh", "#!/bin/sh\necho hi\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(b.PathOf("left/run.sh"), (UnixFileMode)0b110_100_100);
        }
        b.File("left/SHA256SUMS", $"{AbcSha256}  abc.txt\n{new string('0', 64)}  b.txt\n{new string('1', 64)}  missing.txt\n");
    });

    private static void Mark(FilePanel panel, params string[] names)
    {
        foreach (var name in names)
        {
            panel.SetCursor(name);
            panel.ToggleMark(panel.Cursor, 0);
        }
    }

    private static async Task<ChecksumSession> Open(Bench bench)
    {
        await bench.Workspace.Execute(CommandId.Checksums);
        var session = bench.Workspace.ChecksumSession!;
        await Bench.WaitFor(() => session.Finished.IsCompleted);
        return session;
    }

    [AvaloniaFact]
    public async Task K01_checksums_of_the_marked_files_compared_with_a_value_pasted_in()
    {
        using var bench = Make();
        Mark(bench.Left, "abc.txt", "b.txt");
        var session = await Open(bench);
        Assert.False(session.IsVerifying);
        Assert.Equal(ChecksumAlgorithm.Sha256, session.Algorithm);
        var abc = session.Rows.Single(r => r.Name == "abc.txt");
        var b = session.Rows.Single(r => r.Name == "b.txt");
        Assert.Equal(AbcSha256, session.HashText(abc).Text);
        Assert.Equal("900150983cd24fb0d6963f7d28e17f72", abc.Hashes![ChecksumAlgorithm.Md5]);
        Assert.Equal(L("File: %@", "2"), session.Status().Text);

        session.CompareWith = AbcSha256.ToUpperInvariant();
        Assert.True(session.Agrees(abc));
        Assert.False(session.Agrees(b));
        Assert.Equal(StatusTone.Good, session.ResultText(abc).Tone);
        Assert.Equal(StatusTone.Bad, session.ResultText(b).Tone);
        Assert.Equal((L("Corrisponde: %@ di %@", "1", "2"), StatusTone.Good), session.Status());

        // Whatever the algorithm of the value pasted in.
        session.CompareWith = abc.Hashes[ChecksumAlgorithm.Sha1];
        Assert.True(session.Agrees(abc));
    }

    [AvaloniaFact]
    public async Task K02_copy_and_save_write_lines_as_shasum_does()
    {
        using var bench = Make();
        Mark(bench.Left, "abc.txt", "b.txt");
        var session = await Open(bench);
        var b = session.Rows.Single(r => r.Name == "b.txt").Hashes![ChecksumAlgorithm.Sha256];
        Assert.Equal($"{AbcSha256}  abc.txt\n{b}  b.txt\n", session.Lines());
        Assert.Equal($"{b}  b.txt\n", session.Lines([1]));
        Assert.Equal("SHA256SUMS", session.ProposedSaveName);
        Assert.Equal(bench.PathOf("left"), session.ProposedSaveFolder);
        session.Algorithm = ChecksumAlgorithm.Md5;
        Assert.Equal("MD5SUMS", session.ProposedSaveName);
        session.Algorithm = ChecksumAlgorithm.Sha256;

        // Saved elsewhere, the names are seen from the file's folder.
        Directory.CreateDirectory(bench.PathOf("right/sums"));
        session.Save(bench.PathOf("right/sums/SHA256SUMS"));
        Assert.Equal($"{AbcSha256}  ../../left/abc.txt\n{b}  ../../left/b.txt\n", File.ReadAllText(bench.PathOf("right/sums/SHA256SUMS")));

        bench.Left.MarkAll(false);
        bench.Left.SetCursor("abc.txt");
        var one = await Open(bench);
        Assert.Equal("abc.txt.sha256", one.ProposedSaveName);
    }

    [AvaloniaFact]
    public async Task K03_a_file_of_checksums_is_verified()
    {
        using var bench = Make();
        bench.Left.SetCursor("SHA256SUMS");
        var session = await Open(bench);
        Assert.True(session.IsVerifying);
        Assert.Equal(["abc.txt", "b.txt", "missing.txt"], session.Rows.Select(r => r.Name));
        Assert.True(session.Agrees(session.Rows[0]));
        Assert.False(session.Agrees(session.Rows[1]));
        Assert.Equal(L("File assente"), session.Rows[2].Failure);
        Assert.Equal((L("File assente"), StatusTone.Bad), session.ResultText(session.Rows[2]));
        Assert.Equal((L("Corrispondono: %@; diversi: %@; assenti o illeggibili: %@", "1", "1", "1"), StatusTone.Bad), session.Status());
    }

    [AvaloniaFact]
    public async Task Checksums_of_a_folder_beep()
    {
        using var bench = new Bench(b => b.Dir("left/sub"));
        bench.Left.SetCursor("sub");
        await bench.Workspace.Execute(CommandId.Checksums);
        Assert.Equal(1, bench.Dialogs.Beeps);
        Assert.Null(bench.Workspace.ChecksumSession);
    }

    [AvaloniaFact]
    public async Task K04_make_executable_or_not_twice()
    {
        using var bench = Make();
        if (OperatingSystem.IsWindows())
        {
            Assert.False(bench.Workspace.CanExecute(CommandId.ToggleExecutable));
            return;
        }
        var path = bench.PathOf("left/run.sh");
        bench.Left.SetCursor("run.sh");
        await bench.Workspace.Execute(CommandId.ToggleExecutable);
        Assert.Equal((UnixFileMode)0b111_101_101, File.GetUnixFileMode(path));
        Assert.Equal(L("Resi eseguibili: %@", "1"), bench.Workspace.LastNotice);
        await bench.Workspace.Execute(CommandId.ToggleExecutable);
        Assert.Equal((UnixFileMode)0b110_100_100, File.GetUnixFileMode(path));
        Assert.Equal(L("Non più eseguibili: %@", "1"), bench.Workspace.LastNotice);
    }

    [AvaloniaFact]
    public async Task K05_make_symbolic_link_proposes_the_other_panel_and_links_there()
    {
        using var bench = Make();
        bench.Left.SetCursor("abc.txt");
        var proposed = Path.Combine(bench.Right.Directory, "abc.txt");
        bench.Dialogs.Texts.Enqueue(proposed);
        await bench.Workspace.Execute(CommandId.MakeSymbolicLink);
        Assert.EndsWith("|" + proposed, bench.Dialogs.Asked[^1], StringComparison.Ordinal);
        if (OperatingSystem.IsWindows() && bench.Dialogs.Errors.Count > 0)
        {
            // Links need Developer Mode or an administrator on Windows: the error is shown.
            return;
        }
        Assert.Empty(bench.Dialogs.Errors);
        Assert.Equal(bench.PathOf("left/abc.txt"), new FileInfo(proposed).LinkTarget);
        Assert.Contains("abc.txt", Bench.Names(bench.Right));

        // A folder typed: the link goes in it; a name taken: an error.
        bench.Dir("right/in");
        bench.Dialogs.Texts.Enqueue(bench.PathOf("right/in"));
        await bench.Workspace.Execute(CommandId.MakeSymbolicLink);
        Assert.Equal(bench.PathOf("left/abc.txt"), new FileInfo(bench.PathOf("right/in/abc.txt")).LinkTarget);
        bench.Dialogs.Texts.Enqueue(proposed);
        await bench.Workspace.Execute(CommandId.MakeSymbolicLink);
        Assert.Single(bench.Dialogs.Errors);
    }
}
