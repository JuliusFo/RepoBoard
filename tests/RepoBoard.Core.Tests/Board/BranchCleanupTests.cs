using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Tests.Board;

/// <summary>Clean-up of branches (WP-08, ADR 0017): in one repository and over all of them.</summary>
public sealed class BranchCleanupTests : BranchTestBase
{
    [Fact]
    public async Task Clean_up_lists_what_looks_done_and_ticks_only_what_is_gone_on_the_remote_and_loses_nothing()
    {
        // Every branch pushed with one push, merged in one pass and deleted with one push: one by one this test started about
        // 90 git processes and took 25 s (review 1.3.0, C4).
        string[] pushed = ["merged", "squashed", "abandoned", "taken-back", "reviewed", "alive", "conflicting", "wt"];
        foreach (var name in pushed)
        {
            Branch(name, name == "conflicting" ? "a.txt" : "", push: false); // conflicting changes the file main changes too
        }

        // A pull request with a review fix of its own first commit, squash-merged: the first commit alone conflicts with main,
        // the whole is in it (second review pass WP-08).
        GitSandbox.Git(_git.Mine, "switch", "reviewed");
        GitSandbox.Commit(_git.Mine, "reviewed.txt", "reviewed, fixed");
        GitSandbox.Git(_git.Mine, "switch", "main");
        GitSandbox.Git(_git.Mine, ["push", "-q", "-u", "origin", .. pushed]);
        GitSandbox.Git(_git.Theirs, "pull", "--ff-only");
        GitSandbox.Git(_git.Theirs, "fetch");
        foreach (var name in new[] { "merged", "alive" }) // alive: merged, but its remote branch stays – a long-lived one, maybe
        {
            GitSandbox.Git(_git.Theirs, "merge", "--no-ff", "--no-edit", "origin/" + name);
        }

        foreach (var name in new[] { "squashed", "taken-back", "reviewed" })
        {
            GitSandbox.Git(_git.Theirs, "merge", "--squash", "origin/" + name);
            GitSandbox.Git(_git.Theirs, "commit", "-m", "squash " + name);
        }

        GitSandbox.Commit(_git.Theirs, "a.txt", "theirs"); // no squash merge of conflicting then
        GitSandbox.Git(_git.Theirs, "push");
        GitSandbox.Git(_git.Theirs, "push", "-q", "origin", "--delete", "merged", "squashed", "abandoned", "taken-back", "reviewed", "conflicting", "wt");
        // Squash-merged, then a commit of its own takes part of it back: merged as a whole it would look "in" (code review WP-08).
        GitSandbox.Git(_git.Mine, "switch", "taken-back");
        GitSandbox.Git(_git.Mine, "rm", "-q", "taken-back.txt");
        GitSandbox.Git(_git.Mine, "commit", "-m", "take it back");
        GitSandbox.Git(_git.Mine, "switch", "main");
        Branch("work", push: false); // work of its own, never pushed
        var worktree = Path.Combine(_git.Root, "wt");
        GitSandbox.Git(_git.Mine, "worktree", "add", worktree, "wt");
        Fetch();
        GitSandbox.Git(_git.Mine, "branch", "fresh", "origin/main"); // just created, on the default branch's very commit
        var repo = await AddMineAsync();

        var cleanup = await _board.FindBranchCleanupAsync(repo, Ct);

        Assert.Equal("origin/main", cleanup.DefaultBranch);
        var found = cleanup.Candidates.ToDictionary(c => c.Name);
        Assert.Equal(["abandoned", "alive", "conflicting", "merged", "reviewed", "squashed", "taken-back", "wt"], found.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((BranchMerge.ContentMerged, true, 2), (found["reviewed"].Merge, found["reviewed"].Gone, found["reviewed"].OnlyHere));
        Assert.Equal((BranchMerge.Unmerged, true, 2), (found["taken-back"].Merge, found["taken-back"].Gone, found["taken-back"].OnlyHere));
        Assert.True(found["taken-back"].LosesCommits);
        Assert.Equal((BranchMerge.Merged, true, 0), (found["merged"].Merge, found["merged"].Gone, found["merged"].OnlyHere));
        Assert.Equal((BranchMerge.ContentMerged, true, 1), (found["squashed"].Merge, found["squashed"].Gone, found["squashed"].OnlyHere));
        Assert.Equal((BranchMerge.Unmerged, true, 1), (found["abandoned"].Merge, found["abandoned"].Gone, found["abandoned"].OnlyHere));
        Assert.Equal((BranchMerge.Merged, false, 0), (found["alive"].Merge, found["alive"].Gone, found["alive"].OnlyHere));
        Assert.Equal(BranchMerge.Unmerged, found["conflicting"].Merge);
        Assert.Equal(BranchBlock.CheckedOut, found["wt"].Block);
        Assert.Equal(Path.GetFullPath(worktree), found["wt"].CheckedOutAt);
        Assert.False(found["squashed"].LosesCommits);
        Assert.True(found["abandoned"].LosesCommits);
        Assert.Equal(["merged", "reviewed", "squashed"], cleanup.Candidates.Where(c => c.Ticked).Select(c => c.Name).Order(StringComparer.Ordinal));

        var squashedTip = found["squashed"].Tip;
        await _board.DeleteBranchesAsync([.. cleanup.Candidates.Where(c => c.Ticked)], Ct);

        Assert.False(Exists("merged"));
        Assert.False(Exists("squashed"));
        Assert.True(Exists("abandoned"));
        Assert.True(Exists("alive"));
        Assert.True(Exists("wt"));
        // The activity log says how to get it back.
        Assert.Contains(_board.Activity.Entries, e => e.Text == TextFormat.Format(SyncText.Branch_Deleted, "squashed", squashedTip[..7], squashedTip));
    }

    [Fact]
    public async Task Two_branches_on_the_same_squash_merged_commit_both_go()
    {
        Branch("feature");
        TheyMerge("feature", squash: true);
        TheyDelete("feature");
        GitSandbox.Git(_git.Mine, "branch", "--track", "feature-copy", "feature"); // a copy that follows the same, now deleted, upstream
        GitSandbox.Git(_git.Mine, "config", "branch.feature-copy.remote", "origin");
        GitSandbox.Git(_git.Mine, "config", "branch.feature-copy.merge", "refs/heads/feature");
        Fetch();
        var repo = await AddMineAsync();

        var cleanup = await _board.FindBranchCleanupAsync(repo, Ct);
        Assert.Equal(["feature", "feature-copy"], cleanup.Candidates.Where(c => c.Ticked).Select(c => c.Name).Order(StringComparer.Ordinal));

        // The first takes the second's other copy, but its changes are in main: no loss, no refusal (code review WP-08).
        await _board.DeleteBranchesAsync([.. cleanup.Candidates.Where(c => c.Ticked)], Ct);

        Assert.False(Exists("feature"));
        Assert.False(Exists("feature-copy"));
        Assert.Null(repo.Error);
    }

    [Fact]
    public async Task Clean_up_over_all_repositories_reads_each_repository_once()
    {
        Branch("gone");
        TheyMerge("gone");
        TheyDelete("gone");
        Fetch();
        var linked = Path.Combine(_git.Root, "linked");
        GitSandbox.Git(_git.Mine, "worktree", "add", "-b", "linked", linked, "origin/main");
        GitSandbox.Git(_git.Theirs, "remote", "set-head", "origin", "--delete"); // nothing to measure "merged" against
        // A linked worktree on its own, as before WP-04 – "Add" would put its repository instead, so the configuration is
        // written as an older version left it, the worktree before its repository.
        File.WriteAllText(Path.Combine(_git.Root, "config.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            version = 1,
            repos = new[] { new { path = linked }, new { path = _git.Mine }, new { path = _git.Theirs } },
        }));
        await _board.LoadAsync(Ct);

        var all = await _board.FindAllBranchCleanupAsync(Ct);

        // Mine and its worktree share their branches: read once, as the main worktree (code review WP-08). Theirs has nothing
        // to clean up, but stays with its note: no origin/HEAD.
        Assert.Equal([_git.Mine, _git.Theirs], all.Select(c => c.Repo.Path));
        Assert.Equal(["gone"], all[0].Candidates.Select(c => c.Name));
        Assert.Equal((null, 0), (all[1].DefaultBranch, all[1].Candidates.Count));
    }
}
