using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Trifora.App.Model;
using Trifora.App.Views;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>The window, driven by keys as a user would, without a screen.</summary>
public class WindowTests
{
    private static MainWindow Open(Bench bench)
    {
        var window = new MainWindow(bench.Workspace);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public void Shows_two_panels_a_command_line_and_function_keys()
    {
        using var bench = new Bench();
        var window = Open(bench);
        Assert.Equal(2, window.GetVisualDescendants().OfType<FileListControl>().Count());
        Assert.Contains(window.GetVisualDescendants().OfType<FunctionKeyBar>(), _ => true);
        Assert.True(window.LeftPane.List.IsActivePanel);
        Assert.False(window.RightPane.List.IsActivePanel);
        window.Close();
    }

    [AvaloniaFact]
    public void The_plus_after_the_tabs_opens_a_new_tab_on_the_same_folder_in_its_own_panel()
    {
        using var bench = new Bench();
        var window = Open(bench);
        Assert.Equal(Side.Left, bench.Workspace.ActiveSide);
        var plus = window.RightPane.NewTabButton;
        Assert.True(plus.IsVisible);
        Assert.StartsWith(L("Nuova scheda"), ToolTip.GetTip(plus) as string, StringComparison.Ordinal);
        plus.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, bench.Right.Tabs.Count);
        Assert.Equal(1, bench.Right.SelectedIndex);
        Assert.Equal(bench.Right.Tabs[0].Directory, bench.Right.Tabs[1].Directory);
        Assert.Single(bench.Left.Tabs);
        Assert.Equal(Side.Right, bench.Workspace.ActiveSide);
        window.Close();
    }

    [AvaloniaFact]
    public void Typing_in_a_panel_goes_to_the_command_line_and_the_panel_keeps_the_keyboard()
    {
        using var bench = new Bench();
        var window = Open(bench);
        window.LeftPane.List.Focus();
        window.KeyTextInput("ls -la");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("ls -la", bench.Workspace.CommandText);
        Assert.True(window.LeftPane.List.IsFocused);
        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
        Assert.Equal("ls -l", bench.Workspace.CommandText);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.Equal("", bench.Workspace.CommandText);
        window.Close();
    }

    [AvaloniaFact]
    public void Keys_move_the_cursor_mark_and_switch_panels()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/a.txt");
            b.File("left/b.txt");
            b.File("left/c.txt");
        });
        var window = Open(bench);
        var list = window.LeftPane.List;
        list.Focus();
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Assert.Equal("a.txt", bench.Left.CursorItem?.Name);
        window.KeyPress(Key.Insert, RawInputModifiers.None, PhysicalKey.Insert, null);
        Assert.Contains("a.txt", bench.Left.Marked);
        Assert.Equal("b.txt", bench.Left.CursorItem?.Name);
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Assert.Contains("b.txt", bench.Left.Marked);
        Assert.Equal("c.txt", bench.Left.CursorItem?.Name);
        Assert.Equal("", bench.Workspace.CommandText);
        window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
        Assert.Equal("c.txt", bench.Left.CursorItem?.Name);
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Side.Right, bench.Workspace.ActiveSide);
        Assert.True(window.RightPane.List.IsFocused);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Space_marks_moves_down_and_measures_the_folder_marked()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/one/a.bin", "12345");
            b.File("left/two/b.bin", "1234567");
        });
        var window = Open(bench);
        window.LeftPane.List.Focus();
        void Space() => window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Space();
        Assert.Equal(["one"], bench.Left.Marked);
        Assert.Equal("two", bench.Left.CursorItem?.Name);
        for (var i = 0; i < 200 && bench.Left.Tab.FolderSizes.Count == 0; i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Equal(["one"], bench.Left.Tab.FolderSizes.Keys);
        // On the last row the cursor stays; on a marked item Space unmarks.
        Space();
        Assert.Contains("two", bench.Left.Marked);
        Assert.Equal("two", bench.Left.CursorItem?.Name);
        Space();
        Assert.DoesNotContain("two", bench.Left.Marked);
        window.Close();
    }

    [AvaloniaFact]
    public void Focus_landing_on_the_other_list_does_not_change_the_active_panel()
    {
        using var bench = new Bench();
        var window = Open(bench);
        // What Windows does by itself when the window opens.
        window.RightPane.List.Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Side.Left, bench.Workspace.ActiveSide);
        Assert.True(window.LeftPane.List.IsFocused);
        window.Close();
    }

    [AvaloniaFact]
    public void A_click_makes_a_panel_active_and_gives_it_the_keyboard()
    {
        using var bench = new Bench(b => b.File("right/r.txt"));
        var window = Open(bench);
        var list = window.RightPane.List;
        var point = list.TranslatePoint(new Avalonia.Point(40, list.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Side.Right, bench.Workspace.ActiveSide);
        Assert.True(list.IsFocused);
        window.Close();
    }

    [AvaloniaFact]
    public void Function_keys_say_what_they_do_with_shift()
    {
        using var bench = new Bench();
        var window = Open(bench);
        var bar = window.FunctionKeys;
        string Label(int index) => ((TextBlock)((Button)bar.Children[index]).Content!).Text!;
        Assert.StartsWith("F6", Label(4), StringComparison.Ordinal);
        var plain = Label(4);
        bar.Update(KeyModifiers.Shift);
        Assert.NotEqual(plain, Label(4));
        // Shift+F7 does nothing.
        Assert.False(((Button)bar.Children[5]).IsEnabled);
        bar.Update(KeyModifiers.None);
        Assert.Equal(plain, Label(4));
        window.Close();
    }

    [AvaloniaFact]
    public void Function_keys_follow_a_modifier_pressed_and_released_alone()
    {
        using var bench = new Bench();
        var window = Open(bench);
        var bar = window.FunctionKeys;
        string Label(int index) => ((TextBlock)((Button)bar.Children[index]).Content!).Text!;
        var plain = Label(3);
        bar.Update(KeyModifiers.Shift);
        var shifted = Label(3);
        bar.Update(KeyModifiers.Alt);
        var withAlt = Label(3);
        bar.Update(KeyModifiers.None);
        Assert.Distinct([plain, shifted, withAlt]);

        // macOS and Windows give the modifiers as they are after the key.
        window.KeyPress(Key.LeftShift, RawInputModifiers.Shift, PhysicalKey.ShiftLeft, null);
        Assert.Equal(shifted, Label(3));
        window.KeyRelease(Key.LeftShift, RawInputModifiers.None, PhysicalKey.ShiftLeft, null);
        Assert.Equal(plain, Label(3));

        // X11, which Avalonia uses on Linux, gives them as they were before it.
        window.KeyPress(Key.RightShift, RawInputModifiers.None, PhysicalKey.ShiftRight, null);
        Assert.Equal(shifted, Label(3));
        window.KeyRelease(Key.RightShift, RawInputModifiers.Shift, PhysicalKey.ShiftRight, null);
        Assert.Equal(plain, Label(3));
        window.KeyPress(Key.LeftAlt, RawInputModifiers.None, PhysicalKey.AltLeft, null);
        Assert.Equal(withAlt, Label(3));
        window.KeyRelease(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, null);
        Assert.Equal(plain, Label(3));
        window.Close();
    }

    [AvaloniaFact]
    public void Enter_on_a_folder_opens_it()
    {
        using var bench = new Bench(b => b.Dir("left/Docs"));
        var window = Open(bench);
        window.LeftPane.List.Focus();
        bench.Left.SetCursor("Docs");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(bench.PathOf("left/Docs"), bench.Left.Directory);
        window.KeyPress(Key.Back, RawInputModifiers.None, PhysicalKey.Backspace, null);
        Assert.Equal(bench.PathOf("left"), bench.Left.Directory);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_output_has_a_header_and_closes_to_the_command_line_alone()
    {
        using var bench = new Bench();
        // The command line in the output pane, Settings → Terminal → Command line.
        bench.Workspace.Settings.CommandLineMode = CommandLineMode.Output;
        var window = Open(bench);
        var finished = 0;
        bench.Workspace.CommandFinished += () => finished++;
        bench.Workspace.CommandText = OperatingSystem.IsWindows() ? "Write-Output hello" : "echo hello";
        bench.Workspace.RunCommandLine();
        await Bench.WaitFor(() => finished == 1);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.OutputPane.IsVisible);
        Assert.EndsWith("hello · " + L("completato"), window.OutputPane.HeaderText, StringComparison.Ordinal);

        // The × of the header hides it: one line is left, the command line.
        window.OutputPane.CloseButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.OutputPane.IsVisible);

        // Esc on the empty command line hides it too.
        await bench.Workspace.Execute(CommandId.ToggleOutput);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.OutputPane.IsVisible);
        window.CommandLinePane.Box.Focus();
        window.CommandLinePane.Box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.OutputPane.IsVisible);

        // Dragged down to its header, it closes, and opens again at the height it had.
        await bench.Workspace.Execute(CommandId.ToggleOutput);
        Dispatcher.UIThread.RunJobs();
        var height = window.OutputRow.Height.Value;
        window.OutputRow.Height = new GridLength(OutputView.HeaderHeight);
        window.UpdateLayout();
        window.CollapseOutputIfSmall();
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.OutputPane.IsVisible);
        await bench.Workspace.Execute(CommandId.ToggleOutput);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(height, window.OutputRow.Height.Value);
    }

    [AvaloniaFact]
    public void The_icon_of_the_windows_is_built_into_the_program()
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://Trifora/Assets/AppIcon.png"));
        Assert.True(stream.Length > 1000);
        Assert.NotNull(App.WindowIcon);
    }

    [AvaloniaFact]
    public async Task The_output_follows_its_end_even_when_hidden_unless_the_user_reads_back()
    {
        using var bench = new Bench();
        // The command line in the output, where each line runs on its own.
        bench.Workspace.SetCommandLineMode(CommandLineMode.Output);
        var window = Open(bench);
        var finished = 0;
        bench.Workspace.CommandFinished += () => finished++;
        async Task Run(string command)
        {
            var before = finished;
            bench.Workspace.CommandText = command;
            bench.Workspace.RunCommandLine();
            await Bench.WaitFor(() => finished > before);
            for (var i = 0; i < 10; i++)
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(20);
            }
        }
        var lines = OperatingSystem.IsWindows() ? "1..200 | ForEach-Object { $_ }" : "seq 1 200";
        await Run(lines);
        Assert.True(window.OutputPane.AtEnd, "the end is not in sight");

        // Hidden while the lines come: shown again, it shows the end.
        bench.Workspace.ShowOutput(false);
        Dispatcher.UIThread.RunJobs();
        await Run(lines);
        bench.Workspace.ShowOutput(true);
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
        Assert.True(window.OutputPane.AtEnd, "shown again, the end is not in sight");

        // Read back: new lines leave the text where the user is; at the end again, it follows.
        window.OutputPane.Scroller.Offset = new Vector(0, 0);
        Dispatcher.UIThread.RunJobs();
        Assert.False(window.OutputPane.Follows);
        await Run(lines);
        Assert.Equal(0, window.OutputPane.Scroller.Offset.Y);
        window.OutputPane.Scroller.ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.OutputPane.Follows);
        await Run(lines);
        Assert.True(window.OutputPane.AtEnd);
    }
}
