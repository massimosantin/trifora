namespace Trifora.Core;

/// <summary>Path helpers that behave the same on the three systems; <c>sftp://</c> and <c>docker://</c> addresses are paths too.</summary>
public static class Paths
{
    /// <summary>The user's home folder.</summary>
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Names compare without regard to case on Windows and macOS, exactly on Linux.</summary>
    public static StringComparison Comparison { get; } =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    public static StringComparer Comparer { get; } =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// An absolute path with <c>.</c> and <c>..</c> resolved and no trailing
    /// separator, except for a root (<c>/</c>, <c>C:\</c>).
    /// </summary>
    public static string Standardize(string path)
    {
        if (RemoteLocation.IsAddress(path))
        {
            return RemoteLocation.Parse(path)?.Address ?? path;
        }
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        if (root is not null && full.Length <= root.Length)
        {
            return root;
        }
        return Path.TrimEndingDirectorySeparator(full);
    }

    /// <summary>Replaces a leading <c>~</c> with the home folder.</summary>
    public static string ExpandTilde(string path)
    {
        if (path == "~")
        {
            return Home;
        }
        if (path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            // "~/.ssh/key" on Windows: the separators of the system throughout.
            return Path.Combine(Home, path[2..].Replace('/', Path.DirectorySeparatorChar));
        }
        return path;
    }

    /// <summary>Whether two paths name the same place, after standardizing them.</summary>
    public static bool Same(string a, string b) =>
        RemoteLocation.IsAddress(a) || RemoteLocation.IsAddress(b)
            ? string.Equals(Standardize(a), Standardize(b), StringComparison.Ordinal)
            : string.Equals(Standardize(a), Standardize(b), Comparison);

    /// <summary>The parent of a folder, or null at a root.</summary>
    public static string? Parent(string path)
    {
        if (RemoteLocation.IsAddress(path))
        {
            return RemoteLocation.Parse(path)?.Parent?.Address;
        }
        var standard = Standardize(path);
        return Path.GetDirectoryName(standard);
    }

    /// <summary>The last component, or the path itself for a root.</summary>
    public static string LastComponent(string path)
    {
        if (RemoteLocation.IsAddress(path))
        {
            return RemoteLocation.Parse(path)?.Name ?? path;
        }
        var standard = Standardize(path);
        var name = Path.GetFileName(standard);
        return string.IsNullOrEmpty(name) ? standard : name;
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or inside it.</summary>
    public static bool IsInside(string path, string folder)
    {
        if (RemoteLocation.IsAddress(path) || RemoteLocation.IsAddress(folder))
        {
            return RemoteLocation.Parse(path) is { } inner && RemoteLocation.Parse(folder) is { } outer && inner.IsInside(outer);
        }
        var p = Standardize(path);
        var f = Standardize(folder);
        if (string.Equals(p, f, Comparison))
        {
            return true;
        }
        var prefix = f.EndsWith(Path.DirectorySeparatorChar) ? f : f + Path.DirectorySeparatorChar;
        return p.StartsWith(prefix, Comparison);
    }
}
