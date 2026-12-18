using Avalonia.Controls;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

public sealed partial class SettingsWindow
{
    /// <summary>The git features, off unless turned on, and the files changed lately: the end of Settings → For Developers.</summary>
    /// <remarks>As Bifora's <c>GitSettingsViewController</c>, and the recent changes of <c>DeveloperSettings.swift</c>.</remarks>
    private Control GitSettings()
    {
        var settings = _workspace.Settings;
        var panel = new StackPanel { Spacing = 4 };
        var status = new CheckBox { Content = L("Attiva le funzioni git"), IsChecked = settings.ShowsGit, IsEnabled = Git.IsAvailable };
        status.IsCheckedChanged += (_, _) =>
        {
            settings.ShowsGit = status.IsChecked == true;
            _workspace.GitSettingsChanged();
        };
        panel.Children.Add(Label("Git:"));
        panel.Children.Add(status);
        panel.Children.Add(Note(L("Il menu Git, i suoi pulsanti nella barra degli strumenti e, nelle cartelle di un repository, il branch accanto al percorso, una colonna con lo stato di ogni file e i file ignorati attenuati.")));
        if (!Git.IsAvailable)
        {
            panel.Children.Add(Note(OperatingSystem.IsMacOS()
                ? L("Su questo Mac git non è installato: lo installano Xcode e i Command Line Tools di Apple.")
                : L("Su questo computer git non è installato: installalo e riapri Trifora.")));
        }

        var recent = new CheckBox { Content = L("Evidenzia i file modificati da poco"), IsChecked = settings.HighlightsRecentChanges };
        var periods = RecentChanges.Periods.Select(p => (p.TotalMinutes, PeriodTitle(p))).ToList();
        var period = Choice(periods, settings.RecentChangesPeriodMinutes, minutes =>
        {
            settings.RecentChangesPeriodMinutes = minutes;
            _workspace.RecentSettingsChanged();
        });
        recent.IsCheckedChanged += (_, _) =>
        {
            settings.HighlightsRecentChanges = recent.IsChecked == true;
            _workspace.RecentSettingsChanged();
        };
        var help = L("Le righe dei file modificati nel periodo, e delle cartelle che ne contengono, hanno lo sfondo giallo; la riga di stato dice quanti sono. Con Vista → Evidenzia le modifiche da adesso contano solo quelle fatte da quel momento: comodo prima di lasciar lavorare un agente o di avviare una build.");
        ToolTip.SetTip(recent, help);
        ToolTip.SetTip(period, help);
        panel.Children.Add(Label(L("Modifiche:")));
        panel.Children.Add(recent);
        panel.Children.Add(Label(L("Periodo:")));
        panel.Children.Add(period);
        panel.Children.Add(Note(L("Sfondo giallo; Vista → Evidenzia le modifiche da adesso conta da quel momento.")));
        return panel;
    }

    private static string PeriodTitle(TimeSpan period) => period.TotalSeconds switch
    {
        < 3600 => L("Ultimi %d minuti", (int)period.TotalMinutes),
        3600 => L("Ultima ora"),
        < 24 * 3600 => L("Ultime %d ore", (int)period.TotalHours),
        _ => L("Ultime 24 ore"),
    };
}
