using System.Reflection;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace Trifora.App.Model;

/// <summary>A version newer than this one, found in the list of versions.</summary>
/// <param name="Version">As the package gives it: 0.2.0.</param>
/// <param name="Notes">What is new in it, in Markdown, as given to <c>vpk pack --releaseNotes</c>; null when there are none.</param>
public sealed record AvailableUpdate(string Version, string? Notes, UpdateInfo Info)
{
    public VelopackAsset Package => Info.TargetFullRelease;
}

/// <summary>
/// Automatic updates, with Velopack: the list of versions is read from the
/// releases of Trifora's repository on GitHub; a newer package is downloaded,
/// its SHA-256 checked, and installed by Velopack's updater once Trifora has
/// quit. Only a copy installed from one of Trifora's packages updates itself:
/// not a build run with <c>dotnet run</c>, nor the tests.
/// </summary>
/// <remarks>As Bifora's <c>Updates.swift</c>, which does it with Sparkle.</remarks>
public sealed class Updates
{
    /// <summary>
    /// Trifora's repository. Its GitHub Releases are the feed of the updates
    /// (Velopack's GithubSource), and the Help menu opens its pages.
    /// </summary>
    /// <remarks>The repository is private for now: see "Updates" in docs/DECISIONS.md.</remarks>
    public const string Repository = "https://github.com/massimosantin/trifora";

    /// <summary>
    /// For trying updates against the private repository only: a GitHub token
    /// that can read its releases. Never set it for users.
    /// </summary>
    public const string TokenVariable = "TRIFORA_UPDATES_TOKEN";

    /// <summary>
    /// For trying updates only: a folder of packages made by <c>Scripts/release.sh</c>,
    /// read instead of GitHub, as Bifora's TESTING.md points Sparkle at a local list.
    /// </summary>
    public const string FeedVariable = "TRIFORA_UPDATES_FEED";

    private readonly UpdateManager? _manager;

    private Updates(UpdateManager? manager) => _manager = manager;

    /// <summary>Updates from a source of the caller's, for a copy the locator describes: the tests' folder of packages.</summary>
    public Updates(IUpdateSource source, IVelopackLocator locator)
        : this(new UpdateManager(source, null, locator))
    {
    }

    /// <summary>A copy that does not update itself.</summary>
    public static Updates Unavailable { get; } = new((UpdateManager?)null);

    /// <summary>The updates of this copy: available only when it was installed from a package.</summary>
    public static Updates ForThisCopy()
    {
        // Program.Main starts Velopack first of all; not started through it (the tests, the previewer), nothing updates.
        if (!VelopackLocator.IsCurrentSet)
        {
            return Unavailable;
        }
        try
        {
            var manager = new UpdateManager(Source());
            return manager.IsInstalled ? new Updates(manager) : Unavailable;
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            return Unavailable;
        }
    }

    /// <summary>The releases on GitHub; a local folder while trying updates.</summary>
    private static IUpdateSource Source()
    {
        if (Environment.GetEnvironmentVariable(FeedVariable) is { Length: > 0 } folder)
        {
            return new SimpleFileSource(new DirectoryInfo(folder));
        }
        return new GithubSource(Repository, Environment.GetEnvironmentVariable(TokenVariable) ?? "", prerelease: false);
    }

    /// <summary>Whether this copy updates itself: Check for Updates is dimmed otherwise.</summary>
    public bool IsAvailable => _manager is not null;

    /// <summary>The version of this copy: the package's when installed from one, else the program's.</summary>
    public string CurrentVersion => _manager?.CurrentVersion?.ToString() ?? ProgramVersion;

    /// <summary>The version the program was built with (<c>-p:Version=</c>), without the commit Git adds.</summary>
    public static string ProgramVersion
    {
        get
        {
            var assembly = typeof(Updates).Assembly;
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (informational is { Length: > 0 })
            {
                var plus = informational.IndexOf('+', StringComparison.Ordinal);
                return plus >= 0 ? informational[..plus] : informational;
            }
            return assembly.GetName().Version?.ToString(3) ?? "0.1.0";
        }
    }

    /// <summary>Reads the list of versions; null when there is nothing newer. Throws when it cannot be read.</summary>
    public async Task<AvailableUpdate?> Check()
    {
        var manager = _manager ?? throw new InvalidOperationException("This copy of Trifora does not update itself.");
        var info = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
        if (info is null)
        {
            return null;
        }
        var package = info.TargetFullRelease;
        var notes = string.IsNullOrWhiteSpace(package.NotesMarkdown) ? null : package.NotesMarkdown.Trim();
        return new AvailableUpdate(package.Version.ToString(), notes, info);
    }

    /// <summary>Downloads the package into Velopack's folder and checks its SHA-256; progress from 0 to 100.</summary>
    public Task Download(AvailableUpdate update, Action<int>? progress = null, CancellationToken cancel = default)
    {
        var manager = _manager ?? throw new InvalidOperationException("This copy of Trifora does not update itself.");
        return manager.DownloadUpdatesAsync(update.Info, progress, cancel);
    }

    /// <summary>A package downloaded in an earlier session and not installed yet, if any.</summary>
    public VelopackAsset? DownloadedBefore()
    {
        try
        {
            return _manager?.UpdatePendingRestart;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Starts Velopack's updater, which waits for Trifora to quit, replaces
    /// it with the package and, when asked, opens it again. Trifora must quit
    /// right after: the updater waits a minute at most.
    /// </summary>
    public void InstallWhenTriforaQuits(VelopackAsset package, bool relaunch)
    {
        var manager = _manager ?? throw new InvalidOperationException("This copy of Trifora does not update itself.");
        manager.WaitExitThenApplyUpdates(package, silent: !relaunch, restart: relaunch);
    }
}
