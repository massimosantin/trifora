using CommunityToolkit.Mvvm.ComponentModel;
using Trifora.Platform;

namespace Trifora.App.ViewModels;

public sealed partial class MainWindowViewModel(PanelViewModel left, PanelViewModel right) : ObservableObject
{
    public PanelViewModel Left { get; } = left;
    public PanelViewModel Right { get; } = right;

    public string Status { get; } =
        $"Trifora on {CurrentPlatform.Instance.Kind} · shell: {CurrentPlatform.Instance.Shell.Executable}";

    public static MainWindowViewModel AtHome()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new MainWindowViewModel(new PanelViewModel(home), new PanelViewModel(home));
    }
}
