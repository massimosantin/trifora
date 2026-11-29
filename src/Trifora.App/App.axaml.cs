using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Trifora.App.Model;
using Trifora.App.Views;
using Trifora.Core;

namespace Trifora.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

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
