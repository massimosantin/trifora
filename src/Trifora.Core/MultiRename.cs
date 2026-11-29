using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Trifora.Core;

/// <summary>A file or folder to rename.</summary>
/// <remarks>Ported from Bifora's <c>MultiRename.swift</c>, as the rest of this file.</remarks>
public sealed record RenameEntry(string Path, DateTime? Modified = null)
{
    public string Name => System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path));

    internal string Directory =>
        System.IO.Path.GetDirectoryName(System.IO.Path.TrimEndingDirectorySeparator(Path)) ?? Path;
}

/// <summary>How the letters of the new names are changed.</summary>
public enum RenameCase
{
    Unchanged,
    Lower,
    Upper,
    /// <summary>The first letter in capitals, the others small.</summary>
    FirstUpper,
    /// <summary>The first letter of each word in capitals.</summary>
    Words,
}

/// <summary>What makes the new names.</summary>
public sealed record RenameOptions
{
    /// <summary>
    /// The name before the extension, with placeholders: <c>[N]</c> the old
    /// name, <c>[N2-5]</c> its letters 2 to 5, <c>[N3]</c> the third,
    /// <c>[N3-]</c> from the third on, <c>[E]</c> the old extension, <c>[C]</c>
    /// the counter, <c>[P]</c> the folder the file is in, <c>[Y]</c> <c>[M]</c>
    /// <c>[D]</c> <c>[h]</c> <c>[m]</c> <c>[s]</c> the date it was modified.
    /// </summary>
    public string NameMask { get; set; } = "[N]";

    /// <summary>The extension, with the same placeholders; empty for none.</summary>
    public string ExtensionMask { get; set; } = "[E]";

    /// <summary>Text to look for in the new name.</summary>
    public string Search { get; set; } = "";

    /// <summary>What replaces <see cref="Search"/>.</summary>
    public string Replacement { get; set; } = "";

    /// <summary><see cref="Search"/> is a regular expression, and <c>$1</c> in the replacement stands for its first group.</summary>
    public bool UsesRegularExpression { get; set; }

    public bool MatchesCase { get; set; }
    public RenameCase LetterCase { get; set; } = RenameCase.Unchanged;
    public int CounterStart { get; set; } = 1;
    public int CounterStep { get; set; } = 1;

    /// <summary>The counter is written with at least this many digits.</summary>
    public int CounterDigits { get; set; } = 1;
}

/// <summary>What stands in the way of a new name, if anything.</summary>
public enum RenameStatus
{
    /// <summary>The name stays as it is.</summary>
    Unchanged,
    Rename,
    /// <summary>Two files of the folder would get this name.</summary>
    Duplicate,
    /// <summary>A file not being renamed already has this name.</summary>
    Exists,
    /// <summary>Not a name a file can have: empty, <c>.</c>, <c>..</c>, or with <c>/</c>.</summary>
    Invalid,
}

/// <summary>One row of what a multi-rename will do.</summary>
public sealed record RenamePlanItem(RenameEntry Entry, string NewName, RenameStatus Status)
{
    public bool IsConflict => Status is RenameStatus.Duplicate or RenameStatus.Exists or RenameStatus.Invalid;
}

/// <summary>The result of a renaming, one per file asked for.</summary>
/// <param name="To">Where the file is now; null when it could not be renamed.</param>
public sealed record RenameOutcome(string From, string? To, string? Error);

/// <summary>
/// Renaming many files at once, as Total Commander's Multi-Rename Tool:
/// masks for the name and the extension, search and replace (also with
/// regular expressions), capitals, a counter.
/// </summary>
public static class MultiRename
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The new names of <paramref name="entries"/>, in their order, and what
    /// stands in the way of each. <c>RegexError</c> says why a regular
    /// expression is not one; the names are then made without the replacement.
    /// </summary>
    public static (IReadOnlyList<RenamePlanItem> Items, string? RegexError) Plan(
        IReadOnlyList<RenameEntry> entries, RenameOptions options)
    {
        Regex? regex = null;
        string? regexError = null;
        if (options.UsesRegularExpression && options.Search.Length > 0)
        {
            try
            {
                regex = new Regex(options.Search,
                    options.MatchesCase ? RegexOptions.None : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                    RegexTimeout);
            }
            catch (ArgumentException e)
            {
                regexError = e.Message;
            }
        }
        var names = entries.Select((entry, index) =>
            NewName(entry, index, options, regex, skipReplace: regexError is not null)).ToList();

        // Names compared without regard to capitals where the file system
        // does so (Windows, macOS), exactly on Linux.
        var taken = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < entries.Count; i++)
        {
            var key = Key(entries[i].Directory, names[i]);
            taken[key] = taken.GetValueOrDefault(key) + 1;
        }
        var renamedAway = entries.Select(e => Key(e.Directory, e.Name)).ToHashSet(StringComparer.Ordinal);
        var items = new List<RenamePlanItem>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var name = names[i];
            RenameStatus status;
            if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                status = RenameStatus.Invalid;
            }
            else if (taken.GetValueOrDefault(Key(entry.Directory, name)) > 1)
            {
                status = RenameStatus.Duplicate;
            }
            else if (name == entry.Name)
            {
                status = RenameStatus.Unchanged;
            }
            else if (!string.Equals(name, entry.Name, Paths.Comparison)
                && FileNode.Of(Path.Combine(entry.Directory, name)) is not null
                && !renamedAway.Contains(Key(entry.Directory, name)))
            {
                status = RenameStatus.Exists;
            }
            else
            {
                status = RenameStatus.Rename;
            }
            items.Add(new RenamePlanItem(entry, name, status));
        }
        return (items, regexError);
    }

    private static string Key(string directory, string name)
    {
        var normal = name.Normalize(NormalizationForm.FormC);
        if (!OperatingSystem.IsLinux())
        {
            normal = normal.ToLowerInvariant();
        }
        return Paths.Standardize(directory) + Path.DirectorySeparatorChar + normal;
    }

    /// <summary>The new name of one entry, the <paramref name="index"/>-th of the list.</summary>
    internal static string NewName(RenameEntry entry, int index, RenameOptions options, Regex? regex, bool skipReplace = false)
    {
        var (baseName, extension) = SplitName(entry.Name);
        var counter = options.CounterStart + index * options.CounterStep;
        var digits = Math.Abs((long)counter).ToString(CultureInfo.InvariantCulture);
        if (digits.Length < options.CounterDigits)
        {
            digits = new string('0', options.CounterDigits - digits.Length) + digits;
        }
        var values = new Placeholders(
            baseName, extension, (counter < 0 ? "-" : "") + digits, Path.GetFileName(entry.Directory), entry.Modified);
        var newBase = values.Render(options.NameMask);
        var newExtension = values.Render(options.ExtensionMask);
        var name = newExtension.Length == 0 ? newBase : newBase + "." + newExtension;

        if (options.Search.Length > 0 && !skipReplace)
        {
            if (regex is not null)
            {
                try
                {
                    name = regex.Replace(name, options.Replacement);
                }
                catch (RegexMatchTimeoutException)
                {
                    // An expression too slow for this name leaves it as it is.
                }
            }
            else if (!options.UsesRegularExpression)
            {
                name = name.Replace(options.Search, options.Replacement,
                    options.MatchesCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
            }
        }

        return options.LetterCase switch
        {
            RenameCase.Lower => name.ToLowerInvariant(),
            RenameCase.Upper => name.ToUpperInvariant(),
            RenameCase.FirstUpper => name.Length == 0 ? name
                : name[..1].ToUpperInvariant() + name[1..].ToLowerInvariant(),
            RenameCase.Words => Capitalized(name),
            _ => name,
        };
    }

    /// <summary>The name before the extension and the extension, as Foundation's path extension splits them.</summary>
    private static (string Base, string Extension) SplitName(string name)
    {
        var dot = name.LastIndexOf('.');
        if (dot <= 0 || dot == name.Length - 1)
        {
            return (name, "");
        }
        return (name[..dot], name[(dot + 1)..]);
    }

    /// <summary>Every word with its first letter in capitals and the others small; words end at anything but letters and digits.</summary>
    private static string Capitalized(string text)
    {
        var result = new StringBuilder(text.Length);
        var inWord = false;
        foreach (var c in text)
        {
            result.Append(inWord ? char.ToLowerInvariant(c) : char.ToUpperInvariant(c));
            inWord = char.IsLetterOrDigit(c) || c == '\'';
        }
        return result.ToString();
    }

    /// <summary>
    /// Renames the files of the plan that change. Each goes first to a
    /// temporary name in its folder, then to the new one: names swapped
    /// between two files (<c>a</c> to <c>b</c> and <c>b</c> to <c>a</c>)
    /// work. A file that cannot get its new name goes back to its old one.
    /// </summary>
    public static IReadOnlyList<RenameOutcome> Apply(IEnumerable<RenamePlanItem> items)
    {
        var moves = items.Where(i => i.Status == RenameStatus.Rename).ToList();
        var parked = new List<(RenamePlanItem Item, string Temporary)>();
        var outcomes = new List<RenameOutcome>();
        for (var index = 0; index < moves.Count; index++)
        {
            var item = moves[index];
            var temporary = Path.Combine(item.Entry.Directory, $".trifora-rename-{Guid.NewGuid()}-{index}");
            try
            {
                Move(item.Entry.Path, temporary);
                parked.Add((item, temporary));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                outcomes.Add(new RenameOutcome(item.Entry.Path, null, e.Message));
            }
        }
        foreach (var (item, temporary) in parked)
        {
            var target = Path.Combine(item.Entry.Directory, item.NewName);
            try
            {
                if (FileNode.Of(target) is not null)
                {
                    throw new IOException(Texts.L("«%@» esiste già.", item.NewName));
                }
                Move(temporary, target);
                outcomes.Add(new RenameOutcome(item.Entry.Path, target, null));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Back where it was, so that nothing is left with a strange name.
                try
                {
                    Move(temporary, item.Entry.Path);
                }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException)
                {
                    // Left under the temporary name; the error says what happened.
                }
                outcomes.Add(new RenameOutcome(item.Entry.Path, null, e.Message));
            }
        }
        return outcomes;
    }

    private static void Move(string source, string destination)
    {
        if (FileNode.Of(source) is not { } node)
        {
            throw new FileNotFoundException(Texts.L("«%@» non esiste.", Path.GetFileName(source)), source);
        }
        if (node.Kind == NodeKind.Directory)
        {
            Directory.Move(source, destination);
        }
        else
        {
            File.Move(source, destination);
        }
    }

    /// <summary>The plan that gives back the old names to what <paramref name="outcomes"/> renamed.</summary>
    public static IReadOnlyList<RenamePlanItem> UndoPlan(IEnumerable<RenameOutcome> outcomes) =>
        outcomes.Where(o => o.To is not null)
            .Select(o => new RenamePlanItem(new RenameEntry(o.To!), Path.GetFileName(o.From), RenameStatus.Rename))
            .ToList();

    /// <summary>The values the placeholders of a mask stand for.</summary>
    private sealed record Placeholders(string Base, string Extension, string Counter, string Parent, DateTime? Date)
    {
        public string Render(string mask)
        {
            var result = new StringBuilder();
            var rest = mask.AsSpan();
            while (true)
            {
                var open = rest.IndexOf('[');
                if (open < 0)
                {
                    break;
                }
                result.Append(rest[..open]);
                var close = rest[open..].IndexOf(']');
                if (close < 0)
                {
                    result.Append(rest[open..]);
                    return result.ToString();
                }
                var token = rest.Slice(open + 1, close - 1).ToString();
                result.Append(Value(token) ?? "[" + token + "]");
                rest = rest[(open + close + 1)..];
            }
            return result.Append(rest).ToString();
        }

        private string? Value(string token)
        {
            switch (token)
            {
                case "N":
                    return Base;
                case "E":
                    return Extension;
                case "C":
                    return Counter;
                case "P":
                    return Parent;
                case "Y" or "M" or "D" or "h" or "m" or "s":
                    if (Date is not { } date)
                    {
                        return "";
                    }
                    var local = date.Kind == DateTimeKind.Utc ? date.ToLocalTime() : date;
                    return token switch
                    {
                        "Y" => local.Year.ToString("D4", CultureInfo.InvariantCulture),
                        "M" => local.Month.ToString("D2", CultureInfo.InvariantCulture),
                        "D" => local.Day.ToString("D2", CultureInfo.InvariantCulture),
                        "h" => local.Hour.ToString("D2", CultureInfo.InvariantCulture),
                        "m" => local.Minute.ToString("D2", CultureInfo.InvariantCulture),
                        _ => local.Second.ToString("D2", CultureInfo.InvariantCulture),
                    };
            }
            // [N2-5], [N3], [N3-]: letters of the name, counted from 1.
            if (token.Length == 0 || token[0] is not ('N' or 'E'))
            {
                return null;
            }
            var source = token[0] == 'N' ? Base : Extension;
            var bounds = token[1..].Split('-', 2);
            if (!int.TryParse(bounds[0], NumberStyles.None, CultureInfo.InvariantCulture, out var first) || first < 1)
            {
                return null;
            }
            var letters = new StringInfo(source);
            var count = letters.LengthInTextElements;
            int last;
            if (bounds.Length == 1)
            {
                last = first;
            }
            else if (bounds[1].Length == 0)
            {
                last = count;
            }
            else if (int.TryParse(bounds[1], NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= first)
            {
                last = value;
            }
            else
            {
                return null;
            }
            if (first > count)
            {
                return "";
            }
            return letters.SubstringByTextElements(first - 1, Math.Min(last, count) - first + 1);
        }
    }
}
