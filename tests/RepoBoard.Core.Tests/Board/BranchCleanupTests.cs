using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Tests.Board;

/// <summary>Deleting branches (WP-08, ADR 0017): clean-up, a single branch, a remote branch, a worktree's branch.</summary>
public sealed class BranchCleanupTests : IDisposable
{
    private readonly GitSandbox _git = new();
    private readonly FakeTimeProvider _time = new();
    private readonly InfoLog _log = new();
    private readonly BoardService _board;

    public BranchCleanupTests() =>
        _board = new BoardService(new GitClient(new GitRunner()), new ConfigStore(Path.Combine(_git.Root, "config.json"), _time), _time, _log);

    /// <summary>What the board writes to the log file (Serilog in the app).</summary>
    private sealed class InfoLog : Microsoft.Extensions.Logging.ILogger<BoardService>
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _messages = new();

        public IReadOnlyList<string> Messages => [.. _messages];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter) => _messages.Enqueue(formatter(state, exception));
    }

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<RepoState> AddMineAsync()
    {
        await _board.AddAsync([_git.Mine], Ct);
        return _board.Repos.Single();
    }

    /// <summary>A branch of <see cref="GitSandbox.Mine"/> from origin/main with one commit of its own; pushed unless said so.</summary>
    private string Branch(string name, string file = "", bool push = true)
    {
        GitSandbox.Git(_git.Mine, "switch", "-c", name, "origin/main");
        GitSandbox.Commit(_git.Mine, file.Length > 0 ? file : name + ".txt", name);
        if (push)
        {
            GitSandbox.Git(_git.Mine, "push", "-u", "origin", name);
        }

        GitSandbox.Git(_git.Mine, "switch", "main");
        return GitSandbox.Git(_git.Mine, "rev-parse", name).Trim();
    }

    /// <summary>The colleague merges <paramref name="name"/> into main on the remote: a merge commit, or a squash merge.</summary>
    private void TheyMerge(string name, bool squash = false)
    {
        GitSandbox.Git(_git.Theirs, "pull", "--ff-only");
        if (squash)
        {
            GitSandbox.Git(_git.Theirs, "merge", "--squash", "origin/" + name);
            GitSandbox.Git(_git.Theirs, "commit", "-m", "squash " + name);
        }
        else
        {
            GitSandbox.Git(_git.Theirs, "merge", "--no-ff", "--no-edit", "origin/" + name);
        }

        GitSandbox.Git(_git.Theirs, "push");
    }

    /// <summary>The colleague deletes the branch on the remote, as after a merged pull request.</summary>
    private void TheyDelete(string name)
    {
        GitSandbox.Git(_git.Theirs, "fetch");
        GitSandbox.Git(_git.Theirs, "push", "origin", "--delete", name);
    }

    private void Fetch() => GitSandbox.Git(_git.Mine, "fetch", "--prune");

    private bool Exists(string name) => GitSandbox.TryGit(_git.Mine, "rev-parse", "--verify", "--quiet", "refs/heads/" + name);

    private bool OnRemote(string name) => GitSandbox.Git(_git.Remote, "branch", "--list", name).Trim().Length > 0;

    private async Task<BranchCandidate> AskAsync(RepoState repo, string name) =>
        Assert.Single((await _board.InspectBranchAsync(repo, new BranchInfo(name, false, false, null, 0, 0, false, null), Ct)).Candidates);

    [Fact]
    public async Task Clean_up_lists_what_looks_done_and_ticks_only_what_is_gone_on_the_remote_and_loses_nothing()
    {
        Branch("merged");
        TheyMerge("merged");
        TheyDelete("merged");
        Branch("squashed");
        TheyMerge("squashed", squash: true);
        TheyDelete("squashed");
        Branch("abandoned");
        TheyDelete("abandoned");
        // Squash-merged, then a commit of its own takes part of it back: merged as a whole it would look "in" (code review WP-08).
        Branch("taken-back");
        TheyMerge("taken-back", squash: true);
        TheyDelete("taken-back");
        GitSandbox.Git(_git.Mine, "switch", "taken-back");
        GitSandbox.Git(_git.Mine, "rm", "-q", "taken-back.txt");
        GitSandbox.Git(_git.Mine, "commit", "-m", "take it back");
        GitSandbox.Git(_git.Mine, "switch", "main");
        // A pull request with a review fix of its own first commit, squash-merged: the first commit alone conflicts with main,
        // the whole is in it (second review pass WP-08).
        Branch("reviewed");
        GitSandbox.Git(_git.Mine, "switch", "reviewed");
        GitSandbox.Commit(_git.Mine, "reviewed.txt", "reviewed, fixed");
        GitSandbox.Git(_git.Mine, "push");
        GitSandbox.Git(_git.Mine, "switch", "main");
        TheyMerge("reviewed", squash: true);
        TheyDelete("reviewed");
        Branch("alive");
        TheyMerge("alive"); // merged, but its remote branch stays – a long-lived one, maybe
        Branch("conflicting", "a.txt"); // changes the file main changes too: no squash merge of it
        TheyDelete("conflicting");
        GitSandbox.Commit(_git.Theirs, "a.txt", "theirs");
        GitSandbox.Git(_git.Theirs, "push");
        Branch("work", push: false); // work of its own, never pushed
        Branch("wt");
        TheyDelete("wt");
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
    /// </summary>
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

    private static BranchInfo Remote(string name) => new(name, false, true, null, 0, 0, false, null);

    private async Task<RemoteBranchCandidate> AskRemoteAsync(RepoState repo, string name)
    {
        var (candidate, problem) = await _board.InspectRemoteBranchAsync(repo, Remote(name), Ct);
        Assert.Null(problem);
        return candidate!;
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

    public void Dispose() => _git.Dispose();
}
