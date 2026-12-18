using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

public sealed partial class SettingsWindow
{
    /// <summary>The editors Trifora's Linux platform opens text in when none is chosen, in its order.</summary>
    private static readonly string[] LinuxTextEditors = ["gnome-text-editor", "gedit", "kate", "kwrite", "mousepad", "xed", "pluma"];

    /// <summary>The name the system's text editor goes by: what F4 opens when no editor is chosen.</summary>
    internal static string SystemTextEditorName(ProgramLocator locator)
    {
        switch (locator.System)
        {
            case HostSystem.MacOS:
                return "TextEdit";
            case HostSystem.Windows:
                return "Notepad";
            default:
                if (Environment.GetEnvironmentVariable("VISUAL") is { Length: > 0 } visual && locator.OnPath(visual) is not null)
                {
                    return Path.GetFileName(visual);
                }
                return LinuxTextEditors.FirstOrDefault(p => locator.OnPath(p) is not null) ?? "xdg-open";
        }
    }

    /// <summary>
    /// Settings → For Developers: the editor of F4, secrets, git and the files
    /// changed lately. The agent's settings have a page of their own.
    /// </summary>
    /// <remarks>As Bifora's <c>DeveloperToolsSettings</c> (the editor) and <c>DeveloperFilesSettings</c> (secrets).</remarks>
    private Control DevelopersPage()
    {
        var settings = _workspace.Settings;
        var editor = new ComboBox { MinWidth = 320 };
        var editors = new List<EditorApp?>();
        var loading = false;

        void Reload()
        {
            loading = true;
            var current = _workspace.ChosenEditor;
            editors = [null, .. EditorApp.For(_workspace.Locator.System).Where(e => _workspace.EditorLocation(e) is not null)];
            if (current is not null && !editors.Any(e => e?.Id == current.Id))
            {
                editors.Add(current);
            }
            var titles = editors.Select(e => e?.Name ?? L("Editor di testo del sistema (%@)", SystemTextEditorName(_workspace.Locator))).ToList();
            titles.Add(L("Altra applicazione…"));
            editor.ItemsSource = titles;
            editor.SelectedIndex = Math.Max(0, editors.FindIndex(e => e?.Id == current?.Id));
            loading = false;
        }

        editor.SelectionChanged += async (_, _) =>
        {
            if (loading || editor.SelectedIndex < 0)
            {
                return;
            }
            if (editor.SelectedIndex < editors.Count)
            {
                settings.Editor = editors[editor.SelectedIndex]?.Id;
                return;
            }
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = L("Scegli l'editor"), AllowMultiple = false });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } chosen)
            {
                settings.Editor = chosen;
            }
            Reload();
        };
        Reload();

        var secrets = new CheckBox { Content = L("Segnala i file con segreti e avvisa prima che escano da qui"), IsChecked = settings.ProtectsSecrets };
        ToolTip.SetTip(secrets, L("I file come .env, le chiavi private, i certificati e le credenziali hanno il nome in viola. Prima di metterli in un archivio Trifora chiede conferma; nei file piccoli riconosce anche chiavi e token di AWS, GitHub, OpenAI, Anthropic, Slack, Google e Stripe."));
        secrets.IsCheckedChanged += (_, _) =>
        {
            settings.ProtectsSecrets = secrets.IsChecked == true;
            _applyAppearance();
        };
        var folderKey = Commands.Info(CommandId.OpenFolderInEditor).Gesture is { } gesture ? Commands.Describe(gesture) : "";
        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Label(L("Editor:")), editor,
                Note(L("F4 apre i file, %@ la cartella come progetto; dal visualizzatore, dal confronto dei file e da Cerca nel testo, alla riga giusta.", folderKey)),
                Label(L("Segreti:")), secrets,
                Note(L("Nome in viola e una domanda prima che i file escano da qui, per esempio in un archivio.")),
                GitSettings(),
            },
        };
    }

    /// <summary>Settings → Terminal: which terminal Open Terminal Here and Run in Terminal start.</summary>
    /// <remarks>As Bifora's <c>TerminalSettingsViewController</c>, with the terminals of each system.</remarks>
    private Control TerminalChoice()
    {
        var settings = _workspace.Settings;
        var box = new ComboBox { MinWidth = 260 };
        var missing = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 12, Foreground = Avalonia.Media.Brushes.DarkOrange, IsVisible = false };
        var choices = new List<TerminalApp>();
        var loading = false;
        var system = _workspace.Locator.System;

        void Reload()
        {
            loading = true;
            var fallback = TerminalApp.Default(_workspace.Locator, Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"));
            var current = settings.Terminal is { Length: > 0 } id ? TerminalApp.With(id, system) : fallback;
            choices = TerminalApp.For(system).Where(t => t.Locate(_workspace.Locator) is not null).ToList();
            if (current is not null && !choices.Any(t => t.Id == current.Id))
            {
                choices.Add(current);
            }
            box.ItemsSource = choices.Select(t => t.Name).Append(L("Altra applicazione…")).ToList();
            box.SelectedIndex = Math.Max(0, choices.FindIndex(t => t.Id == current?.Id));
            var isMissing = current is not null && current.Locate(_workspace.Locator) is null;
            missing.IsVisible = isMissing;
            missing.Text = !isMissing ? ""
                : system == HostSystem.MacOS ? L("%@ non è installato su questo Mac: si usa Terminale.", current!.Name)
                : L("%1$@ non si trova su questo computer: si usa %2$@.", current!.Name, fallback?.Name ?? "—");
            loading = false;
        }

        box.SelectionChanged += async (_, _) =>
        {
            if (loading || box.SelectedIndex < 0)
            {
                return;
            }
            if (box.SelectedIndex < choices.Count)
            {
                settings.Terminal = choices[box.SelectedIndex].Id;
                Reload();
                return;
            }
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = L("Scegli il terminale"), AllowMultiple = false });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } chosen)
            {
                settings.Terminal = chosen;
            }
            Reload();
        };
        Reload();
        var openKey = Commands.Info(CommandId.OpenTerminalHere).Gesture is { } gesture ? Commands.Describe(gesture) : "";
        return new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Label(L("Terminale:")), box, missing,
                Note(L("Esegue i comandi di «Esegui in un terminale» e apre «Apri un terminale qui» (%@). Un'applicazione che Trifora non conosce riceve lo script da aprire, o la shell sotto Windows.", openKey)),
            },
        };
    }
}
