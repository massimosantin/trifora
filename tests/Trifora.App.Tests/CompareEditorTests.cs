using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>Bifora's 12f (editor): E-05, F4 in Compare Files at the line, from a gap at the nearest line above.</summary>
public class CompareEditorTests
{
    [AvaloniaFact]
    public async Task E05_F4_opens_the_right_file_at_the_line_of_the_caret()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/list.txt", "one\ntwo\nthree\nfour\n");
            b.File("right/list.txt", "one\nfour\n");
        });
        var launcher = Wave3.Prepare(bench);
        bench.Workspace.Settings.Editor = "vscode";
        bench.Workspace.Locator = Wave3.Linux("code");
        var left = bench.PathOf("left/list.txt");
        var right = bench.PathOf("right/list.txt");
        var window = CompareWindow.Show(bench.Workspace, null, new CompareRequest(left, right, left, right));
        await window.Loading!;
        await Wave3.Settle(() => window.CurrentBlock >= 0 && window.RightText.Split('\n').Length >= 4);

        // Right side: one, (gap), (gap), four.
        var editor = window.RightEditor;
        editor.TextArea.Focus();
        editor.TextArea.Caret.Line = 4;
        window.KeyPress(Key.F4, RawInputModifiers.None, PhysicalKey.F4, null);
        editor.TextArea.Caret.Line = 3;
        window.KeyPress(Key.F4, RawInputModifiers.None, PhysicalKey.F4, null);
        Assert.Equal([new ProgramStart("/fake/bin/code", ["-g", right + ":2"]), new ProgramStart("/fake/bin/code", ["-g", right + ":1"])], launcher.Started);
        window.Close();
    }
}
