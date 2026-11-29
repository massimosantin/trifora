namespace Trifora.Core;

/// <summary>
/// One row of two files shown side by side: a line of each, or a line of
/// one facing a gap in the other.
/// </summary>
/// <param name="Left">Index of the line in the left file; null for a gap.</param>
/// <param name="Right">Index of the line in the right file; null for a gap.</param>
/// <remarks>Ported from Bifora's <c>TextDiff.swift</c>.</remarks>
public readonly record struct DiffRow(DiffRow.Kinds Kind, int? Left, int? Right)
{
    public enum Kinds
    {
        /// <summary>The same line on both sides.</summary>
        Same,
        /// <summary>A line of the left file replaced by a line of the right one.</summary>
        Changed,
        /// <summary>A line only the right file has.</summary>
        Added,
        /// <summary>A line only the left file has.</summary>
        Removed,
    }
}

/// <summary>The lines of two texts lined up, with what differs between them.</summary>
/// <remarks>
/// Ported from Bifora's <c>TextDiff.swift</c>. Bifora takes the differences
/// from Swift's <c>difference(from:)</c>; here they come from Myers'
/// algorithm in linear space, as in diff-match-patch. Both find the fewest
/// lines removed and added; where several alignments are equally short, the
/// two may choose a different one.
/// </remarks>
public sealed class LineDiff
{
    private LineDiff(IReadOnlyList<DiffRow> rows)
    {
        Rows = rows;
    }

    public IReadOnlyList<DiffRow> Rows { get; }

    /// <summary>The runs of rows that differ, to go from one to the next.</summary>
    public IReadOnlyList<Range> Blocks
    {
        get
        {
            var blocks = new List<Range>();
            int? start = null;
            for (var index = 0; index < Rows.Count; index++)
            {
                if (Rows[index].Kind == DiffRow.Kinds.Same)
                {
                    if (start is { } open)
                    {
                        blocks.Add(open..index);
                    }
                    start = null;
                }
                else
                {
                    start ??= index;
                }
            }
            if (start is { } last)
            {
                blocks.Add(last..Rows.Count);
            }
            return blocks;
        }
    }

    public bool IsIdentical => Rows.All(r => r.Kind == DiffRow.Kinds.Same);

    /// <summary>How many lines changed, were added and were removed.</summary>
    public (int Changed, int Added, int Removed) Counts
    {
        get
        {
            var counts = (Changed: 0, Added: 0, Removed: 0);
            foreach (var row in Rows)
            {
                switch (row.Kind)
                {
                    case DiffRow.Kinds.Changed:
                        counts.Changed++;
                        break;
                    case DiffRow.Kinds.Added:
                        counts.Added++;
                        break;
                    case DiffRow.Kinds.Removed:
                        counts.Removed++;
                        break;
                }
            }
            return counts;
        }
    }

    /// <summary>
    /// Lines up <paramref name="left"/> and <paramref name="right"/>. With
    /// <paramref name="ignoringWhitespace"/>, lines that differ only in
    /// spaces and tabs count as the same.
    /// </summary>
    public static LineDiff Compare(IReadOnlyList<string> left, IReadOnlyList<string> right, bool ignoringWhitespace = false)
    {
        // Lines as numbers: comparing numbers is what the algorithm does
        // most, and equal lines get equal numbers.
        var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
        int Number(string line)
        {
            var key = ignoringWhitespace
                ? string.Join(' ', line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
                : line;
            if (!numbers.TryGetValue(key, out var known))
            {
                known = numbers.Count;
                numbers[key] = known;
            }
            return known;
        }
        var a = left.Select(Number).ToArray();
        var b = right.Select(Number).ToArray();

        var removed = new bool[a.Length];
        var inserted = new bool[b.Length];
        Differences(a, 0, a.Length, b, 0, b.Length, removed, inserted);

        var rows = new List<DiffRow>(Math.Max(a.Length, b.Length));
        int i = 0, j = 0;
        while (i < a.Length || j < b.Length)
        {
            var removedRun = 0;
            while (i + removedRun < a.Length && removed[i + removedRun])
            {
                removedRun++;
            }
            var insertedRun = 0;
            while (j + insertedRun < b.Length && inserted[j + insertedRun])
            {
                insertedRun++;
            }
            if (removedRun == 0 && insertedRun == 0)
            {
                if (i >= a.Length || j >= b.Length)
                {
                    break;
                }
                rows.Add(new DiffRow(DiffRow.Kinds.Same, i, j));
                i++;
                j++;
                continue;
            }
            // Lines taken out facing lines put in are changed lines.
            var paired = Math.Min(removedRun, insertedRun);
            for (var k = 0; k < paired; k++)
            {
                rows.Add(new DiffRow(DiffRow.Kinds.Changed, i + k, j + k));
            }
            for (var k = paired; k < removedRun; k++)
            {
                rows.Add(new DiffRow(DiffRow.Kinds.Removed, i + k, null));
            }
            for (var k = paired; k < insertedRun; k++)
            {
                rows.Add(new DiffRow(DiffRow.Kinds.Added, null, j + k));
            }
            i += removedRun;
            j += insertedRun;
        }
        return new LineDiff(rows);
    }

    /// <summary>
    /// The part of two changed lines that differs: what is left once the
    /// characters they start and end with in common are set aside. In
    /// UTF-16 units, as .NET's strings count.
    /// </summary>
    public static (Range Left, Range Right) ChangedRanges(string left, string right)
    {
        var start = 0;
        while (start < left.Length && start < right.Length && left[start] == right[start])
        {
            start++;
        }
        var end = 0;
        while (end < left.Length - start && end < right.Length - start
            && left[left.Length - 1 - end] == right[right.Length - 1 - end])
        {
            end++;
        }
        return (start..(left.Length - end), start..(right.Length - end));
    }

    /// <summary>
    /// Marks the lines of <c>a[aStart..aEnd]</c> to remove and those of
    /// <c>b[bStart..bEnd]</c> to insert for the shortest way from one to
    /// the other.
    /// </summary>
    private static void Differences(int[] a, int aStart, int aEnd, int[] b, int bStart, int bEnd, bool[] removed, bool[] inserted)
    {
        // What both start and end with needs no search.
        while (aStart < aEnd && bStart < bEnd && a[aStart] == b[bStart])
        {
            aStart++;
            bStart++;
        }
        while (aStart < aEnd && bStart < bEnd && a[aEnd - 1] == b[bEnd - 1])
        {
            aEnd--;
            bEnd--;
        }
        if (aStart == aEnd || bStart == bEnd)
        {
            Array.Fill(removed, true, aStart, aEnd - aStart);
            Array.Fill(inserted, true, bStart, bEnd - bStart);
            return;
        }
        // A split at a corner would not make the problem smaller.
        if (MiddleSplit(a, aStart, aEnd, b, bStart, bEnd) is var (x, y)
            && (x, y) != (aStart, bStart) && (x, y) != (aEnd, bEnd))
        {
            Differences(a, aStart, x, b, bStart, y, removed, inserted);
            Differences(a, x, aEnd, b, y, bEnd, removed, inserted);
            return;
        }
        // Nothing in common.
        Array.Fill(removed, true, aStart, aEnd - aStart);
        Array.Fill(inserted, true, bStart, bEnd - bStart);
    }

    /// <summary>
    /// A point on a shortest path through the two ranges, about halfway:
    /// the paths searched from both ends meet there. The start of the
    /// ranges when they have nothing in common.
    /// </summary>
    private static (int X, int Y) MiddleSplit(int[] a, int aStart, int aEnd, int[] b, int bStart, int bEnd)
    {
        var n = aEnd - aStart;
        var m = bEnd - bStart;
        var maxD = (n + m + 1) / 2;
        var offset = maxD;
        var length = 2 * maxD + 2;
        var forward = new int[length];
        var backward = new int[length];
        Array.Fill(forward, -1);
        Array.Fill(backward, -1);
        forward[offset + 1] = 0;
        backward[offset + 1] = 0;
        var delta = n - m;
        // With an odd difference the paths meet going forward, else backward.
        var front = delta % 2 != 0;
        int k1Start = 0, k1End = 0, k2Start = 0, k2End = 0;
        for (var d = 0; d < maxD; d++)
        {
            for (var k1 = -d + k1Start; k1 <= d - k1End; k1 += 2)
            {
                var k1Offset = offset + k1;
                var x1 = k1 == -d || (k1 != d && forward[k1Offset - 1] < forward[k1Offset + 1])
                    ? forward[k1Offset + 1]
                    : forward[k1Offset - 1] + 1;
                var y1 = x1 - k1;
                while (x1 < n && y1 < m && a[aStart + x1] == b[bStart + y1])
                {
                    x1++;
                    y1++;
                }
                forward[k1Offset] = x1;
                if (x1 > n)
                {
                    k1End += 2; // off the right edge
                }
                else if (y1 > m)
                {
                    k1Start += 2; // off the bottom edge
                }
                else if (front)
                {
                    var k2Offset = offset + delta - k1;
                    if (k2Offset >= 0 && k2Offset < length && backward[k2Offset] != -1 && x1 >= n - backward[k2Offset])
                    {
                        return (aStart + x1, bStart + y1);
                    }
                }
            }
            for (var k2 = -d + k2Start; k2 <= d - k2End; k2 += 2)
            {
                var k2Offset = offset + k2;
                var x2 = k2 == -d || (k2 != d && backward[k2Offset - 1] < backward[k2Offset + 1])
                    ? backward[k2Offset + 1]
                    : backward[k2Offset - 1] + 1;
                var y2 = x2 - k2;
                while (x2 < n && y2 < m && a[aEnd - 1 - x2] == b[bEnd - 1 - y2])
                {
                    x2++;
                    y2++;
                }
                backward[k2Offset] = x2;
                if (x2 > n)
                {
                    k2End += 2;
                }
                else if (y2 > m)
                {
                    k2Start += 2;
                }
                else if (!front)
                {
                    var k1Offset = offset + delta - k2;
                    if (k1Offset >= 0 && k1Offset < length && forward[k1Offset] != -1)
                    {
                        var x1 = forward[k1Offset];
                        var y1 = offset + x1 - k1Offset;
                        if (x1 >= n - x2)
                        {
                            return (aStart + x1, bStart + y1);
                        }
                    }
                }
            }
        }
        return (aStart, bStart);
    }
}

/// <summary>Compares two files byte by byte.</summary>
/// <remarks>Ported from Bifora's <c>TextDiff.swift</c>.</remarks>
public static class FileBytes
{
    private const int Chunk = 1 << 20;

    /// <summary>
    /// The offset of the first byte that differs; null when the files are
    /// the same. A file that is the start of the other differs where it ends.
    /// </summary>
    public static long? FirstDifference(string a, string b, Func<bool>? shouldStop = null)
    {
        using var first = Open(a);
        using var second = Open(b);
        var x = new byte[Chunk];
        var y = new byte[Chunk];
        long offset = 0;
        while (shouldStop?.Invoke() != true)
        {
            var readX = first.ReadAtLeast(x, Chunk, throwOnEndOfStream: false);
            var readY = second.ReadAtLeast(y, Chunk, throwOnEndOfStream: false);
            if (readX == 0 && readY == 0)
            {
                return null;
            }
            var common = x.AsSpan(0, readX).CommonPrefixLength(y.AsSpan(0, readY));
            if (common < readX || common < readY)
            {
                return offset + common;
            }
            offset += readX;
        }
        return null;
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 0, FileOptions.SequentialScan);
}
