using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.IO;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.Core.Sync;

namespace RepoBoard.Core.Tests.Sync;

/// <summary>Auto-fetch and auto-pull against real repositories (ADR 0003): what they do, and what they leave alone.</summary>
public sealed class AutoSyncTests : IDisposable
{
    private readonly GitSandbox _git = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-11-20T08:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
    private readonly BoardService _board;

    public AutoSyncTests() => _board = NewBoard();

    private BoardService NewBoard() => Boards.New(_git.Root, _time);

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Auto_pull_fast_forwards_new_commits()
    {
        var repo = await AddMineAsync(autoPull: true);
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Commit(_git.Theirs, "c.txt", "three");
        GitSandbox.Git(_git.Theirs, "push");

        await _board.AutoSyncAsync(repo, Ct);

        Assert.Null(repo.Error);
        Assert.Equal(0, repo.Status!.Behind);
        Assert.True(File.Exists(Path.Combine(_git.Mine, "c.txt")));
        Assert.Contains(_board.Activity.Entries, e => e is { Text: "2 Commits gepullt (main)", Kind: ActivityKind.Pulled, IsAuto: true } && e.RepoPath == repo.Path);
    }

    /// <summary>
    /// Review 0.5.0, A5: the exit cancelled a started fast-forward at once – git ended mid-checkout and left a half-updated
    /// worktree and index.lock. Once git runs, only its own time limit ends it.
    /// </summary>
    [Fact]
    public async Task The_exit_never_cancels_a_started_fast_forward()
    {
        var runner = new StopAt("merge");
        var board = new BoardService(new GitClient(runner), new ConfigStore(Path.Combine(_git.Root, "stop.json"), _time), _time);
        await board.AddAsync([_git.Mine], Ct);
        var repo = Assert.Single(board.Repos);
        await board.SetAutoPullAsync(repo, true, Ct);
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");
        using var exit = new CancellationTokenSource();
        runner.On = exit.Cancel; // the exit comes while git checks out

        try
        {
            await board.AutoSyncAsync(repo, exit.Token);
        }
        catch (OperationCanceledException)
        {
            // what comes after the fast-forward may stop; the fast-forward itself must not
        }

        Assert.True(File.Exists(Path.Combine(_git.Mine, "b.txt")));
        Assert.Equal(GitSandbox.Git(_git.Mine, "rev-parse", "origin/main"), GitSandbox.Git(_git.Mine, "rev-parse", "HEAD"));
    }

    /// <summary>Runs git, and calls <see cref="On"/> when the command starts.</summary>
    private sealed class StopAt(string command) : GitRunner
    {
        public Action? On { get; set; }

        public System.Collections.Concurrent.ConcurrentQueue<string> Commands { get; } = new();

        /// <summary>Every call with its arguments, joined by spaces.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<string> Calls { get; } = new();

        public override Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args, GitCallMode mode, TimeSpan timeout,
            string? input, CancellationToken cancellationToken)
        {
            Commands.Enqueue(args[0]);
            Calls.Enqueue(string.Join(' ', args));
            if (args[0] == command)
            {
                On?.Invoke();
            }

            return base.RunAsync(workingDirectory, args, mode, timeout, input, cancellationToken);
        }
    }

    [Fact]
    public async Task Auto_fetch_alone_only_reports_how_far_behind()
    {
        var repo = await AddMineAsync(autoPull: false);
        await _board.SetAutoFetchAsync(repo, true, Ct);
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");

        await _board.AutoSyncAsync(repo, Ct);

        Assert.Equal(1, repo.Status!.Behind);
        Assert.False(File.Exists(Path.Combine(_git.Mine, "b.txt")));
        Assert.Contains(_board.Activity.Entries, e => e is { Text: "1 Commit neu auf origin/main", Kind: ActivityKind.NewCommits });
    }

    /// <summary>
    /// Diverged: said once – also across a fetch that fails in between, which must leave the reason standing (review 0.4.0,
    /// A2; the failed fetch had no test, review 0.5.0, C8).
    /// </summary>
    [Fact]
    public async Task Auto_pull_leaves_a_diverged_branch_alone_and_says_so_once()
    {
        var repo = await AddMineAsync(autoPull: true);
        GitSandbox.Commit(_git.Theirs, "b.txt", "theirs");
        GitSandbox.Git(_git.Theirs, "push");
        GitSandbox.Commit(_git.Mine, "local.txt", "mine");

        await _board.AutoSyncAsync(repo, Ct);
        var url = GitSandbox.Git(_git.Mine, "remote", "get-url", "origin").Trim();
        GitSandbox.Git(_git.Mine, "remote", "set-url", "origin", Path.Combine(_git.Root, "gone.git"));
        await _board.AutoSyncAsync(repo, Ct); // the fetch fails: the reason stays
        GitSandbox.Git(_git.Mine, "remote", "set-url", "origin", url);
        await _board.AutoSyncAsync(repo, Ct);

        Assert.Equal((1, 1), (repo.Status!.Ahead, repo.Status.Behind));
        Assert.NotNull(repo.AutoPullBlocked);
        Assert.False(File.Exists(Path.Combine(_git.Mine, "b.txt")));
        Assert.Single(_board.Activity.Entries, e => e.Text.StartsWith("Auto-Pull übersprungen", StringComparison.Ordinal) && e.Kind == ActivityKind.Skipped);
    }

    /// <summary>
    /// Review 0.5.0, A4 (reproduced with git 2.41): a colleague force-adds the file the user keeps ignored (.env). The fast-forward
    /// overwrote it with exit 0, and once the colleague took it out again the next one deleted it – unattended. Auto-pull
    /// skips with the file as reason, once; a click on Pull refuses and names it (the user's decision).
    /// Review 1.3.0, A3 (reproduced): where file names ignore case, the colleague's .env overwrote the user's ignored .ENV –
    /// a pathspec matches by case even with core.ignorecase.
    /// </summary>
    [Theory]
    [InlineData(true, ".env")]
    [InlineData(false, ".env")]
    [InlineData(true, ".ENV")]
    [InlineData(false, ".ENV")]
    public async Task An_ignored_file_the_upstream_brings_is_never_overwritten(bool auto, string local)
    {
        Assert.SkipWhen(local != ".env" && Paths.Comparison != StringComparison.OrdinalIgnoreCase, "File names ignore case only on Windows here.");
        var repo = await AddMineAsync(autoPull: auto);
        File.AppendAllText(Path.Combine(_git.Mine, ".git", "info", "exclude"), ".env\n");
        File.WriteAllText(Path.Combine(_git.Mine, local), "mine");
        GitSandbox.Commit(_git.Theirs, ".env", "theirs");
        GitSandbox.Git(_git.Theirs, "push");
        var expected = TextFormat.Format(SyncText.Pick_Ignored, local);

        if (auto)
        {
            await _board.AutoSyncAsync(repo, Ct);
            await _board.AutoSyncAsync(repo, Ct);

            Assert.Equal(expected, repo.AutoPullBlocked);
            Assert.Null(repo.Error);
            Assert.Single(_board.Activity.Entries, e => e.Kind == ActivityKind.Skipped);
        }
        else
        {
            Assert.False(await _board.PullAsync(repo, Ct));
            Assert.Contains(expected, repo.Error, StringComparison.Ordinal);
        }

        Assert.Equal("mine", File.ReadAllText(Path.Combine(_git.Mine, local)));
        Assert.Equal(1, repo.Status!.Behind);
    }

    /// <summary>
    /// Review 0.4.0, A1: with the user's autostash git stashes the overlapping change, fast-forwards and puts it back with
    /// conflict markers – and ends with success. Auto-pull and a click on Pull must refuse instead, as without it.
    /// </summary>
    [Theory]
    [InlineData(true, "merge.autoStash", "true")]
    [InlineData(false, "pull.rebase", "true", "rebase.autoStash", "true")]
    [InlineData(false, "merge.autoStash", "true")]
    public async Task The_users_autostash_never_puts_local_changes_back_with_conflicts(bool auto, params string[] config)
    {
        var repo = await AddMineAsync(autoPull: auto);
        for (var i = 0; i < config.Length; i += 2)
        {
            GitSandbox.Git(_git.Mine, "config", config[i], config[i + 1]);
        }

        GitSandbox.Commit(_git.Theirs, "a.txt", "theirs");
        GitSandbox.Git(_git.Theirs, "push");
        File.WriteAllText(Path.Combine(_git.Mine, "a.txt"), "my unsaved work");

        if (auto)
        {
            await _board.AutoSyncAsync(repo, Ct);
        }
        else
        {
            Assert.False(await _board.PullAsync(repo, Ct));
        }

        Assert.NotNull(repo.Error);
        Assert.Equal("my unsaved work", File.ReadAllText(Path.Combine(_git.Mine, "a.txt")));
        Assert.Equal("", GitSandbox.Git(_git.Mine, "stash", "list"));
        Assert.Equal(0, repo.Status!.Conflicts);
    }

    /// <summary>
    /// Review 0.4.0, A2: the fetch before succeeds and cleared the row's error, so the same failed fast-forward was logged –
    /// and notified – on every interval until the user committed.
    /// </summary>
    [Fact]
    public async Task A_fast_forward_local_changes_keep_out_is_logged_once()
    {
        var repo = await AddMineAsync(autoPull: true);
        GitSandbox.Commit(_git.Theirs, "a.txt", "theirs");
        GitSandbox.Git(_git.Theirs, "push");
        File.WriteAllText(Path.Combine(_git.Mine, "a.txt"), "my unsaved work");

        await _board.AutoSyncAsync(repo, Ct);
        await _board.AutoSyncAsync(repo, Ct);

        Assert.NotNull(repo.Error);
        Assert.Single(_board.Activity.Entries, e => e.Kind == ActivityKind.Error);
        // From the former Auto_pull_keeps_local_changes_it_would_overwrite (review 0.5.0, C14): the work stays.
        Assert.Equal("my unsaved work", File.ReadAllText(Path.Combine(_git.Mine, "a.txt")));
    }

    /// <summary>Offline or signed out, every interval fails the same way: one entry, not one per interval (ADR 0003, review 0.4.0, C1).</summary>
    [Fact]
    public async Task The_same_failed_fetch_is_logged_once()
    {
        var repo = await AddMineAsync(autoPull: false);
        await _board.SetAutoFetchAsync(repo, true, Ct);
        GitSandbox.Git(_git.Mine, "remote", "set-url", "origin", Path.Combine(_git.Root, "gone.git"));

        await _board.AutoSyncAsync(repo, Ct);
        await _board.AutoSyncAsync(repo, Ct);

        Assert.NotNull(repo.Error);
        Assert.Single(_board.Activity.Entries, e => e.Kind == ActivityKind.Error);
    }

    /// <summary>Review 0.5.0, A16: switched off and on again days later, the same failure is news again – an entry, a notification.</summary>
    [Fact]
    public async Task The_same_failure_after_switching_auto_sync_off_and_on_is_logged_again()
    {
        var repo = await AddMineAsync(autoPull: false);
        await _board.SetAutoFetchAsync(repo, true, Ct);
        GitSandbox.Git(_git.Mine, "remote", "set-url", "origin", Path.Combine(_git.Root, "gone.git"));
        await _board.AutoSyncAsync(repo, Ct);

        await _board.SetAutoFetchAsync(repo, false, Ct);
        await _board.SetAutoFetchAsync(repo, true, Ct);
        await _board.AutoSyncAsync(repo, Ct);

        Assert.Equal(2, _board.Activity.Entries.Count(e => e.Kind == ActivityKind.Error));
    }

    /// <summary>
    /// A stopped revert: git itself fast-forwards past REVERT_HEAD, so <see cref="PullCheck"/> is the only thing that keeps
    /// auto-pull out (ADR 0003, review 0.4.0, C1 – reproduced with git 2.41).
    /// </summary>
    [Fact]
    public async Task Auto_pull_keeps_out_of_an_unfinished_revert()
    {
        var repo = await AddMineAsync(autoPull: true);
        File.WriteAllText(Path.Combine(_git.Mine, ".git", "REVERT_HEAD"), GitSandbox.Git(_git.Mine, "rev-parse", "HEAD"));
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");

        await _board.AutoSyncAsync(repo, Ct);

        Assert.Equal(1, repo.Status!.Behind);
        Assert.NotNull(repo.AutoPullBlocked);
        Assert.False(File.Exists(Path.Combine(_git.Mine, "b.txt")));
    }

    [Fact]
    public async Task A_busy_repository_is_left_for_the_next_tick()
    {
        var repo = await AddMineAsync(autoPull: true);
        await repo.Gate.WaitAsync(Ct);
        try
        {
            await _board.AutoSyncAsync(repo, Ct);
        }
        finally
        {
            repo.Gate.Release();
        }

        Assert.Null(repo.LastAutoSync);
    }

    /// <summary>
    /// Review 0.4.0, A18: a clone of an empty repository has no commit, git writes no ahead/behind for it – it read as
    /// "upstream deleted" and never got the first commit a colleague pushed.
    /// </summary>
    [Fact]
    public async Task A_clone_of_an_empty_repository_gets_the_first_commit()
    {
        var remote = Path.Combine(_git.Root, "empty.git");
        var mine = Path.Combine(_git.Root, "empty-mine");
        var theirs = Path.Combine(_git.Root, "empty-theirs");
        GitSandbox.Git(_git.Root, "init", "-q", "--bare", "-b", "main", remote);
        GitSandbox.Git(_git.Root, "clone", "-q", remote, mine);
        GitSandbox.Git(_git.Root, "clone", "-q", remote, theirs);
        await _board.AddAsync([mine], Ct);
        var repo = Assert.Single(_board.Repos);
        await _board.SetAutoPullAsync(repo, true, Ct);
        Assert.False(repo.Status!.UpstreamGone);

        GitSandbox.Commit(theirs, "first.txt", "hello");
        GitSandbox.Git(theirs, "push", "-q", "origin", "main");
        await _board.AutoSyncAsync(repo, Ct);

        Assert.Null(repo.Error);
        Assert.True(File.Exists(Path.Combine(mine, "first.txt")));
        Assert.False(repo.Status!.IsInitial);
    }

    /// <summary>
    /// Pull fetches only the upstream's remote, as git pull did (code review R2): with "fetch --all" a second remote that is
    /// offline failed every Pull.
    /// </summary>
    [Fact]
    public async Task Pull_needs_only_the_remote_of_the_upstream()
    {
        var repo = await AddMineAsync(autoPull: false);
        GitSandbox.Git(_git.Mine, "remote", "add", "offline", Path.Combine(_git.Root, "gone.git"));
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");

        Assert.True(await _board.PullAsync(repo, Ct), repo.Error);

        Assert.True(File.Exists(Path.Combine(_git.Mine, "b.txt")));
    }

    /// <summary>
    /// A branch with a commit of its own that stopped tracking a file now ignored: no fast-forward to make, and the file is no
    /// obstacle – Pull named it "in the way" because the paths from HEAD included the own commit's (code review R2).
    /// </summary>
    [Fact]
    public async Task Pull_of_a_branch_ahead_does_not_name_its_own_ignored_file()
    {
        GitSandbox.Commit(_git.Mine, "local.json", "tracked");
        GitSandbox.Git(_git.Mine, "push");
        GitSandbox.Git(_git.Mine, "rm", "-q", "--cached", "local.json");
        File.AppendAllText(Path.Combine(_git.Mine, ".git", "info", "exclude"), "local.json\n");
        GitSandbox.Git(_git.Mine, "commit", "-m", "stop tracking local.json");
        var repo = await AddMineAsync(autoPull: false);

        Assert.True(await _board.PullAsync(repo, Ct), repo.Error);

        Assert.Equal("tracked", File.ReadAllText(Path.Combine(_git.Mine, "local.json")));
        Assert.Equal(1, repo.Status!.Ahead);
    }

    /// <summary>The fast-forward a click on Pull makes with the user's <c>pull.rebase</c>: unrelated local changes stay (review 0.4.0, A1).</summary>
    [Fact]
    public async Task Pull_fast_forwards_past_unrelated_local_changes_whatever_pull_rebase_says()
    {
        var repo = await AddMineAsync(autoPull: false);
        GitSandbox.Git(_git.Mine, "config", "pull.rebase", "true");
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");
        File.WriteAllText(Path.Combine(_git.Mine, "a.txt"), "my unsaved work");

        Assert.True(await _board.PullAsync(repo, Ct), repo.Error);

        Assert.True(File.Exists(Path.Combine(_git.Mine, "b.txt")));
        Assert.Equal("my unsaved work", File.ReadAllText(Path.Combine(_git.Mine, "a.txt")));
    }

    [Fact]
    public async Task A_repository_is_due_again_only_after_the_interval()
    {
        var repo = await AddMineAsync(autoPull: false);
        await _board.SetAutoFetchAsync(repo, true, Ct);
        await _board.AutoSyncDueAsync(Ct);
        var first = repo.LastAutoSync;

        _time.Advance(TimeSpan.FromMinutes(_board.AutoSyncMinutes) - TimeSpan.FromSeconds(1));
        await _board.AutoSyncDueAsync(Ct);
        Assert.Equal(first, repo.LastAutoSync);

        _time.Advance(TimeSpan.FromSeconds(1));
        await _board.AutoSyncDueAsync(Ct);
        Assert.Equal(_time.GetUtcNow(), repo.LastAutoSync);
    }

    /// <summary>Review WP-02: real fetches take seconds; a run that outlasts the gathering time is still one notification.</summary>
    [Fact]
    public async Task One_auto_sync_run_is_one_notification_however_long_its_fetches_take()
    {
        var mine = await AddMineAsync(autoPull: true);
        var second = Path.Combine(_git.Root, "second");
        GitSandbox.Git(_git.Root, "clone", "-q", _git.Remote, second);
        await _board.AddAsync([second], Ct);
        await _board.SetAutoPullAsync(_board.Repos.Single(r => r != mine), true, Ct);
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");
        using var notifier = new SyncNotifier(_board, _time);
        var shown = new List<SyncNotification>();
        notifier.Show += shown.Add;
        _board.Activity.Added += _ => _time.Advance(SyncNotifier.Gather + TimeSpan.FromSeconds(1)); // each pull "takes" 3 s

        await _board.AutoSyncDueAsync(Ct);

        var notification = Assert.Single(shown);
        Assert.Contains("2", notification.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_paused_auto_sync_syncs_nothing_until_resumed()
    {
        var repo = await AddMineAsync(autoPull: true);
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");

        _board.SetAutoSyncPaused(true);
        await _board.AutoSyncDueAsync(Ct);
        Assert.Null(repo.LastAutoSync);
        Assert.False(File.Exists(Path.Combine(_git.Mine, "b.txt")));

        _board.SetAutoSyncPaused(false);
        await _board.AutoSyncDueAsync(Ct);
        Assert.True(File.Exists(Path.Combine(_git.Mine, "b.txt")));
    }

    /// <summary>
    /// Review 1.3.0, A5 (reproduced): a click on Pull ran without PullCheck – under a stopped revert git fast-forwarded and
    /// the revert's abort then named the pulled commits as going; detached and with a deleted upstream it said "no
    /// upstream". The same check as auto-pull, with the reason.
    /// </summary>
    [Theory]
    [InlineData("revert")]
    [InlineData("detached")]
    [InlineData("gone")]
    public async Task Pull_by_click_is_checked_like_auto_pull(string state)
    {
        var repo = await AddMineAsync(autoPull: false);
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");
        string expected;
        switch (state)
        {
            case "revert":
                File.WriteAllText(Path.Combine(_git.Mine, ".git", "REVERT_HEAD"), GitSandbox.Git(_git.Mine, "rev-parse", "HEAD"));
                expected = TextFormat.Format(SyncText.Blocker_Operation, OperationText.Name(GitOperation.Revert));
                break;
            case "detached":
                GitSandbox.Git(_git.Mine, "switch", "--detach");
                expected = SyncText.Blocker_Detached;
                break;
            default:
                GitSandbox.Git(_git.Mine, "switch", "-c", "feat");
                GitSandbox.Git(_git.Mine, "push", "-u", "origin", "feat");
                GitSandbox.Git(_git.Theirs, "push", "origin", "--delete", "feat");
                expected = TextFormat.Format(SyncText.Update_UpstreamGone, "origin/feat");
                break;
        }

        await _board.RefreshAsync(repo, Ct);

        Assert.False(await _board.PullAsync(repo, Ct));
        Assert.Contains(expected, repo.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_git.Mine, "b.txt")));
    }

    /// <summary>
    /// Code review R3 (reproduced): with :(literal,icase) in front of each path the batches were measured on the bare paths,
    /// and an upstream with 2500 short files passed the command line's limit – the check failed, the pull was refused.
    /// </summary>
    [Fact]
    public async Task An_upstream_with_thousands_of_files_is_checked_and_pulled()
    {
        var repo = await AddMineAsync(autoPull: false);
        Directory.CreateDirectory(Path.Combine(_git.Theirs, "i"));
        for (var n = 0; n < 2500; n++)
        {
            File.WriteAllText(Path.Combine(_git.Theirs, "i", $"{n:0000}.svg"), "<svg/>");
        }

        GitSandbox.Git(_git.Theirs, "add", "-A");
        GitSandbox.Git(_git.Theirs, "commit", "-q", "-m", "icons");
        GitSandbox.Git(_git.Theirs, "push");

        Assert.True(await _board.PullAsync(repo, Ct), repo.Error);
        Assert.True(File.Exists(Path.Combine(_git.Mine, "i", "2499.svg")));
    }

    /// <summary>
    /// Review 1.3.0, A5: a click that waited for the gate while an auto-pull brought the commits counted them a second time
    /// – HEAD was read before the wait. Read inside the gate, the click brings nothing new.
    /// </summary>
    [Fact]
    public async Task A_pull_that_waited_for_the_gate_counts_only_what_it_brought()
    {
        var repo = await AddMineAsync(autoPull: false);
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");
        await _board.RefreshAsync(repo, Ct);

        await repo.Gate.WaitAsync(Ct);
        var pull = _board.PullAsync(repo, Ct);
        GitSandbox.Git(_git.Mine, "pull", "--ff-only"); // what the auto-pull holding the gate did
        repo.Gate.Release();

        Assert.True(await pull);
        Assert.DoesNotContain(_board.Activity.Entries, e => e.Kind == ActivityKind.Pulled);
    }

    /// <summary>
    /// Review 1.3.0, A6 (reproduced): with fetch --all a second remote that does not answer failed every auto-fetch, and
    /// the fast-forward never ran. The upstream's remote comes first; the other's failure is said once.
    /// </summary>
    [Fact]
    public async Task A_second_remote_that_does_not_answer_does_not_stop_auto_pull()
    {
        var repo = await AddMineAsync(autoPull: true);
        GitSandbox.Git(_git.Mine, "remote", "add", "dead", Path.Combine(_git.Root, "gone.git"));
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");

        await _board.AutoSyncAsync(repo, Ct);
        await _board.AutoSyncAsync(repo, Ct);

        Assert.True(File.Exists(Path.Combine(_git.Mine, "b.txt")));
        Assert.Single(_board.Activity.Entries, e => e.Kind == ActivityKind.Error);
    }

    /// <summary>
    /// Code review R3, both passes: after the upstream's remote, auto-pull fetches the other remotes – not the upstream's a
    /// second time (fetch --all did), and not one the user took out of fetch --all with skipFetchAll (--multiple with its
    /// name fetched it, a remote behind a VPN failed every tick; reproduced).
    /// </summary>
    [Fact]
    public async Task Auto_pull_fetches_each_remote_once_and_none_the_user_left_out()
    {
        var runner = new StopAt("none");
        var board = new BoardService(new GitClient(runner), new ConfigStore(Path.Combine(_git.Root, "remotes.json"), _time), _time);
        await board.AddAsync([_git.Mine], Ct);
        var repo = Assert.Single(board.Repos);
        await board.SetAutoPullAsync(repo, true, Ct);
        GitSandbox.Git(_git.Mine, "remote", "add", "mirror", _git.Remote);
        GitSandbox.Git(_git.Mine, "remote", "add", "vpn", Path.Combine(_git.Root, "behind-a-vpn.git"));
        GitSandbox.Git(_git.Mine, "config", "remote.vpn.skipFetchAll", "true");
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");

        await board.AutoSyncAsync(repo, Ct);

        var fetches = runner.Calls.Where(c => c.StartsWith("fetch", StringComparison.Ordinal)).ToList();
        Assert.Single(fetches, f => f.Contains("origin", StringComparison.Ordinal));
        Assert.Single(fetches, f => f.Contains("mirror", StringComparison.Ordinal));
        Assert.DoesNotContain(fetches, f => f.Contains("vpn", StringComparison.Ordinal) || f.Contains("--all", StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(_git.Mine, "b.txt")));
        Assert.DoesNotContain(board.Activity.Entries, e => e.Kind == ActivityKind.Error);
    }

    /// <summary>
    /// Review 1.3.0, A14: between the fetch and the fast-forward no operation shows, so the exit did not wait – and the
    /// fast-forward could start while RepoBoard ended. An exit that began meanwhile starts none.
    /// </summary>
    [Fact]
    public async Task An_exit_during_the_fetch_starts_no_fast_forward()
    {
        var runner = new StopAt("fetch");
        var board = new BoardService(new GitClient(runner), new ConfigStore(Path.Combine(_git.Root, "stop.json"), _time), _time);
        await board.AddAsync([_git.Mine], Ct);
        var repo = Assert.Single(board.Repos);
        await board.SetAutoPullAsync(repo, true, Ct);
        GitSandbox.Commit(_git.Theirs, "b.txt", "two");
        GitSandbox.Git(_git.Theirs, "push");
        runner.On = board.BeginClosing;

        await board.AutoSyncAsync(repo, Ct);

        Assert.False(File.Exists(Path.Combine(_git.Mine, "b.txt")));
        Assert.DoesNotContain(runner.Commands, c => c == "merge");
    }
    private async Task<RepoState> AddMineAsync(bool autoPull)
    {
        await _board.AddAsync([_git.Mine], Ct);
        var repo = Assert.Single(_board.Repos);
        if (autoPull)
        {
            await _board.SetAutoPullAsync(repo, true, Ct);
        }

        return repo;
    }

    public void Dispose() => _git.Dispose();
}
