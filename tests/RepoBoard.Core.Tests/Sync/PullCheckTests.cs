using RepoBoard.Core.Git;
using RepoBoard.Core.Sync;

namespace RepoBoard.Core.Tests.Sync;

/// <summary>When auto-pull keeps out (ADR 0003). The cases with real repositories: <see cref="AutoSyncTests"/>.</summary>
public sealed class PullCheckTests
{
    [Theory]
    [InlineData("main", "origin/main", 0, 2, 0, null, null)] // only behind: fast-forward
    [InlineData(null, "origin/main", 0, 2, 0, null, "kein Branch ausgecheckt (detached HEAD)")]
    [InlineData("main", null, 0, 0, 0, null, "der Branch hat keinen Upstream")]
    [InlineData("main", "origin/main", 0, 2, 0, GitOperation.Rebase, "ein Rebase läuft noch")]
    [InlineData("main", "origin/main", 0, 2, 0, GitOperation.Merge, "ein Merge läuft noch")]
    [InlineData("main", "origin/main", 0, 2, 0, GitOperation.CherryPick, "ein Cherry-Pick läuft noch")]
    [InlineData("main", "origin/main", 0, 2, 0, GitOperation.Revert, "ein Revert läuft noch")] // git fast-forwards past REVERT_HEAD itself (review 0.4.0, C1)
    [InlineData("main", "origin/main", 0, 2, 1, null, "ungelöste Konflikte")]
    [InlineData("main", "origin/main", 1, 2, 0, null, "der Branch ist auseinandergelaufen (1 lokal, 2 remote) – bitte selbst mergen oder rebasen")]
    public void Only_a_branch_that_has_only_fallen_behind_is_fast_forwarded(
        string? branch, string? upstream, int ahead, int behind, int conflicts, GitOperation? running, string? expected)
    {
        var changes = Enumerable.Range(0, conflicts).Select(i => new FileChange($"c{i}.txt", null, 'U', 'U', false, true)).ToList();
        var status = new RepoStatus(branch, "abc", upstream, ahead, behind, changes);

        Assert.Equal(expected, PullCheck.Blocker(status, running));
    }

    /// <summary>
    /// WP-11: a local change git would refuse to overwrite – the same path, a file where the upstream needs a folder or the
    /// other way round, the old path of a rename; a change elsewhere or a path that only starts alike is no obstacle.
    /// </summary>
    [Theory]
    [InlineData("src/a.cs", null, "src/a.cs", "src/a.cs")]
    [InlineData("docs", null, "docs/new.md", "docs")]
    [InlineData("lib/x/y.txt", null, "lib/x", "lib/x/y.txt")]
    [InlineData("new.cs", "old.cs", "old.cs", "old.cs")]
    [InlineData("src/a.cs", null, "src/b.cs", null)]
    [InlineData("src/a", null, "src/ab.cs", null)]
    [InlineData("readme.md", null, "README.md", null)] // a file system that tells case apart
    [InlineData("lib", null, "lib", null, true)] // a submodule's own commits: git moves only its recorded commit (code review WP-11, K2, reproduced)
    public void A_local_change_is_in_the_way_only_where_the_upstream_writes(string path, string? original, string incoming, string? expected,
        bool submodule = false)
    {
        var status = new RepoStatus("main", "abc", "origin/main", 0, 1, [new FileChange(path, original, '.', 'M', false, false, submodule)]);

        Assert.Equal(expected, PullCheck.LocalChangeInTheWay(status, [incoming]));
    }

    /// <summary>Code review WP-11, K2 (reproduced): where the file system ignores case, git refuses readme.md against README.md.</summary>
    [Fact]
    public void Ignoring_case_a_new_file_is_in_the_way_of_one_that_differs_only_in_case()
    {
        var status = new RepoStatus("main", "abc", "origin/main", 0, 1, [new FileChange("Docs/readme.md", null, '.', '?', true, false)]);

        Assert.Equal("Docs/readme.md", PullCheck.LocalChangeInTheWay(status, ["docs/README.md"], StringComparison.OrdinalIgnoreCase));
    }
}
