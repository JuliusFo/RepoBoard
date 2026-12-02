using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Tests.Board;

/// <summary>Deleting a branch on its remote, and a worktree's branch with the worktree (WP-08, ADR 0017).</summary>
public sealed class RemoteBranchDeleteTests : BranchTestBase
{
    [Fact]
    public async Task A_remote_branch_that_lost_its_last_other_copy_since_the_question_stays()
    {
        Branch("feature");
        var repo = await AddMineAsync();
        var asked = await AskRemoteAsync(repo, "origin/feature");
        Assert.Equal(0, asked.OnlyHere);
        GitSandbox.Git(_git.Mine, "branch", "-D", "feature");

        Assert.False(await _board.DeleteRemoteBranchAsync(asked, Ct));

        Assert.True(OnRemote("feature"));
        Assert.Contains(TextFormat.Format(SyncText.Branch_MoreOnlyHere, "origin/feature", TextFormat.Plural(1, SyncText.CommitsOne, SyncText.CommitsOther)), repo.Error);
    }

    [Fact]
    public async Task A_remote_branch_is_deleted_on_its_remote_only_on_the_commit_its_question_showed()
    {
        GitSandbox.Git(_git.Theirs, "switch", "-c", "theirs");
        GitSandbox.Commit(_git.Theirs, "t.txt", "t");
        GitSandbox.Git(_git.Theirs, "push", "-u", "origin", "theirs");
        Fetch();
        var repo = await AddMineAsync();

        // Its commit is on no other ref here: deleting it on the remote takes the remote-tracking branch with it (code review WP-08).
        var asked = await AskRemoteAsync(repo, "origin/theirs");
        Assert.Equal(("origin", "theirs", 1, true), (asked.Remote, asked.Branch, asked.OnlyHere, asked.LosesCommits));

        // A commit the board has not seen: the lease refuses on the server.
        GitSandbox.Commit(_git.Theirs, "t2.txt", "t2");
        GitSandbox.Git(_git.Theirs, "push");
        Assert.False(await _board.DeleteRemoteBranchAsync(asked, Ct));
        Assert.True(OnRemote("theirs"));

        // A fetch (auto-fetch) brings it in while the question is open: the gate refuses, not the commit the fetch brought.
        Fetch();
        Assert.False(await _board.DeleteRemoteBranchAsync(asked, Ct));
        Assert.True(OnRemote("theirs"));
        Assert.Contains(TextFormat.Format(SyncText.Branch_Moved, "origin/theirs"), repo.Error);

        var tip = GitSandbox.Git(_git.Mine, "rev-parse", "refs/remotes/origin/theirs").Trim();
        Assert.True(await _board.DeleteRemoteBranchAsync(await AskRemoteAsync(repo, "origin/theirs"), Ct));
        Assert.False(OnRemote("theirs"));
        Assert.Contains(_log.Messages, m => m.Contains($"git push origin {tip}:refs/heads/theirs", StringComparison.Ordinal)); // A10
        Assert.False(GitSandbox.TryGit(_git.Mine, "rev-parse", "--verify", "--quiet", "refs/remotes/origin/theirs"));
    }

    [Fact]
    public async Task The_remotes_default_branch_is_never_deleted_also_without_a_local_HEAD_or_with_a_branch_named_like_it()
    {
        // A remote from "remote add" has no HEAD of its own: the board asks the server (code review WP-08).
        GitSandbox.Git(_git.Mine, "remote", "add", "upstream", _git.Remote);
        GitSandbox.Git(_git.Mine, "fetch", "upstream");
        // git 2.48 and later set refs/remotes/upstream/HEAD on that fetch (remote.*.followRemoteHEAD): taken away again, as an
        // older git or a remote added without a fetch leaves it (CI WP-08, git 2.56).
        GitSandbox.TryGit(_git.Mine, "remote", "set-head", "upstream", "--delete");
        // A local branch called origin/main made "symbolic-ref --short" answer remotes/origin/main.
        GitSandbox.Git(_git.Mine, "branch", "origin/main");
        var repo = await AddMineAsync();

        var origin = await AskRemoteAsync(repo, "origin/main");
        var upstream = await AskRemoteAsync(repo, "upstream/main");

        Assert.True(origin.IsDefault);
        Assert.False(upstream.IsDefault); // nothing local names it
        Assert.False(await _board.DeleteRemoteBranchAsync(origin with { IsDefault = false }, Ct)); // checked again, whatever was asked
        Assert.Contains(TextFormat.Format(SyncText.Branch_RemoteDefault, "origin/main"), repo.Error);
        Assert.False(await _board.DeleteRemoteBranchAsync(upstream, Ct));
        Assert.Contains(TextFormat.Format(SyncText.Branch_RemoteDefault, "upstream/main"), repo.Error);
        Assert.True(OnRemote("main"));
    }

    [Fact]
    public async Task A_stale_local_HEAD_of_the_remote_does_not_let_its_default_branch_go()
    {
        // The server renamed master to main: the local origin/HEAD still names the deleted origin/master (second review pass WP-08).
        GitSandbox.Git(_git.Mine, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/master");
        var repo = await AddMineAsync();

        var asked = await AskRemoteAsync(repo, "origin/main");

        Assert.False(asked.IsDefault); // nothing local says so
        Assert.False(await _board.DeleteRemoteBranchAsync(asked, Ct)); // the server does
        Assert.Contains(TextFormat.Format(SyncText.Branch_RemoteDefault, "origin/main"), repo.Error);
        Assert.True(OnRemote("main"));
    }

    [Fact]
    public async Task A_worktree_takes_its_branch_with_it_only_when_ticked_and_nothing_is_lost()
    {
        Branch("done");
        TheyMerge("done");
        TheyDelete("done");
        Branch("own");
        TheyDelete("own");
        Fetch();
        GitSandbox.Git(_git.Mine, "worktree", "add", Path.Combine(_git.Root, "done"), "done");
        GitSandbox.Git(_git.Mine, "worktree", "add", Path.Combine(_git.Root, "own"), "own");
        var repo = await AddMineAsync();

        var done = await _board.InspectWorktreeAsync(repo.Worktrees.Single(w => w.Name == "done"), Ct);
        var own = await _board.InspectWorktreeAsync(repo.Worktrees.Single(w => w.Name == "own"), Ct);

        Assert.True(done.CanDeleteBranch);
        Assert.True(done.BranchTicked);
        Assert.Null(done.Branch!.Block); // checked out only in the worktree that goes
        Assert.False(own.CanDeleteBranch); // a commit only it has: the branch list's own question
        await Assert.ThrowsAsync<ArgumentException>(() => _board.RemoveWorktreeAsync(own, Ct, withBranch: true));

        await _board.RemoveWorktreesAsync([done, own], Ct, withBranch: [done.Worktree]);

        Assert.Empty(repo.Worktrees);
        Assert.False(Exists("done"));
        Assert.True(Exists("own"));
    }
}
