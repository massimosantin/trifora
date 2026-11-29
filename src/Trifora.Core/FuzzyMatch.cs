namespace Trifora.Core;

/// <summary>A path that matches what was typed, and how well.</summary>
/// <param name="Positions">The characters of the path that matched the letters typed, as offsets in the string.</param>
public sealed record FuzzyResult(string Path, int Score, IReadOnlyList<int> Positions)
{
    public bool Equals(FuzzyResult? other) =>
        other is not null && Path == other.Path && Score == other.Score && Positions.SequenceEqual(other.Positions);

    public override int GetHashCode() => HashCode.Combine(Path, Score, Positions.Count);
}

/// <summary>
/// Matching a few letters against paths, as the quick open of an editor
/// does: the letters must come in order, not next to each other; matches in
/// the file name, at the start of words and in a row count more.
/// </summary>
/// <remarks>
/// Ported from Bifora's <c>FuzzyMatch.swift</c>. Bifora counts in grapheme
/// clusters, Trifora in UTF-16 characters: the same for the paths people type
/// letters of. Both '/' and '\' separate folders.
/// </remarks>
public static class FuzzyMatch
{
    /// <summary>How <paramref name="query"/> matches <paramref name="path"/>; null when it does not. Spaces in the query are ignored, capitals too.</summary>
    public static FuzzyResult? Match(string query, string path)
    {
        var letters = query.ToLowerInvariant().Where(c => !char.IsWhiteSpace(c)).ToArray();
        if (letters.Length == 0)
        {
            return new FuzzyResult(path, 0, []);
        }
        var lower = path.ToLowerInvariant();
        var nameStart = path.LastIndexOfAny(['/', '\\']) + 1;

        // Within the file name if it can be, else over the whole path.
        if (Window(letters, lower, nameStart) is { } inName)
        {
            return new FuzzyResult(path, Score(inName, path, nameStart) + 60, inName);
        }
        return Window(letters, lower, 0) is { } positions ? new FuzzyResult(path, Score(positions, path, nameStart), positions) : null;
    }

    /// <summary>
    /// Where the letters are, as fzf finds them: forward to the first place
    /// where they all are, then back from its end to the shortest stretch.
    /// </summary>
    private static int[]? Window(char[] letters, string text, int start)
    {
        var matched = 0;
        var end = -1;
        for (var index = start; index < text.Length; index++)
        {
            if (text[index] == letters[matched])
            {
                matched++;
                if (matched == letters.Length)
                {
                    end = index;
                    break;
                }
            }
        }
        if (end < 0)
        {
            return null;
        }
        var positions = new int[letters.Length];
        var letter = letters.Length - 1;
        for (var index = end; letter >= 0 && index >= start; index--)
        {
            if (text[index] == letters[letter])
            {
                positions[letter] = index;
                letter--;
            }
        }
        return positions;
    }

    private static bool IsBoundary(string text, int index)
    {
        if (index == 0)
        {
            return true;
        }
        var previous = text[index - 1];
        return "/\\_-. ".Contains(previous, StringComparison.Ordinal) || (char.IsLower(previous) && char.IsUpper(text[index]));
    }

    private static int Score(int[] positions, string text, int nameStart)
    {
        var score = 0;
        var previous = -2;
        foreach (var position in positions)
        {
            score += 16;
            if (IsBoundary(text, position))
            {
                score += 10;
            }
            if (position == previous + 1)
            {
                score += 14;
            }
            if (position == nameStart)
            {
                score += 12;
            }
            previous = position;
        }
        // A shorter stretch, and a shorter path, are closer to what was meant.
        score -= positions[^1] - positions[0] + 1 - positions.Length;
        score -= text.Length / 8;
        return score;
    }

    /// <summary>The paths that match, best first, at most <paramref name="limit"/> of them.</summary>
    public static IReadOnlyList<FuzzyResult> Rank(string query, IEnumerable<string> paths, int limit = 100)
    {
        var results = paths.Select(p => Match(query, p)).OfType<FuzzyResult>().ToList();
        results.Sort((a, b) =>
        {
            if (a.Score != b.Score)
            {
                return b.Score.CompareTo(a.Score);
            }
            if (a.Path.Length != b.Path.Length)
            {
                return a.Path.Length.CompareTo(b.Path.Length);
            }
            return string.CompareOrdinal(a.Path, b.Path);
        });
        return results.Take(limit).ToList();
    }
}
