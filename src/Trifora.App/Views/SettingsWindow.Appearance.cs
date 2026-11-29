using Avalonia.Controls;

namespace Trifora.App.Views;

/// <summary>Settings → Appearance: its four pages are <see cref="AppearanceSettings"/>.</summary>
public sealed partial class SettingsWindow
{
    /// <summary>The Appearance section (tests).</summary>
    internal AppearanceSettings? Appearance { get; private set; }

    private Control AppearancePage() => Appearance = new AppearanceSettings(_workspace, _applyAppearance, new Dialogs(this));
}
