namespace Trifora.Core.Tests;

/// <summary>Helpers shared by the tests ported from Bifora's <c>ComparisonTests.swift</c>.</summary>
internal static class Comparing
{
    public static readonly DateTime Day = DateTime.UnixEpoch.AddSeconds(1_700_000_000);

    /// <summary>A file with a given modification date.</summary>
    public static string File(this Sandbox box, string relative, string content, DateTime date)
    {
        var path = box.File(relative, content);
        System.IO.File.SetLastWriteTimeUtc(path, date);
        return path;
    }

    public static IReadOnlyList<ComparisonEntry> Compare(this Sandbox box, ComparisonOptions? options = null) =>
        new DirectoryComparison(box.PathOf("L"), box.PathOf("R"), options ?? new ComparisonOptions()).Run();

    public static IReadOnlyList<string> States(IEnumerable<ComparisonEntry> entries) =>
        entries.Select(e => $"{e.Path} {char.ToLowerInvariant(e.State.ToString()[0])}{e.State.ToString()[1..]}").ToList();
}

public class DirectoryComparisonTests
{
    private static readonly DateTime Day = Comparing.Day;

    [Fact]
    public void Tells_what_is_on_one_side_newer_or_equal()
    {
        using var box = new Sandbox();
        box.File("L/same.txt", "abc", Day);
        box.File("R/same.txt", "abc", Day);
        box.File("L/newer.txt", "new", Day.AddSeconds(60));
        box.File("R/newer.txt", "old", Day);
        box.File("L/older.txt", "old", Day);
        box.File("R/older.txt", "new", Day.AddSeconds(60));
        box.File("L/size.txt", "abc", Day);
        box.File("R/size.txt", "abcd", Day);
        box.File("L/only-left.txt", "x");
        box.File("R/only-right.txt", "x");

        Assert.Equal([
            "newer.txt leftNewer", "older.txt rightNewer", "only-left.txt leftOnly",
            "only-right.txt rightOnly", "same.txt equal", "size.txt different",
        ], Comparing.States(box.Compare()));
    }

    [Fact]
    public void Lists_what_a_folder_on_one_side_holds()
    {
        using var box = new Sandbox();
        box.File("L/docs/a.txt", "a", Day);
        box.File("L/docs/deep/b.txt", "b", Day);
        box.File("R/docs/a.txt", "a", Day);
        box.File("L/new/inner/c.txt", "c");
        box.File("R/z.txt", "z");
        box.Dir("R/empty");

        Assert.Equal([
            "docs/deep leftOnly",
            "docs/deep/b.txt leftOnly",
            "docs/a.txt equal",
            "empty rightOnly",
            "new leftOnly", "new/inner leftOnly", "new/inner/c.txt leftOnly",
            "z.txt rightOnly",
        ], Comparing.States(box.Compare()));
    }

    [Fact]
    public void Without_subfolders_only_the_top_level_counts()
    {
        using var box = new Sandbox();
        box.File("L/docs/a.txt", "a");
        box.File("R/docs/b.txt", "b");
        box.File("L/new/c.txt", "c");
        Assert.Equal(["new leftOnly"], Comparing.States(box.Compare(new ComparisonOptions { IncludeSubfolders = false })));
    }

    [Fact]
    public void By_content_looks_inside_and_ignores_dates()
    {
        using var box = new Sandbox();
        box.File("L/same.txt", "abc", Day);
        box.File("R/same.txt", "abc", Day.AddSeconds(500));
        box.File("L/changed.txt", "abc", Day);
        box.File("R/changed.txt", "abd", Day);
        box.File("L/later.txt", "abc", Day.AddSeconds(500));
        box.File("R/later.txt", "abd", Day);
        Assert.Equal(["changed.txt different", "later.txt leftNewer", "same.txt equal"],
            Comparing.States(box.Compare(new ComparisonOptions { ByContent = true })));
        Assert.Equal(["changed.txt equal", "later.txt leftNewer", "same.txt rightNewer"],
            Comparing.States(box.Compare()));
    }

    [Fact]
    public void Dates_can_be_ignored_or_shifted_by_an_hour()
    {
        using var box = new Sandbox();
        box.File("L/hour.txt", "abc", Day.AddSeconds(3600));
        box.File("R/hour.txt", "abc", Day);
        box.File("L/close.txt", "abc", Day.AddSeconds(1.5));
        box.File("R/close.txt", "abc", Day);
        Assert.Equal(["close.txt equal", "hour.txt leftNewer"], Comparing.States(box.Compare()));
        Assert.Equal(["close.txt equal", "hour.txt equal"],
            Comparing.States(box.Compare(new ComparisonOptions { IgnoreHourShift = true })));
        Assert.Equal(["close.txt equal", "hour.txt equal"],
            Comparing.States(box.Compare(new ComparisonOptions { IgnoreDates = true })));
    }

    [Fact]
    public void A_file_against_a_folder_is_a_mismatch()
    {
        using var box = new Sandbox();
        box.File("L/thing", "x");
        box.File("R/thing/inside.txt", "x");
        Assert.Equal(["thing kindMismatch"], Comparing.States(box.Compare()));
    }

    [Fact]
    public void Hidden_files_and_patterns_filter()
    {
        using var box = new Sandbox();
        box.File("L/.secret", "x");
        box.File("L/a.txt", "x");
        box.File("L/b.md", "x");
        box.File("L/sub/c.md", "x");
        box.Dir("R");
        Assert.Equal(["sub leftOnly", "sub/c.md leftOnly", "a.txt leftOnly", "b.md leftOnly"], Comparing.States(box.Compare()));
        Assert.Equal(["sub leftOnly", "sub/c.md leftOnly", ".secret leftOnly", "b.md leftOnly"],
            Comparing.States(box.Compare(new ComparisonOptions { IncludeHidden = true, Pattern = "*.md; .*" })));
    }

    [Fact]
    public void Compares_symbolic_links_by_target()
    {
        using var box = new Sandbox();
        box.Dir("L");
        box.Dir("R");
        box.Link("L/same", "target");
        box.Link("R/same", "target");
        box.Link("L/other", "one");
        box.Link("R/other", "two");
        var result = box.Compare();
        Assert.Equal(ComparisonState.Equal, result.Single(e => e.Path == "same").State);
        Assert.NotEqual(ComparisonState.Equal, result.Single(e => e.Path == "other").State);
        Assert.Equal(ComparedItem.Kinds.Symlink, result.Single(e => e.Path == "same").Left!.Kind);
        Assert.Equal(6, result.Single(e => e.Path == "same").Left!.Size);
    }

    [Fact]
    public void Matches_names_written_in_either_Unicode_form()
    {
        var composed = "caffè";
        var decomposed = "caffè";
        Assert.Equal(NameMatching.Key(composed, caseSensitive: true), NameMatching.Key(decomposed, caseSensitive: true));
        Assert.Equal(NameMatching.Key("Readme", caseSensitive: false), NameMatching.Key("README", caseSensitive: false));
        Assert.NotEqual(NameMatching.Key("Readme", caseSensitive: true), NameMatching.Key("README", caseSensitive: true));
    }

    /// <summary>Not in Bifora: .NET cannot ask the volume, so Trifora tries the name with other capitals.</summary>
    [Fact]
    public void Tells_whether_the_volume_minds_capitals()
    {
        using var box = new Sandbox();
        var folder = box.Dir("Folder");
        var expected = OperatingSystem.IsWindows() ? false : !Directory.Exists(box.PathOf("fOLDER"));
        Assert.Equal(expected, NameMatching.IsCaseSensitive(folder));
        // A path not there yet is judged by the folder above it.
        Assert.Equal(expected, NameMatching.IsCaseSensitive(Path.Combine(folder, "Not there", "123")));
    }

    /// <summary>Not in Bifora: on a volume that ignores capitals, names that differ only in them are the same row.</summary>
    [Fact]
    public void Matches_names_whatever_their_capitals_where_the_volume_ignores_them()
    {
        using var box = new Sandbox();
        box.File("L/Readme.txt", "x", Day);
        box.File("R/README.txt", "x", Day);
        var expected = NameMatching.IsCaseSensitive(box.Root)
            ? new[] { "README.txt rightOnly", "Readme.txt leftOnly" }
            : ["Readme.txt equal"];
        Assert.Equal(expected.Order(StringComparer.Ordinal), Comparing.States(box.Compare()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Cancelling_stops()
    {
        using var box = new Sandbox();
        box.File("L/a.txt", "x");
        box.Dir("R");
        var comparison = new DirectoryComparison(box.PathOf("L"), box.PathOf("R"), new ComparisonOptions());
        comparison.Cancel();
        Assert.Throws<OperationCanceledException>(() => comparison.Run());
    }
}

public class SyncPlanTests
{
    private static readonly DateTime Day = Comparing.Day;

    [Fact]
    public void Proposes_actions_by_direction()
    {
        static ComparisonEntry Entry(ComparisonState state)
        {
            var item = new ComparedItem(Path.Combine(Path.GetTempPath(), "x"), "x", ComparedItem.Kinds.File);
            var left = state == ComparisonState.RightOnly ? null : item;
            var right = state == ComparisonState.LeftOnly ? null : item;
            return new ComparisonEntry("x", left, right, state);
        }
        var all = Enum.GetValues<ComparisonState>();
        const SyncAction None = SyncAction.None, ToRight = SyncAction.CopyToRight, ToLeft = SyncAction.CopyToLeft;
        Assert.Equal([ToRight, ToLeft, None, ToRight, ToLeft, None, None, None],
            all.Select(s => Entry(s).ProposedAction(SyncDirection.Both)));
        Assert.Equal([ToRight, None, None, ToRight, None, ToRight, None, None],
            all.Select(s => Entry(s).ProposedAction(SyncDirection.LeftToRight)));
        Assert.Equal([ToRight, SyncAction.DeleteRight, None, ToRight, ToRight, ToRight, ToRight, None],
            all.Select(s => Entry(s).ProposedAction(SyncDirection.LeftToRight, deleteExtra: true)));
        Assert.Equal([SyncAction.DeleteLeft, ToLeft, None, ToLeft, ToLeft, ToLeft, ToLeft, None],
            all.Select(s => Entry(s).ProposedAction(SyncDirection.RightToLeft, deleteExtra: true)));
        Assert.False(Entry(ComparisonState.LeftOnly).Allows(ToLeft));
        Assert.False(Entry(ComparisonState.Unreadable).Allows(ToRight));
    }

    [Fact]
    public void A_whole_folder_is_one_step_and_a_partial_one_is_made()
    {
        using var box = new Sandbox();
        box.File("L/new/a.txt", "a");
        box.File("L/new/b.txt", "bb");
        box.File("L/part/a.txt", "a");
        box.File("L/part/b.txt", "b");
        box.Dir("R");
        var entries = box.Compare();
        Assert.Equal(["new", "new/a.txt", "new/b.txt", "part", "part/a.txt", "part/b.txt"], entries.Select(e => e.Path));

        var actions = entries.Select(e => e.ProposedAction(SyncDirection.Both)).ToArray();
        actions[5] = SyncAction.None; // part/b.txt stays behind
        var plan = new SyncPlan(entries, actions, box.PathOf("L"), box.PathOf("R"));
        Assert.Equal([box.PathOf("R/part")], plan.Directories);
        Assert.Equal([box.PathOf("R/new"), box.PathOf("R/part/a.txt")], plan.Copies.Select(c => c.Destination));
        Assert.Equal(3, plan.FilesToRight);
        Assert.Equal(4, plan.BytesToRight);
    }

    [Fact]
    public void Runs_copies_both_ways_and_deletions()
    {
        using var box = new Sandbox();
        box.File("L/newer.txt", "new", Day.AddSeconds(60));
        box.File("R/newer.txt", "old", Day);
        box.File("R/back.txt", "from right");
        box.File("L/gone.txt", "x");
        box.File("L/keep/inner.txt", "inner");
        box.Dir("R");
        var entries = box.Compare();
        var actions = entries.Select(e => e.ProposedAction(SyncDirection.Both)).ToArray();
        actions[entries.ToList().FindIndex(e => e.Path == "gone.txt")] = SyncAction.DeleteLeft;
        var plan = new SyncPlan(entries, actions, box.PathOf("L"), box.PathOf("R"));
        Assert.Equal(1, plan.DeletionsLeft);

        var summary = new SyncOperation(plan, toTrash: false).Run();
        Assert.Empty(summary.Failures);
        Assert.False(summary.Cancelled);
        Assert.Equal("new", box.Read("R/newer.txt"));
        Assert.Equal("from right", box.Read("L/back.txt"));
        Assert.Equal("inner", box.Read("R/keep/inner.txt"));
        Assert.False(box.Exists("L/gone.txt"));
        Assert.Equal(["keep/inner.txt equal", "back.txt equal", "newer.txt equal"], Comparing.States(box.Compare()));
    }

    [Fact]
    public void A_file_replaces_a_folder_when_chosen()
    {
        using var box = new Sandbox();
        box.File("L/thing", "file");
        box.File("R/thing/inside.txt", "x");
        var entries = box.Compare();
        var plan = new SyncPlan(entries, [SyncAction.CopyToRight], box.PathOf("L"), box.PathOf("R"));
        new SyncOperation(plan, toTrash: false).Run();
        Assert.Equal("file", box.Read("R/thing"));
    }
}

public class PanelComparisonTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "x");

    private static FileItem Item(string name, bool folder = false, long size = 1, double seconds = 0) => new()
    {
        Path = Path.Combine(Folder, name),
        Name = name,
        IsDirectory = folder,
        Size = size,
        Modified = Comparing.Day.AddSeconds(seconds),
    };

    [Fact]
    public void Marks_what_the_other_lacks_and_the_newer()
    {
        FileItem[] left = [
            FileItem.ParentEntry(Folder),
            Item("only.txt"), Item("newer.txt", seconds: 100), Item("same.txt"), Item("size.txt", size: 2),
            Item("dir", folder: true), Item("mine", folder: true), Item("Case.txt"),
        ];
        FileItem[] right = [
            Item("older.txt"), Item("newer.txt"), Item("same.txt", seconds: 1), Item("size.txt", size: 3),
            Item("dir", folder: true), Item("theirs", folder: true), Item("case.txt", seconds: 50),
        ];
        var marks = PanelComparison.Marks(left, right, caseSensitive: false);
        Assert.Equal(["mine", "newer.txt", "only.txt", "size.txt"], marks.Left.Order(StringComparer.Ordinal));
        Assert.Equal(["case.txt", "older.txt", "size.txt", "theirs"], marks.Right.Order(StringComparer.Ordinal));

        var sensitive = PanelComparison.Marks(left, right, caseSensitive: true);
        Assert.True(sensitive.Left.Contains("Case.txt") && sensitive.Right.Contains("case.txt"));
        Assert.True(PanelComparison.Marks([Item("a")], [Item("a")], caseSensitive: true).IsEmpty);
    }
}
