namespace Trifora.Core.Tests;

public class MatchingTests
{
    [Fact]
    public void Matches_wildcards()
    {
        Assert.True(Wildcard.Matches("Photo.JPG", "*.jpg"));
        Assert.True(Wildcard.Matches("notes.txt", "*.md; *.txt"));
        Assert.True(Wildcard.Matches("Makefile", "*.*"));
        Assert.False(Wildcard.Matches("notes.txt", "*.md"));
        Assert.False(Wildcard.Matches("notes.txt", " ; "));
        Assert.True(Wildcard.Matches("a1.txt", "a[0-9].txt"));
        Assert.True(Wildcard.Matches("name with [brackets] *star.txt", "name with \\[brackets\\]*"));
    }

    [Fact]
    public void Quick_filter_looks_anywhere_or_by_pattern()
    {
        Assert.True(QuickFilter.Matches("Forecast.swift", "cast"));
        Assert.True(QuickFilter.Matches("Forecast.swift", "FORE"));
        Assert.True(QuickFilter.Matches("Città.txt", "citta"));
        Assert.False(QuickFilter.Matches("Station.swift", "cast"));
        Assert.True(QuickFilter.Matches("anything", "  "));
        Assert.True(QuickFilter.Matches("main.swift", "*.swift"));
        Assert.False(QuickFilter.Matches("main.ts", "*.swift"));
        Assert.True(QuickFilter.Matches("main.ts", "*.swift; *.ts"));
        Assert.True(QuickFilter.Matches("a1.txt", "a?.txt"));
    }
}
