namespace Trifora.Core.Tests;

/// <summary>A scratch directory removed when the test ends.</summary>
/// <remarks>Same role as the Sandbox in Bifora's CoreTests.swift; paths use '/' and work on every system.</remarks>
internal sealed class Sandbox : IDisposable
{
    public string Root { get; } = Paths.Standardize(Directory.CreateTempSubdirectory("TriforaTests-").FullName);

    public string PathOf(string relative) =>
        relative.Length == 0 ? Root : Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public string File(string relative, string content = "x")
    {
        var target = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        System.IO.File.WriteAllText(target, content);
        return target;
    }

    public string Dir(string relative) => Directory.CreateDirectory(PathOf(relative)).FullName;

    public string? Read(string relative) =>
        System.IO.File.Exists(PathOf(relative)) ? System.IO.File.ReadAllText(PathOf(relative)) : null;

    public bool Exists(string relative) => FileNode.Of(PathOf(relative)) is not null;

    /// <summary>The names in a folder, sorted.</summary>
    public IReadOnlyList<string> Names(string relative = "") =>
        Directory.EnumerateFileSystemEntries(PathOf(relative)).Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal).ToList();

    /// <summary>Makes a symbolic link, or skips the test where the system does not allow it.</summary>
    public void Link(string relative, string target)
    {
        try
        {
            var link = PathOf(relative);
            // Windows does not follow a link whose target is written with "/".
            target = target.Replace('/', Path.DirectorySeparatorChar);
            var resolved = Path.IsPathFullyQualified(target) ? target : Path.Combine(Path.GetDirectoryName(link)!, target);
            // Windows tells links to folders from links to files.
            if (Directory.Exists(resolved))
            {
                Directory.CreateSymbolicLink(link, target);
            }
            else
            {
                System.IO.File.CreateSymbolicLink(link, target);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Windows without Developer Mode cannot create symlinks.
            Assert.Skip("Symlinks are not available here: " + e.Message);
        }
    }

    public void Dispose()
    {
        try
        {
            FileOperation.DeleteItem(Root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Leftovers in the temporary folder are harmless.
        }
    }
}
