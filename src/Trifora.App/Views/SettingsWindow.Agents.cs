using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.App.Views;

/// <summary>
/// The Agents page (the agent of Launch Agent Here, the MCP server, Copy as
/// Context) and, in the Terminal page, the <c>trifora</c> command.
/// </summary>
/// <remarks>As Bifora's <c>DeveloperToolsSettings</c>, the Copy as Context row of <c>DeveloperFilesSettings</c>, and the command of <c>TerminalSettingsViewController</c>.</remarks>
public sealed partial class SettingsWindow
{
    /// <summary>The choices of the agent, for the tests: the presets, then Other command.</summary>
    internal ComboBox? AgentChoice { get; private set; }

    internal TextBox? AgentCommandBox { get; private set; }

    internal TextBlock? CommandLineNote { get; private set; }

    private static string Shortcut(CommandId id) =>
        Commands.Info(id).Gesture is { } gesture ? Commands.Describe(gesture) : Commands.Info(id).Title;

    private Control AgentsPage()
    {
        var settings = _workspace.Settings;
        var mono = new FontFamily(FontCheck.Usable(settings.CommandFont) ?? MainWindow.DefaultMonospace());

        // Launch Agent Here
        var presets = AgentPreset.Known;
        var choice = new ComboBox { ItemsSource = presets.Select(p => $"{p.Name} ({p.Command})").Append(L("Altro comando")).ToList(), MinWidth = 260 };
        var command = new TextBox { Text = settings.AgentCommandOrDefault, FontFamily = mono, MinWidth = 260 };
        var updating = false;
        void Reload()
        {
            updating = true;
            var preset = AgentPreset.For(settings.AgentCommandOrDefault);
            choice.SelectedIndex = preset is null ? presets.Count : presets.ToList().IndexOf(preset);
            if (!command.IsFocused)
            {
                command.Text = settings.AgentCommandOrDefault;
            }
            updating = false;
        }
        choice.SelectionChanged += (_, _) =>
        {
            if (updating || choice.SelectedIndex < 0)
            {
                return;
            }
            if (choice.SelectedIndex < presets.Count)
            {
                settings.AgentCommand = presets[choice.SelectedIndex].Command;
                Reload();
            }
            else
            {
                command.Focus();
            }
        };
        command.TextChanged += (_, _) =>
        {
            if (!updating)
            {
                settings.AgentCommand = command.Text ?? "";
                Reload();
            }
        };
        command.LostFocus += (_, _) => Reload();
        var help = L("Nel comando si possono aggiungere opzioni, per esempio claude --continue.");
        ToolTip.SetTip(choice, help);
        ToolTip.SetTip(command, help);
        var folder = Choice<AgentFolder>(
            [(AgentFolder.Panel, L("La cartella del pannello")), (AgentFolder.Repository, L("La radice del repository"))],
            settings.AgentFolder, value => settings.AgentFolder = value);
        AgentChoice = choice;
        AgentCommandBox = command;
        Reload();

        // The MCP server
        var accepts = new CheckBox { Content = L("Gli agenti possono leggere i pannelli e mostrarti i file (MCP)"), IsChecked = settings.AcceptsAgents };
        accepts.IsCheckedChanged += (_, _) => _workspace.SetAcceptsAgents(accepts.IsChecked == true);
        ToolTip.SetTip(accepts, L("Trifora fa da server MCP: un agente come Claude Code chiede quali file hai selezionato e in quali cartelle sei, e ti mostra una cartella, i file che ha cambiato, un file alla riga giusta o il confronto di due file. Non può modificare, spostare né cancellare file. L'agente avvia Trifora con --mcp; parla solo con questo utente del computer."));
        Button Copy(string title, string text, string tip)
        {
            var button = new Button { Content = title, FontSize = 12 };
            button.Click += (_, _) => _ = Clipboard?.SetTextAsync(text);
            ToolTip.SetTip(button, tip);
            return button;
        }
        var claude = McpService.ClaudeCommand();
        var json = McpService.JsonEntry();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                Copy(L("Copia il comando per Claude Code"), claude, claude),
                Copy(L("Copia la voce JSON"), json, L("Per gli altri agenti (Claude Desktop, Cursor, Codex…), nella sezione mcpServers della loro configurazione:") + "\n" + json),
            },
        };

        // Copy as Context
        var format = Choice<ContextFormat>(
            [(ContextFormat.Markdown, L("Markdown")), (ContextFormat.Xml, L("XML, con i tag <document>"))],
            settings.ContextFormat, value => settings.ContextFormat = value);

        var section = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                Label(L("Agente:")), choice,
                Label(L("Comando:")), command,
                Label(L("Parte da:")), folder,
                Note(L("%@ lo avvia in un terminale; l'agente deve essere installato.", Shortcut(CommandId.LaunchAgent))),
                Label(L("Agenti:")), accepts, buttons,
                Note(L("Solo lettura dei pannelli e file mostrati; nessun file cambiato.")),
                Label(L("Copia come contesto:")), format,
                Note(L("%@: i file segnati con il loro percorso, per una chat con un modello linguistico.", Shortcut(CommandId.CopyAsContext))),
            },
        };
        if (OperatingSystem.IsMacOS())
        {
            section.Children.AddRange(FullDiskAccessRow());
        }
        return section;
    }

    /// <summary>
    /// macOS: whether Trifora has Full Disk Access, told by a file only that
    /// access opens (trying never asks anything), and the list of System
    /// Settings where it is given. As Bifora's <c>DeveloperFilesSettings</c>.
    /// </summary>
    private Control[] FullDiskAccessRow()
    {
        var state = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        void Update()
        {
            bool full;
            try
            {
                using var file = File.OpenRead(Path.Combine(Paths.Home, "Library/Application Support/com.apple.TCC/TCC.db"));
                full = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                full = false;
            }
            state.Text = full ? L("Completo") : L("Chiesto cartella per cartella");
        }
        Update();
        // Back from System Settings, the answer may have changed.
        Activated += (_, _) => Update();
        var open = new Button { Content = L("Apri Impostazioni di Sistema…") };
        ToolTip.SetTip(open, L("Apre Privacy e sicurezza → Accesso completo al disco: accendi Trifora nell'elenco (se non c'è, aggiungilo con +), poi chiudi e riapri Trifora. Da quel momento macOS non chiede più il permesso per Scrivania, Documenti, Download, dischi esterni e volumi di rete uno alla volta."));
        open.Click += (_, _) => _workspace.Platform.Open("x-apple.systempreferences:com.apple.preference.security?Privacy_AllFiles");
        return
        [
            Label(L("Accesso ai file:")),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { state, open } },
            Note(L("Con l'accesso completo al disco macOS chiede il permesso una volta sola, non cartella per cartella.")),
        ];
    }

    // The trifora command

    private Control CommandLineToolSection()
    {
        var windows = OperatingSystem.IsWindows();
        var folders = new ComboBox { MinWidth = 260, IsEnabled = false };
        var install = new Button { Content = L("Installa il comando trifora"), IsEnabled = false };
        ToolTip.SetTip(install, L("Crea in una cartella del PATH il comando trifora per questa app. Poi, da un terminale, trifora -l apre la cartella corrente in una nuova scheda a sinistra, trifora -r a destra, trifora --help dice il resto."));
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12, Text = L("Lettura del PATH…") };
        var fallback = new TextBox { IsReadOnly = true, IsVisible = false, FontFamily = new FontFamily(MainWindow.DefaultMonospace()), TextWrapping = TextWrapping.Wrap };
        var copy = new Button { Content = L("Copia il comando"), IsVisible = false, FontSize = 12 };
        copy.Click += (_, _) => _ = Clipboard?.SetTextAsync(fallback.Text ?? "");
        CommandLineNote = note;
        var executable = Environment.ProcessPath ?? "Trifora";
        var candidates = new List<string>();
        var path = "";

        void ShowFallback(string? text)
        {
            fallback.Text = text;
            fallback.IsVisible = copy.IsVisible = text is not null;
        }

        void Show(string searched)
        {
            path = searched;
            candidates = [.. CommandLineTool.Candidates(searched, Paths.Home, IsWritable, windows,
                windows ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : null)];
            // A folder of Trifora's own on Windows, and ~/.local/bin on Linux, when the PATH has none to offer.
            if (OwnFolder() is { } own && !candidates.Contains(own, Paths.Comparer))
            {
                candidates.Add(own);
            }
            folders.ItemsSource = candidates.Select(Workspace.Abbreviate).ToList();
            folders.SelectedIndex = candidates.Count > 0 ? 0 : -1;
            folders.IsEnabled = install.IsEnabled = candidates.Count > 0;
            ShowFallback(null);
            var found = CommandLineTool.Installed(searched, windows);
            if (found is var (link, target))
            {
                var shown = Workspace.Abbreviate(link);
                note.Text = target is null ? L("%@ non è un collegamento a Trifora: non viene toccato.", shown)
                    : SameProgram(target, executable) ? L("Installato in %@. Prova trifora --help nel terminale.", shown)
                    : L("%@ porta a un'altra copia di Trifora: %@", shown, Workspace.Abbreviate(target));
                install.Content = L("Reinstalla il comando trifora");
            }
            else
            {
                note.Text = L("Con il comando, trifora -l apre la cartella del terminale in una nuova scheda a sinistra.");
                install.Content = L("Installa il comando trifora");
            }
            if (candidates.Count == 0)
            {
                // macOS: no folder of the PATH this user can write to.
                note.Text += "\n" + L("Nessuna cartella del PATH in cui scrivere") + ". " + L("Esegui nel Terminale, con la tua password:");
                ShowFallback("sudo ln -sf " + ShellQuote.Posix(executable) + " /usr/local/bin/" + CommandLineTool.Name);
            }
        }

        void Read()
        {
            note.Text = L("Lettura del PATH…");
            _ = Task.Run(SearchPath).ContinueWith(task => Dispatcher.UIThread.Post(() => Show(task.Result)), TaskScheduler.Default);
        }

        install.Click += (_, _) =>
        {
            if (folders.SelectedIndex < 0 || folders.SelectedIndex >= candidates.Count)
            {
                return;
            }
            var folder = candidates[folders.SelectedIndex];
            try
            {
                Directory.CreateDirectory(folder);
                var link = CommandLineTool.Install(executable, folder, windows);
                Show(path);
                if (!CommandLineTool.InPath(folder, path, windows))
                {
                    note.Text = L("Installato in %@.", Workspace.Abbreviate(link)) + " "
                        + L("La cartella %@ non è nel PATH: aggiungila con questo comando, poi apri un nuovo terminale:", Workspace.Abbreviate(folder));
                    ShowFallback(windows
                        ? $"[Environment]::SetEnvironmentVariable('Path', [Environment]::GetEnvironmentVariable('Path', 'User') + ';{folder.Replace("'", "''", StringComparison.Ordinal)}', 'User')"
                        : "echo 'export PATH=\"" + folder.Replace(Paths.Home, "$HOME", StringComparison.Ordinal) + ":$PATH\"' >> ~/.profile");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                note.Text = e.Message;
            }
        };
        Read();
        return new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Label(L("Riga di comando:")),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { folders, install } },
                note, fallback, copy,
            },
        };
    }

    /// <summary>The folder offered when the PATH has none: Trifora's own on Windows, <c>~/.local/bin</c> on Linux; none on macOS, as in Bifora.</summary>
    private static string? OwnFolder() =>
        OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Trifora", "bin")
        : OperatingSystem.IsLinux() ? Path.Combine(Paths.Home, ".local", "bin")
        : null;

    private static bool SameProgram(string a, string b) =>
        Paths.Same(a, b) || Paths.Same(TransferPlan.RealPath(a), TransferPlan.RealPath(b));

    private static bool IsWritable(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return false;
        }
        try
        {
            using var probe = new FileStream(Path.Combine(folder, ".trifora-" + Guid.NewGuid().ToString("N")[..8]), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The PATH the user's terminals have: on macOS and Linux, the one of the
    /// login shell (the app, opened from the Dock or the desktop, has only the
    /// system's); on Windows, the process's and the user's.
    /// </summary>
    private static string SearchPath()
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        if (OperatingSystem.IsWindows())
        {
            var user = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User);
            return string.IsNullOrEmpty(user) ? path : path + ";" + user;
        }
        var shell = Environment.GetEnvironmentVariable("SHELL") is { Length: > 0 } s ? s : "/bin/sh";
        var info = new ProcessStartInfo(shell) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var argument in new[] { "-l", "-i", "-c", "printf '\\n__TRIFORA_PATH__%s\\n' \"$PATH\"" })
        {
            info.ArgumentList.Add(argument);
        }
        try
        {
            using var process = Process.Start(info);
            if (process is null)
            {
                return path;
            }
            process.StandardInput.Close();
            _ = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(8000))
            {
                process.Kill(entireProcessTree: true);
                return path;
            }
            var line = output.Result.Split('\n').LastOrDefault(l => l.StartsWith("__TRIFORA_PATH__", StringComparison.Ordinal));
            return line is null ? path : line["__TRIFORA_PATH__".Length..].Trim();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return path;
        }
    }
}
