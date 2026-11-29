using Avalonia.Headless.XUnit;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;

namespace Trifora.App.Tests;

/// <summary>Bifora's 12r (command line): L-07, what the system hands to Trifora opens in a new tab of the active panel.</summary>
public class SystemOpeningsTests
{
    [AvaloniaFact]
    public void L07_a_folder_handed_by_the_system_opens_in_a_new_tab_of_the_active_panel()
    {
        using var bench = new Bench(b => b.Dir("given"));
        bench.Workspace.SetActive(Side.Right);
        var tabs = bench.Right.Tabs.Count;
        var request = SystemOpenings.Request([bench.PathOf("given") + Path.DirectorySeparatorChar])!;
        Assert.False(bench.Workspace.OpenFromCommandLine(request).IsError);
        Assert.Equal(tabs + 1, bench.Right.Tabs.Count);
        Assert.Equal(bench.PathOf("given"), bench.Right.Directory);
        Assert.Null(SystemOpenings.Request([]));

        // Windows and Linux: the folder is the program's first argument (Open With, %F), which the trifora command hands over.
        Assert.True(LaunchArguments.IsCommandLine("/opt/trifora/Trifora", [bench.PathOf("given")]));
        var parsed = Assert.IsType<LaunchCommand.Request>(LaunchArguments.Parse([bench.PathOf("given")], bench.Root));
        Assert.Equal([new LaunchTarget(LaunchSide.Active, bench.PathOf("given"))], parsed.Value.Targets);
        Assert.False(LaunchArguments.IsCommandLine("/opt/trifora/Trifora", []));
    }
}
