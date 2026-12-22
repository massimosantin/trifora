using System.Text;

namespace Trifora.Core.Tests;

/// <summary>
/// Keeps the user's own git configuration (identity, signing, hooks, default
/// branch) out of the repositories the tests make, and skips a test where
/// git is not installed.
/// </summary>
internal static class GitTesting
{
    private static readonly Lazy<bool> Prepared = new(() =>
    {
        var empty = Path.Combine(Path.GetTempPath(), "TriforaTests-empty.gitconfig");
        File.WriteAllText(empty, "");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", empty);
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        foreach (var (name, value) in new[]
        {
            ("GIT_AUTHOR_NAME", "Test"), ("GIT_AUTHOR_EMAIL", "test@example.com"),
            ("GIT_COMMITTER_NAME", "Test"), ("GIT_COMMITTER_EMAIL", "test@example.com"),
        })
        {
            Environment.SetEnvironmentVariable(name, value);
        }
        return true;
    });

    /// <summary>Options for the git run by the tests themselves.</summary>
    public static readonly string[] Neutral =
    [
        "-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false",
        "-c", "core.hooksPath=" + (OperatingSystem.IsWindows() ? "NUL" : "/dev/null"), "-c", "init.defaultBranch=main",
        "-c", "core.autocrlf=false",
    ];

    public static void Require()
    {
        _ = Prepared.Value;
        if (!Git.IsAvailable)
        {
            Assert.Skip("git is not installed here");
        }
    }

    /// <summary>Runs git as a person would, asserting it succeeds.</summary>
    public static string Run(string directory, params string[] arguments)
    {
        var result = Git.Launch([.. Neutral, .. arguments], directory);
        Assert.True(result.Status == 0, "git " + string.Join(' ', arguments) + ": " + result.Errors);
        return result.Text;
    }
}

file static class Porcelain
{
    public static byte[] Of(params string[] records) => Encoding.UTF8.GetBytes(string.Concat(records.Select(r => r + "\0")));
}

public sealed class GitStatusParsingTests
{
    private static readonly string Zeros = new('0', 40);

    [Fact]
    public void Reads_the_branch_and_its_upstream()
    {
        var status = Git.ParseStatus(Porcelain.Of(
            "# branch.oid c5071bbe3c81ab9b87159e62e906742bda187b4f", "# branch.head main", "# branch.upstream origin/main", "# branch.ab +2 -3"));
        Assert.Equal("main", status.Branch);
        Assert.Equal("c5071bbe3c81ab9b87159e62e906742bda187b4f", status.Commit);
        Assert.Equal("origin/main", status.Upstream);
        Assert.Equal(2, status.Ahead);
        Assert.Equal(3, status.Behind);
        Assert.Empty(status.Entries);
        Assert.Equal(0, status.ChangeCount);
    }

    [Fact]
    public void Reads_a_repository_without_commits_and_a_detached_head()
    {
        var fresh = Git.ParseStatus(Porcelain.Of("# branch.oid (initial)", "# branch.head main"));
        Assert.Null(fresh.Commit);
        Assert.Equal("main", fresh.Branch);
        Assert.Null(fresh.Upstream);
        var detached = Git.ParseStatus(Porcelain.Of("# branch.oid " + Zeros, "# branch.head (detached)"));
        Assert.Null(detached.Branch);
        Assert.Equal(Zeros, detached.Commit);
    }

    [Fact]
    public void Reads_changed_files()
    {
        var status = Git.ParseStatus(Porcelain.Of(
            $"1 .M N... 100644 100644 100644 {Zeros} {Zeros} a.txt",
            $"1 M. N... 100644 100644 100644 {Zeros} {Zeros} src/in stage.txt",
            $"1 MM N... 100644 100644 100644 {Zeros} {Zeros} both.txt",
            $"1 A. N... 000000 100644 100644 {Zeros} {Zeros} new.txt",
            $"1 .D N... 100644 100644 000000 {Zeros} {Zeros} gone.txt",
            $"1 .T N... 100644 100644 120000 {Zeros} {Zeros} link"));
        Assert.Equal([
            new GitEntry("a.txt", GitEntryState.Changed(null, GitChange.Modified)),
            new GitEntry("src/in stage.txt", GitEntryState.Changed(GitChange.Modified, null)),
            new GitEntry("both.txt", GitEntryState.Changed(GitChange.Modified, GitChange.Modified)),
            new GitEntry("new.txt", GitEntryState.Changed(GitChange.Added, null)),
            new GitEntry("gone.txt", GitEntryState.Changed(null, GitChange.Deleted)),
            new GitEntry("link", GitEntryState.Changed(null, GitChange.TypeChanged)),
        ], status.Entries);
        Assert.Equal(6, status.ChangeCount);
    }

    [Fact]
    public void Reads_renames_with_the_old_path_in_its_own_record()
    {
        var status = Git.ParseStatus(Porcelain.Of(
            $"2 R. N... 100644 100644 100644 {Zeros} {Zeros} R100 dir with space/renamed.txt",
            "dir with space/è file.txt",
            $"1 .M N... 100644 100644 100644 {Zeros} {Zeros} after.txt"));
        Assert.Equal([
            new GitEntry("dir with space/renamed.txt", GitEntryState.Changed(GitChange.Renamed, null), OriginalPath: "dir with space/è file.txt"),
            new GitEntry("after.txt", GitEntryState.Changed(null, GitChange.Modified)),
        ], status.Entries);
    }

    [Fact]
    public void Reads_conflicts_untracked_and_ignored()
    {
        var status = Git.ParseStatus(Porcelain.Of(
            $"u UU N... 100644 100644 100644 100644 {Zeros} {Zeros} {Zeros} both changed.txt",
            "? new.txt", "? newdir/", "! build/", "! y.log"));
        Assert.Equal([
            new GitEntry("both changed.txt", GitEntryState.Conflicted),
            new GitEntry("new.txt", GitEntryState.Untracked),
            new GitEntry("newdir", GitEntryState.Untracked, IsDirectory: true),
            new GitEntry("build", GitEntryState.Ignored, IsDirectory: true),
            new GitEntry("y.log", GitEntryState.Ignored),
        ], status.Entries);
        // Ignored files are not changes.
        Assert.Equal(3, status.ChangeCount);
    }

    [Fact]
    public void Skips_what_it_does_not_understand()
    {
        var status = Git.ParseStatus(Porcelain.Of("# stash 3", "1 .M too short", "x something new", "? ok.txt"));
        Assert.Equal([new GitEntry("ok.txt", GitEntryState.Untracked)], status.Entries);
        Assert.Empty(Git.ParseStatus([]).Entries);
    }
}

public sealed class GitStateIndexTests
{
    private static GitStateIndex Index() => new(new GitStatus
    {
        Entries =
        [
            new GitEntry("a.txt", GitEntryState.Changed(null, GitChange.Modified)),
            new GitEntry("src/b.txt", GitEntryState.Changed(GitChange.Modified, null)),
            new GitEntry("src/deep/c.txt", GitEntryState.Changed(GitChange.Added, null)),
            new GitEntry("docs/guide.md", GitEntryState.Changed(GitChange.Added, GitChange.Modified)),
            new GitEntry("docs/removed.md", GitEntryState.Changed(null, GitChange.Deleted)),
            new GitEntry("lib/merge.c", GitEntryState.Conflicted),
            new GitEntry("new/place.txt", GitEntryState.Changed(GitChange.Renamed, null), OriginalPath: "old/place.txt"),
            new GitEntry("notes.txt", GitEntryState.Untracked),
            new GitEntry("drafts", GitEntryState.Untracked, IsDirectory: true),
            new GitEntry("tools/scratch", GitEntryState.Untracked, IsDirectory: true),
            new GitEntry("build", GitEntryState.Ignored, IsDirectory: true),
            new GitEntry("logs/today.log", GitEntryState.Ignored),
        ],
    });

    private static GitRowState Entry(GitEntryState state) => GitRowState.Of(state);
    private static GitRowState Folder(GitFolderChanges changes) => GitRowState.FolderWith(changes);

    [Fact]
    public void Files_have_their_own_state()
    {
        var index = Index();
        Assert.Equal(Entry(GitEntryState.Changed(null, GitChange.Modified)), index.State("a.txt"));
        Assert.Equal(Entry(GitEntryState.Changed(GitChange.Modified, null)), index.State("src/b.txt"));
        Assert.Equal(Entry(GitEntryState.Changed(GitChange.Added, null)), index.State("src/deep/c.txt"));
        Assert.Equal(Entry(GitEntryState.Untracked), index.State("notes.txt"));
        Assert.Equal(Entry(GitEntryState.Ignored), index.State("logs/today.log"));
        // A clean file has no state; where a renamed file was there is nothing.
        Assert.Null(index.State("README.md"));
        Assert.Null(index.State("src/clean.txt"));
        Assert.Null(index.State("old/place.txt"));
    }

    [Fact]
    public void Folders_sum_up_the_changes_inside()
    {
        var index = Index();
        Assert.Equal(Folder(GitFolderChanges.Staged), index.State("src"));
        Assert.Equal(Folder(GitFolderChanges.Staged), index.State("src/deep"));
        Assert.Equal(Folder(GitFolderChanges.Staged | GitFolderChanges.Unstaged), index.State("docs"));
        Assert.Equal(Folder(GitFolderChanges.Conflicted), index.State("lib"));
        Assert.Equal(Folder(GitFolderChanges.Unstaged), index.State("tools"));
        // A rename marks the folder it left and the one it went to.
        Assert.Equal(Folder(GitFolderChanges.Staged), index.State("new"));
        Assert.Equal(Folder(GitFolderChanges.Staged), index.State("old"));
        // An ignored file does not mark its folder.
        Assert.Null(index.State("logs"));
        // "src" is not "sr" nor "srcs".
        Assert.Null(index.State("sr"));
        Assert.Null(index.State("srcs"));
    }

    [Fact]
    public void Everything_inside_an_untracked_or_ignored_folder_has_its_state()
    {
        var index = Index();
        Assert.Equal(Entry(GitEntryState.Untracked), index.State("drafts"));
        Assert.Equal(Entry(GitEntryState.Untracked), index.State("drafts/2026/any.txt"));
        Assert.Equal(Entry(GitEntryState.Untracked), index.State("tools/scratch/x"));
        Assert.Equal(Entry(GitEntryState.Ignored), index.State("build"));
        Assert.Equal(Entry(GitEntryState.Ignored), index.State("build/debug/bifora.o"));
        // A changed file is not a folder: nothing is "inside" it.
        Assert.Null(index.State("a.txt/x"));
    }

    [Fact]
    public void Names_that_differ_only_in_Unicode_form_are_the_same()
    {
        // Composed in git, decomposed as some volumes give names back.
        var index = new GitStateIndex(new GitStatus { Entries = [new GitEntry("caffè/però.txt", GitEntryState.Untracked)] });
        Assert.Equal(Folder(GitFolderChanges.Unstaged), index.State("caffè"));
        Assert.Equal(Entry(GitEntryState.Untracked), index.State("caffè/però.txt"));
    }
}

public sealed class GitRepositoryTests
{
    public GitRepositoryTests() => GitTesting.Require();

    private static string Git_(Sandbox box, string folder, params string[] arguments) =>
        GitTesting.Run(folder.Length == 0 ? box.Root : box.PathOf(folder), arguments);

    private static string G(Sandbox box, params string[] arguments) => Git_(box, "", arguments);

    internal static void MakeRepository(Sandbox box)
    {
        G(box, "init", "-q");
        box.File(".gitignore", "build/\n*.log\n");
        box.File("a.txt", "a");
        box.File("src/b.txt", "b");
        box.File("src/però è così.txt", "c");
        G(box, "add", "-A");
        G(box, "commit", "-q", "-m", "one");
    }

    /// <summary>Identity and signing for the commits made through <see cref="Git.Commit"/>, read from the configuration of the repository.</summary>
    private static void Configure(Sandbox box, string folder = "")
    {
        Git_(box, folder, "config", "user.name", "Test");
        Git_(box, folder, "config", "user.email", "test@example.com");
        Git_(box, folder, "config", "commit.gpgsign", "false");
        Git_(box, folder, "config", "core.hooksPath", OperatingSystem.IsWindows() ? "NUL" : "/dev/null");
    }

    /// <summary>The entries of the status, as "XY path" with dots for "unchanged".</summary>
    private static List<string> Short(Sandbox box) => Git.Status(box.Root).Entries.Select(entry => entry.State.Kind switch
    {
        GitStateKind.Changed => $"{Letter(entry.State.Staged)}{Letter(entry.State.Unstaged)} {entry.Path}",
        GitStateKind.Conflicted => "UU " + entry.Path,
        GitStateKind.Untracked => "?? " + entry.Path,
        _ => "!! " + entry.Path,
    }).Order(StringComparer.Ordinal).ToList();

    private static char Letter(GitChange? change) => change is { } c ? (char)c : '.';

    [Fact]
    public void Finds_git()
    {
        Assert.NotNull(Git.Executable);
        Assert.NotEqual("/nowhere/usr/bin/git", Git.FindExecutable(developerDirectory: "/nowhere"));
    }

    [Fact]
    public void Locates_the_repository_from_any_folder_inside()
    {
        using var box = new Sandbox();
        Assert.Null(Git.Locate(box.Root));
        MakeRepository(box);
        box.Dir("src/deep/er");

        var root = Git.Locate(box.Root)!;
        Assert.Equal(box.Root, root.Root);
        Assert.Equal("", root.Prefix);
        Assert.Equal(box.PathOf(".git"), root.GitDirectory);

        var deep = Git.Locate(box.PathOf("src/deep/er"))!;
        Assert.Equal(root.Root, deep.Root);
        Assert.Equal("src/deep/er/", deep.Prefix);

        // The inside of .git is not part of the working tree.
        Assert.Null(Git.Locate(box.PathOf(".git")));
        Assert.Null(Git.Locate(box.PathOf(".git/objects")));
    }

    [Fact]
    public void A_stray_dot_git_is_not_a_repository()
    {
        using var box = new Sandbox();
        box.Dir("project/.git");
        box.File("other/.git", "not a pointer");
        Assert.Null(Git.Locate(box.PathOf("project")));
        Assert.Null(Git.Locate(box.PathOf("other")));
    }

    [Fact]
    public void Locates_a_linked_working_tree()
    {
        using var box = new Sandbox();
        box.Dir("main");
        Git_(box, "main", "init", "-q");
        box.File("main/a.txt", "a");
        Git_(box, "main", "add", "-A");
        Git_(box, "main", "commit", "-q", "-m", "one");
        Git_(box, "main", "worktree", "add", "-q", "-b", "side", "../linked");
        box.Dir("linked/sub");

        var location = Git.Locate(box.PathOf("linked/sub"))!;
        Assert.Equal(box.PathOf("linked"), location.Root);
        Assert.Equal("sub/", location.Prefix);
        Assert.EndsWith(Path.Combine("main", ".git", "worktrees", "linked"), location.GitDirectory, StringComparison.Ordinal);
        Assert.Equal("side", Git.Status(location.Root).Branch);
    }

    [Fact]
    public void Reports_branch_and_changes()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        var clean = Git.Status(box.Root);
        Assert.Equal("main", clean.Branch);
        Assert.Equal(40, clean.Commit?.Length);
        Assert.Null(clean.Upstream);
        Assert.Empty(clean.Entries);

        box.File("a.txt", "changed");
        box.File("src/però è così.txt", "changed");
        G(box, "add", "src/però è così.txt");
        box.File("new file.txt", "n");
        box.File("fresh/inside/x.txt", "x");
        box.File("build/out.o", "o");
        box.File("src/trace.log", "l");
        G(box, "mv", "src/b.txt", "src/renamed.txt");

        var status = Git.Status(box.Root);
        Assert.Equal(new HashSet<GitEntry>
        {
            new("a.txt", GitEntryState.Changed(null, GitChange.Modified)),
            new("src/però è così.txt", GitEntryState.Changed(GitChange.Modified, null)),
            new("src/renamed.txt", GitEntryState.Changed(GitChange.Renamed, null), OriginalPath: "src/b.txt"),
            new("new file.txt", GitEntryState.Untracked),
            new("fresh", GitEntryState.Untracked, IsDirectory: true),
            new("build", GitEntryState.Ignored, IsDirectory: true),
            new("src/trace.log", GitEntryState.Ignored),
        }, status.Entries.ToHashSet());
        Assert.Equal(5, status.ChangeCount);

        var location = Git.Locate(box.PathOf("src"))!;
        var index = new GitStateIndex(status);
        Assert.Equal(GitRowState.Of(GitEntryState.Changed(GitChange.Renamed, null)), index.State(location.Prefix + "renamed.txt"));
        Assert.Equal(GitRowState.Of(GitEntryState.Ignored), index.State(location.Prefix + "trace.log"));
        Assert.Equal(GitRowState.FolderWith(GitFolderChanges.Staged), index.State("src"));
        Assert.Equal(GitRowState.Of(GitEntryState.Untracked), index.State("fresh/inside/x.txt"));
    }

    [Fact]
    public void Reports_ahead_and_behind_its_upstream()
    {
        using var box = new Sandbox();
        box.Dir("work");
        G(box, "init", "-q", "--bare", "origin.git");
        Git_(box, "work", "init", "-q");
        box.File("work/a.txt", "a");
        Git_(box, "work", "add", "-A");
        Git_(box, "work", "commit", "-q", "-m", "one");
        Git_(box, "work", "remote", "add", "origin", "../origin.git");
        Git_(box, "work", "push", "-q", "-u", "origin", "main");
        box.File("work/a.txt", "b");
        Git_(box, "work", "commit", "-q", "-am", "two");

        var status = Git.Status(box.PathOf("work"));
        Assert.Equal("origin/main", status.Upstream);
        Assert.Equal(1, status.Ahead);
        Assert.Equal(0, status.Behind);
    }

    [Fact]
    public void Reports_conflicts_and_a_detached_head()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        G(box, "checkout", "-q", "-b", "side");
        box.File("a.txt", "side");
        G(box, "commit", "-q", "-am", "side");
        G(box, "checkout", "-q", "main");
        box.File("a.txt", "main");
        G(box, "commit", "-q", "-am", "main");
        // The merge stops on the conflict: its exit status is not zero.
        Git.Run([.. GitTesting.Neutral, "merge", "-q", "side"], box.Root);
        Assert.Equal([new GitEntry("a.txt", GitEntryState.Conflicted)], Git.Status(box.Root).Entries);

        G(box, "merge", "--abort");
        G(box, "checkout", "-q", "--detach");
        var detached = Git.Status(box.Root);
        Assert.Null(detached.Branch);
        Assert.Equal(40, detached.Commit?.Length);
    }

    [Fact]
    public void Does_not_write_to_the_repository()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        // A file touched without changing it makes git want to refresh the index.
        File.SetLastWriteTime(box.File("a.txt", "a"), DateTime.Now.AddMinutes(1));
        var before = File.ReadAllBytes(box.PathOf(".git/index"));
        Git.Status(box.Root);
        Assert.Equal(before, File.ReadAllBytes(box.PathOf(".git/index")));
    }

    [Fact]
    public void Fails_outside_a_repository()
    {
        using var box = new Sandbox();
        Assert.Throws<GitException>(() => Git.Status(box.Root));
    }

    [Fact]
    public void Stages_files_folders_and_deletions()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        box.File("a.txt", "changed");
        box.File("new.txt", "n");
        box.File("src/b.txt", "changed");
        box.File("src/more/x.txt", "x");
        File.Delete(box.PathOf("src/però è così.txt"));
        Assert.Equal([".D src/però è così.txt", ".M a.txt", ".M src/b.txt", "?? new.txt", "?? src/more"], Short(box));

        Git.Stage(["a.txt", "new.txt"], box.Root);
        Assert.Equal([".D src/però è così.txt", ".M src/b.txt", "?? src/more", "A. new.txt", "M. a.txt"], Short(box));

        // A folder stands for what is inside, deleted files included.
        Git.Stage(["src"], box.Root);
        Assert.Equal(["A. new.txt", "A. src/more/x.txt", "D. src/però è così.txt", "M. a.txt", "M. src/b.txt"], Short(box));
        Git.Stage([], box.Root);
    }

    [Fact]
    public void Takes_names_as_they_are()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows does not allow * in a name");
        }
        using var box = new Sandbox();
        MakeRepository(box);
        // As a pattern this name would match the other file too.
        box.File("we[i]rd*.txt", "x");
        box.File("weird-other.txt", "x");
        Git.Stage(["we[i]rd*.txt"], box.Root);
        Assert.Equal(["?? weird-other.txt", "A. we[i]rd*.txt"], Short(box));
        Git.Unstage(["we[i]rd*.txt"], box.Root);
        Assert.Equal(["?? we[i]rd*.txt", "?? weird-other.txt"], Short(box));
    }

    [Fact]
    public void Refuses_to_stage_an_ignored_file()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        box.File("trace.log", "l");
        Assert.Throws<GitException>(() => Git.Stage(["trace.log"], box.Root));
    }

    [Fact]
    public void Stages_everything_and_unstages()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        box.File("a.txt", "changed");
        box.File("src/b.txt", "changed");
        box.File("new.txt", "n");
        File.Delete(box.PathOf("src/però è così.txt"));
        Git.StageAll(box.Root);
        Assert.Equal(["A. new.txt", "D. src/però è così.txt", "M. a.txt", "M. src/b.txt"], Short(box));

        Git.Unstage(["a.txt", "src"], box.Root);
        Assert.Equal([".D src/però è così.txt", ".M a.txt", ".M src/b.txt", "A. new.txt"], Short(box));
        // The files themselves are untouched.
        Assert.Equal("changed", box.Read("a.txt"));
        // An untracked path is none of its business.
        box.File("other.txt", "o");
        Assert.Throws<GitException>(() => Git.Unstage(["other.txt"], box.Root));
    }

    [Fact]
    public void Unstages_before_the_first_commit()
    {
        using var box = new Sandbox();
        G(box, "init", "-q");
        box.File("a.txt", "a");
        box.File("dir/b.txt", "b");
        Git.StageAll(box.Root);
        Assert.Equal(["A. a.txt", "A. dir/b.txt"], Short(box));
        Git.Unstage(["dir"], box.Root);
        Assert.Equal(["?? dir", "A. a.txt"], Short(box));
        Assert.True(box.Exists("dir/b.txt"));
    }

    [Fact]
    public void Commits_what_is_staged()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Configure(box);
        box.File("a.txt", "changed");
        box.File("src/b.txt", "changed");
        Git.Stage(["a.txt"], box.Root);

        var message = "Change a\n\n# not a comment\n-m is not an option here";
        var name = Git.Commit(message, box.Root);
        Assert.True(name.Length >= 7);
        Assert.Equal(message, G(box, "log", "-1", "--format=%B").Trim());
        Assert.Equal(name, G(box, "log", "-1", "--format=%h").Trim());
        // What was not staged is still to commit.
        Assert.Equal([".M src/b.txt"], Short(box));
    }

    [Fact]
    public void Refuses_a_commit_with_nothing_staged()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Configure(box);
        box.File("a.txt", "changed");
        Assert.Throws<GitException>(() => Git.Commit("nothing", box.Root));
        Assert.Equal("one\n", G(box, "log", "--format=%s"));
    }

    [Fact]
    public void Reports_what_a_hook_says_when_it_refuses()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Configure(box);
        var hook = box.File("hooks/pre-commit", "#!/bin/sh\necho 'the tests fail' >&2\nexit 1\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, (UnixFileMode)0b111_101_101);
        }
        G(box, "config", "core.hooksPath", box.PathOf("hooks"));
        box.File("a.txt", "changed");
        Git.Stage(["a.txt"], box.Root);
        var error = Assert.Throws<GitException>(() => Git.Commit("refused", box.Root));
        Assert.Equal("the tests fail", error.Said);
    }

    [Fact]
    public void Reads_the_log()
    {
        static string Record(params string[] fields) => string.Join('\x1f', fields) + "\0";
        var commits = Git.ParseLog(Encoding.UTF8.GetBytes(
            Record("aaaa1111", "aaaa", "Ada Lovelace", "1700000000", "HEAD -> main, origin/main, tag: v1.0", "Fix: the parser")
            + Record("bbbb2222", "bbbb", "Bob", "1600000000", "", "A subject\x1fwith a separator in it")
            + "broken record\0"));
        Assert.Equal([
            new GitCommit("aaaa1111", "aaaa", "Fix: the parser", "Ada Lovelace", DateTimeOffset.FromUnixTimeSeconds(1_700_000_000),
                ["HEAD -> main", "origin/main", "tag: v1.0"]),
            new GitCommit("bbbb2222", "bbbb", "A subject\x1fwith a separator in it", "Bob", DateTimeOffset.FromUnixTimeSeconds(1_600_000_000), []),
        ], commits);
        Assert.Empty(Git.ParseLog([]));
    }

    /// <summary>A repository with three commits: the second renames a file, the third changes another.</summary>
    internal static void MakeHistory(Sandbox box)
    {
        MakeRepository(box);
        Configure(box);
        G(box, "mv", "src/b.txt", "src/renamed.txt");
        G(box, "commit", "-q", "-m", "two: rename b");
        box.File("a.txt", "a changed\n");
        G(box, "commit", "-q", "-am", "three: change a");
        G(box, "tag", "v1");
    }

    [Fact]
    public void Lists_the_history()
    {
        using var box = new Sandbox();
        MakeHistory(box);
        var all = Git.Log(box.Root, 100);
        Assert.Equal(["three: change a", "two: rename b", "one"], all.Select(c => c.Subject));
        Assert.Equal("Test", all[0].Author);
        Assert.Equal(40, all[0].Hash.Length);
        Assert.StartsWith(all[0].ShortHash, all[0].Hash, StringComparison.Ordinal);
        Assert.Contains("HEAD -> main", all[0].Refs);
        Assert.Contains("tag: v1", all[0].Refs);
        Assert.Empty(all[1].Refs);
        Assert.True((DateTimeOffset.Now - all[0].Date).Duration() < TimeSpan.FromMinutes(2));

        Assert.Equal(2, Git.Log(box.Root, 2).Count);
        // Of a file, of a folder, and through a rename.
        Assert.Equal(["three: change a", "one"], Git.Log(box.Root, 100, ["a.txt"]).Select(c => c.Subject));
        Assert.Equal(["two: rename b", "one"], Git.Log(box.Root, 100, ["src"]).Select(c => c.Subject));
        Assert.Equal(["two: rename b"], Git.Log(box.Root, 100, ["src/renamed.txt"]).Select(c => c.Subject));
        Assert.Equal(["two: rename b", "one"], Git.Log(box.Root, 100, ["src/renamed.txt"], follow: true).Select(c => c.Subject));
        Assert.Empty(Git.Log(box.Root, 100, ["no such file"]));
    }

    [Fact]
    public void A_repository_without_commits_has_no_history()
    {
        using var box = new Sandbox();
        G(box, "init", "-q");
        Assert.Empty(Git.Log(box.Root, 10));
    }

    [Fact]
    public void Exports_a_commit_as_an_archive()
    {
        using var box = new Sandbox();
        MakeHistory(box);
        var first = Git.Log(box.Root, 100)[^1];
        box.Dir("out");
        var archive = box.PathOf("out/first commit.tar");
        Git.Export(first.Hash, archive, box.Root);

        // The files as they were then: before the rename and the change.
        var listing = Archive.List(archive);
        Assert.Equal(["b.txt", "però è così.txt"], listing.Children("src").Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Contains(listing.Entries, e => e.Path == "a.txt");
        ArchiveJob.Extract(archive, ["a.txt"], box.PathOf("out")).Run();
        Assert.Equal("a", box.Read("out/a.txt"));
        Assert.Equal("a changed\n", box.Read("a.txt"));
        // Nothing half-written is left beside it.
        Assert.Equal(["a.txt", "first commit.tar"], box.Names("out"));

        Assert.Throws<GitException>(() => Git.Export("nosuchcommit", box.PathOf("out/x.tar"), box.Root));
        Assert.False(box.Exists("out/x.tar"));
        Assert.False(box.Exists("out/x.tar.partial"));
    }

    [Fact]
    public void Shows_a_commit_as_a_patch()
    {
        using var box = new Sandbox();
        MakeHistory(box);
        var commits = Git.Log(box.Root, 100);
        var third = Git.Show(commits[0].Hash, box.Root);
        Assert.Contains("three: change a", third, StringComparison.Ordinal);
        Assert.Contains("Author: Test <test@example.com>", third, StringComparison.Ordinal);
        Assert.Contains("+a changed", third, StringComparison.Ordinal);
        var first = Git.Show(commits[2].Hash, box.Root, ["a.txt"]);
        Assert.Contains("+++ b/a.txt", first, StringComparison.Ordinal);
        Assert.DoesNotContain("src/b.txt", first, StringComparison.Ordinal);
    }

    [Fact]
    public void Makes_a_repository()
    {
        using var box = new Sandbox();
        box.File("project/a.txt", "a");
        var project = box.PathOf("project");
        Assert.Null(Git.Locate(project));
        Git.Initialize(project, ignoringSystemFiles: true);

        Assert.Equal("", Git.Locate(project)?.Prefix);
        var status = Git.Status(project);
        Assert.False(string.IsNullOrEmpty(status.Branch));
        Assert.Null(status.Commit);
        Assert.Equal(Git.SystemFilesIgnored, box.Read("project/.gitignore"));
        Assert.Equal(new HashSet<string> { ".gitignore", "a.txt" }, status.Entries.Select(e => e.Path).ToHashSet());

        // A .gitignore that is already there is left as it is.
        box.File("other/.gitignore", "mine\n");
        Git.Initialize(box.PathOf("other"), ignoringSystemFiles: true);
        Assert.Equal("mine\n", box.Read("other/.gitignore"));
        box.Dir("bare");
        Git.Initialize(box.PathOf("bare"));
        Assert.False(box.Exists("bare/.gitignore"));
        Assert.True(box.Exists("bare/.git/HEAD"));
    }

    [Fact]
    public void Names_the_folder_of_a_clone()
    {
        Assert.Equal("project", Git.CloneName("git@github.com:me/project.git"));
        Assert.Equal("My Project", Git.CloneName("https://example.org/group/My Project.git/"));
        Assert.Equal("plain", Git.CloneName("https://example.org/plain"));
        Assert.Equal("thing", Git.CloneName("/Users/me/repos/thing/.git"));
        Assert.Equal("origin", Git.CloneName("../origin.git"));
        Assert.Equal("project", Git.CloneName("host:project"));
        Assert.Equal("backup", Git.CloneName(" backup.bundle\n"));
        Assert.Equal("repository", Git.CloneName(""));
        Assert.Equal("example.org", Git.CloneName("https://example.org/"));
    }

    /// <summary><c>work</c> with one commit and <c>origin.git</c>, an empty repository to push to.</summary>
    private static void MakeWorkAndOrigin(Sandbox box)
    {
        G(box, "init", "-q", "--bare", "origin.git");
        box.Dir("work");
        Git_(box, "work", "init", "-q");
        Configure(box, "work");
        box.File("work/a.txt", "one\n");
        Git_(box, "work", "add", "-A");
        Git_(box, "work", "commit", "-q", "-m", "one");
        Git.AddRemote("origin", "../origin.git", box.PathOf("work"));
    }

    [Fact]
    public void Clones_a_repository()
    {
        using var box = new Sandbox();
        MakeWorkAndOrigin(box);
        Assert.True(Git.Push(box.PathOf("work")).Succeeded);
        var copies = box.Dir("copies");

        var report = Git.Clone("../origin.git", copies, "mine");
        Assert.True(report.Succeeded, report.Output);
        Assert.Equal("git clone -- ../origin.git mine", report.Command);
        Assert.Equal("one\n", box.Read("copies/mine/a.txt"));
        Assert.Equal("origin/main", Git.Status(box.PathOf("copies/mine")).Upstream);

        // Where there is something already, git refuses and says why.
        var again = Git.Clone("../origin.git", copies, "mine");
        Assert.False(again.Succeeded);
        Assert.Contains("already exists", again.Output, StringComparison.Ordinal);
        var missing = Git.Clone("../no-such.git", copies, "none");
        Assert.False(missing.Succeeded);
        Assert.False(box.Exists("copies/none"));

        Assert.Throws<GitException>(() => Git.Clone("--upload-pack=x", copies, "x"));
        Assert.Throws<GitException>(() => Git.Clone("../origin.git", copies, "a/b"));
        Assert.Throws<GitException>(() => Git.Clone("../origin.git", copies, ""));
    }

    [Fact]
    public void Writes_ignore_patterns()
    {
        Assert.Equal("/build/", GitIgnore.Pattern("build", isDirectory: true));
        Assert.Equal("/src/notes.txt", GitIgnore.Pattern("src/notes.txt", isDirectory: false));
        Assert.Equal("/we\\[i]rd\\*\\?.txt", GitIgnore.Pattern("we[i]rd*?.txt", isDirectory: false));
        Assert.Equal("/back\\\\slash", GitIgnore.Pattern("back\\slash", isDirectory: false));
        Assert.Equal("/ends with spaces\\ \\ ", GitIgnore.Pattern("ends with spaces  ", isDirectory: false));
        Assert.Equal("/#not a comment", GitIgnore.Pattern("#not a comment", isDirectory: false));

        Assert.Equal("/a\n/b/\n", GitIgnore.Adding(["/a", "/b/"], ""));
        Assert.Equal("*.log\n/a\n/c\n", GitIgnore.Adding(["/a", "/c"], "*.log\n/a\n"));
        // A last line without its line break gets one first.
        Assert.Equal("*.log\n/a\n", GitIgnore.Adding(["/a", "/a"], "*.log"));
        Assert.Equal("*.log\n", GitIgnore.Adding([], "*.log"));
    }

    [Fact]
    public void Ignores_files_and_folders()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        var odd = OperatingSystem.IsWindows() ? "notes [draft].txt" : "notes [draft]*.txt";
        box.File(odd, "n");
        box.File("notes other.txt", "n");
        box.File("cache/data.bin", "d");
        box.File("src/local.cfg", "c");
        var spaced = OperatingSystem.IsWindows() ? null : "ends with space ";
        if (spaced is not null)
        {
            box.File(spaced, "e");
        }

        List<(string, bool)> paths = [(odd, false), ("cache", true), ("src/local.cfg", false)];
        if (spaced is not null)
        {
            paths.Add((spaced, false));
        }
        paths.Add(("build", true));
        var added = GitIgnore.Add(paths, box.Root);
        // "build/" was there already, as written by hand.
        List<string> expected = [GitIgnore.Pattern(odd, false), "/cache/", "/src/local.cfg"];
        if (spaced is not null)
        {
            expected.Add("/ends with space\\ ");
        }
        expected.Add("/build/");
        Assert.Equal(expected, added);
        Assert.StartsWith("build/\n*.log\n/notes", box.Read(".gitignore"), StringComparison.Ordinal);

        var states = Git.Status(box.Root).Entries.ToDictionary(e => e.Path, e => e.State);
        Assert.Equal(GitEntryState.Ignored, states[odd]);
        Assert.Equal(GitEntryState.Ignored, states["cache"]);
        Assert.Equal(GitEntryState.Ignored, states["src/local.cfg"]);
        if (spaced is not null)
        {
            Assert.Equal(GitEntryState.Ignored, states[spaced]);
        }
        // The pattern is the name, not a pattern: the other file is not caught.
        Assert.Equal(GitEntryState.Untracked, states["notes other.txt"]);
        Assert.Equal(GitEntryState.Changed(null, GitChange.Modified), states[".gitignore"]);

        // Asked again, nothing is written.
        Assert.Empty(GitIgnore.Add([("cache", true)], box.Root));
        // With no .gitignore the file is made.
        box.Dir("fresh");
        Git.Initialize(box.PathOf("fresh"));
        Assert.Equal(["/x.txt"], GitIgnore.Add([("x.txt", false), ("line\nbreak", false)], box.PathOf("fresh")));
        Assert.Equal("/x.txt\n", box.Read("fresh/.gitignore"));
    }

    [Fact]
    public void Reads_the_remotes()
    {
        var remotes = Git.ParseRemotes(
            "origin\tgit@example.com:me/project.git (fetch)\norigin\tgit@example.com:me/project.git (push)\n"
            + "mirror\thttps://example.org/a b.git (fetch)\nmirror\tssh://example.org/push.git (push)\nnonsense\n\n");
        Assert.Equal([
            new GitRemote("origin", "git@example.com:me/project.git", null),
            new GitRemote("mirror", "https://example.org/a b.git", "ssh://example.org/push.git"),
        ], remotes);
    }

    [Fact]
    public void Manages_remotes()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Assert.Empty(Git.Remotes(box.Root));
        Git.AddRemote("origin", "../origin.git", box.Root);
        Git.AddRemote(" backup ", "https://example.org/x.git", box.Root);
        Assert.Equal(["backup", "origin"], Git.Remotes(box.Root).Select(r => r.Name).Order(StringComparer.Ordinal));
        Git.SetRemoteUrl("backup", "https://example.org/y.git", box.Root);
        Assert.Equal("https://example.org/y.git", Git.Remotes(box.Root).First(r => r.Name == "backup").Url);
        Git.RemoveRemote("backup", box.Root);
        Assert.Equal(["origin"], Git.Remotes(box.Root).Select(r => r.Name));

        // Nothing typed may be read by git as an option.
        Assert.Throws<GitException>(() => Git.AddRemote("x", "--upload-pack=touch /tmp/x", box.Root));
        Assert.Throws<GitException>(() => Git.AddRemote("-x", "u", box.Root));
        Assert.Throws<GitException>(() => Git.AddRemote("", "u", box.Root));
        Assert.Throws<GitException>(() => Git.AddRemote("origin", "again", box.Root));
    }

    [Fact]
    public void Pushes_fetches_and_pulls()
    {
        using var box = new Sandbox();
        MakeWorkAndOrigin(box);
        var work = box.PathOf("work");

        // The first push makes the branch follow the remote one.
        var first = Git.Push(work);
        Assert.True(first.Succeeded, first.Output);
        Assert.Equal("git push -u origin main", first.Command);
        Assert.Equal("origin/main", Git.Status(work).Upstream);
        box.File("work/a.txt", "two\n");
        Git_(box, "work", "commit", "-q", "-am", "two");
        Assert.Equal(1, Git.Status(work).Ahead);
        var second = Git.Push(work);
        Assert.True(second.Succeeded);
        Assert.Equal("git push", second.Command);
        Assert.Contains("main -> main", second.Output, StringComparison.Ordinal);
        Assert.Equal(0, Git.Status(work).Ahead);

        // Someone else pushes a commit.
        G(box, "clone", "-q", "origin.git", "other");
        Configure(box, "other");
        box.File("other/b.txt", "theirs\n");
        Git_(box, "other", "add", "-A");
        Git_(box, "other", "commit", "-q", "-m", "three");
        Assert.True(Git.Push(box.PathOf("other")).Succeeded);

        // Fetch sees it; pull brings it in.
        Assert.Equal(0, Git.Status(work).Behind);
        Assert.True(Git.Fetch(work).Succeeded);
        Assert.Equal(1, Git.Status(work).Behind);
        Assert.False(box.Exists("work/b.txt"));
        var pull = Git.Pull(work);
        Assert.True(pull.Succeeded, pull.Output);
        Assert.Equal("theirs\n", box.Read("work/b.txt"));
        Assert.Equal(0, Git.Status(work).Behind);
    }

    [Fact]
    public void Reports_a_push_that_is_refused()
    {
        using var box = new Sandbox();
        MakeWorkAndOrigin(box);
        var work = box.PathOf("work");
        Assert.True(Git.Push(work).Succeeded);
        G(box, "clone", "-q", "origin.git", "other");
        Configure(box, "other");
        box.File("other/b.txt", "theirs\n");
        Git_(box, "other", "add", "-A");
        Git_(box, "other", "commit", "-q", "-m", "theirs");
        Assert.True(Git.Push(box.PathOf("other")).Succeeded);

        // Behind the remote: git says so, and nothing is thrown.
        box.File("work/a.txt", "mine\n");
        Git_(box, "work", "commit", "-q", "-am", "mine");
        var refused = Git.Push(work);
        Assert.False(refused.Succeeded);
        Assert.Contains("rejected", refused.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void A_push_needs_a_remote_to_go_to()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Assert.Throws<GitException>(() => Git.Push(box.Root));
        // Two remotes, none called origin: which one is not ours to guess.
        Git.AddRemote("one", "../one.git", box.Root);
        Git.AddRemote("two", "../two.git", box.Root);
        Assert.Throws<GitException>(() => Git.Push(box.Root));
    }

    [Fact]
    public void Stops_a_command_when_cancelled()
    {
        using var box = new Sandbox();
        MakeWorkAndOrigin(box);
        var cancellation = new GitCancellation();
        cancellation.Cancel();
        Assert.True(cancellation.IsCancelled);
        var error = Assert.Throws<GitException>(() => Git.Fetch(box.PathOf("work"), cancellation));
        Assert.Equal(GitErrorKind.Cancelled, error.Kind);
    }

    [Fact]
    public void Lists_creates_switches_and_deletes_branches()
    {
        using var box = new Sandbox();
        MakeWorkAndOrigin(box);
        var work = box.PathOf("work");
        Assert.True(Git.Push(work).Succeeded);
        Assert.Equal([
            new GitBranch("main", false, true, "origin/main"),
            new GitBranch("origin/main", true, false, null),
        ], Git.Branches(work));

        Git.CreateBranch("topic/new-idea", work);
        Assert.Equal("topic/new-idea", Git.Status(work).Branch);
        Assert.Equal("topic/new-idea", Git.Branches(work).First(b => b.IsCurrent).Name);
        Git.SwitchBranch("main", work);
        Assert.Equal("main", Git.Status(work).Branch);
        // Nothing new on it: it goes without a question.
        Git.DeleteBranch("topic/new-idea", work);

        // A branch with a commit that is nowhere else is not thrown away unless asked twice.
        Git.CreateBranch("precious", work);
        box.File("work/a.txt", "precious\n");
        Git_(box, "work", "commit", "-q", "-am", "precious");
        Git.SwitchBranch("main", work);
        Assert.Equal("one\n", box.Read("work/a.txt"));
        var error = Assert.Throws<GitException>(() => Git.DeleteBranch("precious", work));
        Assert.True(Git.IsUnmerged(error));
        Git.DeleteBranch("precious", work, force: true);
        Assert.Equal(["main"], Git.Branches(work).Where(b => !b.IsRemote).Select(b => b.Name));

        Assert.Throws<GitException>(() => Git.SwitchBranch("no-such-branch", work));
        Assert.Throws<GitException>(() => Git.CreateBranch("main", work));
        Assert.Throws<GitException>(() => Git.CreateBranch("--orphan", work));
        Assert.False(Git.IsUnmerged(new GitException(GitErrorKind.Failed, "something else")));
    }

    [Fact]
    public void Refuses_to_switch_over_changes_that_would_be_lost()
    {
        using var box = new Sandbox();
        MakeWorkAndOrigin(box);
        var work = box.PathOf("work");
        Git.CreateBranch("other", work);
        box.File("work/a.txt", "on other\n");
        Git_(box, "work", "commit", "-q", "-am", "other");
        Git.SwitchBranch("main", work);
        box.File("work/a.txt", "not committed\n");
        Assert.Throws<GitException>(() => Git.SwitchBranch("other", work));
        Assert.Equal("not committed\n", box.Read("work/a.txt"));
        Assert.Equal("main", Git.Status(work).Branch);
    }

    [Fact]
    public void Follows_a_branch_of_the_remote()
    {
        using var box = new Sandbox();
        MakeWorkAndOrigin(box);
        var work = box.PathOf("work");
        Assert.True(Git.Push(work).Succeeded);
        Git.CreateBranch("topic", work);
        Assert.True(Git.Push(work).Succeeded);

        G(box, "clone", "-q", "origin.git", "other");
        var other = box.PathOf("other");
        Assert.Equal(["origin/main", "origin/topic"], Git.Branches(other).Where(b => b.IsRemote).Select(b => b.Name).Order(StringComparer.Ordinal));
        Git.TrackBranch("origin/topic", other);
        var current = Git.Branches(other).First(b => b.IsCurrent);
        Assert.Equal("topic", current.Name);
        Assert.Equal("origin/topic", current.Upstream);
    }

    [Fact]
    public void Puts_changes_aside_and_brings_them_back()
    {
        using var box = new Sandbox();
        MakeWorkAndOrigin(box);
        var work = box.PathOf("work");
        Assert.Empty(Git.Stashes(work));
        box.File("work/a.txt", "changed\n");
        box.File("work/new.txt", "new\n");

        Git.Stash("  half an idea ", work);
        // The working tree is as the last commit: new files went too.
        Assert.Empty(Git.Status(work).Entries);
        Assert.Equal("one\n", box.Read("work/a.txt"));
        Assert.False(box.Exists("work/new.txt"));
        var stashes = Git.Stashes(work);
        Assert.Equal(["stash@{0}"], stashes.Select(s => s.Name));
        Assert.Equal("On main: half an idea", stashes[0].Message);
        Assert.True((DateTimeOffset.Now - stashes[0].Date).Duration() < TimeSpan.FromMinutes(2));
        var patch = Git.ShowStash("stash@{0}", work);
        Assert.Contains("+changed", patch, StringComparison.Ordinal);
        Assert.Contains("new.txt", patch, StringComparison.Ordinal);

        // Applied, it stays; dropped, it is gone.
        Git.ApplyStash("stash@{0}", keep: true, work);
        Assert.Equal("changed\n", box.Read("work/a.txt"));
        Assert.Equal("new\n", box.Read("work/new.txt"));
        Assert.Single(Git.Stashes(work));
        Git.DropStash("stash@{0}", work);
        Assert.Empty(Git.Stashes(work));

        // Without a message, and popped: back and gone in one step.
        Git.Stash("", work);
        Assert.StartsWith("WIP on main", Git.Stashes(work)[0].Message, StringComparison.Ordinal);
        Git.ApplyStash("stash@{0}", keep: false, work);
        Assert.Equal("changed\n", box.Read("work/a.txt"));
        Assert.Empty(Git.Stashes(work));
        Assert.Throws<GitException>(() => Git.ApplyStash("stash@{0}", keep: false, work));
    }

    private static List<string> Porcelain(Sandbox box) =>
        G(box, "status", "--porcelain", "-uall").Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void Puts_aside_only_the_chosen_files()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Configure(box);
        foreach (var name in (string[])["old", "gone", "other"])
        {
            box.File(name + ".txt", name + "\n1\n2\n3\n");
        }
        G(box, "add", "-A");
        G(box, "commit", "-q", "-m", "two");
        // Staged elsewhere: not chosen, and must stay so.
        box.File("other.txt", "staged\n");
        G(box, "add", "other.txt");
        G(box, "mv", "old.txt", "renamed.txt");
        G(box, "rm", "-q", "gone.txt");
        box.File("src/b.txt", "changed");
        box.File("src/new [1].txt", "new");
        box.File("a.txt", "mine");
        G(box, "add", "a.txt");
        var before = Porcelain(box);

        // A folder, with a new file inside; a renamed and a deleted one, staged.
        Git.Stash(["src", "renamed.txt", "gone.txt"], " some ", box.Root);
        Assert.Equal(["M  a.txt", "M  other.txt"], Porcelain(box));
        Assert.StartsWith("old", box.Read("old.txt"), StringComparison.Ordinal);
        Assert.True(box.Exists("gone.txt"));
        Assert.False(box.Exists("renamed.txt"));
        Assert.False(box.Exists("src/new [1].txt"));
        Assert.EndsWith("some", Git.Stashes(box.Root)[0].Message, StringComparison.Ordinal);
        var patch = Git.ShowStash("stash@{0}", box.Root);
        Assert.All((string[])["src/b.txt", "new [1].txt", "gone.txt"], name => Assert.Contains(name, patch, StringComparison.Ordinal));
        Assert.DoesNotContain("other.txt", patch, StringComparison.Ordinal);
        Assert.DoesNotContain("a.txt b/a.txt", patch, StringComparison.Ordinal);

        // Nothing changed there: an error, and nothing moves.
        Assert.Throws<GitException>(() => Git.Stash(["src"], "", box.Root));
        Assert.Equal(["M  a.txt", "M  other.txt"], Porcelain(box));
        Assert.Single(Git.Stashes(box.Root));

        // Only the index differs: git has nothing to put aside, and what is staged stays.
        box.File("a.txt", "a");
        Assert.Throws<GitException>(() => Git.Stash(["a.txt"], "", box.Root));
        Assert.Equal(["M  other.txt", "MM a.txt"], Porcelain(box));
        box.File("a.txt", "mine");

        // Back: every change is there again, though not all staged as before.
        Git.ApplyStash("stash@{0}", keep: false, box.Root);
        Assert.Equal("changed", box.Read("src/b.txt"));
        Assert.Equal("new", box.Read("src/new [1].txt"));
        Assert.True(box.Exists("renamed.txt"));
        Assert.False(box.Exists("gone.txt"));
        Assert.False(box.Exists("old.txt"));
        Assert.True(Porcelain(box).Count >= before.Count);
    }

    [Fact]
    public void Puts_aside_a_file_while_another_is_in_conflict()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Configure(box);
        box.File("a.txt", "aside");
        Git.Stash("", box.Root);
        box.File("a.txt", "committed");
        G(box, "commit", "-q", "-am", "two");
        Assert.Throws<GitException>(() => Git.ApplyStash("stash@{0}", keep: true, box.Root));
        box.File("src/b.txt", "changed");
        var conflict = box.Read("a.txt");
        Assert.Throws<GitException>(() => Git.Stash(["a.txt"], "", box.Root));
        Git.Stash(["src/b.txt", "a.txt"], "", box.Root);
        Assert.Equal("b", box.Read("src/b.txt"));
        Assert.Equal(conflict, box.Read("a.txt"));
        Assert.Equal(GitStateKind.Conflicted, Assert.Single(Git.Status(box.Root).Entries).State.Kind);
        Assert.DoesNotContain("a.txt", Git.ShowStash("stash@{0}", box.Root), StringComparison.Ordinal);
    }

    [Fact]
    public void Says_who_changed_each_line()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Configure(box);
        box.File("però [x].txt", "one\r\n\r\nthree\r\n");
        G(box, "add", "-A");
        G(box, "commit", "-q", "-m", "First of these");
        box.File("però [x].txt", "one\r\n\tsecond author 1\r\nthree\r\n");
        G(box, "commit", "-q", "-am", "Second", "--author=Ada L. <ada@example.com>");
        box.File("però [x].txt", "one\r\n\tsecond author 1\r\nthree\r\nnot yet");

        var lines = Git.Blame("però [x].txt", box.Root);
        Assert.Equal(["one", "\tsecond author 1", "three", "not yet"], lines.Select(l => l.Text));
        Assert.Equal(["First of these", "Second", "First of these", null], lines.Select(l => l.Commit?.Subject));
        Assert.Equal(Git.Log(box.Root, 1)[0].Hash, lines[1].Commit!.Hash);
        Assert.True((DateTimeOffset.Now - lines[0].Commit!.Date).Duration() < TimeSpan.FromMinutes(2));

        box.File("untracked.txt", "x");
        Assert.Throws<GitException>(() => Git.Blame("untracked.txt", box.Root));
        File.WriteAllBytes(box.PathOf("picture.png"), [0x89, 0x50, 0, 1, 2, 10, 0, 3]);
        G(box, "add", "picture.png");
        Assert.Throws<GitException>(() => Git.Blame("picture.png", box.Root));
        box.File("empty.txt", "");
        G(box, "add", "empty.txt");
        Assert.Empty(Git.Blame("empty.txt", box.Root));
    }

    [Theory]
    [InlineData("git@github.com:owner/name.git", "https://github.com/owner/name")]
    [InlineData("github.com:owner/name", "https://github.com/owner/name")]
    [InlineData("ssh://git@git.example.com:2222/group/sub/name.git", "https://git.example.com/group/sub/name")]
    // Never the token that a clone may have left in the address.
    [InlineData("https://user:secret@github.com/owner/name.git/", "https://github.com/owner/name")]
    [InlineData("http://intranet:8080/owner/name", "http://intranet:8080/owner/name")]
    [InlineData("../origin.git", null)]
    [InlineData("/Volumes/x/a:b.git", null)]
    [InlineData(@"C:\repos\a.git", null)]
    [InlineData("C:/repos/a.git", null)]
    [InlineData("file:///tmp/a.git", null)]
    [InlineData("work:owner/name.git", null)]
    [InlineData("javascript://x.com/%0aalert(1)", null)]
    [InlineData("git@a.com/evil:x", null)]
    [InlineData("git@github.com:", null)]
    public void Finds_the_site_of_a_remote(string address, string? site) => Assert.Equal(site, Git.SiteOf(address)?.AbsoluteUri);

    [Theory]
    [InlineData("github.com", "/blob/main/a%20b%23%3F.txt", "/tree/abc", "/commit/abc")]
    [InlineData("gitlab.example.com", "/-/blob/main/a%20b%23%3F.txt", "/-/tree/abc", "/-/commit/abc")]
    [InlineData("bitbucket.org", "/src/main/a%20b%23%3F.txt", "/src/abc", "/commits/abc")]
    [InlineData("codeberg.org", "/src/branch/main/a%20b%23%3F.txt", "/src/commit/abc", "/commit/abc")]
    public void Writes_the_address_of_a_page_as_each_site_does(string host, string file, string folder, string commit)
    {
        var site = Git.SiteOf($"git@{host}:o/n.git")!;
        var start = $"https://{host}/o/n";
        Assert.Equal(start + file, Git.FilesPage(site, "main", isBranch: true, "a b#?.txt", isFolder: false));
        Assert.Equal(start + folder, Git.FilesPage(site, "abc", isBranch: false, "", isFolder: true));
        Assert.Equal(start + commit, Git.CommitPage(site, "abc"));
    }

    [Fact]
    public void Opens_only_what_the_remote_has()
    {
        using var box = new Sandbox();
        MakeWorkAndOrigin(box);
        var work = box.PathOf("work");
        Assert.Throws<GitException>(() => Git.WebPage(work)); // a folder of the disk is no site
        // Pushed to a folder, then said to be on a site: nothing goes out.
        void OnSite(string remote = "origin") => Git.SetRemoteUrl(remote, $"git@github.com:{remote}/n.git", work);
        string Head() => Git_(box, "work", "rev-parse", "HEAD").Trim();
        OnSite();
        Assert.Equal("https://github.com/origin/n", Git.WebPage(work));
        Assert.Throws<GitException>(() => Git.WebPage(work, "a.txt"));
        Git.SetRemoteUrl("origin", "../origin.git", work);
        box.File("work/src/x.txt", "x");
        Git_(box, "work", "add", "-A");
        Git_(box, "work", "commit", "-q", "-m", "x");
        Assert.True(Git.Push(work).Succeeded);
        OnSite();
        var pushed = Head();
        Assert.Equal("https://github.com/origin/n/tree/main", Git.WebPage(work));
        Assert.Equal("https://github.com/origin/n/blob/main/src/x.txt", Git.WebPage(work, "src/x.txt"));
        Assert.Equal("https://github.com/origin/n/tree/main/src", Git.WebPage(work, "src"));
        Assert.Equal("https://github.com/origin/n/commit/" + pushed, Git.WebPage(work, commit: pushed));

        // A branch that follows nothing: the same files, by their commit.
        Git.CreateBranch("topic", work);
        Assert.Equal($"https://github.com/origin/n/blob/{pushed}/a.txt", Git.WebPage(work, "a.txt"));
        box.File("work/new.txt", "n");
        Git_(box, "work", "add", "-A");
        Git_(box, "work", "commit", "-q", "-m", "n");
        var local = Head();
        Assert.Throws<GitException>(() => Git.WebPage(work, "new.txt"));
        Assert.Throws<GitException>(() => Git.WebPage(work, commit: local));
        // The remote that has the commit, not the first one.
        G(box, "init", "-q", "--bare", "fork.git");
        Git.AddRemote("fork", "../fork.git", work);
        Git_(box, "work", "push", "-q", "fork", "topic");
        OnSite("fork");
        Assert.Equal("https://github.com/fork/n/commit/" + local, Git.WebPage(work, commit: local));
    }

    [Fact]
    public void Shows_differences()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        box.File("a.txt", "in the index");
        Git.Stage(["a.txt"], box.Root);
        box.File("a.txt", "in the working tree");
        box.File("src/b.txt", "changed");
        box.File("new.txt", "brand new\n");

        var staged = Git.Diff(["a.txt"], staged: true, box.Root);
        Assert.Contains("+in the index", staged, StringComparison.Ordinal);
        Assert.DoesNotContain("working tree", staged, StringComparison.Ordinal);
        var unstaged = Git.Diff(["a.txt"], staged: false, box.Root);
        Assert.Contains("-in the index", unstaged, StringComparison.Ordinal);
        Assert.Contains("+in the working tree", unstaged, StringComparison.Ordinal);
        Assert.DoesNotContain("src/b.txt", unstaged, StringComparison.Ordinal);

        // No path: every change. A folder: what is inside.
        Assert.Contains("src/b.txt", Git.Diff([], staged: false, box.Root), StringComparison.Ordinal);
        Assert.Contains("+changed", Git.Diff(["src"], staged: false, box.Root), StringComparison.Ordinal);
        Assert.Empty(Git.Diff(["src"], staged: true, box.Root));

        var added = Git.DiffOfUntracked("new.txt", box.Root);
        Assert.Contains("new file mode", added, StringComparison.Ordinal);
        Assert.Contains("+brand new", added, StringComparison.Ordinal);
    }

    [Fact]
    public void Reads_the_list_of_worktrees()
    {
        var text = "worktree /work/app\nHEAD 1111111111111111111111111111111111111111\nbranch refs/heads/main\n\n"
            + "worktree /work/app-topic\nHEAD 2222222222222222222222222222222222222222\nbranch refs/heads/topic/one\nlocked reason given\n\n"
            + "worktree /work/app-old\nHEAD 3333333333333333333333333333333333333333\ndetached\nprunable gitdir file points to non-existent location\n\n";
        var trees = Git.ParseWorktrees(text);
        var separator = Path.DirectorySeparatorChar;
        Assert.Equal([$"{separator}work{separator}app", $"{separator}work{separator}app-topic", $"{separator}work{separator}app-old"], trees.Select(t => t.Path));
        Assert.Equal(["main", "topic/one", null], trees.Select(t => t.Branch));
        Assert.Equal([true, false, false], trees.Select(t => t.IsMain));
        Assert.Equal([false, true, false], trees.Select(t => t.IsLocked));
        Assert.Equal([false, false, true], trees.Select(t => t.IsPrunable));
        Assert.Equal("1111111111111111111111111111111111111111", trees[0].Head);
        var app = Path.Combine(Path.GetTempPath(), "work", "app");
        Assert.Equal(Path.Combine(Path.GetTempPath(), "work", "app-topic-one"), Git.SuggestedWorktreePath("topic/one", app));
    }

    [Fact]
    public void Adds_lists_and_removes_worktrees()
    {
        using var box = new Sandbox();
        box.Dir("repo");
        Git_(box, "repo", "init", "-q");
        box.File("repo/a.txt", "one\n");
        Git_(box, "repo", "add", "-A");
        Git_(box, "repo", "commit", "-q", "-m", "one");
        var repo = box.PathOf("repo");

        // A new branch in a new folder, and a branch that already exists.
        Git.AddWorktree(box.PathOf("repo-topic"), "topic", createBranch: true, repo);
        Git_(box, "repo", "branch", "other");
        Git.AddWorktree(box.PathOf("repo-other"), "other", createBranch: false, repo);
        Assert.Equal("one\n", box.Read("repo-topic/a.txt"));
        var trees = Git.Worktrees(repo);
        Assert.Equal(["repo", "repo-other", "repo-topic"], trees.Select(t => Path.GetFileName(t.Path)));
        Assert.Equal(["main", "other", "topic"], trees.Select(t => t.Branch));
        // The same list from inside a linked working tree.
        Assert.Equal(3, Git.Worktrees(box.PathOf("repo-topic")).Count);
        Assert.Equal("repo-topic", Path.GetFileName(Git.Locate(box.PathOf("repo-topic"))?.Root));

        // A branch checked out elsewhere, and names git would read as options, are refused.
        Assert.Throws<GitException>(() => Git.AddWorktree(box.PathOf("again"), "topic", createBranch: false, repo));
        Assert.Throws<GitException>(() => Git.AddWorktree(box.PathOf("x"), "-f", createBranch: true, repo));

        // Changes not committed hold a removal back until it is forced.
        box.File("repo-topic/new.txt", "draft\n");
        var error = Assert.Throws<GitException>(() => Git.RemoveWorktree(box.PathOf("repo-topic"), repo));
        Assert.True(Git.IsDirtyWorktree(error));
        Git.RemoveWorktree(box.PathOf("repo-topic"), repo, force: true);
        Assert.False(box.Exists("repo-topic"));

        // A folder deleted by hand is forgotten by prune.
        FileOperation.DeleteItem(box.PathOf("repo-other"));
        trees = Git.Worktrees(repo);
        Assert.True(trees[^1].IsPrunable);
        Git.PruneWorktrees(repo);
        Assert.Single(Git.Worktrees(repo));
    }

    [Fact]
    public void Lists_what_changed_since_a_commit()
    {
        using var box = new Sandbox();
        var root = box.Root;
        box.File("a.txt", "one");
        box.File("b.txt", "two");
        box.File("docs/c.md", "three");
        Git.Initialize(root);
        G(box, "add", "-A");
        G(box, "commit", "-qm", "first");
        G(box, "tag", "v1");
        box.File("a.txt", "one, changed");
        File.Delete(box.PathOf("b.txt"));
        box.File("docs/new.md", "new");

        Assert.Equal("first", Git.CommitNamed("v1", root).Subject);
        Assert.Throws<GitException>(() => Git.CommitNamed("nope", root));

        var all = Git.Changes("v1", "", root);
        Assert.Equal(["a.txt", "b.txt", "docs/new.md"], all.Select(c => c.Path));
        Assert.Equal([GitChange.Modified, GitChange.Deleted, GitChange.Added], all.Select(c => c.Change));
        Assert.Equal(["docs/new.md"], Git.Changes("v1", "docs", root).Select(c => c.Path));
        Assert.Equal(Encoding.UTF8.GetBytes("one"), Git.Contents("a.txt", "v1", root));
        Assert.Null(Git.Contents("docs/new.md", "v1", root));
    }

    [Fact]
    public void Lists_the_files_git_sees_and_those_it_keeps()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        box.File("src/new.txt", "n");
        box.File("src/x.log", "ignored");
        box.File("bin/Debug/out.dll", "o");
        box.File("obj/kept.txt", "k");
        G(box, "add", "-f", "obj/kept.txt");
        var listed = Git.ListFiles(box.PathOf("src"), box.Root).Select(p => Git.RelativePath(p, box.Root)).Order(StringComparer.Ordinal);
        Assert.Equal(["src/b.txt", "src/new.txt", "src/però è così.txt"], listed);
        Assert.True(Git.HoldsTrackedFiles(box.PathOf("obj")));
        Assert.False(Git.HoldsTrackedFiles(box.PathOf("bin")));
        using var outside = new Sandbox();
        Assert.False(Git.HoldsTrackedFiles(outside.PathOf("bin")));
    }

    /// <summary>A merge of <c>side</c> into <c>main</c> stopped on a conflict in <c>src/b.txt</c>.</summary>
    private static void MakeConflict(Sandbox box)
    {
        MakeRepository(box);
        Configure(box);
        G(box, "config", "core.autocrlf", "false");
        G(box, "checkout", "-q", "-b", "side");
        box.File("src/b.txt", "side\n");
        G(box, "commit", "-q", "-am", "side");
        G(box, "checkout", "-q", "main");
        box.File("src/b.txt", "main\n");
        G(box, "commit", "-q", "-am", "main");
        Git.Run([.. GitTesting.Neutral, "merge", "-q", "side"], box.Root);
    }

    [Fact]
    public void Refuses_to_stage_conflict_markers()
    {
        using var box = new Sandbox();
        MakeConflict(box);
        box.File("a.txt", "changed");
        Assert.Contains("src/b.txt", Assert.Throws<GitException>(() => Git.StageAll(box.Root)).Said, StringComparison.Ordinal);
        Assert.Throws<GitException>(() => Git.Stage(["src/b.txt"], box.Root));
        Assert.Throws<GitException>(() => Git.Stage(["src"], box.Root));
        Assert.Equal([".M a.txt", "UU src/b.txt"], Short(box));
        // The rest of the repository is not held back.
        Git.Stage(["a.txt"], box.Root);
        Assert.Equal(["M. a.txt", "UU src/b.txt"], Short(box));

        // One marker left behind is enough, whatever the line endings.
        box.File("src/b.txt", "main\r\n>>>>>>> side\r\n");
        Assert.Throws<GitException>(() => Git.StageAll(box.Root));
        // Put right by hand, it is staged as any other.
        box.File("src/b.txt", "both\n");
        Git.StageAll(box.Root);
        Assert.Equal(["M. a.txt", "M. src/b.txt"], Short(box));
    }

    [Fact]
    public void Stages_the_markers_of_a_file_not_in_conflict()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        box.File("a.txt", "<<<<<<< an example\n");
        Git.StageAll(box.Root);
        Assert.Equal(["M. a.txt"], Short(box));
    }

    [Fact]
    public void Completes_a_merge_that_changes_nothing()
    {
        using var box = new Sandbox();
        MakeConflict(box);
        var status = Git.Status(box.Root);
        Assert.True(status.IsMerging && status.CanCommit && status.CommitsEverything);

        // Resolved with the lines of the branch checked out: nothing differs.
        box.File("src/b.txt", "main\n");
        Git.Stage(["src/b.txt"], box.Root);
        status = Git.Status(box.Root);
        Assert.Equal(0, status.ChangeCount);
        Assert.True(status.IsMerging && status.CanCommit && !status.CommitsEverything);

        Git.Commit("merge side", box.Root);
        // The monitor compares statuses: one that only stopped merging is another.
        Assert.NotEqual(status, Git.Status(box.Root));
        status = Git.Status(box.Root);
        Assert.False(status.IsMerging || status.CanCommit);
        Assert.Equal(2, G(box, "log", "-1", "--format=%P").Trim().Split(' ').Length);
    }

    [Fact]
    public void Abandons_a_merge()
    {
        using var box = new Sandbox();
        MakeConflict(box);
        Git.Abort(GitPending.Merge, box.Root);
        var status = Git.Status(box.Root);
        Assert.Null(status.Pending);
        Assert.Equal(0, status.ChangeCount);
        Assert.Equal("main\n", box.Read("src/b.txt"));
    }

    /// <summary>A rebase of <c>main</c> on <c>side</c> stopped on a conflict in <c>src/b.txt</c>.</summary>
    private static void MakeRebaseConflict(Sandbox box)
    {
        MakeConflict(box);
        G(box, "merge", "--abort");
        Git.Run([.. GitTesting.Neutral, "rebase", "-q", "side"], box.Root);
    }

    [Fact]
    public void Goes_on_with_a_rebase_or_abandons_it()
    {
        using var box = new Sandbox();
        MakeRebaseConflict(box);
        var status = Git.Status(box.Root);
        Assert.Equal(GitPending.Rebase, status.Pending);
        Assert.False(status.IsMerging || status.CanAmend);
        // With the conflict open it does not go on.
        Assert.False(Git.Resume(GitPending.Rebase, box.Root).Succeeded);

        Git.Abort(GitPending.Rebase, box.Root);
        status = Git.Status(box.Root);
        Assert.Null(status.Pending);
        Assert.Equal("main", status.Branch);
        Assert.Equal("main\n", box.Read("src/b.txt"));

        Git.Run([.. GitTesting.Neutral, "rebase", "-q", "side"], box.Root);
        box.File("src/b.txt", "both\n");
        Git.Stage(["src/b.txt"], box.Root);
        Assert.True(Git.Resume(GitPending.Rebase, box.Root).Succeeded);
        status = Git.Status(box.Root);
        Assert.True(status.Pending is null && status.Branch == "main" && status.CanAmend);
        Assert.Equal("main\nside\none\n", G(box, "log", "--format=%s"));
    }

    [Fact]
    public void Goes_on_with_a_rebase_that_changes_nothing()
    {
        using var box = new Sandbox();
        MakeRebaseConflict(box);
        box.File("src/b.txt", "side\n");
        Git.Stage(["src/b.txt"], box.Root);
        Assert.True(Git.Resume(GitPending.Rebase, box.Root).Succeeded);
        Assert.Null(Git.Status(box.Root).Pending);
        Assert.Equal("side\none\n", G(box, "log", "--format=%s"));
    }

    [Fact]
    public void Merges_a_branch()
    {
        using var box = new Sandbox();
        MakeConflict(box);
        Git.Abort(GitPending.Merge, box.Root);
        // One that stops on a conflict, one that does not, one that is not there.
        Assert.False(Git.Merge("side", box.Root).Succeeded);
        Assert.True(Git.Status(box.Root).IsMerging);
        Git.Abort(GitPending.Merge, box.Root);

        G(box, "switch", "-q", "-c", "topic", "HEAD~1");
        box.File("topic.txt", "t");
        G(box, "add", "-A");
        G(box, "commit", "-q", "-m", "topic");
        G(box, "switch", "-q", "main");
        Assert.True(Git.Merge("topic", box.Root).Succeeded);
        Assert.True(box.Exists("topic.txt"));
        Assert.Equal("Merge branch 'topic'\n", G(box, "log", "-1", "--format=%s"));
        Assert.False(Git.Merge("nowhere", box.Root).Succeeded);
        Assert.Throws<GitException>(() => Git.Merge("--abort", box.Root));
    }

    [Fact]
    public void Applies_and_undoes_a_commit()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Configure(box);
        G(box, "switch", "-q", "-c", "topic");
        box.File("topic.txt", "t");
        G(box, "add", "-A");
        G(box, "commit", "-q", "-m", "topic");
        var commit = Git.Log(box.Root, 1)[0].Hash;
        G(box, "switch", "-q", "main");
        G(box, "commit", "-q", "--allow-empty", "-m", "two");

        // The history of a branch that is not checked out.
        Assert.Equal(["topic", "one"], Git.Log(box.Root, 10, of: "topic").Select(c => c.Subject));
        Assert.Equal(["two", "one"], Git.Log(box.Root, 10).Select(c => c.Subject));
        Assert.Throws<GitException>(() => Git.Log(box.Root, 10, of: "nowhere"));

        Assert.True(Git.Replay(GitPending.CherryPick, commit, box.Root).Succeeded);
        Assert.True(box.Exists("topic.txt"));
        // Again: there is nothing to add, and nothing is left halfway.
        box.File("a.txt", "not committed");
        Assert.False(Git.Replay(GitPending.CherryPick, commit, box.Root).Succeeded);
        Assert.Null(Git.Status(box.Root).Pending);
        Assert.Equal("not committed", box.Read("a.txt"));

        Assert.True(Git.Replay(GitPending.Revert, commit, box.Root).Succeeded);
        Assert.False(box.Exists("topic.txt"));
        Assert.Equal("Revert \"topic\"", Git.Log(box.Root, 1)[0].Subject);
        Assert.False(Git.Replay(GitPending.Revert, commit, box.Root).Succeeded);
        Assert.Null(Git.Status(box.Root).Pending);
    }

    [Fact]
    public void A_cherry_pick_in_conflict_goes_on_or_is_abandoned()
    {
        using var box = new Sandbox();
        MakeConflict(box);
        Git.Abort(GitPending.Merge, box.Root);
        Assert.False(Git.Replay(GitPending.CherryPick, "side", box.Root).Succeeded);
        Assert.Equal(GitPending.CherryPick, Git.Status(box.Root).Pending);
        // A second one does not throw the first away.
        Assert.False(Git.Replay(GitPending.CherryPick, "side", box.Root).Succeeded);
        Assert.Equal(GitPending.CherryPick, Git.Status(box.Root).Pending);
        Git.Abort(GitPending.CherryPick, box.Root);
        Assert.Null(Git.Status(box.Root).Pending);

        Git.Replay(GitPending.CherryPick, "side", box.Root);
        box.File("src/b.txt", "both\n");
        Git.Stage(["src/b.txt"], box.Root);
        Assert.True(Git.Resume(GitPending.CherryPick, box.Root).Succeeded);
        Assert.Equal("side", Git.Log(box.Root, 1)[0].Subject);
    }

    [Fact]
    public void Makes_a_branch_and_tags_from_a_commit()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Configure(box);
        G(box, "config", "tag.gpgSign", "false");
        Assert.Empty(Git.Tags(box.Root));
        G(box, "commit", "-q", "--allow-empty", "-m", "two");
        Git.CreateTag("plain", " ", box.Root, "HEAD~1");
        Git.CreateTag("v1", "The first\n\nwith notes", box.Root);
        Assert.Equal(["plain", "v1"], Git.Tags(box.Root).Select(t => t.Name).Order(StringComparer.Ordinal));
        Assert.All(Git.Tags(box.Root), t => Assert.True(t.Date.Year >= 2026));
        Assert.Equal("one\n", G(box, "log", "-1", "--format=%s", "plain"));
        Assert.Equal("The first\n", G(box, "tag", "-l", "--format=%(contents:subject)", "v1"));
        Assert.Throws<GitException>(() => Git.CreateTag("v1", "", box.Root));
        Assert.Throws<GitException>(() => Git.CreateTag("--list", "", box.Root));

        Assert.Throws<GitException>(() => Git.PushTag("v1", box.Root));
        G(box, "init", "-q", "--bare", "remote.git");
        G(box, "remote", "add", "elsewhere", box.PathOf("remote.git"));
        Assert.True(Git.PushTag("v1", box.Root).Succeeded);
        Assert.EndsWith("refs/tags/v1\n", G(box, "ls-remote", "--tags", "--refs", "elsewhere"), StringComparison.Ordinal);
        Git.DeleteTag("v1", box.Root);
        Assert.Equal(["plain"], Git.Tags(box.Root).Select(t => t.Name));

        Git.CreateBranch("old", box.Root, "HEAD~1");
        Assert.Equal("old", Git.Status(box.Root).Branch);
        Assert.Equal(["one"], Git.Log(box.Root, 5).Select(c => c.Subject));
    }

    [Fact]
    public void Stops_tracking_files_that_stay_on_disk()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Git.Untrack(["a.txt", "src"], box.Root);
        Assert.Equal("a", box.Read("a.txt"));
        Assert.True(box.Exists("src/b.txt"));
        Assert.Equal(["?? a.txt", "?? src", "D. a.txt", "D. src/b.txt", "D. src/però è così.txt"], Short(box));
        box.File("new.txt", "n");
        Assert.Throws<GitException>(() => Git.Untrack(["new.txt"], box.Root));
    }

    [Fact]
    public void Amends_the_last_commit()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Configure(box);
        box.File("a.txt", "changed");
        Git.Stage(["a.txt"], box.Root);
        Git.Commit("tow\n\nbody", box.Root);
        Assert.Equal("tow\n\nbody", Git.LastCommit(box.Root).Message);

        // The message alone, then with a file that was left out.
        Git.Commit("two", box.Root, amend: true);
        box.File("new.txt", "n");
        Git.Stage(["new.txt"], box.Root);
        Git.Commit("two", box.Root, amend: true);
        Assert.Equal("two\none\n", G(box, "log", "--format=%s"));
        Assert.Equal("a.txt\nnew.txt\n", G(box, "show", "--name-only", "--format=", "HEAD"));

        Assert.False(Git.LastCommit(box.Root).IsOnRemote);
        G(box, "init", "-q", "--bare", "remote.git");
        G(box, "remote", "add", "origin", box.PathOf("remote.git"));
        G(box, "push", "-q", "origin", "main");
        Assert.True(Git.LastCommit(box.Root).IsOnRemote);
    }

    /// <summary>Stands in for the trash: a folder git does not look at.</summary>
    private static Action<string> Bin(Sandbox box) => path =>
    {
        var place = Path.Combine(box.Dir(".git/trash"), Path.GetFileName(path));
        if (Directory.Exists(path))
        {
            Directory.Move(path, place);
        }
        else
        {
            File.Move(path, place);
        }
    };

    [Fact]
    public void Discards_changes_keeping_them_in_the_trash()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Configure(box);
        box.File("we[i]rd.txt", "w");
        box.File("old.txt", "a file long enough to be seen as renamed\n");
        Git.StageAll(box.Root);
        Git.Commit("two", box.Root);

        box.File("a.txt", "staged");
        G(box, "mv", "old.txt", "renamed.txt");
        box.File("added.txt", "added");
        Git.StageAll(box.Root);
        box.File("a.txt", "on disk");
        box.File("we[i]rd.txt", "changed");
        box.File("src/b.txt", "changed");
        File.Delete(box.PathOf("src/però è così.txt"));
        box.File("fresh/one.txt", "1");
        box.File("fresh/two.txt", "2");

        // Only what is asked for, and only one file of a new folder.
        Git.Discard(["a.txt", "fresh/one.txt", "src"], box.Root, Bin(box));
        Assert.Equal([".M we[i]rd.txt", "?? fresh", "A. added.txt", "R. renamed.txt"], Short(box));
        Assert.Equal("a", box.Read("a.txt"));
        Assert.Equal("b", box.Read("src/b.txt"));
        Assert.True(box.Exists("src/però è così.txt"));
        Assert.Equal("on disk", box.Read(".git/trash/a.txt"));
        Assert.Equal("changed", box.Read(".git/trash/b.txt"));
        Assert.True(box.Exists("fresh/two.txt"));
        Assert.False(box.Exists("fresh/one.txt"));

        Git.Discard(["we[i]rd.txt", "renamed.txt", "added.txt", "fresh"], box.Root, Bin(box));
        Assert.Empty(Short(box));
        Assert.True(box.Exists("old.txt"));
        Assert.False(box.Exists("renamed.txt") || box.Exists("added.txt") || box.Exists("fresh"));
        Assert.Equal("added", box.Read(".git/trash/added.txt"));
        Assert.True(box.Exists(".git/trash/fresh/two.txt"));
    }

    [Fact]
    public void A_discard_that_fails_puts_the_files_back()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        box.File("a.txt", "mine");
        box.File("src/b.txt", "mine too");
        // Another git command holds the index.
        box.File(".git/index.lock", "");
        Assert.Throws<GitException>(() => Git.Discard(["a.txt"], box.Root, Bin(box)));
        Assert.Equal("mine", box.Read("a.txt"));
        File.Delete(box.PathOf(".git/index.lock"));

        // The second file cannot go to the trash: the first comes back.
        var trash = Bin(box);
        Assert.Throws<IOException>(() => Git.Discard(["a.txt", "src"], box.Root, path =>
        {
            if (Path.GetFileName(path) == "b.txt")
            {
                throw new IOException("no trash here");
            }
            trash(path);
        }));
        Assert.Equal("mine", box.Read("a.txt"));
        Assert.Equal("mine too", box.Read("src/b.txt"));
    }

    /// <summary>An untracked file where the folder of a committed one was: git would write over it, so it goes to the trash first.</summary>
    [Fact]
    public void Discard_saves_what_is_in_the_way_of_a_file_that_comes_back()
    {
        using var box = new Sandbox();
        MakeRepository(box);
        Directory.Delete(box.PathOf("src"), recursive: true);
        box.File("src", "in the way");
        Git.Discard(["src"], box.Root, Bin(box));
        Assert.Empty(Short(box));
        Assert.Equal("b", box.Read("src/b.txt"));
        Assert.Equal("in the way", box.Read(".git/trash/src"));
    }

    [Fact]
    public void Discard_leaves_conflicts_and_submodules_alone()
    {
        using var box = new Sandbox();
        MakeConflict(box);
        Assert.Empty(Git.Discardable(["src"], Git.Status(box.Root), box.Root).Restored);

        var status = new GitStatus { Entries = { new GitEntry("src", GitEntryState.Changed(null, GitChange.Modified)) } };
        Assert.Empty(Git.Discardable(["src"], status, box.Root).Restored);
    }

    [Fact]
    public void Sees_a_merge_in_a_linked_working_tree()
    {
        using var box = new Sandbox();
        MakeConflict(box);
        G(box, "merge", "--abort");
        G(box, "worktree", "add", "-q", "-b", "other", "linked", "main");
        Git.Run([.. GitTesting.Neutral, "merge", "-q", "side"], box.PathOf("linked"));
        Assert.True(Git.Status(box.PathOf("linked")).IsMerging);
        Assert.False(Git.Status(box.Root).IsMerging);
    }
}

public sealed class MergeConflictsTests
{
    private const string Text = "first\n<<<<<<< HEAD\nours 1\nours 2\n=======\ntheirs 1\n>>>>>>> feature\nmiddle\n"
        + "<<<<<<< HEAD\na\n||||||| base\no\n=======\nb\n>>>>>>> feature\nlast\n";

    [Fact]
    public void Reads_the_conflicts()
    {
        var file = ConflictedFile.Parse(Text)!;
        Assert.Equal(2, file.Conflicts.Count);
        Assert.Equal(["ours 1", "ours 2"], file.Conflicts[0].Ours);
        Assert.Equal(["theirs 1"], file.Conflicts[0].Theirs);
        Assert.Equal("HEAD", file.Conflicts[0].OursLabel);
        Assert.Equal("feature", file.Conflicts[0].TheirsLabel);
        Assert.Equal(["o"], file.Conflicts[1].Base!);
        Assert.Equal(["a"], file.Conflicts[1].Ours);
        Assert.Equal(["b"], file.Conflicts[1].Theirs);
        Assert.Equal(["first", "C0", "middle", "C1", "last"], file.Parts.Select(p => p.Common is { } c ? string.Join('|', c) : "C" + p.Conflict));
        Assert.Null(ConflictedFile.Parse("no markers\n"));
        Assert.Null(ConflictedFile.Parse("<<<<<<< HEAD\nnever closed\n=======\n"));
    }

    [Fact]
    public void Resolves_as_chosen()
    {
        var file = ConflictedFile.Parse(Text)!;
        Assert.Equal("first\nours 1\nours 2\nmiddle\nb\nlast\n",
            file.Resolved(new Dictionary<int, ConflictChoice> { [0] = ConflictChoice.Ours, [1] = ConflictChoice.Theirs }));
        Assert.Equal("first\ntheirs 1\nours 1\nours 2\nmiddle\na\nb\nlast\n",
            file.Resolved(new Dictionary<int, ConflictChoice> { [0] = ConflictChoice.TheirsThenOurs, [1] = ConflictChoice.OursThenTheirs }));
        // What is not chosen keeps its markers.
        Assert.Contains("<<<<<<< HEAD\na\n=======\nb\n>>>>>>> feature",
            file.Resolved(new Dictionary<int, ConflictChoice> { [0] = ConflictChoice.Theirs }), StringComparison.Ordinal);
        var crlf = ConflictedFile.Parse("x\r\n<<<<<<< HEAD\r\na\r\n=======\r\nb\r\n>>>>>>> f\r\n")!;
        Assert.Equal("x\r\nb\r\n", crlf.Resolved(new Dictionary<int, ConflictChoice> { [0] = ConflictChoice.Theirs }));
    }
}

public sealed class RecentChangesTests
{
    [Fact]
    public void Counts_from_the_mark_or_the_period()
    {
        var now = new DateTime(2026, 1, 1, 10, 0, 0);
        Assert.Equal(now.AddMinutes(-10), RecentChanges.Threshold(TimeSpan.FromMinutes(10), null, now));
        var mark = now.AddHours(-2);
        Assert.Equal(mark, RecentChanges.Threshold(TimeSpan.FromMinutes(10), mark, now));
        Assert.True(RecentChanges.IsRecent(now.AddMinutes(-5), now.AddMinutes(-10)));
        Assert.False(RecentChanges.IsRecent(now.AddMinutes(-15), now.AddMinutes(-10)));
        Assert.False(RecentChanges.IsRecent(null, DateTime.MinValue));
    }

    [Fact]
    public void Finds_changes_deep_in_a_folder()
    {
        using var box = new Sandbox();
        var old = DateTime.Now.AddHours(-2);
        box.File("quiet/a/b.txt");
        box.File("busy/a/deep/c.txt");
        box.File("gitonly/.git/index");
        foreach (var path in new[] { "quiet/a/b.txt", "gitonly/.git/index" })
        {
            File.SetLastWriteTime(box.PathOf(path), old);
        }
        foreach (var path in new[] { "quiet/a", "quiet", "busy/a/deep", "busy/a", "busy", "gitonly/.git", "gitonly" })
        {
            Directory.SetLastWriteTime(box.PathOf(path), old);
        }
        var hourAgo = DateTime.Now.AddHours(-1);
        Assert.False(RecentChanges.FolderHasChanges(box.PathOf("quiet"), hourAgo));
        Assert.True(RecentChanges.FolderHasChanges(box.PathOf("busy"), hourAgo));
        // What git does in its own folder is not a change of the files.
        Assert.False(RecentChanges.FolderHasChanges(box.PathOf("gitonly"), hourAgo));
        // A file just removed changes its folder.
        File.Delete(box.PathOf("quiet/a/b.txt"));
        Assert.True(RecentChanges.FolderHasChanges(box.PathOf("quiet"), hourAgo));
        // Past the limit the answer is no.
        Assert.False(RecentChanges.FolderHasChanges(box.PathOf("busy"), hourAgo, limit: 1));
    }
}
