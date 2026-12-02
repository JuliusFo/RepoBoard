using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.IO;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Sync;

namespace RepoBoard.Core.Tests.Sync;

/// <summary>
/// How many repositories auto-sync and "Fetch all" work on at once, with a git that only counts (review 0.4.0, A3): a
/// repository waiting for the network held its gate meanwhile – spinner, commit locked, no status –, minutes offline.
/// </summary>
public sealed class AutoSyncQueueTests : IDisposable
{
    private readonly TestFolder _folder = new();
    private readonly FlakyTime _time = new();
    private readonly ErrorLog _log = new();

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Auto_sync_holds_no_more_gates_than_it_fetches_and_leaves_a_slot_for_clicks()
    {
        var (board, git) = await BoardAsync(repos: 7);

        await board.AutoSyncDueAsync(Ct);

        Assert.Equal(7, git.Fetches);
        Assert.Equal(BoardService.MaxParallelNetwork - 1, git.MostAtOnce);
        Assert.True(git.MostBusy <= BoardService.MaxParallelNetwork - 1, $"{git.MostBusy} repositories were busy at once");
    }

    /// <summary>
    /// Review 0.5.0, A9 (reproduced): a run offline takes minutes, and the repositories still waiting in it were fetched and
    /// fast-forwarded after the user paused auto-sync, switched it off for them or removed them from the board.
    /// </summary>
    [Theory]
    [InlineData("pause")]
    [InlineData("off")]
    [InlineData("remove")]
    public async Task What_the_user_stops_during_a_run_is_left_alone(string stop)
    {
        var (board, git) = await BoardAsync(repos: 5);
        git.FetchTime = TimeSpan.FromSeconds(1);
        var run = board.AutoSyncDueAsync(Ct);
        await Wait.UntilAsync(() => git.Fetches == BoardService.MaxParallelNetwork - 1, "the first fetches");

        foreach (var repo in board.Repos.Skip(3).ToList())
        {
            switch (stop)
            {
                case "pause":
                    board.SetAutoSyncPaused(true);
                    break;
                case "off":
                    await board.SetAutoFetchAsync(repo, false, Ct);
                    break;
                default:
                    await board.RemoveAsync(repo, Ct);
                    break;
            }
        }

        await run;

        Assert.Equal(BoardService.MaxParallelNetwork - 1, git.Fetches);
    }

    /// <summary>
    /// Review 0.5.0, A5: at exit auto-sync starts nothing more, and the host waits for what runs – at most its limit – instead
    /// of ending git midway.
    /// </summary>
    [Fact]
    public async Task At_exit_auto_sync_starts_nothing_more_and_the_host_can_wait_for_what_runs()
    {
        var (board, git) = await BoardAsync(repos: 5);
        git.FetchTime = TimeSpan.FromSeconds(1);
        var run = board.AutoSyncDueAsync(Ct);
        await Wait.UntilAsync(() => git.Fetches == BoardService.MaxParallelNetwork - 1, "the first fetches");

        board.BeginClosing();

        Assert.NotNull(board.Working);
        Assert.False(await board.WaitUntilIdleAsync(TimeSpan.Zero, Ct));
        Assert.True(await board.WaitUntilIdleAsync(TimeSpan.FromSeconds(30), Ct));
        await run;
        await board.AutoSyncDueAsync(Ct);
        Assert.Equal(BoardService.MaxParallelNetwork - 1, git.Fetches);
    }

    /// <summary>
    /// Review 1.3.0, A4: after the exit began, "Fetch all" from the tray went on with every repository still in line, and a
    /// click started a new operation – cut off after the wait. Nothing new starts, what runs ends.
    /// </summary>
    [Fact]
    public async Task After_the_exit_begins_no_click_and_no_repository_in_line_starts()
    {
        var (board, git) = await BoardAsync(repos: 6);
        git.FetchTime = TimeSpan.FromSeconds(1);
        var all = board.FetchAllAsync(Ct);
        await Wait.UntilAsync(() => git.Fetches == BoardService.MaxParallelNetwork, "the first fetches");

        board.BeginClosing();
        await all;
        var click = await board.PullAsync(board.Repos[0], Ct);

        Assert.False(click);
        Assert.Equal(BoardService.MaxParallelNetwork, git.Fetches);
    }

    /// <summary>
    /// Review 1.3.0, A15: a repository taken off the board while its fetch ran was no longer waited for at exit, and added
    /// again it had a gate of its own beside the running fetch. It leaves the board when its operation is done.
    /// </summary>
    [Fact]
    public async Task A_repository_leaves_the_board_after_its_running_operation()
    {
        var (board, git) = await BoardAsync(repos: 1);
        var repo = board.Repos[0];
        git.FetchTime = TimeSpan.FromSeconds(1);
        var fetch = board.FetchAsync(repo, Ct);
        await Wait.UntilAsync(() => repo.Busy is not null, "the fetch");

        var remove = board.RemoveAsync(repo, Ct);

        Assert.Same(repo, board.Working);
        await Task.WhenAll(fetch, remove);
        Assert.DoesNotContain(repo, board.Repos);
    }

    /// <summary>
    /// Review 1.3.0, A7 (reproduced): curl names the milliseconds it waited, so every tick offline was a new failure – an
    /// entry and a notification each time. Compared without its numbers, it is said once.
    /// </summary>
    [Fact]
    public async Task A_failure_that_differs_only_in_its_numbers_is_said_once()
    {
        var (board, git) = await BoardAsync(repos: 1);
        var waited = 2077;
        git.FetchFails = () => $"fatal: unable to access 'https://example.invalid/r.git/': Failed to connect to example.invalid port 443 after {waited++} ms";

        await board.AutoSyncAsync(board.Repos[0], Ct);
        await board.AutoSyncAsync(board.Repos[0], Ct);

        Assert.Single(board.Activity.Entries, e => e.Kind == ActivityKind.Error);
        Assert.Contains("2078 ms", board.Repos[0].Error, StringComparison.Ordinal); // the row shows git's own message
    }
    /// <summary>"Fetch all" and a group's "Fetch" (review 1.3.0, C5: the group's copy of the filter had no test).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fetch_all_skips_missing_repositories_and_waits_in_line_without_a_gate(bool group)
    {
        var (board, git) = await BoardAsync(repos: 6);
        var missing = board.Repos[0];
        SafeDelete.DirectoryBelow(_folder.Path, missing.Path);
        await board.RefreshAsync(missing, Ct);

        await (group ? board.FetchManyAsync(board.Repos, Ct) : board.FetchAllAsync(Ct));

        Assert.Equal(5, git.Fetches);
        Assert.True(git.MostBusy <= BoardService.MaxParallelNetwork, $"{git.MostBusy} repositories were busy at once");
    }

    /// <summary>Review 0.4.0, A15 (reproduced): a fetch of the repository beside a pull in its worktree – "cannot lock ref".</summary>
    [Fact]
    public async Task A_repository_and_its_worktrees_reach_the_network_one_after_the_other()
    {
        var (board, git) = await BoardAsync(repos: 1);
        var repo = board.Repos[0];
        var worktreePath = _folder.Combine("worktree");
        Directory.CreateDirectory(worktreePath);
        File.WriteAllText(Path.Combine(worktreePath, ".git"), "gitdir: elsewhere");
        git.Worktrees = $"worktree {repo.Path}\0HEAD {new string('a', 40)}\0branch refs/heads/main\0\0"
            + $"worktree {worktreePath}\0HEAD {new string('b', 40)}\0branch refs/heads/side\0\0";
        await board.RefreshAsync(repo, Ct);
        var worktree = Assert.Single(repo.Worktrees);

        await Task.WhenAll(board.FetchAsync(repo, Ct), board.PullAsync(worktree, Ct), board.FetchAsync(worktree, Ct));

        Assert.Equal(3, git.Fetches);
        Assert.Equal(1, git.MostAtOnce);
    }

    /// <summary>
    /// Review 0.5.0, A15 (reproduced): auto-sync waited for the network of its family with its gate held – a push of a
    /// worktree waiting for a sign-in kept the repository "Auto-fetch" for minutes, commit locked, no status. It leaves it to
    /// the next tick instead.
    /// </summary>
    [Fact]
    public async Task Auto_sync_leaves_a_repository_whose_family_is_on_the_network_to_the_next_tick()
    {
        var (board, git) = await BoardAsync(repos: 1);
        var repo = board.Repos[0];
        var worktreePath = _folder.Combine("worktree");
        Directory.CreateDirectory(worktreePath);
        File.WriteAllText(Path.Combine(worktreePath, ".git"), "gitdir: elsewhere");
        git.Worktrees = $"worktree {repo.Path}\0HEAD {new string('a', 40)}\0branch refs/heads/main\0\0"
            + $"worktree {worktreePath}\0HEAD {new string('b', 40)}\0branch refs/heads/side\0\0";
        await board.RefreshAsync(repo, Ct);
        git.FetchTime = TimeSpan.FromSeconds(5);
        var click = board.FetchAsync(Assert.Single(repo.Worktrees), Ct); // the worktree's click holds the family's network
        await Wait.UntilAsync(() => git.Fetches == 1, "the click's fetch");
        var reads = git.StatusReads;

        await board.AutoSyncAsync(repo, Ct);

        Assert.False(click.IsCompleted); // auto-sync did not wait for it
        Assert.Equal(1, git.Fetches);
        Assert.Null(repo.LastAutoSync); // due again on the next tick
        Assert.Equal(reads, git.StatusReads); // nor read the worktrees without a fetch (review 1.3.0, A16)
        await click;
    }

    /// <summary>
    /// A click cancelled while it waits for a network slot holds its family already: without the release in that path every
    /// network operation of the repository and its worktrees hung for good (review 0.5.0, C6 – the path had no test).
    /// </summary>
    [Fact]
    public async Task A_click_cancelled_while_it_waits_for_the_network_leaves_its_family_free()
    {
        var (board, git) = await BoardAsync(repos: BoardService.MaxParallelNetwork + 1);
        git.FetchTime = TimeSpan.FromSeconds(1);
        var busy = board.Repos.Skip(1).Select(r => board.FetchAsync(r, Ct)).ToList(); // every slot taken
        await Wait.UntilAsync(() => git.Fetches == BoardService.MaxParallelNetwork, "the slots taken");
        using var cancel = new CancellationTokenSource();
        var waiting = board.FetchAsync(board.Repos[0], cancel.Token);
        await Wait.UntilAsync(() => board.Repos[0].Busy is not null, "the click waiting for a slot");

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        await Task.WhenAll(busy);

        Assert.True(await board.FetchAsync(board.Repos[0], Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct));
    }

    /// <summary>
    /// Review 0.5.0, A17: after a fetch every worktree's status was read at once – 25 Claude worktrees, 25 git processes per
    /// fetch. No more than the tick reads at once.
    /// </summary>
    [Fact]
    public async Task The_worktrees_status_is_read_no_more_at_once_than_the_tick_reads()
    {
        var (board, git) = await BoardAsync(repos: 1);
        var repo = board.Repos[0];
        var list = $"worktree {repo.Path}\0HEAD {new string('a', 40)}\0branch refs/heads/main\0\0";
        for (var i = 0; i < 20; i++)
        {
            var path = _folder.Combine($"wt{i}");
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, ".git"), "gitdir: elsewhere");
            list += $"worktree {path}\0HEAD {new string('b', 40)}\0branch refs/heads/w{i}\0\0";
        }

        git.Worktrees = list;
        await board.RefreshAsync(repo, Ct);
        Assert.Equal(20, repo.Worktrees.Count);
        git.StatusTime = TimeSpan.FromMilliseconds(50);

        await board.FetchAsync(repo, Ct);

        Assert.InRange(git.MostStatusAtOnce, 2, BoardService.MaxParallelReads);
    }

    /// <summary>
    /// Review 0.4.0, A9 (decision of the user): a worktree entry on another host's share comes from a file in the repository –
    /// reading its status every tick would send a sign-in there. Only for a repository on a share itself.
    /// </summary>
    [Fact]
    public async Task A_worktree_on_a_share_is_left_out_for_a_repository_that_is_not_on_one()
    {
        var (board, git) = await BoardAsync(repos: 1);
        var repo = board.Repos[0];
        git.Worktrees = $"worktree {repo.Path}\0HEAD {new string('a', 40)}\0branch refs/heads/main\0\0"
            + $"worktree \\\\host\\share\\wt\0HEAD {new string('b', 40)}\0branch refs/heads/side\0\0";

        await board.RefreshAsync(repo, Ct);

        Assert.Empty(repo.Worktrees);
    }

    /// <summary>
    /// Second review pass R1: a failure in one repository cancelled the loop's token, and that killed git in all the others –
    /// a fast-forward mid-checkout. Each runs to its end; the failure stays in its row.
    /// </summary>
    [Fact]
    public async Task A_failure_in_one_repository_never_stops_the_others()
    {
        var (board, git) = await BoardAsync(repos: 2);
        git.FailGitDirIn = board.Repos[0].Path;

        await board.AutoSyncDueAsync(Ct);

        Assert.Equal(2, git.FetchesDone);
        Assert.NotNull(board.Repos[0].Error);
        Assert.Null(board.Repos[1].Error);
        Assert.IsType<InvalidOperationException>(Assert.Single(_log.Errors)); // with its stack trace (code review R1)
    }

    /// <summary>
    /// Second review pass R1: the tick waited for the auto-sync – offline for minutes, and no status of a repository without a
    /// watcher was read meanwhile.
    /// </summary>
    [Fact]
    public async Task The_status_is_read_while_an_auto_sync_still_runs()
    {
        var (board, git) = await BoardAsync(repos: 2);
        await board.SetAutoFetchAsync(board.Repos[1], false, Ct); // only read by the tick
        git.FetchTime = TimeSpan.FromSeconds(30);
        var service = new AutoSyncService(board, _time, NullLogger<AutoSyncService>.Instance);

        await service.StartAsync(Ct);
        await Wait.UntilAsync(() => git.Fetches == 1, "the auto-sync's fetch");
        var reads = git.StatusReads;
        _time.Advance(AutoSyncService.Tick);
        await Wait.UntilAsync(() => git.StatusReads > reads, "a status read during the fetch");

        Assert.Equal(0, git.FetchesDone);
        await service.StopAsync(Ct);
    }

    /// <summary>A tick that throws is logged and the next one runs; stopping ends the loop quietly (ADR 0003, review 0.4.0, C1).</summary>
    [Fact]
    public async Task The_tick_goes_on_after_one_that_threw_and_stops_quietly()
    {
        var (board, git) = await BoardAsync(repos: 1);
        git.FailGitDir = true; // the status after the fetch throws
        var service = new AutoSyncService(board, _time, NullLogger<AutoSyncService>.Instance);

        await service.StartAsync(Ct);
        await Wait.UntilAsync(() => git.Fetches == 1, "the first tick");
        _time.Advance(TimeSpan.FromMinutes(board.AutoSyncMinutes));
        // The tick does not wait for a run: one still finishing is left alone, the next tick starts the new one.
        await Wait.UntilAsync(() =>
        {
            _time.Advance(AutoSyncService.Tick);
            return git.Fetches == 2;
        }, "a run after one that threw");
        await service.StopAsync(Ct);

        Assert.True(service.ExecuteTask!.IsCompletedSuccessfully);
    }

    /// <summary>
    /// Review 0.5.0, C2: the test above throws inside one repository, where the board catches – neither catch of the service
    /// ran, and without one the loop ends for good. Here the clock throws once: in the status tick (it reads how old a status
    /// is) and in the run (it reads which repositories are due). Logged, and the next tick syncs.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_tick_or_a_run_that_throws_is_logged_and_the_next_one_syncs(bool inTheTick)
    {
        var (board, git) = await BoardAsync(repos: 1);
        await board.RefreshAsync(board.Repos[0], Ct); // a status read, so the tick asks how old it is
        var log = new ErrorLog<AutoSyncService>();
        var service = new AutoSyncService(board, _time, log);
        _time.ThrowOnce = inTheTick ? nameof(TimeProvider.GetTimestamp) : nameof(TimeProvider.GetUtcNow);

        await service.StartAsync(Ct);
        await Wait.UntilAsync(() => log.Errors.Count == 1, "the failure logged");
        await Wait.UntilAsync(() =>
        {
            _time.Advance(AutoSyncService.Tick);
            return git.Fetches == 1;
        }, "a sync on a later tick");
        await service.StopAsync(Ct);

        Assert.True(service.ExecuteTask!.IsCompletedSuccessfully);
        Assert.IsType<InvalidOperationException>(Assert.Single(log.Errors));
        Assert.Equal(inTheTick ? "Auto-sync tick failed" : "Auto-sync run failed", Assert.Single(log.Messages)); // each catch, not one twice
    }

    /// <summary>A clock that throws once, on the next call of the named method (for the catches of the service).</summary>
    private sealed class FlakyTime : FakeTimeProvider
    {
        public string? ThrowOnce { get; set; }

        public override DateTimeOffset GetUtcNow() => Take(nameof(GetUtcNow)) ? throw new InvalidOperationException("clock") : base.GetUtcNow();

        // Not base.GetTimestamp(): FakeTimeProvider computes it with the virtual GetUtcNow, so a throw meant for the run came in
        // the tick, and the catch of the run was never reached (review 1.3.0, C1).
        public override long GetTimestamp() => Take(nameof(GetTimestamp)) ? throw new InvalidOperationException("clock") : base.GetUtcNow().UtcTicks;

        private bool Take(string method)
        {
            if (ThrowOnce != method)
            {
                return false;
            }

            ThrowOnce = null;
            return true;
        }
    }

    private sealed class ErrorLog<T> : ILogger<T>
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Exception> _errors = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _messages = new();

        public IReadOnlyList<Exception> Errors => [.. _errors];

        /// <summary>The messages of the errors – which catch logged it.</summary>
        public IReadOnlyList<string> Messages => [.. _messages];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error && exception is not null)
            {
                _errors.Enqueue(exception);
                _messages.Enqueue(formatter(state, exception));
            }
        }
    }

    private async Task<(BoardService Board, CountingGit Git)> BoardAsync(int repos)
    {
        var entries = Enumerable.Range(0, repos).Select(i =>
        {
            var path = _folder.Combine($"repo{i}");
            Directory.CreateDirectory(Path.Combine(path, ".git"));
            return new RepoEntry(path, AutoFetch: true);
        }).ToList();
        var store = new ConfigStore(_folder.Combine("config.json"), _time);
        await store.SaveAsync(new BoardConfig { Repos = entries }, Ct);
        var git = new CountingGit();
        var board = new BoardService(new GitClient(git), store, _time, _log);
        git.Board = board;
        await board.LoadAsync(Ct);
        return (board, git);
    }

    /// <summary>The exceptions the board logs as errors.</summary>
    private sealed class ErrorLog : ILogger<BoardService>
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Exception> _errors = new();

        public IReadOnlyList<Exception> Errors => [.. _errors];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error && exception is not null)
            {
                _errors.Enqueue(exception);
            }
        }
    }

    /// <summary>Answers every call at once, except a fetch or pull, which takes a moment and is counted.</summary>
    private sealed class CountingGit : GitRunner
    {
        private readonly Lock _lock = new();
        private int _running;

        public BoardService Board { get; set; } = null!;

        /// <summary>What <c>git worktree list --porcelain -z</c> answers.</summary>
        public string Worktrees { get; set; } = "";

        /// <summary><c>rev-parse</c> throws – a surprise inside the board.</summary>
        public bool FailGitDir { get; set; }

        /// <summary>The same, only in this repository.</summary>
        public string? FailGitDirIn { get; set; }

        /// <summary>Fetches that ran to their end (not cancelled).</summary>
        public int FetchesDone { get; private set; }

        /// <summary>How long a fetch takes.</summary>
        public TimeSpan FetchTime { get; set; } = TimeSpan.FromMilliseconds(300);

        /// <summary>A fetch fails with this message (asked each time).</summary>
        public Func<string>? FetchFails { get; set; }

        public int StatusReads { get; private set; }

        /// <summary>How long a status read takes – zero unless a test measures how many run at once.</summary>
        public TimeSpan StatusTime { get; set; } = TimeSpan.Zero;

        public int MostStatusAtOnce { get; private set; }

        private int _statusRunning;
        public int Fetches { get; private set; }
        public int MostAtOnce { get; private set; }
        public int MostBusy { get; private set; }

        public override async Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args, GitCallMode mode,
            TimeSpan timeout, string? input, CancellationToken cancellationToken)
        {
            if (args[0] == "rev-parse")
            {
                return FailGitDir || (FailGitDirIn is { } broken && Paths.Same(broken, workingDirectory))
                    ? throw new InvalidOperationException("git broke")
                    : new GitResult(0, Path.Combine(workingDirectory, ".git"), "");
            }

            if (args[0] == "worktree")
            {
                return new GitResult(0, Worktrees, "");
            }

            // Pull asks for the upstream's remote first (code review R2).
            if (args[0] == "symbolic-ref")
            {
                return new GitResult(0, "refs/heads/main\n", "");
            }

            if (args[0] == "config")
            {
                return new GitResult(0, "origin\n", "");
            }

            if (args[0] == "status")
            {
                lock (_lock)
                {
                    StatusReads++;
                    MostStatusAtOnce = Math.Max(MostStatusAtOnce, ++_statusRunning);
                }

                try
                {
                    await Task.Delay(StatusTime, cancellationToken);
                }
                finally
                {
                    lock (_lock)
                    {
                        _statusRunning--;
                    }
                }
            }

            if (args[0] is not ("fetch" or "pull"))
            {
                return new GitResult(0, "", "");
            }

            lock (_lock)
            {
                Fetches++;
                MostAtOnce = Math.Max(MostAtOnce, ++_running);
                MostBusy = Math.Max(MostBusy, Board.Repos.Count(r => r.Busy is not null));
            }

            // The failing repository is done first, so its failure comes while the others still fetch.
            var failing = FailGitDirIn is { } path && Paths.Same(path, workingDirectory);
            try
            {
                await Task.Delay(failing ? TimeSpan.FromMilliseconds(10) : FetchTime, cancellationToken);
            }
            finally
            {
                lock (_lock)
                {
                    _running--;
                }
            }

            lock (_lock)
            {
                FetchesDone++;
            }

            return FetchFails is { } fails ? new GitResult(128, "", fails()) : new GitResult(0, "", "");
        }
    }

    public void Dispose() => _folder.Dispose();
}
