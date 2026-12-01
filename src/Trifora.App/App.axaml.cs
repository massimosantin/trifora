using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;

namespace Trifora.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // A text cut short by its column shows whole under the mouse.
        CutText.Install();
        // Every window of Trifora, of whatever class, wears the trifora.
        Styles.Add(new Style(x => x.Is<Window>())
        {
            Setters = { new Setter(Window.IconProperty, WindowIcon) },
        });
    }

    /// <summary>Trifora's icon: Packaging/AppIcon.png, built into the program.</summary>
    public static WindowIcon WindowIcon { get; } = new(AssetLoader.Open(new Uri("avares://Trifora/Assets/AppIcon.png")));

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The language first: every text is read in it from here on.
            var settings = AppSettings.Load();
            Localization.Use(Localization.Resolve(settings.Language, Localization.SystemLanguages()));
            Commands.Reset();
            desktop.MainWindow = new MainWindow(settings: settings);
            AppMenu.Install(this, (MainWindow)desktop.MainWindow);
            AgentsHost.Start(desktop, (MainWindow)desktop.MainWindow);
            SystemOpenings.Start(this, (MainWindow)desktop.MainWindow);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
