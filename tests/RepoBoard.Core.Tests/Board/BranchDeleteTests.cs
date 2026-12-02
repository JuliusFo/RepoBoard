using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Tests.Board;

/// <summary>Deleting a local branch (WP-08, ADR 0017): its question, and what the gate checks again.</summary>
public sealed class BranchDeleteTests : BranchTestBase
{
    [Fact]
    public async Task A_branch_with_commits_only_it_has_is_deleted_after_its_own_question_and_can_be_restored()
    {
        var tip = Branch("abandoned");
        TheyDelete("abandoned");
        Fetch();
        var repo = await AddMineAsync();

        var asked = await AskAsync(repo, "abandoned");

        Assert.True(asked.LosesCommits);
        Assert.Equal(1, asked.OnlyHere);
        Assert.True(await _board.DeleteBranchAsync(asked, Ct));
        Assert.False(Exists("abandoned"));
        // The command is in the log file too: the activity log is gone after a restart (review 0.5.0, A10).
        Assert.Contains(_log.Messages, m => m.Contains($"git branch abandoned {tip}", StringComparison.Ordinal));
        GitSandbox.Git(_git.Mine, "branch", "abandoned", tip); // the command of the activity log
        Assert.True(Exists("abandoned"));
    }

    [Fact]
    public async Task A_branch_that_moved_since_the_question_stays()
    {
        Branch("feature");
        var repo = await AddMineAsync();
        var asked = await AskAsync(repo, "feature");
        GitSandbox.Git(_git.Mine, "switch", "feature");
        GitSandbox.Commit(_git.Mine, "more.txt", "more"); // a session goes on working
        GitSandbox.Git(_git.Mine, "switch", "main");

        Assert.False(await _board.DeleteBranchAsync(asked, Ct));

        Assert.True(Exists("feature"));
        Assert.Contains(TextFormat.Format(SyncText.Branch_Moved, "feature"), repo.Error);
    }

    /// <summary>
    /// A fetch with prune takes the remote copy of the branch's commits after the question: it stays. Also when the question
    /// already named commits of its own – one more than it named is still a loss nobody agreed to (review 0.5.0, C3).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_branch_that_lost_its_last_other_copy_since_the_question_stays(bool ownCommitAsked)
    {
        Branch("feature"); // pushed: every commit of it is on origin/feature
        if (ownCommitAsked)
        {
            GitSandbox.Git(_git.Mine, "switch", "feature");
            GitSandbox.Commit(_git.Mine, "mine.txt", "not pushed");
            GitSandbox.Git(_git.Mine, "switch", "main");
        }

        var repo = await AddMineAsync();
        var asked = await AskAsync(repo, "feature");
        Assert.Equal(ownCommitAsked ? 1 : 0, asked.OnlyHere);
        TheyDelete("feature");
        Fetch(); // now only the local branch has its commits

        Assert.False(await _board.DeleteBranchAsync(asked, Ct));

        Assert.True(Exists("feature"));
        var now = ownCommitAsked ? 2 : 1;
        Assert.Contains(TextFormat.Format(SyncText.Branch_MoreOnlyHere, "feature", TextFormat.Plural(now, SyncText.CommitsOne, SyncText.CommitsOther)), repo.Error);
    }

    /// <summary>
    /// The remote branch's commit was on the local branch when the question said "nothing lost"; a session deletes the local
    /// branch meanwhile. Deleting on the remote now would drop the last ref to it without "Delete anyway" (review 0.5.0, C3).

    [Fact]
    public async Task The_checked_out_branch_is_never_deleted()
    {
        Branch("feature");
        GitSandbox.Git(_git.Mine, "switch", "feature");
        var repo = await AddMineAsync();

        var asked = await AskAsync(repo, "feature");

        Assert.Equal(BranchBlock.Current, asked.Block);
        Assert.False(await _board.DeleteBranchAsync(asked with { Block = null }, Ct)); // checked again, whatever was asked
        Assert.True(Exists("feature"));
        Assert.Contains(TextFormat.Format(SyncText.Branch_Block_Current, "feature"), repo.Error);
    }

    [Fact]
    public async Task A_branch_a_worktree_is_rebasing_counts_as_checked_out_there()
    {
        Branch("feature", "a.txt");
        GitSandbox.Commit(_git.Theirs, "a.txt", "theirs"); // main changes the same line: the rebase stops at a conflict
        GitSandbox.Git(_git.Theirs, "push");
        Fetch();
        var worktree = Path.Combine(_git.Root, "wt");
        GitSandbox.Git(_git.Mine, "worktree", "add", worktree, "feature");
        Assert.False(GitSandbox.TryGit(worktree, "rebase", "origin/main")); // detached in "worktree list" while it runs
        var repo = await AddMineAsync();

        var asked = await AskAsync(repo, "feature");

        // git would refuse with its own message; the question says why instead (code review WP-08).
        Assert.Equal(BranchBlock.CheckedOut, asked.Block);
        Assert.Equal(Path.GetFullPath(worktree), asked.CheckedOutAt);
    }
}
