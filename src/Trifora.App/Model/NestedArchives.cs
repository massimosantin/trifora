using Trifora.Core;

namespace Trifora.App.Model;

/// <summary>
/// Archives found inside archives, or on a server or in a container. To be
/// entered, such an archive is copied into a temporary folder, and the panel
/// shows that copy; leaving it goes back where it was found (the folder of
/// the outer archive, or of the server, with the cursor on it), not to the
/// temporary folder, and the copy is deleted as soon as no tab shows it.
/// </summary>
/// <remarks>The archives of a server as Bifora's <c>enterArchiveCopy</c> (3160c09).</remarks>
public sealed class NestedArchives
{
    private sealed record Origin(string Folder, string Copy, string Directory, string Name);

    private readonly List<Origin> _origins = [];

    /// <summary>Where the copies go: a folder of their own under the system's temporary folder.</summary>
    public static string Root { get; } = Path.Combine(Path.GetTempPath(), "Trifora", "archives");

    /// <summary>Whether a path is one of these copies or inside one: such archives cannot be changed, since changing the copy would change nothing.</summary>
    public static bool IsCopy(string path) => Paths.IsInside(path, Path.Combine(Path.GetTempPath(), "Trifora"));

    /// <summary>A copy taken out into <paramref name="folder"/>, found as <paramref name="name"/> in <paramref name="directory"/> (a folder here, or the address of one on a server).</summary>
    public void Add(string folder, string copy, string directory, string name) =>
        _origins.Add(new Origin(Paths.Standardize(folder), Paths.Standardize(copy), RemoteLocation.IsAddress(directory) ? directory : Paths.Standardize(directory), name));

    /// <summary>
    /// The path a header shows for <paramref name="directory"/>: inside the copy
    /// of an archive of a server, the address of the archive there and the
    /// folder inside it; null for any other.
    /// </summary>
    public string? Shown(string directory)
    {
        for (var i = _origins.Count - 1; i >= 0; i--)
        {
            var origin = _origins[i];
            if (RemoteLocation.Parse(origin.Directory) is { } server && RemoteLocation.IsAddress(origin.Directory)
                && Paths.IsInside(directory, origin.Copy))
            {
                var inside = directory.Length > origin.Copy.Length ? directory[origin.Copy.Length..].Replace('\\', '/') : "";
                return server.Child(origin.Name).DisplayAddress + inside;
            }
        }
        return null;
    }

    /// <summary>
    /// Where a panel goes instead of <paramref name="target"/>: where the
    /// archive was found, when the target is the temporary folder around its
    /// copy (going up from the copy), or inside a copy deleted since (going
    /// back in history). Null when the target can be shown as it is.
    /// </summary>
    public (string Directory, string Name)? Redirect(string target)
    {
        for (var i = _origins.Count - 1; i >= 0; i--)
        {
            var origin = _origins[i];
            if (!Paths.IsInside(target, origin.Folder))
            {
                continue;
            }
            if (Paths.IsInside(target, origin.Copy) && File.Exists(origin.Copy))
            {
                return null;
            }
            // The outer archive may itself be a copy that has gone.
            return Redirect(origin.Directory) ?? (origin.Directory, origin.Name);
        }
        return null;
    }

    /// <summary>The folder to remember for a tab: where its archive was found, when it shows a copy.</summary>
    public string Saved(string directory) => Redirect(directory) is { } found ? found.Directory
        : _origins.LastOrDefault(o => Paths.IsInside(directory, o.Folder)) is { } origin ? Saved(origin.Directory)
        : directory;

    /// <summary>Deletes the copies that no tab shows any more.</summary>
    public void Release(Func<string, bool> shown)
    {
        foreach (var origin in _origins)
        {
            if (Directory.Exists(origin.Folder) && !shown(origin.Folder))
            {
                Delete(origin.Folder);
            }
        }
    }

    /// <summary>Deletes every copy: Trifora is closing.</summary>
    public void DeleteAll()
    {
        foreach (var origin in _origins)
        {
            Delete(origin.Folder);
        }
    }

    private static void Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                FileOperation.DeleteItem(folder);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
