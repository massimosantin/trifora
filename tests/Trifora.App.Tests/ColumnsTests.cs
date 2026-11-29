using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>Bifora's V-05 – V-08 and P-14: columns of one's choice, per side.</summary>
public class ColumnsTests
{
    [AvaloniaFact]
    public void Extra_columns_read_the_details_on_their_side_only()
    {
        using var bench = new Bench(b =>
        {
            b.File("left/a.txt");
            b.File("right/b.txt");
        });
        var layout = bench.Workspace.Columns(Side.Left);
        Assert.Equal(ColumnLayout.Standard, layout);
        Assert.Null(bench.Left.Items.Single(i => i.Name == "a.txt").Details);

        layout.Toggle(SortKey.Permissions);
        layout.Toggle(SortKey.Owner);
        bench.Workspace.SetColumns(Side.Left, layout);
        Assert.NotNull(bench.Left.Items.Single(i => i.Name == "a.txt").Details);
        Assert.Null(bench.Right.Items.Single(i => i.Name == "b.txt").Details);
        Assert.Contains(bench.Workspace.Settings.LeftColumns!, c => c.StartsWith("permissions", StringComparison.Ordinal));
        Assert.Null(bench.Workspace.Settings.RightColumns);
    }

    [AvaloniaFact]
    public void Columns_copy_to_the_other_panel_and_come_back_to_the_defaults()
    {
        using var bench = new Bench();
        var layout = bench.Workspace.Columns(Side.Left);
        layout.Toggle(SortKey.Kind);
        bench.Workspace.SetColumns(Side.Left, layout);
        bench.Workspace.SetColumns(Side.Right, bench.Workspace.Columns(Side.Left));
        Assert.Equal(bench.Workspace.Columns(Side.Left), bench.Workspace.Columns(Side.Right));
        bench.Workspace.SetColumns(Side.Left, ColumnLayout.Standard);
        Assert.Equal(ColumnLayout.Standard, bench.Workspace.Columns(Side.Left));
        Assert.True(bench.Workspace.Columns(Side.Right).Contains(SortKey.Kind));
    }

    [AvaloniaFact]
    public void Sorting_by_an_extra_column_keeps_folders_first()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Permission bits are Unix's.");
        using var bench = new Bench(b =>
        {
            b.File("left/open.txt");
            b.File("left/closed.txt");
            b.Dir("left/folder");
        });
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(bench.PathOf("left/closed.txt"), UnixFileMode.UserRead);
            File.SetUnixFileMode(bench.PathOf("left/open.txt"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }
        var layout = bench.Workspace.Columns(Side.Left);
        layout.Toggle(SortKey.Permissions);
        bench.Workspace.SetColumns(Side.Left, layout);
        bench.Left.SortBy(SortKey.Permissions);
        Assert.Equal(["..", "folder", "closed.txt", "open.txt"], Bench.Names(bench.Left));
        bench.Left.SortBy(SortKey.Permissions);
        Assert.Equal(["..", "folder", "open.txt", "closed.txt"], Bench.Names(bench.Left));
    }
}
