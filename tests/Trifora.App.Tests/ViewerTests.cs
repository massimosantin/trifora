using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>Bifora's V-01, V-02, V-04, V-05, V-07, V-09 (viewer) and C-01, C-03 – C-05 (Compare Files).</summary>
public class ViewerTests
{
    private static async Task Settle(Func<bool>? until = null)
    {
        for (var i = 0; i < 200; i++)
        {
            Dispatcher.UIThread.RunJobs();
            if (until?.Invoke() ?? i > 5)
            {
                return;
            }
            await Task.Delay(20);
        }
    }

    private static ViewerWindow Open(Bench bench, string path, int? line = null)
    {
        var viewer = ViewerWindow.Show(bench.Workspace, null, new ViewRequest(path, path, line));
        return viewer;
    }

    [AvaloniaFact]
    public async Task F3_asks_for_the_viewer_on_a_file_and_beeps_on_the_parent()
    {
        using var bench = new Bench(b => b.File("left/code.swift", "let a = 1\n"));
        var asked = new List<ViewRequest>();
        bench.Workspace.ViewRequested += asked.Add;
        bench.Left.SetCursor("code.swift");
        await bench.Workspace.Execute(CommandId.View);
        Assert.Equal(bench.PathOf("left/code.swift"), Assert.Single(asked).Path);
        bench.Left.SetCursor("..");
        await bench.Workspace.Execute(CommandId.View);
        Assert.Equal(1, bench.Dialogs.Beeps);
    }

    [AvaloniaFact]
    public async Task A_file_in_an_archive_is_viewed_from_a_copy_taken_out_once()
    {
        using var bench = new Bench(b =>
        {
            b.File("make/note.txt", "inside");
            ArchiveJob.Create(b.PathOf("left/a.zip"), b.PathOf("make"), ["note.txt"]).Run();
        });
        var asked = new List<ViewRequest>();
        bench.Workspace.ViewRequested += asked.Add;
        bench.Left.Navigate(bench.PathOf("left/a.zip"));
        bench.Left.SetCursor("note.txt");
        await bench.Workspace.Execute(CommandId.View);
        await bench.Workspace.Execute(CommandId.View);
        Assert.Equal(2, asked.Count);
        Assert.Equal("inside", File.ReadAllText(asked[0].Path));
        Assert.Equal(asked[0].Path, asked[1].Path);
        Assert.Equal(Path.Combine(bench.PathOf("left/a.zip"), "note.txt"), asked[0].DisplayPath);
    }

    [AvaloniaFact]
    public async Task Shift_F3_compares_two_marked_files_or_the_same_name_in_the_other_panel()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/a.txt", "1");
            b.File("left/b.txt", "2");
            b.File("right/b.txt", "3");
        });
        var asked = new List<CompareRequest>();
        bench.Workspace.CompareRequested += asked.Add;
        bench.Left.MarkAll(true);
        await bench.Workspace.Execute(CommandId.CompareFiles);
        Assert.Equal((bench.PathOf("left/a.txt"), bench.PathOf("left/b.txt")), (asked[0].Left, asked[0].Right));

        bench.Left.MarkAll(false);
        bench.Left.SetCursor("b.txt");
        await bench.Workspace.Execute(CommandId.CompareFiles);
        Assert.Equal((bench.PathOf("left/b.txt"), bench.PathOf("right/b.txt")), (asked[1].Left, asked[1].Right));

        // From the right panel, the left file still goes on the left.
        await bench.Workspace.Execute(CommandId.SwitchPanel);
        bench.Right.SetCursor("b.txt");
        await bench.Workspace.Execute(CommandId.CompareFiles);
        Assert.Equal(bench.PathOf("left/b.txt"), asked[2].Left);

        bench.Right.SetCursor("..");
        bench.Left.SetCursor("..");
        await bench.Workspace.Execute(CommandId.CompareFiles);
        Assert.Single(bench.Dialogs.Told);
    }

    [AvaloniaFact]
    public async Task Text_opens_with_its_status_and_a_line_can_be_revealed()
    {
        using var bench = new Bench(b => b.File("left/code.swift", "import Foundation\nlet a = 1\nlet b = 2\n"));
        var viewer = Open(bench, bench.PathOf("left/code.swift"), line: 2);
        await Settle();
        Assert.Contains("Swift", viewer.StatusText, StringComparison.Ordinal);
        Assert.Contains("UTF-8", viewer.StatusText, StringComparison.Ordinal);
        Assert.Contains("LF", viewer.StatusText, StringComparison.Ordinal);
        Assert.StartsWith(Texts.L("Righe: %@", "3"), viewer.StatusText, StringComparison.Ordinal);
        Assert.Equal(2, viewer.CurrentLine());
        viewer.Close();
    }

    [AvaloniaFact]
    public async Task Binary_opens_in_hexadecimal_and_JSON_can_be_laid_out()
    {
        using var bench = new Bench(b =>
        {
            File.WriteAllBytes(b.PathOf("left/random.bin"), [0, 1, 2, 255, 0, 7]);
            b.File("left/data.json", "{\"b\":[1,2],\"a\":{}}");
        });
        var binary = Open(bench, bench.PathOf("left/random.bin"));
        await Settle();
        Assert.True(binary.ShowsRows);
        Assert.Null(binary.CurrentLine());
        binary.Close();

        var json = Open(bench, bench.PathOf("left/data.json"));
        await Settle();
        Assert.Equal("{\"b\":[1,2],\"a\":{}}", json.ShownText);
        json.SetModeForTests(2);
        await Settle(() => json.ShownText.Contains('\n', StringComparison.Ordinal));
        Assert.StartsWith("{\n", json.ShownText, StringComparison.Ordinal);
        Assert.Contains("\"a\": {}", json.ShownText, StringComparison.Ordinal);
        json.Close();
    }

    [AvaloniaFact]
    public async Task A_large_file_is_shown_a_line_at_a_time()
    {
        using var bench = new Bench();
        var path = bench.PathOf("left/big.log");
        using (var writer = new StreamWriter(path))
        {
            long written = 0;
            for (var i = 1; written <= ViewerWindow.TextLimit + 1000; i++)
            {
                var line = $"line {i} of a large log that keeps going for a while\n";
                writer.Write(line);
                written += line.Length;
            }
        }
        var viewer = Open(bench, path, line: 30);
        await Settle(() => viewer.StatusText.StartsWith(Texts.L("Righe: %@", ""), StringComparison.Ordinal));
        Assert.True(viewer.ShowsRows);
        Assert.Contains(Texts.L("file grande: mostrato una riga alla volta"), viewer.StatusText, StringComparison.Ordinal);
        Assert.Equal(30, viewer.CurrentLine());
        Assert.Null(ViewerWindow.Search("line 10000123 "u8.ToArray(), path, 0, default));
        Assert.NotNull(ViewerWindow.Search("line 200000 of"u8.ToArray(), path, 0, default));
        viewer.Close();
    }

    [AvaloniaFact]
    public async Task Follow_shows_what_is_added_and_reads_a_replaced_file_again()
    {
        using var bench = new Bench(b => b.File("left/small.log", "first\n"));
        var path = bench.PathOf("left/small.log");
        var viewer = Open(bench, path);
        await Settle();
        viewer.FollowForTests();
        File.AppendAllText(path, "more\n");
        viewer.CheckGrowth();
        Assert.Equal("first\nmore\n", viewer.ShownText);
        File.Delete(path);
        File.WriteAllText(path, "rotated\n");
        viewer.CheckGrowth();
        await Settle();
        Assert.Equal("rotated\n", viewer.ShownText);
        viewer.Close();
    }

    [AvaloniaFact]
    public async Task Compare_lines_up_the_two_files_with_gaps()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/code.swift", "let a = 1\nlet b = 2\n");
            b.File("right/code.swift", "let a = 1\nlet b = 3\nlet c = 4\n");
        });
        var window = CompareWindow.Show(bench.Workspace, null, new CompareRequest(bench.PathOf("left/code.swift"), bench.PathOf("right/code.swift"), bench.PathOf("left/code.swift"), bench.PathOf("right/code.swift")));
        await window.Loading!;
        await Settle(() => window.CurrentBlock == 0);
        Assert.Equal(Texts.L("Righe cambiate: %@, aggiunte: %@, tolte: %@", "1", "1", "0") + "  ·  " + Texts.L("Blocchi di differenze: %@", "1"), window.StatusText);
        // The added line faces a gap: both sides have the same number of rows.
        Assert.Equal(window.LeftText.Split('\n').Length, window.RightText.Split('\n').Length);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Compare_says_when_only_line_endings_differ_and_compares_binaries_by_bytes()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/a.txt", "one\ntwo\n");
            b.File("right/a.txt", "one\r\ntwo\r\n");
            File.WriteAllBytes(b.PathOf("left/x.bin"), [0, 1, 2, 3]);
            File.WriteAllBytes(b.PathOf("right/x.bin"), [0, 1, 9, 3]);
        });
        var text = CompareWindow.Show(bench.Workspace, null, new CompareRequest(bench.PathOf("left/a.txt"), bench.PathOf("right/a.txt"), "a.txt", "a.txt"));
        await text.Loading!;
        await Settle(() => text.StatusText != Texts.L("Confronto…"));
        Assert.Equal(Texts.L("Il testo è uguale; cambia solo il modo di andare a capo (%@ e %@).", "LF", "CRLF"), text.StatusText);
        text.Close();

        var binary = CompareWindow.Show(bench.Workspace, null, new CompareRequest(bench.PathOf("left/x.bin"), bench.PathOf("right/x.bin"), "x.bin", "x.bin"));
        await binary.Loading!;
        await Settle(() => binary.NoteText.Length > 0);
        Assert.Contains(Texts.L("File binari: confrontati byte per byte."), binary.NoteText, StringComparison.Ordinal);
        Assert.Contains("0x2", binary.NoteText, StringComparison.Ordinal);
        binary.Close();
    }

    [AvaloniaFact]
    public async Task Acknowledgements_open_laid_out_and_paragraphs_wrap_to_a_narrow_viewer()
    {
        var words = string.Join(' ', Enumerable.Repeat("word", 120));
        using var bench = new Bench(b => b.File("notices/THIRD-PARTY-NOTICES.md", "# Third-party notices\n\n" + words + "\n\n```\n" + words + "\n```\n"));
        var asked = new List<ViewRequest>();
        bench.Workspace.ViewRequested += asked.Add;
        bench.Workspace.AcknowledgementsFolder = bench.PathOf("notices");
        Assert.Contains(Commands.Menus().Single(m => m.Title == L("Aiuto")).Items.OfType<CommandEntry>(), c => c.Id == CommandId.Acknowledgements);
        await bench.Workspace.Execute(CommandId.Acknowledgements);
        var request = Assert.Single(asked);
        Assert.True(request.Formatted);
        Assert.EndsWith("THIRD-PARTY-NOTICES.md", request.DisplayPath, StringComparison.Ordinal);

        // Laid out, and as wide as the viewer whatever Wrap says: nothing to scroll sideways.
        bench.Workspace.Settings.ViewerWraps = false;
        var viewer = ViewerWindow.Show(bench.Workspace, null, request);
        viewer.Width = 420;
        await Settle(() => viewer.LaidOutPage is not null);
        await Settle();
        var page = Assert.IsAssignableFrom<Control>(viewer.LaidOutPage);
        Assert.True(viewer.PageViewportWidth > 0);
        Assert.True(page.Bounds.Width <= viewer.PageViewportWidth + 1, $"page {page.Bounds.Width}, viewer {viewer.PageViewportWidth}");
        viewer.Close();

        // Without notices beside the program: the file on GitHub.
        bench.Workspace.AcknowledgementsFolder = bench.PathOf("nowhere");
        asked.Clear();
        await bench.Workspace.Execute(CommandId.Acknowledgements);
        Assert.Empty(asked);
        Assert.Equal([HelpLinks.Notices], bench.OpenedAddresses);
    }
}
