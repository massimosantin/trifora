using Avalonia.Controls;
using Avalonia.Threading;
using Trifora.App.Model;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

public sealed partial class SettingsWindow
{
    /// <summary>Which containers the menus show, and the contexts where writing into a pod asks first.</summary>
    /// <remarks>As Bifora's <c>ContainersSettingsViewController</c>.</remarks>
    private Control ContainersPage()
    {
        var settings = _workspace.Settings;
        var panel = new StackPanel { Spacing = 6 };
        var docker = new CheckBox { Content = L("Contenitori Docker e Podman"), IsChecked = settings.ShowsDocker };
        var kubernetes = new CheckBox { Content = L("Pod di Kubernetes"), IsChecked = settings.ShowsKubernetes };
        void Changed()
        {
            settings.ShowsDocker = docker.IsChecked == true;
            settings.ShowsKubernetes = kubernetes.IsChecked == true;
            _workspace.ContainersSettingsChanged();
        }
        docker.IsCheckedChanged += (_, _) => Changed();
        kubernetes.IsCheckedChanged += (_, _) => Changed();
        var kubectl = Note(L("Ricerca di kubectl…"));
        var production = new TextBox { Text = settings.ProductionContexts, PlaceholderText = "*prod*; live-*", MinWidth = 260, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        void SaveProduction()
        {
            if (settings.ProductionContexts != (production.Text ?? ""))
            {
                settings.ProductionContexts = production.Text ?? "";
                _workspace.ContainersSettingsChanged();
            }
        }
        production.LostFocus += (_, _) => SaveProduction();
        production.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                SaveProduction();
            }
        };
        Closed += (_, _) => SaveProduction();

        panel.Children.Add(Label(L("Mostra:")));
        panel.Children.Add(docker);
        panel.Children.Add(Note(L("Nel menu dei luoghi e in Vai: i contenitori in esecuzione, con docker o podman.")));
        panel.Children.Add(kubernetes);
        panel.Children.Add(Note(L("Nel menu dei luoghi e in Vai: i pod del contesto attuale di kubectl, i cui file si aprono in un pannello come quelli di un server. Usa kubectl e ~/.kube/config come in un terminale.")));
        panel.Children.Add(kubectl);
        panel.Children.Add(Label(L("Contesti di produzione:")));
        panel.Children.Add(production);
        panel.Children.Add(Note(L("Nomi di contesti, con * e ?, separati da punto e virgola. Su un pod di questi contesti la barra del pannello è rossa e ogni scrittura (copia, spostamento, nuova cartella, rinomina, eliminazione, F4) chiede conferma.")));

        // Where kubectl is, looked for off the UI thread: it may read the login shell.
        var remote = _workspace.Remote;
        _ = Task.Run(() => remote.KubectlTool).ContinueWith(found => Dispatcher.UIThread.Post(() =>
            kubectl.Text = found.Result is { } tool ? L("kubectl: %@", Workspace.Abbreviate(tool))
                : OperatingSystem.IsMacOS() ? L("Su questo Mac kubectl non c'è: si installa con Homebrew (brew install kubectl) o con Docker Desktop.")
                : L("Su questo computer kubectl non c'è: si installa con Docker Desktop, il gestore di pacchetti del sistema o dal sito di Kubernetes.")),
            TaskScheduler.Default);
        return panel;
    }
}
