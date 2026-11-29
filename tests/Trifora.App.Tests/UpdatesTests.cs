using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Trifora.App.Model;
using Trifora.App.Views;
using Velopack.Locators;
using Velopack.Sources;
using static Trifora.Core.Texts;

namespace Trifora.App.Tests;

/// <summary>
/// A copy of Trifora "installed" in a folder of the test, updating from a
/// folder of packages: Velopack's own code reads the list, downloads and
/// checks the package; starting its updater is only remembered.
/// </summary>
internal sealed class UpdateBench : IDisposable
{
    public const string Channel = "test";

    public UpdateBench(Bench bench, string installed = "0.1.0")
    {
        Bench = bench;
        Feed = bench.Dir("feed");
        Packages = bench.Dir("install/packages");
        UpdateExe = bench.File("install/Update", "");
        Locator = new RecordingLocator(installed, Packages, bench.Dir("install/current"), bench.PathOf("install"), UpdateExe);
        Bench.Workspace.Updates = new Updates(new SimpleFileSource(new DirectoryInfo(Feed)), Locator);
        Bench.Workspace.OpenAddress = Opened.Add;
    }

    public Bench Bench { get; }
    public string Feed { get; }
    public string Packages { get; }
    public string UpdateExe { get; }
    public RecordingLocator Locator { get; }
    public List<string> Opened { get; } = [];

    /// <summary>Puts versions in the list, each with a package as vpk makes them.</summary>
    public void Publish(params (string Version, string? Notes)[] versions)
    {
        var assets = new List<object>();
        foreach (var (version, notes) in versions)
        {
            var name = $"Trifora-{version}-{Channel}-full.nupkg";
            var path = Path.Combine(Feed, name);
            WritePackage(path, version, notes);
            var bytes = File.ReadAllBytes(path);
            assets.Add(new
            {
                PackageId = "Trifora",
                Version = version,
                Type = "Full",
                FileName = name,
                SHA256 = Convert.ToHexString(SHA256.HashData(bytes)),
                Size = bytes.LongLength,
                NotesMarkdown = notes ?? "",
            });
        }
        File.WriteAllText(Path.Combine(Feed, $"releases.{Channel}.json"), JsonSerializer.Serialize(new { Assets = assets }));
    }

    private static void WritePackage(string path, string version, string? notes)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(zip.CreateEntry("Trifora.nuspec").Open()))
        {
            writer.Write($"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd">
                <metadata>
                <id>Trifora</id>
                <title>Trifora</title>
                <description>Trifora</description>
                <authors>Massimo A. Santin</authors>
                <version>{version}</version>
                <channel>{Channel}</channel>
                <mainExe>Trifora</mainExe>
                <releaseNotes><![CDATA[{notes}]]></releaseNotes>
                </metadata>
                </package>
                """);
        }
        using var program = new StreamWriter(zip.CreateEntry("lib/app/Trifora").Open());
        program.Write("version " + version);
    }

    public void Dispose()
    {
    }
}

/// <summary>Velopack's test locator, with the updater's start remembered instead of run.</summary>
internal sealed class RecordingLocator(string version, string packages, string app, string root, string updateExe)
    : TestVelopackLocator("Trifora", version, packages, app, root, updateExe, UpdateBench.Channel, null, null, Path.Combine(app, "Trifora"))
{
    private readonly Recorder _recorder = new();

    public override IProcessImpl Process => _recorder;

    public List<(string Program, List<string> Arguments)> Started => _recorder.Started;

    private sealed class Recorder : IProcessImpl
    {
        public List<(string, List<string>)> Started { get; } = [];

        public string GetCurrentProcessPath() => "Trifora";

        public uint GetCurrentProcessId() => 4242;

        public void StartProcess(string exePath, IEnumerable<string> args, string workDir, bool showWindow) => Started.Add((exePath, args.ToList()));

        public void Exit(int exitCode) => throw new InvalidOperationException("Trifora quits by itself, never through Velopack.");
    }
}

/// <summary>Bifora's 12l3 (automatic updates): U-01, U-02, U-04, U-05, U-06, without network.</summary>
public class UpdatesTests
{
    [AvaloniaFact]
    public void A_copy_not_installed_from_a_package_does_not_update_itself()
    {
        // U-01: a build run from the terminal, as the tests are.
        using var bench = new Bench();
        Assert.False(bench.Workspace.Updates.IsAvailable);
        Assert.False(bench.Workspace.CanExecute(CommandId.CheckForUpdates));
        Assert.Equal(Updates.ProgramVersion, bench.Workspace.Updates.CurrentVersion);

        using var updates = new UpdateBench(bench);
        Assert.True(bench.Workspace.CanExecute(CommandId.CheckForUpdates));
        Assert.Equal("0.1.0", bench.Workspace.Updates.CurrentVersion);
    }

    [AvaloniaFact]
    public void Check_for_updates_is_in_the_application_menu_on_macOS_and_in_Help_elsewhere()
    {
        var help = Commands.Menus().Single(m => m.Title == L("Aiuto")).Items.OfType<CommandEntry>().Select(e => e.Id).ToList();
        Assert.Equal(!OperatingSystem.IsMacOS(), help.Contains(CommandId.CheckForUpdates));
        Assert.Contains(CommandId.CheckForUpdates, AppMenu.Commands);
        Assert.Equal(L("Controlla aggiornamenti…"), Commands.Info(CommandId.CheckForUpdates).Title);
        Assert.Equal([CommandId.Manual, CommandId.Shortcuts, CommandId.WhatsNew, CommandId.Repository, CommandId.ReportProblem], help.Take(5));
    }

    [AvaloniaFact]
    public async Task With_nothing_newer_Check_for_Updates_says_so()
    {
        // U-04.
        using var bench = new Bench();
        using var updates = new UpdateBench(bench);
        updates.Publish(("0.0.9", null), ("0.1.0", null));
        Assert.Null(bench.Workspace.Settings.LastUpdateCheck);
        await bench.Workspace.Execute(CommandId.CheckForUpdates);
        Assert.Equal([L("Hai la versione più recente")], bench.Dialogs.Told);
        Assert.NotNull(bench.Workspace.Settings.LastUpdateCheck);
        Assert.False(bench.Workspace.CheckingForUpdates);
    }

    [AvaloniaFact]
    public async Task A_list_that_cannot_be_read_is_told_when_asked_and_kept_quiet_in_the_background()
    {
        using var bench = new Bench();
        using var updates = new UpdateBench(bench);
        File.WriteAllText(Path.Combine(updates.Feed, $"releases.{UpdateBench.Channel}.json"), "not a list");
        await bench.Workspace.CheckForUpdatesAtStart();
        Assert.Empty(bench.Dialogs.Errors);
        await bench.Workspace.Execute(CommandId.CheckForUpdates);
        Assert.StartsWith(L("Non è stato possibile controllare gli aggiornamenti: %@", ""), Assert.Single(bench.Dialogs.Errors), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task With_automatic_installs_a_new_version_is_downloaded_and_installed_on_quitting()
    {
        // U-02: found in the background, downloaded and checked; installed when Trifora quits, not reopened.
        using var bench = new Bench();
        using var updates = new UpdateBench(bench);
        updates.Publish(("0.1.0", null), ("0.2.0", "Faster panels."));
        var settings = bench.Workspace.Settings;
        settings.InstallsUpdatesAutomatically = true;
        var shown = 0;
        bench.Workspace.UpdateFound += _ => shown++;

        await bench.Workspace.CheckForUpdatesAtStart();
        Assert.Equal(0, shown);
        Assert.Equal("0.2.0", bench.Workspace.UpdateReadyToInstall);
        Assert.True(File.Exists(Path.Combine(updates.Packages, $"Trifora-0.2.0-{UpdateBench.Channel}-full.nupkg")));
        Assert.Empty(updates.Locator.Started);

        bench.Workspace.InstallDownloadedUpdateOnQuit();
        var (program, arguments) = Assert.Single(updates.Locator.Started);
        Assert.Equal(updates.UpdateExe, program);
        Assert.Equal(["--silent", "apply", "--package"], arguments.Take(3));
        Assert.EndsWith("Trifora-0.2.0-test-full.nupkg", arguments[3], StringComparison.Ordinal);
        Assert.Contains("--norestart", arguments);
        Assert.Contains("4242", arguments);

        // Only once.
        bench.Workspace.InstallDownloadedUpdateOnQuit();
        Assert.Single(updates.Locator.Started);
    }

    [AvaloniaFact]
    public async Task Without_automatic_checks_nothing_is_read_at_start_nor_installed_on_quitting()
    {
        using var bench = new Bench();
        using var updates = new UpdateBench(bench);
        updates.Publish(("0.2.0", null));
        bench.Workspace.Settings.ChecksForUpdates = false;
        bench.Workspace.Settings.InstallsUpdatesAutomatically = true;
        await bench.Workspace.CheckForUpdatesAtStart();
        Assert.Null(bench.Workspace.Settings.LastUpdateCheck);
        bench.Workspace.InstallDownloadedUpdateOnQuit();
        Assert.Empty(updates.Locator.Started);
    }

    [AvaloniaFact]
    public async Task Without_automatic_installs_the_new_version_is_shown_and_installed_on_request()
    {
        // U-05: the window shows the version and its notes; Install and Relaunch installs and reopens.
        using var bench = new Bench();
        using var updates = new UpdateBench(bench);
        updates.Publish(("0.1.0", null), ("0.2.0", "## What is new\n\nFaster panels."));
        AvailableUpdate? found = null;
        bench.Workspace.UpdateFound += update => found = update;
        var requests = new List<UiRequest>();
        bench.Workspace.Requested += requests.Add;

        await bench.Workspace.CheckForUpdatesAtStart();
        Assert.NotNull(found);
        Assert.Equal("0.2.0", found.Version);
        Assert.Equal("## What is new\n\nFaster panels.", found.Notes);
        Assert.Null(bench.Workspace.UpdateReadyToInstall);

        var window = new UpdateWindow(bench.Workspace, found);
        window.Show();
        Assert.Equal(L("È disponibile una nuova versione di Trifora"), window.Headline);
        Assert.Equal(L("Trifora %1$@ è disponibile; tu hai la %2$@.", "0.2.0", "0.1.0"), window.Message);
        Assert.Contains(window.GetLogicalDescendants().OfType<SelectableTextBlock>(), t => t.Inlines?.Text?.Contains("Faster panels.", StringComparison.Ordinal) == true || t.Text == "Faster panels.");

        window.InstallButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.NotNull(window.Installing);
        await window.Installing;
        var (_, arguments) = Assert.Single(updates.Locator.Started);
        Assert.Equal(["apply", "--package"], arguments.Take(2));
        Assert.DoesNotContain("--norestart", arguments);
        Assert.DoesNotContain("--silent", arguments);
        Assert.Contains(UiRequest.Quit, requests);

        // Quitting now does not start the updater a second time.
        bench.Workspace.Settings.InstallsUpdatesAutomatically = true;
        bench.Workspace.InstallDownloadedUpdateOnQuit();
        Assert.Single(updates.Locator.Started);
        window.Close();
    }

    /// <summary>The controls of Settings → Updates.</summary>
    private static List<ILogical> Page(SettingsWindow window)
    {
        var tab = window.GetLogicalDescendants().OfType<TabItem>().Single(t => t.Header as string == L("Aggiornamenti"));
        var page = (Control)((ScrollViewer)tab.Content!).Content!;
        return [page, .. page.GetLogicalDescendants()];
    }

    [AvaloniaFact]
    public async Task The_settings_page_shows_the_version_the_choices_check_now_and_the_last_check()
    {
        // U-06.
        using var bench = new Bench();
        var window = new SettingsWindow(bench.Workspace, () => { });
        window.Show();
        window.ShowPage("updates");
        Dispatcher.UIThread.RunJobs();
        var boxes = Page(window).OfType<CheckBox>()
            .Where(b => b.Content as string == L("Controlla automaticamente se c'è una nuova versione") || b.Content as string == L("Scarica e installa da solo gli aggiornamenti"))
            .ToList();
        Assert.Equal(2, boxes.Count);
        var check = Page(window).OfType<Button>().Single(b => b.Content as string == L("Controlla ora"));
        var texts = () => Page(window).OfType<TextBlock>().Select(t => t.Text).ToList();
        // A copy that does not update itself: everything dimmed, and why.
        Assert.All(boxes, b => Assert.False(b.IsEnabled));
        Assert.False(check.IsEnabled);
        Assert.Contains(L("Questa copia di Trifora non si aggiorna da sola: non è stata installata da un suo pacchetto."), texts());
        window.Close();

        using var updates = new UpdateBench(bench);
        updates.Publish(("0.1.0", null));
        window = new SettingsWindow(bench.Workspace, () => { });
        window.Show();
        window.ShowPage("updates");
        Dispatcher.UIThread.RunJobs();
        boxes = [.. Page(window).OfType<CheckBox>()
            .Where(b => b.Content as string == L("Controlla automaticamente se c'è una nuova versione") || b.Content as string == L("Scarica e installa da solo gli aggiornamenti"))];
        var (automatic, install) = (boxes[0], boxes[1]);
        check = Page(window).OfType<Button>().Single(b => b.Content as string == L("Controlla ora"));
        Assert.Contains("0.1.0", texts());
        Assert.Contains(L("Nessun controllo ancora."), texts());
        Assert.True(automatic.IsEnabled);
        Assert.True(automatic.IsChecked);
        Assert.True(install.IsEnabled);
        Assert.False(install.IsChecked);
        Assert.True(check.IsEnabled);

        install.IsChecked = true;
        Assert.True(bench.Workspace.Settings.InstallsUpdatesAutomatically);
        // The second only with the first.
        automatic.IsChecked = false;
        Assert.False(install.IsEnabled);
        Assert.False(install.IsChecked);
        Assert.False(bench.Workspace.Settings.ChecksForUpdates);
        Assert.False(bench.Workspace.Settings.InstallsUpdatesAutomatically);
        automatic.IsChecked = true;
        Assert.True(install.IsEnabled);

        check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Bench.WaitFor(() => bench.Workspace.Settings.LastUpdateCheck is not null && !bench.Workspace.CheckingForUpdates);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(L("Ultimo controllo: %@", bench.Workspace.Formatter.Date(bench.Workspace.Settings.LastUpdateCheck!.Value)), texts());
        window.Close();
    }
}

/// <summary>Bifora's 12s (menus and help): H-03 and H-05.</summary>
public class HelpTests
{
    [AvaloniaFact]
    public async Task Help_opens_the_manual_the_release_the_repository_and_a_new_issue()
    {
        using var bench = new Bench();
        var opened = new List<string>();
        bench.Workspace.OpenAddress = opened.Add;
        var version = bench.Workspace.Updates.CurrentVersion;
        foreach (var id in new[] { CommandId.Manual, CommandId.WhatsNew, CommandId.Repository, CommandId.ReportProblem })
        {
            Assert.True(bench.Workspace.CanExecute(id));
            await bench.Workspace.Execute(id);
        }
        Assert.Equal("https://github.com/massimosantin/trifora#readme", opened[0]);
        Assert.Equal("https://github.com/massimosantin/trifora/releases/tag/v" + version, opened[1]);
        Assert.Equal("https://github.com/massimosantin/trifora", opened[2]);

        // A new issue, with the versions of Trifora and of the system at the end of its text, and nothing of the user.
        const string prefix = "https://github.com/massimosantin/trifora/issues/new?body=";
        Assert.StartsWith(prefix, opened[3], StringComparison.Ordinal);
        var query = opened[3][prefix.Length..];
        Assert.DoesNotContain(' ', query);
        Assert.DoesNotContain('\n', query);
        var body = Uri.UnescapeDataString(query);
        Assert.Equal($"\n\n---\nTrifora {version}, {HelpLinks.SystemDescription()}", body);
        Assert.DoesNotContain(Environment.UserName, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_system_is_named_with_its_version()
    {
        var system = HelpLinks.SystemDescription();
        var name = OperatingSystem.IsMacOS() ? "macOS " : OperatingSystem.IsWindows() ? "Windows " : "";
        Assert.StartsWith(name, system, StringComparison.Ordinal);
        Assert.Matches(@"\d+\.\d+", system);
        Assert.EndsWith(")", system, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void The_manual_is_Cmd_question_mark_on_macOS_as_in_Bifora()
    {
        var info = Commands.Info(CommandId.Manual);
        Assert.Equal(L("Manuale di Trifora"), info.Title);
        Assert.NotNull(info.Mac);
        Assert.Equal(Avalonia.Input.KeyModifiers.Meta | Avalonia.Input.KeyModifiers.Shift, info.Mac.KeyModifiers);
        Assert.Null(info.Pc);
    }
}
