using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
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
    [InlineData("merge running")]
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
            // Review 1.3.0, C8: read from the git folder now – a merge started in the terminal (not detached, no conflict) was
            // a failure from git's refusal, not a reason, had the last status been asked.
            case "merge running":
                GitSandbox.Git(_git.Mine, "switch", "-c", "side");
                GitSandbox.Commit(_git.Mine, "side.txt", "side");
                GitSandbox.Git(_git.Mine, "switch", "main");
                await _board.RefreshAsync(repo, Ct);
                GitSandbox.Git(_git.Mine, "merge", "--no-commit", "--no-ff", "side");
                expected = TextFormat.Format(SyncText.Blocker_Operation, OperationText.Name(GitOperation.Merge));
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

        if (state != "merge running") // the merge: as the last status did not see it
        {
            await _board.RefreshAsync(repo, Ct);
        }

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

    /// <summary>
    /// Code review WP-11, K-a: a folder that lost its .git since the last status gets no git call – git would read the
    /// repository around it (review 0.4.0, A6) – and is skipped as missing, not failed; its row shows it missing (K-d).
    /// </summary>
    [Fact]
    public async Task A_folder_that_lost_its_git_since_the_last_status_gets_no_git_call()
    {
        var runner = new WatchingGit();
        var board = new BoardService(new GitClient(runner), new ConfigStore(Path.Combine(_git.Root, "watch.json"), _time), _time);
        await board.AddAsync([_git.Mine], Ct);
        Directory.Move(Path.Combine(_git.Mine, ".git"), Path.Combine(_git.Root, "git-moved"));
        runner.Calls.Clear();

        var result = Assert.Single(await board.UpdateManyAsync(board.Repos, Ct));

        Assert.Equal((UpdateOutcome.Skipped, SyncText.Update_Missing), (result.Outcome, result.Text));
        Assert.Empty(runner.Calls);
        Assert.True(board.Repos[0].Missing); // the row says so too (K-d)
        Assert.Null(board.Repos[0].Status);
    }

    /// <summary>
    /// Code review WP-11, K-b: a repository still waiting for its network slot when the exit begins does not fetch – a fetch
    /// may ask for credentials, and the exit waits for it.
    /// </summary>
    [Fact]
    public async Task A_repository_waiting_for_the_network_when_the_exit_begins_does_not_fetch()
    {
        var runner = new WatchingGit();
        var board = new BoardService(new GitClient(runner), new ConfigStore(Path.Combine(_git.Root, "watch.json"), _time), _time);
        await board.AddAsync([_git.Mine], Ct);
        var repo = Assert.Single(board.Repos);
        TheyPush();
        await repo.FamilyNetwork.WaitAsync(Ct); // the network of its family is taken: it waits in the gate

        var update = board.UpdateManyAsync(board.Repos, Ct);
        await Wait.UntilAsync(() => repo.Busy is not null, "the update waiting for the network");

        board.BeginClosing();
        repo.FamilyNetwork.Release();
        var result = Assert.Single(await update);

        Assert.Equal((UpdateOutcome.Skipped, SyncText.Update_Closing), (result.Outcome, result.Text));
        Assert.DoesNotContain("fetch", runner.Commands);
        Assert.False(File.Exists(Path.Combine(_git.Mine, "b.txt")));
    }

    /// <summary>
    /// Code review WP-11, K-b and K-c: an exit that begins during the fetch or during the checks after it (the paths the
    /// upstream writes: "diff") leaves the fast-forward out.
    /// </summary>
    [Theory]
    [InlineData("fetch")]
    [InlineData("diff")]
    public async Task An_exit_during_the_fetch_or_the_checks_leaves_the_fast_forward_out(string during)
    {
        var runner = new WatchingGit();
        var board = new BoardService(new GitClient(runner), new ConfigStore(Path.Combine(_git.Root, "watch.json"), _time), _time);
        await board.AddAsync([_git.Mine], Ct);
        TheyPush();
        runner.On = (during, board.BeginClosing);

        var result = Assert.Single(await board.UpdateManyAsync(board.Repos, Ct));

        Assert.Equal((UpdateOutcome.Skipped, SyncText.Update_Closing), (result.Outcome, result.Text));
        Assert.Contains(during, runner.Commands);
        Assert.DoesNotContain("merge", runner.Commands);
        Assert.False(File.Exists(Path.Combine(_git.Mine, "b.txt")));
    }

    /// <summary>
    /// Review 1.3.0, C7: the push target is for the status the row shows – "Update all" and the gates read their own status
    /// without it (code review of the push fix, N1, N2: asked there, every status read in a gate started a second process).
    /// </summary>
    [Fact]
    public async Task Update_all_does_not_ask_for_the_push_target()
    {
        var runner = new WatchingGit();
        var board = new BoardService(new GitClient(runner), new ConfigStore(Path.Combine(_git.Root, "watch.json"), _time), _time);
        await board.AddAsync([_git.Mine], Ct);
        TheyPush();
        var asked = runner.PushTargetAsks;

        var result = Assert.Single(await board.UpdateManyAsync(board.Repos, Ct));

        Assert.Equal(UpdateOutcome.Updated, result.Outcome);
        Assert.Equal(asked, runner.PushTargetAsks); // the row's read after it knows it already (A19)
    }

    /// <summary>Runs git and records each call's folder and command; <see cref="On"/> runs as its command starts.</summary>
    private sealed class WatchingGit : GitRunner
    {
        public System.Collections.Concurrent.ConcurrentQueue<(string Folder, string Command)> Calls { get; } = new();

        public IEnumerable<string> Commands => Calls.Select(c => c.Command);

        public (string Command, Action Do)? On { get; set; }

        /// <summary>How often the push target was asked (<c>%(push:remotename)</c>).</summary>
        public int PushTargetAsks => Volatile.Read(ref _pushTargetAsks);

        private int _pushTargetAsks;

        public override Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args, GitCallMode mode, TimeSpan timeout,
            string? input, CancellationToken cancellationToken)
        {
            var command = Command(args);
            Calls.Enqueue((workingDirectory, command));
            if (args.Any(a => a.Contains("%(push:remotename)", StringComparison.Ordinal)))
            {
                Interlocked.Increment(ref _pushTargetAsks);
            }

            if (On is { } on && on.Command == command)
            {
                on.Do();
            }

            return base.RunAsync(workingDirectory, args, mode, timeout, input, cancellationToken);
        }
    }
}
