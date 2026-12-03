using System.Text.Json;
using Trifora.Core;

namespace Trifora.Platform;

/// <summary>
/// The folders kept in sync by cloud services, as each system has them. The
/// finders take the folders to look in as arguments, so that the tests give
/// them a home of their own.
/// </summary>
/// <remarks>As <c>CloudDrives</c> in Bifora's <c>Places.swift</c>, with what Windows and Linux do.</remarks>
public static class CloudDrives
{
    private static readonly Dictionary<string, string> ProviderNames = new(StringComparer.Ordinal)
    {
        ["OneDrive"] = "OneDrive", ["ProtonDrive"] = "Proton Drive", ["GoogleDrive"] = "Google Drive",
        ["Dropbox"] = "Dropbox", ["Box"] = "Box", ["pCloud"] = "pCloud", ["Nextcloud"] = "Nextcloud",
        ["MEGA"] = "MEGA", ["SynologyDrive"] = "Synology Drive", ["iCloudDrive"] = "iCloud Drive",
    };

    /// <summary>
    /// A readable name for a folder of macOS's <c>~/Library/CloudStorage</c>,
    /// which is called <c>Provider-Account</c>: <c>OneDrive-Personal</c> →
    /// <c>OneDrive – Personal</c>.
    /// </summary>
    public static string TitleOfCloudStorage(string name)
    {
        var dash = name.IndexOf('-', StringComparison.Ordinal);
        var provider = ServiceOfCloudStorage(name);
        if (dash < 0)
        {
            return provider;
        }
        var account = name[(dash + 1)..];
        if (account.EndsWith("-folder", StringComparison.Ordinal))
        {
            account = account[..^"-folder".Length];
        }
        return account.Length == 0 ? provider : $"{provider} – {account}";
    }

    /// <summary>A folder found, with the service it is of and its title should the service have another.</summary>
    private sealed record Found(string Service, string Title, string Path);

    /// <summary>
    /// The folders found, by name: each once, a link to one of them left out
    /// (OneDrive puts one beside its own folder), and a service with one
    /// account by its name alone.
    /// </summary>
    private static List<Place> Named(IEnumerable<Found> found)
    {
        // The real folders first, so that it is a link that is left out.
        var kept = found.OrderBy(f => IsLink(f.Path)).DistinctBy(f => Real(f.Path), Paths.Comparer).ToList();
        var accounts = kept.CountBy(f => f.Service).ToDictionary();
        return Sorted(kept.Select(f => new Place(accounts[f.Service] == 1 ? f.Service : f.Title, f.Path)));
    }

    private static bool IsLink(string path) => FileNode.Of(path) is { Kind: NodeKind.Symlink };

    private static string ServiceOfCloudStorage(string name)
    {
        var dash = name.IndexOf('-', StringComparison.Ordinal);
        var head = dash < 0 ? name : name[..dash];
        return ProviderNames.GetValueOrDefault(head, head);
    }

    /// <summary>
    /// macOS: iCloud Drive first, then the folders of
    /// <c>~/Library/CloudStorage</c> by name; the account only where a service
    /// has more than one, as in the Finder.
    /// </summary>
    public static IReadOnlyList<Place> ForMac(string home)
    {
        var drives = new List<Place>();
        var iCloud = Path.Combine(home, "Library", "Mobile Documents", "com~apple~CloudDocs");
        if (Directory.Exists(iCloud))
        {
            drives.Add(new Place("iCloud Drive", iCloud));
        }
        var storage = Path.Combine(home, "Library", "CloudStorage");
        drives.AddRange(Named(Folders(storage).Order(StringComparer.Ordinal)
            .Select(f => new Found(ServiceOfCloudStorage(Path.GetFileName(f)), TitleOfCloudStorage(Path.GetFileName(f)), f))));
        return drives;
    }

    /// <summary>What Windows says of its cloud folders: the environment, the profile, the drives.</summary>
    /// <param name="Environment">The variables <c>OneDrive</c>, <c>OneDriveConsumer</c>, <c>OneDriveCommercial</c>.</param>
    /// <param name="Drives">The drives with their labels: Google Drive is one of them.</param>
    public sealed record WindowsSources(
        Func<string, string?> Environment, string UserProfile, string LocalAppData, string AppData, IReadOnlyList<(string Root, string Label)> Drives);

    /// <summary>
    /// Windows: iCloud Drive (<c>%USERPROFILE%\iCloudDrive</c>), the OneDrive
    /// folders of the environment, Dropbox's from its <c>info.json</c>, and
    /// the drive Google Drive for desktop makes. The account only where a
    /// service has more than one.
    /// </summary>
    public static IReadOnlyList<Place> ForWindows(WindowsSources sources)
    {
        var drives = new List<Place>();
        var iCloud = Path.Combine(sources.UserProfile, "iCloudDrive");
        if (Directory.Exists(iCloud))
        {
            drives.Add(new Place("iCloud Drive", iCloud));
        }
        var others = new List<Found>();
        foreach (var variable in new[] { "OneDriveConsumer", "OneDriveCommercial", "OneDrive" })
        {
            if (sources.Environment(variable) is { Length: > 0 } folder && Directory.Exists(folder))
            {
                others.Add(new Found("OneDrive", OneDriveTitle(Path.GetFileName(folder.TrimEnd('\\', '/'))), folder));
            }
        }
        others.AddRange(DropboxFound(Path.Combine(sources.LocalAppData, "Dropbox", "info.json")));
        others.AddRange(DropboxFound(Path.Combine(sources.AppData, "Dropbox", "info.json")));
        foreach (var (root, label) in sources.Drives)
        {
            if (label.Equals("Google Drive", StringComparison.OrdinalIgnoreCase))
            {
                others.Add(new Found("Google Drive", "Google Drive", root));
            }
        }
        drives.AddRange(Named(others));
        return drives;
    }

    /// <summary><c>OneDrive - Contoso</c>, the folder of a work account, → <c>OneDrive – Contoso</c>.</summary>
    public static string OneDriveTitle(string folderName)
    {
        const string Prefix = "OneDrive - ";
        return folderName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && folderName.Length > Prefix.Length
            ? "OneDrive – " + folderName[Prefix.Length..]
            : "OneDrive";
    }

    /// <summary>
    /// Linux: Dropbox (from <c>~/.dropbox/info.json</c>, else <c>~/Dropbox</c>),
    /// the Google Drive and OneDrive accounts GNOME mounts with gvfs, and the
    /// remotes rclone mounts (from <paramref name="mounts"/>, the text of
    /// <c>/proc/mounts</c>).
    /// </summary>
    public static IReadOnlyList<Place> ForLinux(string home, string? gvfs, string? mounts)
    {
        var drives = new List<Found>();
        var dropbox = DropboxFound(Path.Combine(home, ".dropbox", "info.json"));
        if (dropbox.Count == 0 && Directory.Exists(Path.Combine(home, "Dropbox")))
        {
            dropbox.Add(new Found("Dropbox", "Dropbox", Path.Combine(home, "Dropbox")));
        }
        drives.AddRange(dropbox);
        if (gvfs is not null)
        {
            foreach (var folder in Folders(gvfs))
            {
                if (Gvfs.Parse(Path.GetFileName(folder)) is not { } mount)
                {
                    continue;
                }
                var values = mount.Values;
                var account = values.GetValueOrDefault("user") is { Length: > 0 } user
                    ? values.GetValueOrDefault("host") is { Length: > 0 } host && !user.Contains('@', StringComparison.Ordinal) ? $"{user}@{host}" : user
                    : null;
                var provider = mount.Kind switch { "google-drive" => "Google Drive", "onedrive" => "OneDrive", _ => null };
                if (provider is not null)
                {
                    drives.Add(new Found(provider, account is null ? provider : $"{provider} – {account}", folder));
                }
            }
        }
        foreach (var line in (mounts ?? "").Split('\n'))
        {
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 3 && fields[2] == "fuse.rclone")
            {
                var remote = fields[0].TrimEnd(':');
                var title = $"rclone – {Gvfs.Unescape(remote)}";
                drives.Add(new Found(title, title, MountPath(fields[1])));
            }
        }
        return Named(drives);
    }

    /// <summary>The drive <paramref name="path"/> is in, the innermost; links are followed, so that <c>~/OneDrive</c> counts as OneDrive.</summary>
    public static Place? Containing(string path, IEnumerable<Place> drives)
    {
        var list = drives.ToList();
        if (list.Count == 0 || RemoteLocation.IsAddress(path))
        {
            return null;
        }
        var real = Real(path);
        return list.Where(d => Paths.IsInside(path, d.Path) || Paths.IsInside(real, Real(d.Path)))
            .MaxBy(d => d.Path.Length);
    }

    private static readonly string[] MacCloudRoots = ["Mobile Documents", "CloudStorage"];

    /// <summary>
    /// macOS: whether a folder is inside iCloud Drive or a drive of
    /// <c>~/Library/CloudStorage</c>. Links are followed. In them, not they:
    /// these two hold the folders of the services.
    /// </summary>
    public static bool IsCloudFolderOnMac(string folder, string home)
    {
        var library = Path.Combine(Real(home), "Library");
        var real = Real(folder);
        return MacCloudRoots.Any(root => real.StartsWith(Path.Combine(library, root) + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    /// <summary>Whether a folder is one of <paramref name="roots"/> or inside one; links are followed.</summary>
    public static bool IsInside(string folder, IReadOnlyList<string> roots)
    {
        if (roots.Count == 0 || RemoteLocation.IsAddress(folder))
        {
            return false;
        }
        var real = Real(folder);
        return roots.Any(root => Paths.IsInside(folder, root) || Paths.IsInside(real, Real(root)));
    }

    private static string Real(string path)
    {
        try
        {
            return TransferPlan.RealPath(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return path;
        }
    }

    /// <summary>The folders of Dropbox's <c>info.json</c>: the personal one, and the one of a team.</summary>
    private static List<Found> DropboxFound(string infoFile)
    {
        var found = new List<Found>();
        try
        {
            if (!File.Exists(infoFile))
            {
                return found;
            }
            using var json = JsonDocument.Parse(File.ReadAllText(infoFile));
            foreach (var (key, title) in new[] { ("personal", "Dropbox"), ("business", "Dropbox – Business") })
            {
                if (json.RootElement.ValueKind == JsonValueKind.Object
                    && json.RootElement.TryGetProperty(key, out var account) && account.ValueKind == JsonValueKind.Object
                    && account.TryGetProperty("path", out var path) && path.GetString() is { Length: > 0 } folder && Directory.Exists(folder))
                {
                    found.Add(new Found("Dropbox", title, folder));
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // Damaged or unreadable: no Dropbox.
        }
        return found;
    }

    /// <summary>A mount point of <c>/proc/mounts</c>, where a space is written <c>\040</c>.</summary>
    internal static string MountPath(string field) =>
        field.Replace(@"\040", " ", StringComparison.Ordinal).Replace(@"\011", "\t", StringComparison.Ordinal).Replace(@"\134", @"\", StringComparison.Ordinal);

    private static List<string> Folders(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateDirectories(folder).Where(f => !Path.GetFileName(f).StartsWith('.')).ToList()
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static List<Place> Sorted(IEnumerable<Place> drives) =>
        [.. drives.OrderBy(d => d.Title, StringComparer.CurrentCultureIgnoreCase)];
}
