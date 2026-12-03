namespace Trifora.Core;

/// <summary>
/// The bytes on disk under every folder of a tree, read once: what the
/// window of what takes space shows, a level at a time.
/// </summary>
/// <remarks>Ported from Bifora's <c>DiskUsage.swift</c>, as the rest of this file.</remarks>
public sealed class DiskUsageTree
{
    private readonly Dictionary<string, long> _sizes;

    public DiskUsageTree(string root, IReadOnlyDictionary<string, long> sizes, int folders)
    {
        Root = root;
        _sizes = new Dictionary<string, long>(sizes, Paths.Comparer);
        Folders = folders;
    }

    public string Root { get; }

    /// <summary>Bytes on disk under each folder, by path, the root included.</summary>
    public IReadOnlyDictionary<string, long> Sizes => _sizes;

    /// <summary>How many folders were read.</summary>
    public int Folders { get; }

    public long Total => _sizes.GetValueOrDefault(Root);

    /// <summary>A copy, to change without changing this one.</summary>
    public DiskUsageTree Clone() => new(Root, _sizes, Folders);

    /// <summary>
    /// After <paramref name="path"/> has gone (to the Trash): its bytes come
    /// off every folder that held it, and the folders under it are forgotten.
    /// </summary>
    public void Remove(string path, long size)
    {
        var prefix = path + Path.DirectorySeparatorChar;
        foreach (var key in _sizes.Keys.Where(k => string.Equals(k, path, Paths.Comparison) || k.StartsWith(prefix, Paths.Comparison)).ToList())
        {
            _sizes.Remove(key);
        }
        var folder = Path.GetDirectoryName(path);
        while (folder is not null && folder.Length >= Root.Length)
        {
            if (_sizes.TryGetValue(folder, out var value))
            {
                _sizes[folder] = Math.Max(0, value - size);
            }
            if (string.Equals(folder, Root, Paths.Comparison))
            {
                break;
            }
            folder = Path.GetDirectoryName(folder);
        }
    }
}

/// <summary>A file or folder with what it takes on disk.</summary>
public sealed record SpaceEntry(string Path, bool IsDirectory, long Size)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// What files take on disk: the blocks they use, not their length, so that
/// a folder of many small files counts for what it really costs. Links are
/// not followed and other volumes are not entered.
/// </summary>
/// <remarks>
/// On Windows the length of the files is counted, as reading the space
/// each takes would mean opening every one of them; links and junctions,
/// which mount points are too, are not entered.
/// </remarks>
public static class DiskUsage
{
    private static readonly EnumerationOptions Listing = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
    };

    /// <summary>
    /// Every folder under <paramref name="root"/> with its bytes;
    /// <paramref name="onFolder"/> is told how many folders have been read
    /// so far, every so often. A root that is a link is followed; the links
    /// inside are not.
    /// </summary>
    public static DiskUsageTree Scan(string root, Func<bool>? shouldStop = null, Action<int>? onFolder = null)
    {
        root = Paths.Standardize(root);
        var sizes = new Dictionary<string, long>(Paths.Comparer);
        var count = 0;
        // A root that is a link is followed: its volume is that of the folder it leads to.
        if (Measure(TransferPlan.RealPath(root)) is not { } top)
        {
            return new DiskUsageTree(root, sizes, 0);
        }

        long Walk(string path, long own)
        {
            var total = own;
            count++;
            if (count % 500 == 0)
            {
                onFolder?.Invoke(count);
            }
            foreach (var child in Children(path))
            {
                if (shouldStop?.Invoke() == true)
                {
                    break;
                }
                if (child.IsDirectory)
                {
                    total += child.Device == top.Device ? Walk(child.Path, child.OnDisk) : 0;
                }
                else
                {
                    total += child.OnDisk;
                }
            }
            sizes[path] = total;
            return total;
        }

        Walk(root, top.OnDisk);
        onFolder?.Invoke(count);
        return new DiskUsageTree(root, sizes, count);
    }

    /// <summary>The bytes on disk under one file or folder.</summary>
    public static long SizeOf(string path, Func<bool>? shouldStop = null)
    {
        if (Measure(Paths.Standardize(path)) is not { } item)
        {
            return 0;
        }
        return item.IsDirectory ? Scan(path, shouldStop).Total : item.OnDisk;
    }

    /// <summary>What <paramref name="folder"/> holds, largest first, its folders measured by <paramref name="tree"/>.</summary>
    public static IReadOnlyList<SpaceEntry> Entries(string folder, DiskUsageTree tree)
    {
        var result = Children(Paths.Standardize(folder))
            .Select(c => new SpaceEntry(c.Path, c.IsDirectory,
                c.IsDirectory ? tree.Sizes.GetValueOrDefault(c.Path, c.OnDisk) : c.OnDisk))
            .ToList();
        result.Sort((a, b) => a.Size != b.Size ? b.Size.CompareTo(a.Size) : DirectoryListing.CompareNames(a.Name, b.Name));
        return result;
    }

    /// <summary>
    /// An item as the scan counts it: folders are only those really entered
    /// (not links, nor junctions on Windows), and the device tells volumes apart.
    /// </summary>
    internal readonly record struct Measured(string Path, bool IsDirectory, long OnDisk, long Device);

    internal static Measured? Measure(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return UnixNative.LStat(path) is { } status
                ? new Measured(path, status.IsDirectory, status.OnDisk, status.Device)
                : null;
        }
        FileSystemInfo info = new DirectoryInfo(path);
        if (!info.Exists)
        {
            info = new FileInfo(path);
            if (!info.Exists)
            {
                return null;
            }
        }
        return FromInfo(info);
    }

    private static Measured FromInfo(FileSystemInfo info)
    {
        var isLink = info.Attributes.HasFlag(FileAttributes.ReparsePoint);
        var isDirectory = info is DirectoryInfo && !isLink;
        long length = 0;
        if (info is FileInfo file && !isLink)
        {
            try
            {
                length = file.Length;
            }
            catch (IOException)
            {
                // Gone while measuring.
            }
        }
        return new Measured(info.FullName, isDirectory, length, 0);
    }

    internal static IEnumerable<Measured> Children(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            IEnumerable<FileSystemInfo> infos;
            try
            {
                infos = new DirectoryInfo(path).EnumerateFileSystemInfos("*", Listing).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                yield break;
            }
            foreach (var info in infos)
            {
                yield return FromInfo(info);
            }
            yield break;
        }
        foreach (var child in Names(path))
        {
            if (Measure(Path.Join(path, child)) is { } measured)
            {
                yield return measured;
            }
        }
    }

    /// <summary>The names in a folder; none when it cannot be read.</summary>
    internal static List<string> Names(string path)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(path, "*", Listing).Select(p => Path.GetFileName(p)).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

/// <summary>
/// A folder that a build tool or a package manager makes again by itself:
/// <c>node_modules</c>, <c>.build</c>, <c>target</c>, <c>bin</c> and <c>obj</c>, DerivedData…
/// </summary>
/// <param name="Tool">What makes it, as "Node.js" or "Cargo".</param>
public sealed record BuildFolder(string Path, string Tool)
{
    /// <summary>The folder of the project it belongs to.</summary>
    public string Project => System.IO.Path.GetDirectoryName(Path) ?? Path;
}

public static class BuildFolders
{
    /// <summary>
    /// The tool that makes a folder called <paramref name="name"/>, judged by
    /// the files next to it (<paramref name="siblings"/>) and, for some, by one
    /// inside it; null for a folder that is not one of them, or not next to
    /// the file of its project.
    /// </summary>
    public static string? Tool(string name, IReadOnlySet<string> siblings, Func<string, bool> contains)
    {
        bool Has(params string[] names) => names.Any(siblings.Contains);
        bool HasExtension(params string[] extensions) => siblings.Any(s => extensions.Contains(ExtensionOf(s)));
        string[] gradle = ["build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts"];
        return name switch
        {
            "node_modules" => Has("package.json") ? "Node.js" : null,
            ".next" => Has("package.json") ? "Next.js" : null,
            ".nuxt" => Has("package.json") ? "Nuxt" : null,
            ".parcel-cache" or ".turbo" => Has("package.json") ? "Node.js" : null,
            ".build" => Has("Package.swift") ? "Swift Package Manager" : null,
            "DerivedData" => HasExtension("xcodeproj", "xcworkspace") ? "Xcode" : null,
            "Pods" => Has("Podfile") ? "CocoaPods" : null,
            "target" => Has("Cargo.toml") ? "Cargo" : Has("pom.xml") ? "Maven" : null,
            "bin" or "obj" => HasExtension("csproj", "fsproj", "vbproj") ? ".NET" : null,
            "build" => Has(gradle) ? "Gradle" : Has("pubspec.yaml") ? "Flutter" : null,
            ".gradle" => Has(gradle) ? "Gradle" : null,
            ".dart_tool" => Has("pubspec.yaml") ? "Dart" : null,
            "__pycache__" => HasExtension("py") ? "Python" : null,
            ".venv" or "venv" => contains("pyvenv.cfg") ? "Python" : null,
            _ => null,
        };
    }

    private static string ExtensionOf(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1 ? name[(dot + 1)..].ToLowerInvariant() : "";
    }

    /// <summary>
    /// The build folders under <paramref name="root"/> (<paramref name="root"/>
    /// itself included when it is one), without looking inside them, nor
    /// inside <c>.git</c>; other volumes and links are not entered,
    /// but <paramref name="root"/> may be a link.
    /// <paramref name="onFolder"/> names each folder looked into.
    /// </summary>
    public static IReadOnlyList<BuildFolder> Find(string root, Func<bool>? shouldStop = null, Action<string>? onFolder = null)
    {
        root = Paths.Standardize(root);
        var found = new List<BuildFolder>();
        if (DiskUsage.Measure(TransferPlan.RealPath(root)) is not { } top)
        {
            return found;
        }

        bool IsFolder(string path) => DiskUsage.Measure(path) is { IsDirectory: true } item && item.Device == top.Device;

        void Look(string path, IReadOnlySet<string> siblings)
        {
            var name = Path.GetFileName(path);
            if (Tool(name, siblings, inside => FileNode.Of(Path.Join(path, inside)) is not null) is { } tool)
            {
                found.Add(new BuildFolder(path, tool));
                return;
            }
            // Inside these there is nothing of the project's own.
            if (name is ".git" or "node_modules" or ".Trash")
            {
                return;
            }
            onFolder?.Invoke(path);
            var names = DiskUsage.Names(path);
            var inside = names.ToHashSet(StringComparer.Ordinal);
            foreach (var child in names.Order(StringComparer.Ordinal))
            {
                if (shouldStop?.Invoke() == true)
                {
                    return;
                }
                var childPath = Path.Join(path, child);
                if (IsFolder(childPath))
                {
                    Look(childPath, inside);
                }
            }
        }

        var parent = Path.GetDirectoryName(root);
        Look(root, (parent is null ? [] : DiskUsage.Names(parent)).ToHashSet(StringComparer.Ordinal));
        return found;
    }

    /// <summary>The folders of Xcode's DerivedData, one a project.</summary>
    public static IReadOnlyList<BuildFolder> XcodeDerivedData(string? home = null)
    {
        var folder = Path.Combine(home ?? Paths.Home, "Library", "Developer", "Xcode", "DerivedData");
        return DiskUsage.Names(folder).Order(StringComparer.Ordinal)
            .Select(name => Path.Combine(folder, name))
            .Where(Directory.Exists)
            .Select(path => new BuildFolder(path, "Xcode"))
            .ToList();
    }

    /// <summary>
    /// The name of the project of a folder of DerivedData: what comes
    /// before the hash Xcode adds (<c>Bifora-abcdefgh…</c> is Bifora).
    /// </summary>
    public static string DerivedDataProject(string name)
    {
        var dash = name.LastIndexOf('-');
        return dash < 0 || name.Length - dash <= 20 ? name : name[..dash];
    }
}
