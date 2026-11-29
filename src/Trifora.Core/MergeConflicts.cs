namespace Trifora.Core;

/// <summary>How a conflict is resolved.</summary>
public enum ConflictChoice { Ours, Theirs, OursThenTheirs, TheirsThenOurs }

/// <summary>
/// A file left in conflict by a merge, read from the markers git writes in
/// it: the text both sides agree on, and the places where they differ.
/// </summary>
/// <remarks>Ported from Bifora's <c>MergeConflicts.swift</c>.</remarks>
public sealed class ConflictedFile
{
    /// <summary>One place where the two sides differ.</summary>
    /// <param name="Ours">The lines of the branch checked out.</param>
    /// <param name="Theirs">The lines of the other branch.</param>
    /// <param name="Base">The lines of the common ancestor, when git wrote them (diff3).</param>
    /// <param name="OursLabel">The name after the first marker: <c>HEAD</c>.</param>
    /// <param name="TheirsLabel">The name after the last marker: the other branch.</param>
    public sealed record Conflict(IReadOnlyList<string> Ours, IReadOnlyList<string> Theirs, IReadOnlyList<string>? Base, string OursLabel, string TheirsLabel);

    /// <summary>A piece of the file: lines both sides agree on, or the conflict at <paramref name="Conflict"/>.</summary>
    public sealed record Part(IReadOnlyList<string>? Common, int Conflict = -1)
    {
        public bool IsConflict => Common is null;
    }

    public IReadOnlyList<Part> Parts { get; }
    public IReadOnlyList<Conflict> Conflicts { get; }

    /// <summary>The line ending of the file, kept in the result.</summary>
    public string LineEnding { get; }

    public bool EndsWithNewline { get; }

    private ConflictedFile(List<Part> parts, List<Conflict> conflicts, string lineEnding, bool endsWithNewline)
    {
        Parts = parts;
        Conflicts = conflicts;
        LineEnding = lineEnding;
        EndsWithNewline = endsWithNewline;
    }

    /// <summary>The file read from its text; null when the text has no complete conflict markers.</summary>
    public static ConflictedFile? Parse(string text)
    {
        var lineEnding = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var endsWithNewline = text.EndsWith('\n');
        var lines = text.Split(lineEnding).ToList();
        if (endsWithNewline)
        {
            lines.RemoveAt(lines.Count - 1);
        }
        var parts = new List<Part>();
        var conflicts = new List<Conflict>();
        var common = new List<string>();
        static string Label(string line, string marker) => line[marker.Length..].Trim(' ', '\t');

        var index = 0;
        while (index < lines.Count)
        {
            var line = lines[index];
            if (!line.StartsWith("<<<<<<<", StringComparison.Ordinal))
            {
                common.Add(line);
                index++;
                continue;
            }
            // A conflict: ours, maybe the base, theirs.
            var ours = new List<string>();
            List<string>? @base = null;
            var theirs = new List<string>();
            var section = 0;
            var theirsLabel = "";
            var cursor = index + 1;
            var closed = false;
            while (cursor < lines.Count)
            {
                var inner = lines[cursor];
                if (inner.StartsWith("|||||||", StringComparison.Ordinal) && section == 0)
                {
                    section = 1;
                    @base = [];
                }
                else if (inner.StartsWith("=======", StringComparison.Ordinal) && section < 2 && inner.Trim(' ', '\t') == "=======")
                {
                    section = 2;
                }
                else if (inner.StartsWith(">>>>>>>", StringComparison.Ordinal) && section == 2)
                {
                    theirsLabel = Label(inner, ">>>>>>>");
                    closed = true;
                    break;
                }
                else
                {
                    (section switch { 0 => ours, 1 => @base!, _ => theirs }).Add(inner);
                }
                cursor++;
            }
            if (!closed)
            {
                return null;
            }
            if (common.Count > 0)
            {
                parts.Add(new Part(common));
                common = [];
            }
            parts.Add(new Part(null, conflicts.Count));
            conflicts.Add(new Conflict(ours, theirs, @base, Label(line, "<<<<<<<"), theirsLabel));
            index = cursor + 1;
        }
        if (common.Count > 0)
        {
            parts.Add(new Part(common));
        }
        return conflicts.Count == 0 ? null : new ConflictedFile(parts, conflicts, lineEnding, endsWithNewline);
    }

    /// <summary>The lines a conflict becomes with a choice.</summary>
    public static IReadOnlyList<string> Lines(Conflict conflict, ConflictChoice choice) => choice switch
    {
        ConflictChoice.Ours => conflict.Ours,
        ConflictChoice.Theirs => conflict.Theirs,
        ConflictChoice.OursThenTheirs => [.. conflict.Ours, .. conflict.Theirs],
        _ => [.. conflict.Theirs, .. conflict.Ours],
    };

    /// <summary>The file with the conflicts chosen so far resolved; a conflict not chosen keeps its markers.</summary>
    public string Resolved(IReadOnlyDictionary<int, ConflictChoice> choices)
    {
        var lines = new List<string>();
        foreach (var part in Parts)
        {
            if (part.Common is { } common)
            {
                lines.AddRange(common);
                continue;
            }
            var conflict = Conflicts[part.Conflict];
            if (choices.TryGetValue(part.Conflict, out var choice))
            {
                lines.AddRange(Lines(conflict, choice));
            }
            else
            {
                lines.Add("<<<<<<< " + conflict.OursLabel);
                lines.AddRange(conflict.Ours);
                lines.Add("=======");
                lines.AddRange(conflict.Theirs);
                lines.Add(">>>>>>> " + conflict.TheirsLabel);
            }
        }
        return string.Join(LineEnding, lines) + (EndsWithNewline ? LineEnding : "");
    }
}
