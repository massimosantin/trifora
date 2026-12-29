using static Trifora.Core.Texts;

namespace Trifora.Core;

/// <summary>A source and where it goes.</summary>
public sealed record TransferPair(string Source, string Destination);

/// <summary>Why an operation cannot even start, or a file cannot be handled.</summary>
/// <remarks>Ported from Bifora's <c>TransferPlan.swift</c>.</remarks>
public sealed class FileOperationException : IOException
{
    public enum Reason { EmptyDestination, SameFile, IntoItself, SpecialFile }

    public FileOperationException(Reason reason, string name = "")
        : base(Describe(reason, name))
    {
        Kind = reason;
        Name = name;
    }

    public FileOperationException() : this(Reason.EmptyDestination)
    {
    }

    public FileOperationException(string message) : base(message)
    {
        Name = "";
    }

    public FileOperationException(string message, Exception innerException) : base(message, innerException)
    {
        Name = "";
    }

    public Reason Kind { get; }
    public string Name { get; }

    private static string Describe(Reason reason, string name) => reason switch
    {
        Reason.EmptyDestination => L("Nessuna destinazione specificata."),
        Reason.SameFile => L("«%@»: origine e destinazione coincidono.", name),
        Reason.IntoItself => L("Non è possibile copiare o spostare la cartella «%@» dentro se stessa.", name),
        _ => L("«%@» è un file speciale (socket o dispositivo) e non può essere copiato.", name),
    };
}

public static class TransferPlan
{
    /// <summary>
    /// Turns what the user typed in the copy/move dialog into concrete
    /// source → destination pairs.
    /// </summary>
    /// <remarks>
    /// The typed path is a directory to copy <em>into</em> when it ends with a
    /// separator, already exists as a directory, or there is more than one
    /// source. Otherwise (single source) it is the new full name of the item.
    /// Relative paths are resolved against <paramref name="baseDirectory"/>;
    /// <c>~</c> is expanded.
    /// </remarks>
    public static IReadOnlyList<TransferPair> Resolve(IReadOnlyList<string> sources, string typed, string baseDirectory)
    {
        var trimmed = typed.Trim();
        if (trimmed.Length == 0 || sources.Count == 0)
        {
            throw new FileOperationException(FileOperationException.Reason.EmptyDestination);
        }

        var expanded = Paths.ExpandTilde(trimmed);
        var target = Paths.Standardize(Path.IsPathFullyQualified(expanded) ? expanded : Path.Combine(baseDirectory, expanded));
        var endsWithSeparator = trimmed.EndsWith('/') || trimmed.EndsWith(Path.DirectorySeparatorChar);
        var intoDirectory = endsWithSeparator || Directory.Exists(target) || sources.Count > 1;

        return sources.Select(source =>
        {
            var name = Paths.LastComponent(source);
            var destination = intoDirectory ? Path.Combine(target, name) : target;
            var from = Paths.Standardize(source);
            var to = Paths.Standardize(destination);
            if (string.Equals(from, to, StringComparison.Ordinal))
            {
                throw new FileOperationException(FileOperationException.Reason.SameFile, name);
            }
            if (Paths.IsInside(to, from) && !string.Equals(from, to, Paths.Comparison) || LiesInside(to, from))
            {
                throw new FileOperationException(FileOperationException.Reason.IntoItself, name);
            }
            return new TransferPair(source, destination);
        }).ToList();
    }

    /// <summary>
    /// True when moving <paramref name="source"/> to <paramref name="destination"/> would pour
    /// one folder into another. The same folder, its name in other capitals, is not.
    /// </summary>
    public static bool MergesFolders(string source, string destination) =>
        FileNode.Of(source) is { Kind: NodeKind.Directory } from && FileNode.Of(destination) is { Kind: NodeKind.Directory } to
        && !from.SameObject(to)
        // Where the disk gives no identity, the path tells.
        && !(to.Inode == 0 && string.Equals(Paths.Standardize(source), Paths.Standardize(destination), Paths.Comparison));

    /// <summary>
    /// True when one of the folders above <paramref name="destination"/> is the
    /// folder <paramref name="source"/> itself, even if reached by another
    /// spelling: through a symbolic link, or with other capitals.
    /// </summary>
    internal static bool LiesInside(string destination, string source)
    {
        if (FileNode.Of(source) is not { Kind: NodeKind.Directory } folder)
        {
            return false;
        }
        var real = RealPath(source);
        for (var above = Path.GetDirectoryName(Paths.Standardize(destination)); above is not null; above = Path.GetDirectoryName(above))
        {
            if (FileNode.Followed(above) is { } node && node.SameObject(folder))
            {
                return true;
            }
            if (Directory.Exists(above) && string.Equals(RealPath(above), real, Paths.Comparison))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The path with every symbolic link along it resolved, as far as it exists.</summary>
    public static string RealPath(string path)
    {
        var full = Paths.Standardize(path);
        var root = Path.GetPathRoot(full) ?? "";
        var current = root;
        foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(current, part);
            try
            {
                FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
                var target = info.ResolveLinkTarget(returnFinalTarget: true);
                // The target may itself lie under links: resolve it again.
                current = target is null ? next : RealPath(target.FullName);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                current = next;
            }
        }
        return current;
    }
}
