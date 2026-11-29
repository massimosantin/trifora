namespace Trifora.Core.Tests;

/// <summary>Bifora's FuzzyMatchTests.swift, and the files Go to File reads.</summary>
public class FuzzyMatchTests
{
    [Fact]
    public void Matches_letters_in_order()
    {
        Assert.Equal([15, 20, 24], FuzzyMatch.Match("pvc", "Sources/Bifora/PanelViewController.swift")?.Positions);
        Assert.NotNull(FuzzyMatch.Match("PVC", "Sources/Bifora/PanelViewController.swift"));
        Assert.Null(FuzzyMatch.Match("cvp", "Sources/Bifora/PanelViewController.swift"));
        Assert.Null(FuzzyMatch.Match("x", "abc"));
        // Spaces are ignored.
        Assert.NotNull(FuzzyMatch.Match("panel view", "Sources/Bifora/PanelViewController.swift"));
        // Letters across folders when the file name alone has not them all.
        Assert.NotNull(FuzzyMatch.Match("tcore", "Tests/BiforaCoreTests/CoreTests.swift"));
        Assert.Equal(0, FuzzyMatch.Match("", "anything")?.Score);
        // Windows' separator ends a folder too.
        Assert.Equal([15, 20, 24], FuzzyMatch.Match("pvc", "Sources\\Bifora\\PanelViewController.swift")?.Positions);
    }

    [Fact]
    public void Ranks_what_was_meant_first()
    {
        string[] paths = ["Sources/Bifora/Preview/vc.txt", "Sources/Bifora/PanelViewController.swift", "docs/private/viewer-config.md", "Sources/Bifora/PanelViews.swift"];
        Assert.Equal("Sources/Bifora/PanelViewController.swift", FuzzyMatch.Rank("pvc", paths)[0].Path);
        // In the name beats in the folders.
        Assert.Equal("src/ViewerWindow.swift", FuzzyMatch.Rank("viewer", ["viewer/a.txt", "src/ViewerWindow.swift"])[0].Path);
        // Letters in a row beat scattered ones.
        Assert.Equal("main.swift", FuzzyMatch.Rank("main", ["m_a_i_n.txt", "main.swift"])[0].Path);
        // The same match in a shorter path first.
        Assert.Equal(["README.md", "docs/old/README.md"], FuzzyMatch.Rank("readme", ["docs/old/README.md", "README.md"]).Select(r => r.Path));
        Assert.Equal(10, FuzzyMatch.Rank("a", Enumerable.Range(0, 500).Select(i => $"f{i}a.txt"), limit: 10).Count);
    }

    [Fact]
    public void Lists_the_files_of_a_folder_without_hidden_ones_and_dependencies()
    {
        using var box = new Sandbox();
        box.File("docs/a.md");
        box.File("src/Main.cs");
        box.File(".hidden/x.txt");
        box.File("src/.env");
        box.File("node_modules/lib/index.js");
        var files = ProjectFiles.List(box.Root, cancel: TestContext.Current.CancellationToken).Select(p => p.Replace('\\', '/'));
        Assert.Equal(["docs/a.md", "src/Main.cs"], files);
        Assert.Single(ProjectFiles.List(box.Root, limit: 1, cancel: TestContext.Current.CancellationToken));
    }
}
