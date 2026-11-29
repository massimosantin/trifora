namespace Trifora.Core;

/// <summary>One row of a panel: a file, a directory, or the ".." entry.</summary>
/// <remarks>Ported from Bifora's <c>FileItem.swift</c>.</remarks>
public sealed record FileItem
{
    public required string Path { get; init; }
    public required string Name { get; init; }

    /// <summary>True for directories and for symlinks that point to a directory.</summary>
    public required bool IsDirectory { get; init; }

    public bool IsSymlink { get; init; }
    public bool IsHidden { get; init; }

    /// <summary>Logical size in bytes; 0 for directories.</summary>
    public long Size { get; init; }

    public DateTime? Modified { get; init; }
    public bool IsParentEntry { get; init; }

    /// <summary>A member of an archive: its <see cref="Path"/> is the archive's followed by the path inside it.</summary>
    public bool InArchive { get; init; }

    /// <summary>Owner, permissions, other dates…: only when a column shows them.</summary>
    public FileDetails? Details { get; init; }

    /// <summary>The ".." entry shown at the top of every directory except the root.</summary>
    public static FileItem ParentEntry(string directory) => new()
    {
        Path = System.IO.Path.GetDirectoryName(System.IO.Path.TrimEndingDirectorySeparator(directory)) ?? directory,
        Name = "..",
        IsDirectory = true,
        IsParentEntry = true,
    };

    /// <summary>Directories you enter with Enter.</summary>
    public bool IsNavigable => IsDirectory;

    /// <summary>Name without extension (the whole name for directories and dotfiles).</summary>
    public string BaseName => SplitName().Base;

    /// <summary>Extension without the dot; empty for directories and dotfiles.</summary>
    public string Extension => SplitName().Ext;

    private (string Base, string Ext) SplitName()
    {
        if (IsNavigable || IsParentEntry)
        {
            return (Name, "");
        }
        var dot = Name.LastIndexOf('.');
        if (dot <= 0 || dot == Name.Length - 1)
        {
            return (Name, "");
        }
        return (Name[..dot], Name[(dot + 1)..]);
    }
}
