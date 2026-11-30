using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Tests.Sync;

/// <summary>
/// "Update all" (WP-11) against real repositories: the rules of a pull (ADR 0003, <c>PullCheck</c>, nothing ignored in the
/// way), a repository it leaves alone named with the reason – never as a failure in its row.
/// </summary>
public sealed class UpdateAllTests : IDisposable
{
    private readonly GitSandbox _git = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-11-30T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private readonly BoardService _board;

    public UpdateAllTests() => _board = Boards.New(_git.Root, _time);

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _git.Dispose();

    private async Task<RepoState> AddMineAsync()
    {
        await _board.AddAsync([_git.Mine], Ct);
        return Assert.Single(_board.Repos);
    }

    private void TheyPush(string file = "b.txt", string content = "theirs")
    {
        GitSandbox.Commit(_git.Theirs, file, content);
        GitSandbox.Git(_git.Theirs, "push");
    }

    [Fact]
    public async Task A_repository_only_behind_is_fast_forwarded()
    {
        var repo = await AddMineAsync();
        TheyPush();
        TheyPush("c.txt");

        var result = Assert.Single(await _board.UpdateManyAsync(_board.Repos, Ct));

        Assert.Equal((UpdateOutcome.Updated, "2 Commits gepullt (main)"), (result.Outcome, result.Text));
        Assert.True(File.Exists(Path.Combine(_git.Mine, "c.txt")));
        Assert.Equal(0, repo.Status!.Behind);
        Assert.Contains(_board.Activity.Entries, e => e is { Kind: ActivityKind.Pulled, IsAuto: false });
    }

    [Fact]
    public async Task A_repository_with_nothing_new_is_up_to_date()
    {
        await AddMineAsync();

        var result = Assert.Single(await _board.UpdateManyAsync(_board.Repos, Ct));

        Assert.Equal((UpdateOutcome.UpToDate, SyncText.AlreadyUpToDate), (result.Outcome, result.Text));
    }

    /// <summary>What a pull must not do is skipped with the reason – in the list and the log, not as an error in the row.</summary>
    [Theory]
    [InlineData("diverged")]
    [InlineData("detached")]
    [InlineData("no upstream")]
    [InlineData("ignored")]
    [InlineData("changed")]
    [InlineData("untracked")]
    [InlineData("case")]
    [InlineData("upstream gone")]
    [InlineData("closing")]
    public async Task What_a_pull_must_not_do_is_skipped_with_the_reason(string state)
    {
        Assert.SkipWhen(state == "case" && !OperatingSystem.IsWindows(), "Only Windows file systems ignore the case.");
        var repo = await AddMineAsync();
        TheyPush(state switch { "ignored" => ".env", "case" => "README.md", _ => "b.txt" });
        string expected;
        switch (state)
        {
            case "diverged":
                GitSandbox.Commit(_git.Mine, "local.txt", "mine");
                expected = TextFormat.Format(SyncText.Blocker_Diverged, 1, 1);
                break;
            case "detached":
                GitSandbox.Git(_git.Mine, "checkout", "--detach");
                expected = SyncText.Blocker_Detached;
                break;
            case "no upstream":
                GitSandbox.Git(_git.Mine, "branch", "--unset-upstream");
                expected = SyncText.Blocker_NoUpstream;
                break;
            // A local change git would refuse to overwrite: left alone with the reason, not failed (decision of the user, 2026-11-30).
            case "changed":
                GitSandbox.Commit(_git.Mine, "b.txt", "mine");
                GitSandbox.Git(_git.Mine, "reset", "--soft", "HEAD~1"); // staged, not committed
                expected = TextFormat.Format(SyncText.Update_LocalChange, "b.txt");
                break;
            case "untracked":
                File.WriteAllText(Path.Combine(_git.Mine, "b.txt"), "mine, new");
                expected = TextFormat.Format(SyncText.Update_LocalChange, "b.txt");
                break;
            // Code review WP-11, K2 (reproduced): git refuses – the file system takes readme.md for README.md.
            case "case":
                File.WriteAllText(Path.Combine(_git.Mine, "readme.md"), "mine, new");
                expected = TextFormat.Format(SyncText.Update_LocalChange, "readme.md");
                break;
            // Code review WP-11, M1: a branch whose remote branch was deleted after its pull request is not "up to date".
            case "upstream gone":
                GitSandbox.Git(_git.Mine, "switch", "-c", "feature");
                GitSandbox.Git(_git.Mine, "push", "-u", "origin", "feature");
                GitSandbox.Git(_git.Theirs, "push", "origin", "--delete", "feature");
                expected = TextFormat.Format(SyncText.Update_UpstreamGone, "origin/feature");
                break;
            // Code review WP-11, M2: RepoBoard ending starts nothing more – the exit waits only for what runs.
            case "closing":
                _board.BeginClosing();
                expected = SyncText.Update_Closing;
                break;
            default:
                // Review 0.5.0, A4: git overwrites an ignored file without a word.
                File.AppendAllText(Path.Combine(_git.Mine, ".git", "info", "exclude"), ".env\n");
                File.WriteAllText(Path.Combine(_git.Mine, ".env"), "mine");
                expected = TextFormat.Format(SyncText.Pick_Ignored, ".env");
                break;
        }

        await _board.RefreshAsync(repo, Ct);
        var head = GitSandbox.Git(_git.Mine, "rev-parse", "HEAD");

        var result = Assert.Single(await _board.UpdateManyAsync(_board.Repos, Ct));

        Assert.Equal((UpdateOutcome.Skipped, expected), (result.Outcome, result.Text));
        Assert.Null(repo.Error);
        Assert.Equal(head, GitSandbox.Git(_git.Mine, "rev-parse", "HEAD"));
        Assert.Contains(_board.Activity.Entries, e => e.Kind == ActivityKind.Skipped && e.Text == TextFormat.Format(SyncText.Update_Skipped, expected));
        if (state is "ignored" or "changed")
        {
            Assert.Equal("mine", File.ReadAllText(Path.Combine(_git.Mine, state == "ignored" ? ".env" : "b.txt")));
        }

        if (state == "closing")
        {
            Assert.Equal(head, GitSandbox.Git(_git.Mine, "rev-parse", "origin/main")); // not even fetched
        }
    }

    /// <summary>A local change elsewhere does not keep the update out, and it stays (as with a pull; CLAUDE.md §2).</summary>
    [Fact]
    public async Task A_local_change_elsewhere_stays_and_the_repository_is_updated()
    {
        var repo = await AddMineAsync();
        TheyPush("b.txt");
        File.WriteAllText(Path.Combine(_git.Mine, "a.txt"), "mine, not committed");

        var result = Assert.Single(await _board.UpdateManyAsync(_board.Repos, Ct));

        Assert.Equal(UpdateOutcome.Updated, result.Outcome);
        Assert.Equal("mine, not committed", File.ReadAllText(Path.Combine(_git.Mine, "a.txt")));
        Assert.True(File.Exists(Path.Combine(_git.Mine, "b.txt")));
        Assert.Null(repo.Error);
    }

    /// <summary>
    /// Code review WP-11, M1 (review 0.4.0, A18): a clone of an empty repository, once a colleague pushed the first commit, is
    /// behind – not "up to date".
    /// </summary>
    [Fact]
    public async Task A_clone_of_an_empty_repository_gets_the_first_commit()
    {
        var remote = Path.Combine(_git.Root, "empty.git");
        GitSandbox.Git(_git.Root, "init", "--bare", "-b", "main", remote);
        GitSandbox.Git(_git.Root, "clone", remote, Path.Combine(_git.Root, "empty-mine"));
        GitSandbox.Git(_git.Root, "clone", remote, Path.Combine(_git.Root, "empty-theirs"));
        GitSandbox.Commit(Path.Combine(_git.Root, "empty-theirs"), "first.txt", "first");
        GitSandbox.Git(Path.Combine(_git.Root, "empty-theirs"), "push", "-u", "origin", "main");
        await _board.AddAsync([Path.Combine(_git.Root, "empty-mine")], Ct);

        var result = Assert.Single(await _board.UpdateManyAsync(_board.Repos, Ct));

        Assert.Equal(UpdateOutcome.Updated, result.Outcome);
        Assert.True(File.Exists(Path.Combine(_git.Root, "empty-mine", "first.txt")));
    }

    /// <summary>
    /// Code review WP-11, K9: worktrees are not updated (decision of the user, 2026-11-30), a missing folder is left alone, a
    /// fetch that fails is a failure with git's message – also in the row.
    /// </summary>
    [Fact]
    public async Task Worktrees_stay_out_a_missing_folder_is_skipped_and_a_failed_fetch_fails()
    {
        var mine = await AddMineAsync();
        GitSandbox.Git(_git.Mine, "worktree", "add", "-b", "wt", Path.Combine(_git.Root, "wt"));
        GitSandbox.Git(_git.Mine, "remote", "set-url", "origin", Path.Combine(_git.Root, "gone.git"));
        GitSandbox.Git(_git.Root, "clone", _git.Remote, Path.Combine(_git.Root, "later-gone"));
        await _board.AddAsync([Path.Combine(_git.Root, "later-gone")], Ct);
        var gone = _board.Repos.Single(r => r.Name == "later-gone");
        Directory.Move(Path.Combine(_git.Root, "later-gone", ".git"), Path.Combine(_git.Root, "later-gone", "git-moved"));
        await _board.RefreshAllAsync(Ct);
        var worktree = Assert.Single(mine.Worktrees);

        var results = await _board.UpdateManyAsync([mine, worktree, gone], Ct);

        Assert.Equal([mine, gone], results.Select(r => r.Repo));
        Assert.Equal(UpdateOutcome.Failed, results[0].Outcome);
        Assert.NotNull(mine.Error);
        Assert.Equal(mine.Error, results[0].Text);
        Assert.Equal((UpdateOutcome.Skipped, SyncText.Update_Missing), (results[1].Outcome, results[1].Text));
    }
}
