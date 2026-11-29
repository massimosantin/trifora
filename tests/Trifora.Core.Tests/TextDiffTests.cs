namespace Trifora.Core.Tests;

/// <summary>Ported from the TextDiffTests of Bifora's <c>ViewerTests.swift</c>.</summary>
public class TextDiffTests
{
    private static DiffRow Row(DiffRow.Kinds kind, int? left, int? right) => new(kind, left, right);

    [Fact]
    public void Lines_up_two_texts()
    {
        var diff = LineDiff.Compare(["a", "b", "c", "d", "e"], ["a", "B", "c", "e", "f"]);
        Assert.Equal([
            Row(DiffRow.Kinds.Same, 0, 0),
            Row(DiffRow.Kinds.Changed, 1, 1),
            Row(DiffRow.Kinds.Same, 2, 2),
            Row(DiffRow.Kinds.Removed, 3, null),
            Row(DiffRow.Kinds.Same, 4, 3),
            Row(DiffRow.Kinds.Added, null, 4),
        ], diff.Rows);
        Assert.Equal([1..2, 3..4, 5..6], diff.Blocks);
        Assert.Equal((1, 1, 1), diff.Counts);
        Assert.False(diff.IsIdentical);
    }

    [Fact]
    public void Compares_edge_cases()
    {
        Assert.Empty(LineDiff.Compare([], []).Rows);
        Assert.True(LineDiff.Compare(["a"], ["a"]).IsIdentical);
        Assert.Equal([Row(DiffRow.Kinds.Added, null, 0), Row(DiffRow.Kinds.Added, null, 1)], LineDiff.Compare([], ["x", "y"]).Rows);
        Assert.Equal([Row(DiffRow.Kinds.Removed, 0, null)], LineDiff.Compare(["x"], []).Rows);
        // More lines taken out than put in: the extra ones are removed.
        Assert.Equal([
            Row(DiffRow.Kinds.Same, 0, 0),
            Row(DiffRow.Kinds.Changed, 1, 1),
            Row(DiffRow.Kinds.Removed, 2, null),
            Row(DiffRow.Kinds.Removed, 3, null),
        ], LineDiff.Compare(["a", "x", "y", "z"], ["a", "w"]).Rows);
    }

    [Fact]
    public void Can_ignore_whitespace()
    {
        Assert.False(LineDiff.Compare(["if x {", "  y"], ["if  x {", "\ty"]).IsIdentical);
        Assert.True(LineDiff.Compare(["if x {", "  y"], ["if  x {", "\ty"], ignoringWhitespace: true).IsIdentical);
    }

    [Fact]
    public void Finds_the_changed_part_of_a_line()
    {
        var (left, right) = LineDiff.ChangedRanges("let count = 10", "let total = 10");
        Assert.Equal(4..9, left);
        Assert.Equal(4..9, right);
        var grown = LineDiff.ChangedRanges("abc", "abXc");
        Assert.Equal(2..2, grown.Left);
        Assert.Equal(2..3, grown.Right);
    }

    /// <summary>Not in Bifora: the alignment found is always a shortest one, whatever the texts.</summary>
    [Fact]
    public void Finds_a_shortest_alignment()
    {
        var random = new Random(7);
        for (var round = 0; round < 300; round++)
        {
            var left = Enumerable.Range(0, random.Next(0, 30)).Select(_ => "abcd"[random.Next(4)].ToString()).ToArray();
            var right = Enumerable.Range(0, random.Next(0, 30)).Select(_ => "abcd"[random.Next(4)].ToString()).ToArray();
            var rows = LineDiff.Compare(left, right).Rows;
            // Every line once, in order, and the same lines are the same.
            Assert.Equal(Enumerable.Range(0, left.Length), rows.Where(r => r.Left is not null).Select(r => r.Left!.Value));
            Assert.Equal(Enumerable.Range(0, right.Length), rows.Where(r => r.Right is not null).Select(r => r.Right!.Value));
            Assert.All(rows.Where(r => r.Kind == DiffRow.Kinds.Same), r => Assert.Equal(left[r.Left!.Value], right[r.Right!.Value]));
            Assert.Equal(LongestCommon(left, right), rows.Count(r => r.Kind == DiffRow.Kinds.Same));
        }
    }

    private static int LongestCommon(string[] a, string[] b)
    {
        var table = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
        {
            for (var j = b.Length - 1; j >= 0; j--)
            {
                table[i, j] = a[i] == b[j] ? table[i + 1, j + 1] + 1 : Math.Max(table[i + 1, j], table[i, j + 1]);
            }
        }
        return table[0, 0];
    }

    [Fact]
    public void Compares_bytes()
    {
        using var box = new Sandbox();
        var a = box.PathOf("a");
        var b = box.PathOf("b");
        var c = box.PathOf("c");
        File.WriteAllBytes(a, [1, 2, 3, 4]);
        File.WriteAllBytes(b, [1, 2, 3, 4]);
        File.WriteAllBytes(c, [1, 2, 9]);
        Assert.Null(FileBytes.FirstDifference(a, b));
        Assert.Equal(2, FileBytes.FirstDifference(a, c));
        File.WriteAllBytes(c, [1, 2]);
        Assert.Equal(2, FileBytes.FirstDifference(a, c));
        Assert.Equal(2, FileBytes.FirstDifference(c, a));
    }
}
