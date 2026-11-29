using System.Globalization;

namespace Trifora.Core;

/// <summary>
/// What Change Attributes does to files: dates, permission bits (the
/// attributes on Windows), owner, group and tags; whatever is left null, or
/// a bit left unchanged, stays as each file has it.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>Attributes.swift</c>, as the rest of this file.
/// The permission bits apply on macOS and Linux, the attributes on Windows,
/// where there are no permission bits; the owner and the group change only
/// on macOS and Linux. Tags are kept in the model, but Trifora does not
/// write Finder tags (see docs/PARITY.md).
/// </remarks>
public sealed record AttributeChange
{
    public DateTime? Modified { get; init; }

    /// <summary>The date of creation: set on Windows and macOS; Linux cannot change it.</summary>
    public DateTime? Created { get; init; }

    /// <summary>The bits to set (of 0o7777); the others stay.</summary>
    public int SetBits { get; init; }

    /// <summary>The bits to clear (of 0o7777); the others stay.</summary>
    public int ClearBits { get; init; }

    /// <summary>On Windows, the attributes to give (of <see cref="ChangeAttributes.WindowsAttributes"/>).</summary>
    public FileAttributes SetAttributes { get; init; }

    /// <summary>On Windows, the attributes to take away.</summary>
    public FileAttributes ClearAttributes { get; init; }

    public IReadOnlyList<string> AddTags { get; init; } = [];
    public IReadOnlyList<string> RemoveTags { get; init; } = [];

    /// <summary>The user the files are given, by number (macOS and Linux).</summary>
    public uint? Owner { get; init; }

    /// <summary>The group the files are given, by number (macOS and Linux).</summary>
    public uint? Group { get; init; }

    /// <summary>Folders pass the change to everything inside them.</summary>
    public bool Recursive { get; init; }

    public bool IsEmpty =>
        Modified is null && Created is null && SetBits == 0 && ClearBits == 0
        && SetAttributes == 0 && ClearAttributes == 0
        && AddTags.Count == 0 && RemoveTags.Count == 0 && !ChangesOwnership;

    public bool ChangesOwnership => Owner is not null || Group is not null;

    /// <summary>The same change without the owner and the group.</summary>
    public AttributeChange WithoutOwnership => this with { Owner = null, Group = null };

    /// <summary>The permission bits of a file once changed.</summary>
    public int Mode(int old) => ((old & ~ClearBits) | SetBits) & 0xFFF;

    /// <summary>The attributes of a file on Windows once changed.</summary>
    public FileAttributes Attributes(FileAttributes old) => (old & ~ClearAttributes) | SetAttributes;

    /// <summary>The tags of a file once changed, in their order, the new ones last.</summary>
    public IReadOnlyList<string> Tags(IEnumerable<string> old)
    {
        var kept = old.Where(t => !RemoveTags.Contains(t)).ToList();
        return kept.Concat(AddTags.Where(t => !kept.Contains(t))).ToList();
    }
}

/// <summary>What the files have in common, to fill the form: a value they share, or null when they differ.</summary>
public sealed record SharedAttributes
{
    public DateTime? Modified { get; init; }
    public DateTime? Created { get; init; }

    /// <summary>
    /// For each of the 12 bits: true when every file has it, false when
    /// none has it, null when they differ. Empty on Windows.
    /// </summary>
    public IReadOnlyDictionary<int, bool?> Bits { get; init; } = new Dictionary<int, bool?>();

    /// <summary>The same for the attributes of Windows; empty elsewhere.</summary>
    public IReadOnlyDictionary<FileAttributes, bool?> Attributes { get; init; } = new Dictionary<FileAttributes, bool?>();

    /// <summary>The tags every file has.</summary>
    public IReadOnlyList<string> CommonTags { get; init; } = [];

    /// <summary>The tags only some have.</summary>
    public IReadOnlyList<string> SomeTags { get; init; } = [];

    /// <summary>The user of every file, when they all have the same (macOS and Linux).</summary>
    public uint? Owner { get; init; }

    /// <summary>The group of every file, when they all have the same (macOS and Linux).</summary>
    public uint? Group { get; init; }
}

/// <summary>A user or a group of this computer.</summary>
/// <param name="FullName">The full name of a user; empty for a group.</param>
public sealed record Account(uint Id, string Name, string FullName = "")
{
    /// <summary>The user running Trifora; null on Windows, which has no user numbers.</summary>
    public static uint? CurrentUserId => OperatingSystem.IsWindows() ? null : UnixNative.GetUid();

    /// <summary>The groups the user running Trifora is in: those a file can be given without an administrator.</summary>
    public static IReadOnlyList<uint> CurrentGroupIds() => OperatingSystem.IsWindows() ? [] : UnixNative.CurrentGroups();

    /// <summary>
    /// The people of this computer and root, without the accounts the system
    /// keeps for its services (<c>_www</c>, <c>daemon</c>…); those in
    /// <paramref name="keep"/> stay whatever they are. Empty on Windows.
    /// </summary>
    public static IReadOnlyList<Account> Users(IReadOnlySet<uint>? keep = null)
    {
        if (OperatingSystem.IsWindows())
        {
            return [];
        }
        // People start from 500 on macOS, from 1000 on Linux.
        var first = OperatingSystem.IsMacOS() ? 500u : 1000u;
        var found = new List<Account>();
        foreach (var (uid, name, fullName) in UnixNative.AllUsers())
        {
            var person = uid == 0 || (uid >= first && uid < 65534 && !name.StartsWith('_'));
            if ((keep?.Contains(uid) == true || person) && !found.Any(a => a.Id == uid))
            {
                found.Add(new Account(uid, name, fullName));
            }
        }
        // root last.
        return found.OrderBy(a => a.Id == 0 ? 1 : 0).ThenBy(a => a.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The groups, without those macOS keeps for its services (<c>_</c>
    /// names); those in <paramref name="keep"/> stay whatever they are. Empty on Windows.
    /// </summary>
    public static IReadOnlyList<Account> Groups(IReadOnlySet<uint>? keep = null)
    {
        if (OperatingSystem.IsWindows())
        {
            return [];
        }
        var found = new List<Account>();
        foreach (var (gid, name) in UnixNative.AllGroups())
        {
            if ((keep?.Contains(gid) == true || !name.StartsWith('_')) && !found.Any(a => a.Id == gid))
            {
                found.Add(new Account(gid, name));
            }
        }
        found.Sort((a, b) => DirectoryListing.CompareNames(a.Name, b.Name));
        return found;
    }

    public static string? UserName(uint uid) => OperatingSystem.IsWindows() ? null : UnixNative.UserName(uid);

    public static string? GroupName(uint gid) => OperatingSystem.IsWindows() ? null : UnixNative.GroupName(gid);
}

/// <summary>Reads and changes the attributes of files, for Change Attributes.</summary>
public static class ChangeAttributes
{
    /// <summary>The nine permission bits, owner's first: <c>rwxrwxrwx</c>.</summary>
    public static IReadOnlyList<int> PermissionBits { get; } = [0x100, 0x80, 0x40, 0x20, 0x10, 0x8, 0x4, 0x2, 0x1];

    /// <summary>Set-user-ID, set-group-ID and sticky.</summary>
    public static IReadOnlyList<int> SpecialBits { get; } = [0x800, 0x400, 0x200];

    /// <summary>The attributes of Windows the form offers.</summary>
    public static IReadOnlyList<FileAttributes> WindowsAttributes { get; } =
        [FileAttributes.ReadOnly, FileAttributes.Hidden, FileAttributes.System, FileAttributes.Archive];

    public static SharedAttributes Shared(IReadOnlyList<string> paths)
    {
        var modified = new List<DateTime?>();
        var created = new List<DateTime?>();
        var modes = new List<int>();
        var attributes = new List<FileAttributes>();
        var owners = new List<uint?>();
        var groups = new List<uint?>();
        foreach (var path in paths)
        {
            if (OperatingSystem.IsWindows())
            {
                FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
                var exists = info.Exists;
                modified.Add(exists ? info.LastWriteTimeUtc : null);
                created.Add(exists ? info.CreationTimeUtc : null);
                attributes.Add(exists ? info.Attributes : 0);
                owners.Add(null);
                groups.Add(null);
            }
            else
            {
                var status = UnixNative.LStat(path);
                modified.Add(status?.Modified);
                created.Add(status?.Created);
                modes.Add(status?.Mode ?? 0);
                owners.Add(status?.Owner);
                groups.Add(status?.Group);
            }
        }

        static T? Same<T>(List<T?> values) where T : struct =>
            values.Count > 0 && values.All(v => Nullable.Equals(v, values[0])) ? values[0] : null;
        static bool? Every(int set, int count) => set == count ? true : set == 0 ? false : null;

        var bits = new Dictionary<int, bool?>();
        if (!OperatingSystem.IsWindows())
        {
            foreach (var bit in PermissionBits.Concat(SpecialBits))
            {
                bits[bit] = Every(modes.Count(m => (m & bit) != 0), modes.Count);
            }
        }
        var flags = new Dictionary<FileAttributes, bool?>();
        if (OperatingSystem.IsWindows())
        {
            foreach (var flag in WindowsAttributes)
            {
                flags[flag] = Every(attributes.Count(a => a.HasFlag(flag)), attributes.Count);
            }
        }
        return new SharedAttributes
        {
            Modified = Same(modified),
            Created = Same(created),
            Bits = bits,
            Attributes = flags,
            Owner = Same(owners),
            Group = Same(groups),
        };
    }

    /// <summary>
    /// Changes every file (and, recursively, what folders hold); returns
    /// how many items were changed. Stops at the first that cannot be.
    /// </summary>
    public static int Apply(AttributeChange change, IReadOnlyList<string> paths)
    {
        var count = 0;
        void One(string path)
        {
            if (FileNode.Of(path) is not { } node)
            {
                throw new FileNotFoundException(Texts.L("«%@» non esiste.", Path.GetFileName(path)), path);
            }
            // The owner first: changing it may take the set-id bits away.
            if (change.ChangesOwnership && !OperatingSystem.IsWindows())
            {
                UnixNative.ChangeOwner(path, change.Owner, change.Group);
            }
            var isDirectory = node.Kind == NodeKind.Directory;
            if (change.Modified is { } modified)
            {
                if (isDirectory)
                {
                    Directory.SetLastWriteTimeUtc(path, modified);
                }
                else
                {
                    File.SetLastWriteTimeUtc(path, modified);
                }
            }
            if (change.Created is { } created && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()))
            {
                if (isDirectory)
                {
                    Directory.SetCreationTimeUtc(path, created);
                }
                else
                {
                    File.SetCreationTimeUtc(path, created);
                }
            }
            // A link's own bits cannot be changed everywhere, and changing
            // them through it would reach out of the folders chosen.
            if ((change.SetBits != 0 || change.ClearBits != 0) && !OperatingSystem.IsWindows() && node.Kind != NodeKind.Symlink)
            {
                File.SetUnixFileMode(path, (UnixFileMode)change.Mode((int)File.GetUnixFileMode(path)));
            }
            if ((change.SetAttributes != 0 || change.ClearAttributes != 0) && OperatingSystem.IsWindows())
            {
                File.SetAttributes(path, change.Attributes(File.GetAttributes(path)));
            }
            count++;
        }

        foreach (var path in paths)
        {
            // Inside first, so that a folder losing its x bit is changed last.
            if (change.Recursive && FileNode.Of(path) is { Kind: NodeKind.Directory })
            {
                var inner = Directory.EnumerateFileSystemEntries(path, "*", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    AttributesToSkip = 0,
                    IgnoreInaccessible = false,
                }).ToList();
                for (var i = inner.Count - 1; i >= 0; i--)
                {
                    One(inner[i]);
                }
            }
            One(path);
        }
        return count;
    }

    /// <summary>
    /// Whether an error of <see cref="Apply"/> means that only an
    /// administrator may do it: giving a file to someone else, or to a group
    /// one is not in.
    /// </summary>
    public static bool NeedsAdministrator(Exception error) =>
        error is UnauthorizedAccessException || error.InnerException is UnauthorizedAccessException;

    /// <summary>
    /// The arguments of <c>chown</c> that give <paramref name="paths"/> the
    /// owner and the group of <paramref name="change"/> (into folders when it
    /// is recursive; links are changed themselves, not followed).
    /// </summary>
    public static IReadOnlyList<string>? ChownArguments(AttributeChange change, IReadOnlyList<string> paths)
    {
        if (!change.ChangesOwnership || paths.Count == 0)
        {
            return null;
        }
        var who = (change.Owner?.ToString(CultureInfo.InvariantCulture) ?? "")
            + (change.Group is { } group ? ":" + group.ToString(CultureInfo.InvariantCulture) : "");
        string[] options = change.Recursive ? ["-R", "-P"] : ["-h"];
        return [.. options, who, "--", .. paths];
    }
}
