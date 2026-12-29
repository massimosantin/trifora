namespace Trifora.Core.Tests;

public class TransferPlanTests
{
    [Fact]
    public void Copies_into_an_existing_directory()
    {
        using var box = new Sandbox();
        var src = box.File("a.txt");
        var dest = box.Dir("dest");
        var pairs = TransferPlan.Resolve([src], dest, box.Root);
        Assert.Equal([Path.Combine(dest, "a.txt")], pairs.Select(p => p.Destination));
    }

    [Fact]
    public void A_single_source_with_a_new_name_is_a_rename()
    {
        using var box = new Sandbox();
        var src = box.File("a.txt");
        var pairs = TransferPlan.Resolve([src], "b.txt", box.Root);
        Assert.Equal([box.PathOf("b.txt")], pairs.Select(p => p.Destination));
    }

    [Fact]
    public void Trailing_separator_or_many_sources_mean_directory()
    {
        using var box = new Sandbox();
        var a = box.File("a.txt");
        var b = box.File("b.txt");
        Assert.Equal(box.PathOf("new/a.txt"), TransferPlan.Resolve([a], "new/", box.Root)[0].Destination);
        var many = TransferPlan.Resolve([a, b], "new", box.Root);
        Assert.Equal([box.PathOf("new/a.txt"), box.PathOf("new/b.txt")], many.Select(p => p.Destination));
    }

    [Fact]
    public void Tells_a_merge_of_folders_from_a_rename()
    {
        using var box = new Sandbox();
        var dir = box.Dir("one");
        var file = box.File("a.txt");
        Assert.True(TransferPlan.MergesFolders(dir, box.Dir("two")));
        Assert.False(TransferPlan.MergesFolders(dir, box.PathOf("free")));
        Assert.False(TransferPlan.MergesFolders(dir, file));
        Assert.False(TransferPlan.MergesFolders(file, dir));
        // Only the capitals change: the same folder.
        Assert.False(TransferPlan.MergesFolders(dir, box.PathOf("ONE")));
    }

    [Fact]
    public void Rejects_same_location_and_self_nesting()
    {
        using var box = new Sandbox();
        var file = box.File("a.txt");
        var dir = box.Dir("folder");
        Assert.Equal(FileOperationException.Reason.SameFile,
            Assert.Throws<FileOperationException>(() => TransferPlan.Resolve([file], box.Root, box.Root)).Kind);
        Assert.Equal(FileOperationException.Reason.IntoItself,
            Assert.Throws<FileOperationException>(() => TransferPlan.Resolve([dir], "folder/sub/", box.Root)).Kind);
        Assert.Equal(FileOperationException.Reason.EmptyDestination,
            Assert.Throws<FileOperationException>(() => TransferPlan.Resolve([file], "  ", box.Root)).Kind);
    }

    [Fact]
    public void Rejects_self_nesting_through_a_link()
    {
        using var box = new Sandbox();
        var dir = box.Dir("folder/sub");
        box.Link("alias", box.PathOf("folder"));
        // The path typed does not start with the folder's own path.
        Assert.Equal(FileOperationException.Reason.IntoItself,
            Assert.Throws<FileOperationException>(() => TransferPlan.Resolve([box.PathOf("folder")], "alias/sub/", box.Root)).Kind);
        // Into a sibling is fine.
        Assert.Single(TransferPlan.Resolve([dir], "alias/", box.Root));
    }
}

public class FileOperationTests
{
    private static TransferPair Pair(Sandbox box, string from, string to) => new(box.PathOf(from), box.PathOf(to));

    [Fact]
    public void Copies_a_tree_keeping_symlinks()
    {
        using var box = new Sandbox();
        box.File("src/one.txt", "one");
        box.File("src/deep/two.txt", "two");
        box.Dir("src/empty");
        box.Link("src/link", "one.txt");

        var summary = FileOperation.Copy([Pair(box, "src", "out/copy")]).Run();

        Assert.Empty(summary.Failures);
        Assert.False(summary.Cancelled);
        Assert.Equal("one", box.Read("out/copy/one.txt"));
        Assert.Equal("two", box.Read("out/copy/deep/two.txt"));
        Assert.True(box.Exists("out/copy/empty"));
        Assert.Equal("one.txt", new FileInfo(box.PathOf("out/copy/link")).LinkTarget);
        Assert.Equal("one", box.Read("src/one.txt"));
    }

    [Fact]
    public void Reports_progress_up_to_completion()
    {
        using var box = new Sandbox();
        box.File("src/a.txt", new string('a', 4096));
        box.File("src/b.txt", new string('b', 4096));
        var op = FileOperation.Copy([Pair(box, "src", "dst")]);
        var fractions = new List<double>();
        op.OnProgress = p =>
        {
            if (p.Fraction is { } f)
            {
                fractions.Add(f);
            }
        };
        op.Run();
        Assert.All(fractions, f => Assert.InRange(f, 0, 1));
        Assert.Equal(fractions.Order(), fractions);
    }

    [Fact]
    public void A_conflict_can_skip_or_overwrite()
    {
        using var box = new Sandbox();
        box.File("src/a.txt", "new");
        box.File("dst/a.txt", "old");

        var skipping = FileOperation.Copy([Pair(box, "src/a.txt", "dst/a.txt")]);
        skipping.OnConflict = (_, _) => FileOperation.ConflictChoice.Skip;
        skipping.Run();
        Assert.Equal("old", box.Read("dst/a.txt"));

        var overwriting = FileOperation.Copy([Pair(box, "src/a.txt", "dst/a.txt")]);
        overwriting.OnConflict = (_, _) => FileOperation.ConflictChoice.Overwrite;
        overwriting.Run();
        Assert.Equal("new", box.Read("dst/a.txt"));
    }

    [Fact]
    public void Overwrite_all_asks_only_once()
    {
        using var box = new Sandbox();
        box.File("src/a.txt", "A");
        box.File("src/b.txt", "B");
        box.File("dst/a.txt", "old");
        box.File("dst/b.txt", "old");
        var op = FileOperation.Copy([Pair(box, "src", "dst")]);
        var questions = 0;
        op.OnConflict = (_, _) =>
        {
            questions++;
            return FileOperation.ConflictChoice.OverwriteAll;
        };
        op.Run();
        Assert.Equal(1, questions);
        Assert.Equal("A", box.Read("dst/a.txt"));
        Assert.Equal("B", box.Read("dst/b.txt"));
    }

    [Fact]
    public void Cancel_from_a_conflict_stops_the_job()
    {
        using var box = new Sandbox();
        box.File("src/a.txt", "A");
        box.File("dst/a.txt", "old");
        var op = FileOperation.Copy([Pair(box, "src/a.txt", "dst/a.txt")]);
        op.OnConflict = (_, _) => FileOperation.ConflictChoice.Cancel;
        Assert.True(op.Run().Cancelled);
        Assert.Equal("old", box.Read("dst/a.txt"));
    }

    [Fact]
    public void Move_merges_into_an_existing_directory()
    {
        using var box = new Sandbox();
        box.File("src/new.txt", "new");
        box.File("src/sub/inner.txt", "inner");
        box.File("dst/kept.txt", "kept");
        box.File("dst/sub/other.txt", "other");

        var summary = FileOperation.Move([Pair(box, "src", "dst")]).Run();

        Assert.Empty(summary.Failures);
        Assert.Equal(["kept.txt", "new.txt", "sub"], box.Names("dst"));
        Assert.Equal(["inner.txt", "other.txt"], box.Names("dst/sub"));
        Assert.False(box.Exists("src"));
    }

    [Fact]
    public void Move_renames_and_can_change_only_the_case()
    {
        using var box = new Sandbox();
        box.File("report.txt", "data");

        FileOperation.Move([Pair(box, "report.txt", "renamed.txt")]).Run();
        Assert.Equal(["renamed.txt"], box.Names());

        var summary = FileOperation.Move([Pair(box, "renamed.txt", "RENAMED.txt")]).Run();
        Assert.Empty(summary.Failures);
        Assert.Equal(["RENAMED.txt"], box.Names());
        Assert.Equal("data", box.Read("RENAMED.txt"));
    }

    [Fact]
    public void Copying_a_file_onto_itself_fails_without_data_loss()
    {
        using var box = new Sandbox();
        var file = box.File("a.txt", "precious");
        var op = FileOperation.Copy([new TransferPair(file, file)]);
        op.OnConflict = (_, _) => FileOperation.ConflictChoice.Overwrite;
        Assert.Single(op.Run().Failures);
        Assert.Equal("precious", box.Read("a.txt"));
    }

    [Fact]
    public void Failures_do_not_stop_the_remaining_items()
    {
        using var box = new Sandbox();
        box.File("good.txt", "ok");
        var summary = FileOperation.Copy([Pair(box, "missing.txt", "out/missing.txt"), Pair(box, "good.txt", "out/good.txt")]).Run();
        Assert.Equal(["missing.txt"], summary.Failures.Select(f => Path.GetFileName(f.Path)));
        Assert.Equal("ok", box.Read("out/good.txt"));
    }

    [Fact]
    public void Deletes_permanently()
    {
        using var box = new Sandbox();
        box.File("gone/inner.txt");
        box.File("stay.txt");
        Assert.Empty(FileOperation.Remove([box.PathOf("gone")], toTrash: false).Run().Failures);
        Assert.Equal(["stay.txt"], box.Names());
    }

    [Fact]
    public void Deleting_a_folder_does_not_follow_its_links()
    {
        using var box = new Sandbox();
        box.File("keep/precious.txt", "p");
        box.File("gone/a.txt");
        box.Link("gone/link", box.PathOf("keep"));
        Assert.Empty(FileOperation.Remove([box.PathOf("gone")], toTrash: false).Run().Failures);
        Assert.Equal("p", box.Read("keep/precious.txt"));
    }

    [Fact]
    public void Cancelled_before_start_does_nothing()
    {
        using var box = new Sandbox();
        box.File("a.txt");
        var op = FileOperation.Remove([box.PathOf("a.txt")], toTrash: false);
        op.Cancel();
        Assert.True(op.Run().Cancelled);
        Assert.True(box.Exists("a.txt"));
    }

    [Fact]
    public void Asks_before_deleting_what_cannot_go_to_the_trash()
    {
        using var box = new Sandbox();
        string[] names = ["a.txt", "b.txt", "c.txt", "d.txt"];
        foreach (var name in names)
        {
            box.File(name);
        }
        var op = FileOperation.Remove(names.Select(box.PathOf).ToList(), toTrash: true);
        op.MoveToTrash = _ => throw new IOException("no trash here");
        var answers = new Queue<FileOperation.TrashChoice>([FileOperation.TrashChoice.Skip, FileOperation.TrashChoice.Delete, FileOperation.TrashChoice.DeleteAll]);
        var asked = new List<string>();
        op.OnTrashFailed = (path, _) =>
        {
            asked.Add(Path.GetFileName(path));
            return answers.Dequeue();
        };
        Assert.Empty(op.Run().Failures);
        // "Delete all" answers for the ones after it too.
        Assert.Equal(["a.txt", "b.txt", "c.txt"], asked);
        Assert.Equal(["a.txt"], box.Names());
    }

    [Fact]
    public void A_trash_failure_without_a_question_deletes_nothing()
    {
        using var box = new Sandbox();
        box.File("a.txt");
        var op = FileOperation.Remove([box.PathOf("a.txt")], toTrash: true);
        op.MoveToTrash = _ => throw new IOException("no trash here");
        Assert.Single(op.Run().Failures);
        Assert.True(box.Exists("a.txt"));
    }

    [Fact]
    public void Cancelling_the_trash_question_stops()
    {
        using var box = new Sandbox();
        box.File("a.txt");
        box.File("b.txt");
        var op = FileOperation.Remove([box.PathOf("a.txt"), box.PathOf("b.txt")], toTrash: true);
        op.MoveToTrash = _ => throw new IOException("no trash here");
        op.OnTrashFailed = (_, _) => FileOperation.TrashChoice.Cancel;
        Assert.True(op.Run().Cancelled);
        Assert.Equal(["a.txt", "b.txt"], box.Names());
    }

    [Fact]
    public void Copies_a_large_tree()
    {
        using var box = new Sandbox();
        var expected = new Dictionary<string, string>();
        for (var top = 0; top < 8; top++)
        {
            var path = $"src/top{top}";
            for (var depth = 0; depth < top % 5 + 1; depth++)
            {
                path += $"/level {depth}";
                for (var n = 0; n < 25; n++)
                {
                    var name = $"{path}/file{n}.txt";
                    var content = string.Concat(Enumerable.Repeat($"{top}-{depth}-{n};", n * 40));
                    box.File(name, content);
                    expected[name] = content;
                }
            }
        }
        box.Dir("src/empty/inside");
        box.File("src/.hidden", "h");
        var op = FileOperation.Copy([Pair(box, "src", "dst")]);
        var fractions = new List<double>();
        op.OnProgress = p =>
        {
            if (p.Fraction is { } f)
            {
                fractions.Add(f);
            }
        };
        Assert.Empty(op.Run().Failures);
        foreach (var (name, content) in expected)
        {
            Assert.Equal(content, box.Read("dst" + name[3..]));
        }
        Assert.Equal(["inside"], box.Names("dst/empty"));
        Assert.Equal("h", box.Read("dst/.hidden"));
        Assert.Equal(fractions.Order(), fractions);
        Assert.Equal(1, fractions[^1]);
    }

    [Fact]
    public void Copies_a_large_file_in_chunks_with_its_date()
    {
        using var box = new Sandbox();
        var data = new byte[9 * 1024 * 1024 + 17];
        Random.Shared.NextBytes(data);
        File.WriteAllBytes(box.PathOf("big.bin"), data);
        var old = new DateTime(2001, 9, 9, 1, 46, 40, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(box.PathOf("big.bin"), old);

        Assert.Empty(FileOperation.Copy([Pair(box, "big.bin", "copy.bin")]).Run().Failures);
        Assert.Equal(data, File.ReadAllBytes(box.PathOf("copy.bin")));
        Assert.Equal(old, File.GetLastWriteTimeUtc(box.PathOf("copy.bin")));
    }

    [Fact]
    public void Moving_keeps_the_folders_dates()
    {
        using var box = new Sandbox();
        box.File("src/sub/a.txt");
        var old = new DateTime(2001, 9, 9, 1, 46, 40, DateTimeKind.Utc);
        foreach (var path in new[] { "src/sub", "src" })
        {
            Directory.SetLastWriteTimeUtc(box.PathOf(path), old);
        }
        // Not a rename: the same way as across volumes, one item at a time.
        var op = FileOperation.Move([Pair(box, "src", "dst")]);
        op.ForcesCopy = true;
        Assert.Empty(op.Run().Failures);
        Assert.False(box.Exists("src"));
        foreach (var path in new[] { "dst/sub", "dst" })
        {
            Assert.Equal(old, Directory.GetLastWriteTimeUtc(box.PathOf(path)));
        }
    }

    [Fact]
    public void Remakes_named_pipes()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Named pipes are files only on Unix.");
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        using var box = new Sandbox();
        box.Dir("src");
        FileNode.MakeFifo(box.PathOf("src/pipe"), Convert.ToInt32("640", 8));
        var summary = FileOperation.Copy([Pair(box, "src", "dst")]).Run();
        Assert.Empty(summary.Failures);
        var node = FileNode.Of(box.PathOf("dst/pipe"));
        Assert.Equal(NodeKind.Fifo, node?.Kind);
        Assert.Equal(Convert.ToInt32("640", 8), node!.Value.Mode & 0x1FF);
    }

    [Fact]
    public void Measures_tree_size()
    {
        using var box = new Sandbox();
        box.File("t/a.txt", "12345");
        box.File("t/sub/b.txt", "123");
        Assert.Equal(8, FileOperation.TreeSize(box.PathOf("t")));
        Assert.Equal(5, FileOperation.TreeSize(box.PathOf("t/a.txt")));
        Assert.Equal(0, FileOperation.TreeSize(box.PathOf("nope")));
    }
}
