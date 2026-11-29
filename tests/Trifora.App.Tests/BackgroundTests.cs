using Avalonia.Headless.XUnit;
using Trifora.App.Model;

namespace Trifora.App.Tests;

/// <summary>Bifora's B-01 – B-04: operations in the background.</summary>
public class BackgroundTests
{
    private static Bench Make() => new(b =>
    {
        for (var i = 0; i < 3; i++)
        {
            b.File($"left/file{i}.bin", new string('x', 3_000_000));
        }
    });

    [AvaloniaFact]
    public async Task In_background_frees_the_window_clears_the_marks_and_lists_the_operation()
    {
        using var bench = Make();
        bench.Left.MarkAll(true);
        bench.Dialogs.InBackground = true;
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory + Path.DirectorySeparatorChar);
        var copy = bench.Workspace.Execute(CommandId.Copy);
        // While it runs: listed, marks gone, the window free for another one.
        Assert.False(bench.Workspace.OperationRunning);
        Assert.Empty(bench.Left.Marked);
        Assert.Single(bench.Workspace.Background);
        bench.Left.SetCursor("file0.bin");
        bench.Dialogs.Texts.Enqueue(bench.PathOf("right/second") + Path.DirectorySeparatorChar);
        var second = bench.Workspace.Execute(CommandId.Copy);
        Assert.Equal(0, bench.Dialogs.Beeps);
        await Task.WhenAll(copy, second);
        Assert.Empty(bench.Workspace.Background);
        Assert.Equal(3, Directory.GetFiles(bench.PathOf("right")).Length);
        Assert.True(File.Exists(bench.PathOf("right/second/file0.bin")));
    }

    [AvaloniaFact]
    public async Task A_running_operation_can_be_sent_to_the_background()
    {
        using var bench = Make();
        bench.Left.MarkAll(true);
        bench.Dialogs.Texts.Enqueue(bench.Right.Directory + Path.DirectorySeparatorChar);
        var copy = bench.Workspace.Execute(CommandId.Copy);
        Assert.True(bench.Workspace.OperationRunning);
        bench.Dialogs.LastToBackground!();
        Assert.False(bench.Workspace.OperationRunning);
        Assert.Single(bench.Workspace.Background);
        await copy;
        Assert.Empty(bench.Workspace.Background);
        Assert.Equal(3, Directory.GetFiles(bench.PathOf("right")).Length);
    }
}
