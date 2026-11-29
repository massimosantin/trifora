using Avalonia.Controls;
using Trifora.App.Model;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

public sealed partial class SettingsWindow
{
    /// <summary>The version, the two choices (the second only with the first), Check Now and the date of the last check (U-06).</summary>
    /// <remarks>As Bifora's <c>UpdatesSettingsViewController</c>.</remarks>
    private Control UpdatesPage()
    {
        var settings = _workspace.Settings;
        var updates = _workspace.Updates;
        var panel = new StackPanel { Spacing = 6 };
        var automatic = new CheckBox { Content = L("Controlla automaticamente se c'è una nuova versione"), IsChecked = settings.ChecksForUpdates };
        var install = new CheckBox
        {
            Content = L("Scarica e installa da solo gli aggiornamenti"),
            IsChecked = settings.ChecksForUpdates && settings.InstallsUpdatesAutomatically,
        };
        var check = new Button { Content = L("Controlla ora") };
        var last = new TextBlock { Opacity = 0.7 };

        void Reload()
        {
            automatic.IsEnabled = updates.IsAvailable;
            install.IsEnabled = updates.IsAvailable && settings.ChecksForUpdates;
            check.IsEnabled = _workspace.CanExecute(CommandId.CheckForUpdates);
            last.Text = !updates.IsAvailable
                ? L("Questa copia di Trifora non si aggiorna da sola: non è stata installata da un suo pacchetto.")
                : _workspace.CheckingForUpdates ? L("Controllo in corso…")
                : settings.LastUpdateCheck is { } date ? L("Ultimo controllo: %@", _workspace.Formatter.Date(date))
                : L("Nessun controllo ancora.");
        }

        automatic.IsCheckedChanged += (_, _) =>
        {
            settings.ChecksForUpdates = automatic.IsChecked == true;
            if (!settings.ChecksForUpdates)
            {
                settings.InstallsUpdatesAutomatically = false;
                install.IsChecked = false;
            }
            Reload();
        };
        install.IsCheckedChanged += (_, _) =>
        {
            settings.InstallsUpdatesAutomatically = install.IsChecked == true && settings.ChecksForUpdates;
            Reload();
        };
        check.Click += (_, _) => _ = _workspace.Execute(CommandId.CheckForUpdates);
        _workspace.UpdatesChanged += Reload;
        Closed += (_, _) => _workspace.UpdatesChanged -= Reload;
        Reload();

        panel.Children.Add(Label(L("Versione:")));
        panel.Children.Add(new TextBlock { Text = updates.CurrentVersion });
        panel.Children.Add(Label(L("Aggiornamenti")));
        panel.Children.Add(automatic);
        panel.Children.Add(install);
        panel.Children.Add(check);
        panel.Children.Add(last);
        panel.Children.Add(Note(L("Trifora legge l'elenco delle versioni dalle release del suo repository su GitHub; prima di installare un pacchetto ne controlla l'impronta SHA-256.")));
        return panel;
    }
}
