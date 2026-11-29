using System.Globalization;
using System.Text;
using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>
/// What a panel can show of a file besides name, size and date: read only
/// when a column asks for it, so that the plain lists stay quick.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>FileDetails.swift</c>. On Windows there are no
/// permission bits, owner numbers or flags: <see cref="WindowsAttributes"/>
/// stand in for the permissions and <see cref="OwnerName"/> and
/// <see cref="GroupName"/> for the owner and the group. Dates are in UTC.
/// </remarks>
public sealed record FileDetails
{
    /// <summary>Type and permission bits, as <c>st_mode</c>; on Windows only the type.</summary>
    public int Mode { get; init; }

    public uint Owner { get; init; }
    public uint Group { get; init; }

    /// <summary>Number of hard links.</summary>
    public long Links { get; init; }

    /// <summary>The <c>chflags</c> flags (macOS only).</summary>
    public uint Flags { get; init; }

    /// <summary>
    /// Bytes taken on disk, which can differ from the size (sparse or
    /// compressed files, small files in whole blocks).
    /// </summary>
    public long Allocated { get; init; }

    public DateTime? Created { get; init; }
    public DateTime? Accessed { get; init; }

    /// <summary>Last change of the attributes (permissions, owner, links): <c>ctime</c>.</summary>
    public DateTime? Changed { get; init; }

    /// <summary>When the file was put in its folder (macOS only).</summary>
    public DateTime? Added { get; init; }

    public bool HasExtendedAttributes { get; init; }
    public bool HasAcl { get; init; }

    /// <summary>Where a symbolic link points, as written in the link.</summary>
    public string? LinkTarget { get; init; }

    /// <summary>True for a link whose target does not exist.</summary>
    public bool LinkIsBroken { get; init; }

    /// <summary>The kind of file in words: "PDF document".</summary>
    public string? Kind { get; init; }

    /// <summary>The tags of the Finder: not read by Trifora (see docs/PARITY.md).</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>The attributes of the file on Windows; null elsewhere.</summary>
    public FileAttributes? WindowsAttributes { get; init; }

    /// <summary>The names of the owner and of the group on Windows; null elsewhere, where they come from the numbers.</summary>
    public string? OwnerName { get; init; }

    public string? GroupName { get; init; }

    /// <summary>
    /// The details of the file at <paramref name="path"/> (of the link itself
    /// for a link) that <paramref name="columns"/> need; null when the file
    /// cannot be read.
    /// </summary>
    public static FileDetails? Read(string path, IReadOnlySet<SortKey> columns) =>
        OperatingSystem.IsWindows() ? ReadOnWindows(path, columns) : ReadOnUnix(path, columns);

    private static FileDetails? ReadOnUnix(string path, IReadOnlySet<SortKey> columns)
    {
        if (OperatingSystem.IsWindows() || UnixNative.LStat(path) is not { } status)
        {
            return null;
        }
        var details = new FileDetails
        {
            Mode = status.Mode,
            Owner = status.Owner,
            Group = status.Group,
            Links = status.Links,
            Flags = OperatingSystem.IsMacOS() ? status.Flags : 0,
            Allocated = status.OnDisk,
            Created = status.Created,
            Accessed = status.Accessed,
            Changed = status.Changed,
        };
        if (columns.Contains(SortKey.Permissions))
        {
            var (attributes, acl) = UnixNative.ExtendedAttributesAndAcl(path);
            details = details with { HasExtendedAttributes = attributes, HasAcl = acl };
        }
        if (details.IsSymlink && columns.Contains(SortKey.LinkTarget))
        {
            details = details with { LinkTarget = UnixNative.ReadLink(path), LinkIsBroken = FileNode.Followed(path) is null };
        }
        if (columns.Contains(SortKey.Added))
        {
            details = details with { Added = UnixNative.DateAdded(path) };
        }
        if (columns.Contains(SortKey.Kind))
        {
            details = details with { Kind = KindOf(Path.GetFileName(path), status.IsDirectory, status.IsSymlink) };
        }
        return details;
    }

    private static FileDetails? ReadOnWindows(string path, IReadOnlySet<SortKey> columns)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        FileSystemInfo info = new FileInfo(path);
        if (!info.Exists)
        {
            info = new DirectoryInfo(path);
            if (!info.Exists)
            {
                return null;
            }
        }
        var isLink = info.LinkTarget is not null;
        var isDirectory = info is DirectoryInfo;
        var native = WindowsNative.Stat(path);
        var details = new FileDetails
        {
            Mode = isLink ? 0xA000 : isDirectory ? 0x4000 : 0x8000,
            Links = native?.Links ?? 1,
            Allocated = native?.Allocated ?? (info is FileInfo file ? file.Length : 0),
            Created = info.CreationTimeUtc,
            Accessed = info.LastAccessTimeUtc,
            Changed = native?.Changed,
            WindowsAttributes = info.Attributes,
        };
        if (columns.Contains(SortKey.Owner) || columns.Contains(SortKey.Group))
        {
            var (owner, group) = WindowsNative.OwnerAndGroup(info);
            details = details with { OwnerName = owner, GroupName = group };
        }
        if (isLink && columns.Contains(SortKey.LinkTarget))
        {
            bool broken;
            try
            {
                broken = info.ResolveLinkTarget(returnFinalTarget: true) is not { Exists: true };
            }
            catch (IOException)
            {
                broken = true;
            }
            details = details with { LinkTarget = info.LinkTarget, LinkIsBroken = broken };
        }
        if (columns.Contains(SortKey.Kind))
        {
            details = details with { Kind = KindOf(info.Name, isDirectory && !isLink, isLink) };
        }
        return details;
    }

    /// <summary>
    /// The kind of an item in words, from its type and the extension of its
    /// name: "Folder", "PDF document". The systems' own descriptions (macOS's
    /// types, Windows' registry) are not reached from the core.
    /// </summary>
    public static string KindOf(string name, bool isDirectory, bool isSymlink)
    {
        if (isSymlink)
        {
            return L("Link simbolico");
        }
        if (isDirectory)
        {
            return L("Cartella");
        }
        var dot = name.LastIndexOf('.');
        return dot > 0 && dot < name.Length - 1
            ? L("Documento %@", name[(dot + 1)..].ToUpperInvariant())
            : L("Documento");
    }

    public bool IsSymlink => (Mode & 0xF000) == 0xA000;

    /// <summary>
    /// The permissions as <c>ls -l</c> writes them: <c>drwxr-xr-x@</c>, with
    /// <c>@</c> for extended attributes and <c>+</c> for an access control list.
    /// </summary>
    public string SymbolicPermissions
    {
        get
        {
            var text = new StringBuilder(11);
            text.Append((Mode & 0xF000) switch
            {
                0x4000 => 'd',
                0xA000 => 'l',
                0x1000 => 'p',
                0xC000 => 's',
                0x2000 => 'c',
                0x6000 => 'b',
                _ => '-',
            });
            (int Set, char On, char Off)[] special = [(0x800, 's', 'S'), (0x400, 's', 'S'), (0x200, 't', 'T')];
            int[] shifts = [6, 3, 0];
            for (var index = 0; index < 3; index++)
            {
                var bits = (Mode >> shifts[index]) & 0b111;
                text.Append((bits & 0b100) != 0 ? 'r' : '-');
                text.Append((bits & 0b010) != 0 ? 'w' : '-');
                var execute = (bits & 0b001) != 0;
                if ((Mode & special[index].Set) != 0)
                {
                    text.Append(execute ? special[index].On : special[index].Off);
                }
                else
                {
                    text.Append(execute ? 'x' : '-');
                }
            }
            if (HasExtendedAttributes)
            {
                text.Append('@');
            }
            else if (HasAcl)
            {
                text.Append('+');
            }
            return text.ToString();
        }
    }

    /// <summary>The permissions as a number: <c>755</c>, or <c>4755</c> with the special bits.</summary>
    public string OctalPermissions => Convert.ToString(Mode & 0xFFF, 8).PadLeft(3, '0');

    /// <summary>The attributes of Windows as Total Commander writes them: <c>rahs</c>, with <c>-</c> for each one missing.</summary>
    public static string AttributeLetters(FileAttributes attributes) => string.Concat(
        attributes.HasFlag(FileAttributes.ReadOnly) ? 'r' : '-',
        attributes.HasFlag(FileAttributes.Archive) ? 'a' : '-',
        attributes.HasFlag(FileAttributes.Hidden) ? 'h' : '-',
        attributes.HasFlag(FileAttributes.System) ? 's' : '-');

    /// <summary>What the Permissions column shows: the bits in the chosen style, or the attributes on Windows.</summary>
    public string Permissions(PermissionsStyle style) =>
        WindowsAttributes is { } attributes ? AttributeLetters(attributes)
        : style == PermissionsStyle.Octal ? OctalPermissions
        : SymbolicPermissions;

    /// <summary>What the Owner column shows.</summary>
    public string OwnerText(OwnerStyle style) =>
        OwnerName ?? (style == OwnerStyle.Number ? Owner.ToString(CultureInfo.InvariantCulture) : AccountNames.User(Owner));

    /// <summary>What the Group column shows.</summary>
    public string GroupText(OwnerStyle style) =>
        GroupName ?? (style == OwnerStyle.Number ? Group.ToString(CultureInfo.InvariantCulture) : AccountNames.Group(Group));

    private static readonly (uint Flag, string Name)[] FlagTable =
    [
        (0x1, "nodump"), (0x2, "uchg"), (0x4, "uappnd"), (0x8, "opaque"), (0x20, "compressed"),
        (0x8000, "hidden"), (0x10000, "arch"), (0x20000, "schg"), (0x40000, "sappnd"), (0x80000, "restricted"),
        (0x100000, "sunlnk"), (0x40000000, "dataless"),
    ];

    /// <summary>The flags as <c>ls -lO</c> names them, separated by commas; empty if none.</summary>
    public string FlagNames => string.Join(',', FlagTable.Where(f => (Flags & f.Flag) != 0).Select(f => f.Name));
}

/// <summary>How the Permissions column writes them.</summary>
public enum PermissionsStyle
{
    /// <summary>rwxr-xr-x</summary>
    Symbolic,
    /// <summary>755</summary>
    Octal,
}

/// <summary>How the Owner and Group columns write them.</summary>
public enum OwnerStyle { Name, Number }

/// <summary>The names of users and groups, asked to the system once each.</summary>
public static class AccountNames
{
    private static readonly Lock Gate = new();
    private static readonly Dictionary<uint, string> Users = [];
    private static readonly Dictionary<uint, string> Groups = [];

    /// <summary>The name of user <paramref name="uid"/>, or the number when the system has none.</summary>
    public static string User(uint uid) => Name(Users, uid, user: true);

    /// <summary>The name of group <paramref name="gid"/>, or the number when the system has none.</summary>
    public static string Group(uint gid) => Name(Groups, gid, user: false);

    private static string Name(Dictionary<uint, string> cache, uint id, bool user)
    {
        lock (Gate)
        {
            if (cache.TryGetValue(id, out var known))
            {
                return known;
            }
        }
        string? name = null;
        if (!OperatingSystem.IsWindows())
        {
            name = user ? UnixNative.UserName(id) : UnixNative.GroupName(id);
        }
        name ??= id.ToString(CultureInfo.InvariantCulture);
        lock (Gate)
        {
            cache[id] = name;
        }
        return name;
    }
}
