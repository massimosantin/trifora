namespace Trifora.Core.Tests;

/// <summary>A scratch directory removed when the test ends.</summary>
/// <remarks>Same role as the Sandbox in Bifora's CoreTests.swift.</remarks>
internal sealed class Sandbox : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("TriforaTests-").FullName;

    public string PathOf(string relative) => Path.Combine(Root, relative);

    public string File(string relative, string content = "x")
    {
        var target = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        System.IO.File.WriteAllText(target, content);
        return target;
    }

    public string Dir(string relative) => Directory.CreateDirectory(PathOf(relative)).FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Leftovers in the temporary folder are harmless.
        }
    }
}
