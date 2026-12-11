using Trifora.Core;
using static Trifora.Core.Texts;

namespace Trifora.Platform;

/// <summary>
/// Connects to a share the way each system does, and finds the folder where
/// it shows: the system asks for the password in its own window, Trifora
/// never sees it. Everything that reaches out is a property, so that the
/// tests mount nothing.
/// </summary>
/// <remarks>
/// macOS as Bifora (<c>NSWorkspace.open</c> of the address, then the volume
/// that mounts; a WebDAV folder through AppleScript's <c>mount volume</c>, as
/// Bifora's <c>NetFSMountURLAsync</c>); Windows the share's own path,
/// <c>\\server\share</c>, or that of its WebDAV redirector; Linux
/// <c>gio mount</c>, and the file manager when a password is wanted.
/// </remarks>
public sealed class ServerConnector
{
    public ProcessRunner Run { get; init; } = Processes.Run;

    /// <summary>Where volumes are mounted now: on macOS the folders of <c>/Volumes</c>.</summary>
    public Func<IReadOnlyList<string>> MountPoints { get; init; } = () =>
        [.. DriveInfo.GetDrives().Select(d => d.Name.Length > 1 ? d.Name.TrimEnd('/') : d.Name)];

    /// <summary>The folder where gvfs mounts on Linux.</summary>
    public Func<string> GvfsFolder { get; init; } = Gvfs.Folder;

    public Func<string, bool> DirectoryExists { get; init; } = Directory.Exists;

    /// <summary>
    /// Windows: connects to <c>\\server\share</c>, letting Windows ask for a
    /// name and a password; null when done, else what went wrong.
    /// </summary>
    public Func<string, ConnectionAnswer> AddConnection { get; init; } = share =>
        OperatingSystem.IsWindows() ? Windows.WindowsNetwork.AddConnection(share) : new ConnectionAnswer.Failed("Windows only");

    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    /// <summary>How long to wait for the share to appear after the system was given the address.</summary>
    public TimeSpan Patience { get; init; } = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// The folder to show once connected; null when there is nothing to show
    /// (cancelled, or the system did not mount it in time). Throws
    /// <see cref="IOException"/> with what went wrong.
    /// </summary>
    public Task<string?> Connect(PlatformKind kind, ServerAddress address, CancellationToken cancel) => kind switch
    {
        PlatformKind.MacOS => ConnectMac(address, cancel),
        PlatformKind.Windows => ConnectWindows(address, cancel),
        _ => ConnectLinux(address, cancel),
    };

    private async Task<string?> ConnectMac(ServerAddress address, CancellationToken cancel)
    {
        if (address.IsWebDav)
        {
            return await MountWebDavMac(address, cancel).ConfigureAwait(false);
        }
        if (address.Share.Length > 0)
        {
            // Mounted already: the Finder would only open its window.
            var mounts = await Run("/sbin/mount", [], TimeSpan.FromSeconds(10), cancel).ConfigureAwait(false);
            if (NetworkTexts.MountPointOf(mounts.Output, address) is { } point)
            {
                return Inside(point, address);
            }
        }
        var before = MountPoints().ToHashSet(StringComparer.Ordinal);
        // The system asks for the password (and the share, when not given), then mounts it.
        var opened = await Run("/usr/bin/open", [address.Url], TimeSpan.FromSeconds(30), cancel).ConfigureAwait(false);
        if (!opened.Succeeded)
        {
            throw new IOException(Message(opened));
        }
        return await WaitFor(() => MountPoints().FirstOrDefault(p => !before.Contains(p) && p.StartsWith("/Volumes/", StringComparison.Ordinal)),
            address, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// A WebDAV folder on macOS: <c>open</c> would show it in the browser.
    /// The system asks for the login and keeps it in the Keychain.
    /// </summary>
    private async Task<string?> MountWebDavMac(ServerAddress address, CancellationToken cancel)
    {
        string? Mounted(ProcessResult mounts) => NetworkTexts.MountPointOf(mounts.Output, address);
        if (Mounted(await Run("/sbin/mount", [], TimeSpan.FromSeconds(10), cancel).ConfigureAwait(false)) is { } point)
        {
            return point;
        }
        var before = MountPoints().ToHashSet(StringComparer.Ordinal);
        // The address goes as an argument, never inside the script.
        var mount = await Run("/usr/bin/osascript", ["-e", "on run argv", "-e", "mount volume (item 1 of argv)", "-e", "end run", address.Url],
            Patience, cancel).ConfigureAwait(false);
        switch (Administrator.Outcome(PlatformKind.MacOS, mount))
        {
            case AdministratorOutcome.Cancelled:
                return null;
            case AdministratorOutcome.Failed failed:
                throw new IOException(failed.Message);
        }
        return Mounted(await Run("/sbin/mount", [], TimeSpan.FromSeconds(10), cancel).ConfigureAwait(false))
            ?? MountPoints().FirstOrDefault(p => !before.Contains(p) && p.StartsWith("/Volumes/", StringComparison.Ordinal));
    }

    private async Task<string?> ConnectWindows(ServerAddress address, CancellationToken cancel)
    {
        if (address.IsWebDav)
        {
            // The WebClient service mounts it; Windows asks for the login in its own window.
            if (await Task.Run(() => DirectoryExists(address.WebDavUnc), cancel).ConfigureAwait(false))
            {
                return address.WebDavUnc;
            }
            switch (await Task.Run(() => AddConnection(address.Url), cancel).ConfigureAwait(false))
            {
                case ConnectionAnswer.Cancelled:
                    return null;
                case ConnectionAnswer.Failed failed:
                    throw new IOException(failed.Message);
            }
            return address.WebDavUnc;
        }
        RequireShare(address);
        var share = (address with { Path = address.Share }).Unc;
        if (await Task.Run(() => DirectoryExists(address.Unc), cancel).ConfigureAwait(false))
        {
            return address.Unc;
        }
        // Windows asks for a name and a password in its own window, if it needs them.
        switch (await Task.Run(() => AddConnection(share), cancel).ConfigureAwait(false))
        {
            case ConnectionAnswer.Cancelled:
                return null;
            case ConnectionAnswer.Failed failed:
                throw new IOException(failed.Message);
        }
        return DirectoryExists(address.Unc) ? address.Unc : share;
    }

    private async Task<string?> ConnectLinux(ServerAddress address, CancellationToken cancel)
    {
        if (!address.IsWebDav)
        {
            RequireShare(address);
        }
        var gvfs = GvfsFolder();
        if (Gvfs.FindShare(gvfs, address) is { } mounted)
        {
            return Inside(mounted, address);
        }
        // gvfs mounts a WebDAV folder whole, an SMB share from its top.
        var url = address.IsWebDav ? (address with { Scheme = address.Scheme == "https" ? "davs" : "dav", Query = null }).Url
            : (address with { Path = address.Share }).Url;
        // In English, to read its errors; with nothing on its input, it does not wait for a password.
        var mount = await Run("env", ["LC_ALL=C", "gio", "mount", url], TimeSpan.FromMinutes(2), cancel).ConfigureAwait(false);
        if (mount.Succeeded || mount.Error.Contains("already mounted", StringComparison.OrdinalIgnoreCase))
        {
            // gvfs shows it a moment later.
            for (var i = 0; i < 20; i++)
            {
                if (Gvfs.FindShare(gvfs, address) is { } folder)
                {
                    return Inside(folder, address);
                }
                await Delay(TimeSpan.FromMilliseconds(250), cancel).ConfigureAwait(false);
            }
            throw new IOException(L("%@ è collegato, ma non lo trovo in %@.", url, gvfs));
        }
        if (WantsPassword(mount))
        {
            // The file manager asks for it in its window, and mounts the share.
            var opened = await Run("xdg-open", [url], TimeSpan.FromSeconds(30), cancel).ConfigureAwait(false);
            if (!opened.Succeeded)
            {
                throw new IOException(Message(mount));
            }
            return await WaitFor(() => Gvfs.FindShare(gvfs, address), address, cancel).ConfigureAwait(false);
        }
        throw new IOException(Message(mount));
    }

    /// <summary>Whether gio stopped at the name or the password it asked for.</summary>
    internal static bool WantsPassword(ProcessResult result) =>
        result.Output.Contains("Password", StringComparison.OrdinalIgnoreCase)
        || result.Output.Contains("User", StringComparison.Ordinal)
        || result.Error.Contains("password", StringComparison.OrdinalIgnoreCase)
        || result.Error.Contains("cancel", StringComparison.OrdinalIgnoreCase)
        || result.Error.Contains("authenticat", StringComparison.OrdinalIgnoreCase);

    private static void RequireShare(ServerAddress address)
    {
        if (!address.IsSmb)
        {
            throw new IOException(L("Qui Trifora si collega solo a condivisioni SMB (smb://server/condivisione) e a cartelle WebDAV (https://server/cartella)."));
        }
        if (address.Share.Length == 0)
        {
            throw new IOException(L("Scrivi anche la condivisione: smb://%@/condivisione.", address.Host));
        }
    }

    private async Task<string?> WaitFor(Func<string?> find, ServerAddress address, CancellationToken cancel)
    {
        var waited = TimeSpan.Zero;
        while (waited < Patience)
        {
            await Delay(Step, cancel).ConfigureAwait(false);
            waited += Step;
            if (find() is { } folder)
            {
                return Inside(folder, address);
            }
        }
        return null;
    }

    /// <summary>The folder typed after the share, when it is there; else the share.</summary>
    private string Inside(string mounted, ServerAddress address)
    {
        if (address.Inside.Length == 0 || address.IsWebDav)
        {
            return mounted;
        }
        var folder = Path.Combine([mounted, .. address.Inside.Split('/')]);
        return DirectoryExists(folder) ? folder : mounted;
    }

    private static string Message(ProcessResult result)
    {
        var text = (result.Error.Length > 0 ? result.Error : result.Output).Trim();
        // gio writes "gio: smb://server/share/: the reason".
        if (text.StartsWith("gio: ", StringComparison.Ordinal) && text.IndexOf(": ", 5, StringComparison.Ordinal) is var colon and > 0)
        {
            text = text[(colon + 2)..];
        }
        return text.Length > 0 ? text : L("codice di uscita %d", result.Code);
    }
}

/// <summary>What Windows answered when asked to connect to a share.</summary>
public abstract record ConnectionAnswer
{
    public sealed record Connected : ConnectionAnswer;
    public sealed record Cancelled : ConnectionAnswer;
    public sealed record Failed(string Message) : ConnectionAnswer;
}
