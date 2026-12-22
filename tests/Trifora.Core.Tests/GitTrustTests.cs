using Trifora.Core;

namespace Trifora.Core.Tests;

/// <summary>
/// Repositories prepared to run a command, which leaves a file: it must not
/// be there after what Trifora does with them. Bifora's <c>GitTrustTests</c>.
/// </summary>
public sealed class GitTrustTests : IDisposable
{
    private readonly Sandbox _box = new();

    public GitTrustTests() => GitTesting.Require();

    public void Dispose() => _box.Dispose();

    /// <summary>git as an attacker or the user would run it: without the check.</summary>
    private string G(string folder, params string[] arguments) => GitTesting.Run(_box.PathOf(folder), arguments).TrimEnd('\n');

    private string Repository(string name)
    {
        _box.File(name + "/a.txt", "a");
        G(name, "init", "-q");
        G(name, "add", "-A");
        G(name, "commit", "-q", "-m", "one");
        return _box.PathOf(name);
    }

    private string Command => $"touch '{_box.PathOf("pwned").Replace('\\', '/')}'; false";

    private void AssertNothingRan() => Assert.False(_box.Exists("pwned"));

    private static void AssertUntrusted(string[] settings, Action body)
    {
        var error = Assert.Throws<GitException>(body);
        Assert.Equal(GitErrorKind.Untrusted, error.Kind);
        Assert.Equal(settings, error.Settings);
    }

    [Theory]
    [InlineData("core.fsmonitor", "touch /tmp/x", true)]
    [InlineData("core.fsmonitor", "true", false)]
    [InlineData("core.fsmonitor", "0", false)]
    [InlineData("filter.Mine.clean", "cat", true)]
    [InlineData("filter.a.b.process", "x", true)]
    [InlineData("diff.pdf.textconv", "pdftotext", true)]
    [InlineData("merge.ours.driver", "true", true)]
    [InlineData("filter.lfs.required", "true", false)]
    [InlineData("filter.x.clean", "", false)]
    [InlineData("user.name", "fsmonitor", false)]
    [InlineData("core.sshCommand", "ssh -i key", true)]
    [InlineData("gpg.program", "x", true)]
    [InlineData("gpg.ssh.program", "x", true)]
    [InlineData("credential.https://a.b.helper", "x", true)]
    [InlineData("diff.external", "x", true)]
    [InlineData("remote.origin.uploadpack", "x", true)]
    [InlineData("remote.origin.url", "https://a.b/c", false)]
    [InlineData("protocol.ext.allow", "always", true)]
    [InlineData("protocol.ext.allow", "never", false)]
    [InlineData("protocol.file.allow", "always", false)]
    [InlineData("submodule.x.update", "rebase", false)]
    [InlineData("submodule.x.update", "!x", true)]
    public void Knows_the_settings_that_run_commands(string key, string value, bool runs) => Assert.Equal(runs, Git.RunsCommand(key, value));

    [Fact]
    public void Leaves_an_ordinary_repository_alone()
    {
        var root = Repository("r");
        Assert.Empty(Git.RiskyConfiguration(root));
        Assert.Empty(Git.Status(root).Entries);
        // Outside a repository there is nothing to check.
        Assert.Empty(Git.RiskyConfiguration(_box.Root));
    }

    [Fact]
    public void Nothing_that_uses_git_skips_the_check()
    {
        var root = Repository("r");
        _box.File("r/build/x");
        G("r", "add", "-A");
        G("r", "config", "core.fsmonitor", Command);
        string[] settings = ["core.fsmonitor=" + Command];
        AssertUntrusted(settings, () => Git.Status(root));
        AssertUntrusted(settings, () => Git.ListFiles(root, root));
        AssertUntrusted(settings, () => Git.Log(root, 5));
        // Not known to be made by a tool only: it is not chosen for deletion.
        Assert.True(Git.HoldsTrackedFiles(_box.PathOf("r/build")));
        // Search in Files, Copy as Context and Go to File walk the folder instead.
        Assert.Null(Git.RepositoryFiles(root));
        Assert.Null(ContextGit.ListFiles(root, root));
        Assert.Contains("a.txt", ProjectFiles.List(root, cancel: TestContext.Current.CancellationToken));
        AssertNothingRan();
    }

    [Fact]
    public void A_partial_clone_does_not_fetch_with_its_own_command()
    {
        var root = Repository("r");
        var tree = G("r", "rev-parse", "HEAD^{tree}");
        FileOperation.DeleteItem(_box.PathOf($"r/.git/objects/{tree[..2]}/{tree[2..]}"));
        foreach (var (key, value) in new[]
        {
            ("core.repositoryformatversion", "1"), ("extensions.partialClone", "origin"), ("remote.origin.url", "ssh://h/x"),
            ("remote.origin.promisor", "true"), ("core.sshCommand", Command),
        })
        {
            G("r", "config", key, value);
        }
        AssertUntrusted(["core.sshcommand=" + Command], () => Git.Status(root));
        AssertNothingRan();
    }

    [Fact]
    public void Finds_the_commands_of_submodules_whatever_their_path()
    {
        Repository("sub");
        var root = Repository("r");
        var odd = OperatingSystem.IsWindows() ? "x y" : "x\ntmp";
        foreach (var path in new[] { "s", odd })
        {
            // Not in .gitmodules: git enters them all the same.
            G("r", "clone", "-q", _box.PathOf("sub"), path);
            G("r", "add", "--", path);
        }
        G("r", "commit", "-q", "-m", "subs");
        Assert.Empty(Git.RiskyConfiguration(root));
        Assert.Empty(Git.Status(root).Entries);

        G("r/" + odd, "config", "core.fsmonitor", Command);
        AssertUntrusted([odd + ": core.fsmonitor=" + Command], () => Git.Status(root));
        // One in the repository does not hide those of its submodules.
        G("r", "config", "filter.x.clean", "cat");
        AssertUntrusted(["filter.x.clean=cat", odd + ": core.fsmonitor=" + Command], () => Git.Status(root));
        AssertNothingRan();
    }

    [Fact]
    public void Finds_the_commands_of_a_submodule_of_a_submodule()
    {
        var root = Repository("r");
        Repository("r/s");
        Repository("r/s/t");
        G("r/s", "add", "--", "t");
        G("r/s", "commit", "-q", "-m", "sub");
        G("r", "add", "--", "s");
        G("r", "commit", "-q", "-m", "sub");
        G("r/s/t", "config", "core.fsmonitor", Command);
        AssertUntrusted(["s/t: core.fsmonitor=" + Command], () => Git.Status(root));
        AssertNothingRan();
    }

    [Fact]
    public void Checks_again_when_the_configuration_changes()
    {
        var root = Repository("r");
        Git.Status(root);
        G("r", "config", "core.fsmonitor", Command);
        AssertUntrusted(["core.fsmonitor=" + Command], () => Git.Status(root));
        G("r", "config", "--unset", "core.fsmonitor");
        Git.Status(root);
        // From a file of the working tree, that a pull can change.
        G("r", "config", "include.path", "../shared");
        Git.Status(root);
        _box.File("r/shared", "[core]\n\tfsmonitor = touch pwned\n");
        AssertUntrusted(["core.fsmonitor=touch pwned"], () => Git.Status(root));
        AssertNothingRan();
    }

    [Fact]
    public void A_bare_repository_inside_is_checked_too()
    {
        Repository("r");
        G("r", "init", "-q", "--bare", "inner");
        G("r/inner", "config", "core.sshCommand", Command);
        AssertUntrusted(["core.sshcommand=" + Command], () => Git.Log(_box.PathOf("r/inner"), 5));
        AssertNothingRan();
    }

    [Fact]
    public void A_diff_does_not_run_the_hook_of_the_index()
    {
        var root = Repository("r");
        var hook = _box.File("r/.git/hooks/post-index-change", "#!/bin/sh\n" + Command + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        // Same content, another date: a diff would write the index for it.
        File.SetLastWriteTimeUtc(_box.PathOf("r/a.txt"), DateTime.UnixEpoch.AddDays(1));
        Assert.Empty(Git.Diff(["a.txt"], staged: false, root));
        AssertNothingRan();
    }

    [Fact]
    public void Runs_what_the_user_accepted()
    {
        var root = Repository("r");
        G("r", "config", "filter.x.clean", "cat");
        Git.Trust(root, "filter.x.clean=cat");
        Assert.Empty(Git.Status(root).Entries);
        // Only those: another one asks again.
        G("r", "config", "filter.x.smudge", "cat");
        AssertUntrusted(["filter.x.clean=cat", "filter.x.smudge=cat"], () => Git.Status(root));
    }
}
