using System.Collections.Immutable;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.Core.Sync;
using RepoBoard.Core.IO;
using Microsoft.Extensions.Logging;

namespace RepoBoard.Core.Board;

/// <summary>
/// The board: the repositories, their state and every git operation on them. One operation per repository at a time (its
/// gate), at most <see cref="MaxParallelNetwork"/> network operations at once. <see cref="Changed"/> fires from any
/// thread; the UI marshals itself.
/// </summary>
/// <param name="logger">Where a surprise in one repository of a run over many goes, with its stack trace (code review R1).</param>
/// <param name="recycleBin">Where discarded new files go (WP-06, ADR 0016); without one they stay and the board says why.</param>
public sealed partial class BoardService(GitClient git, ConfigStore store, TimeProvider time, ILogger<BoardService>? logger = null,
    IRecycleBin? recycleBin = null)
{
    public const int MaxParallelNetwork = 4;

    /// <summary>Status reads at once – the board's and the file watcher's (review 0.4.0, B6).</summary>
    public const int MaxParallelReads = 8;
    /// <summary>The commits an opened row shows at first; "Load more" adds <see cref="LogStep"/> up to <see cref="MaxLogLength"/>.</summary>
    public const int LogLength = 15;

    public const int LogStep = 50;
    public const int MaxLogLength = 1000;

    private readonly SemaphoreSlim _network = new(MaxParallelNetwork);
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly Lock _settingsLock = new();
    /// <summary>
    /// The repositories in the user's order – within a group, the order the board shows (decision of the user, 2026-12-01).
    /// Never sorted: the order of <c>repos</c> in the configuration is that order. Files saved before it were saved in the
    /// order of the names, so they read as before.
    /// </summary>
    private ImmutableList<RepoState> _repos = [];
    private ImmutableList<RepoGroup> _groups = [];
    private int _autoSyncMinutes = BoardConfig.DefaultAutoSyncMinutes;
    private AppSettings _settings = new();
    private volatile bool _autoSyncPaused;
    private volatile bool _closing;
    private int _autoSyncRuns;
    private bool _canSave = true;

    public event Action? Changed;

    /// <summary>After each run of <see cref="AutoSyncDueAsync"/> that synced something, on the thread that ran it.</summary>
    public event Action? AutoSyncRunEnded;

    public ActivityLog Activity { get; } = new();
    public IReadOnlyList<RepoState> Repos => _repos;
    public int AutoSyncMinutes => _autoSyncMinutes;
    public AppSettings Settings => _settings;

    /// <summary>Auto-sync skips its runs (tray menu); the status is still read. For this run only (decision of the user).</summary>
    public bool AutoSyncPaused => _autoSyncPaused;

    /// <summary>A run of <see cref="AutoSyncDueAsync"/> is under way: what it logs belongs together (one notification).</summary>
    public bool AutoSyncRunning => Volatile.Read(ref _autoSyncRuns) > 0;

    public async Task LoadAsync(CancellationToken ct)
    {
        var load = await store.LoadAsync(ct);
        _canSave = load.CanSave;
        _autoSyncMinutes = load.Config.AutoSyncMinutes;
        _settings = load.Config.Settings;
        _groups = [.. load.Config.Groups];
        _repos = [.. load.Config.Repos.Select(e => new RepoState(e))];
        if (load.Problem is { } problem)
        {
            Log(AppPaths.AppFolderName, problem, ActivityKind.Error);
        }

        Notify();
    }

    /// <summary>
    /// Names a git older than <see cref="GitClient.MinimumVersion"/> in the activity log: it does some things only in part – it
    /// cannot tell a squash-merged branch (merge-tree --merge-base) – and nothing said why (review 0.5.0, D1, the user's
    /// decision: a hint in the app). The host calls it once the window is up: in <see cref="LoadAsync"/> a git that hangs
    /// delayed the first picture (code review R2).
    /// </summary>
    public async Task CheckGitAsync(CancellationToken ct)
    {
        if (await git.VersionAsync(ct) is { } version && version < GitClient.MinimumVersion)
        {
            Log(AppPaths.AppFolderName, TextFormat.Format(SyncText.Git_TooOld, version.ToString(3), GitClient.MinimumVersion.ToString(2)),
                ActivityKind.Error);
            Notify();
        }
    }

    // ---------- the list ----------

    /// <summary>Adds the repositories the paths are in; returns how many were new.</summary>
    public async Task<int> AddAsync(IEnumerable<string> paths, CancellationToken ct)
    {
        var added = new List<RepoState>();
        foreach (var path in paths)
        {
            var (found, problem) = await git.FindRootAsync(path, ct);
            if (found is not { } root)
            {
                Log(Path.GetFileName(path), problem is null
                    ? TextFormat.Format(SyncText.NotARepository, path)
                    : TextFormat.Format(SyncText.Add_Refused, path, problem), ActivityKind.Error);
                continue;
            }

            // A linked worktree shows under its repository (WP-04): that one goes on the board.
            string? worktree = null;
            if (await MainOfLinkedWorktreeAsync(root, ct) is { } main && !Paths.Same(main, root))
            {
                (worktree, root) = (root, main);
            }

            var repo = new RepoState(new RepoEntry(root));
            var exists = false;
            ImmutableInterlocked.Update(ref _repos, list =>
            {
                exists = list.Any(r => Paths.Same(r.Path, root));
                // At the end: last of the repositories in none (decision of the user, 2026-12-01).
                return exists ? list : list.Add(repo);
            });
            if (!exists)
            {
                added.Add(repo);
                if (worktree is not null)
                {
                    Log(Path.GetFileName(worktree), TextFormat.Format(SyncText.Worktree_AddedMain, worktree, root), ActivityKind.Info);
                }
            }
        }

        if (added.Count > 0)
        {
            await SaveAsync(ct);
            Notify();
            // No more status reads at once than the tick makes: a scan that adds 40 repositories started 80 git processes
            // (review 0.5.0, A17).
            await EachAsync(added, MaxParallelReads, async (r, c) =>
            {
                await RefreshAsync(r, c);
                await RefreshWorktreesAsync(r, c);
                return true;
            }, ct, readOnly: true);
        }

        return added.Count;
    }

    /// <summary>
    /// The repositories below <paramref name="root"/> that are not on the board yet, read without running git in them
    /// (review 0.4.0, A9; review 1.3.0, A8): a repository's configuration and hooks run with every git call RepoBoard makes
    /// there, so the user ticks first.
    /// </summary>
    public Task<IReadOnlyList<ScanCandidate>> ScanAsync(string root, CancellationToken ct) => Task.Run(async () =>
    {
        await using var reader = new ScanReader(git);
        var candidates = await RepoScanner.CandidatesAsync(root, reader, ct);
        return (IReadOnlyList<ScanCandidate>)[.. candidates
            .Where(c => !_repos.Any(r => Paths.Same(r.Path, c.Board)))
            .DistinctBy(c => Paths.Full(c.Board), Paths.Comparer)];
    }, ct);

    /// <summary>Adds the repositories the user ticked from <see cref="ScanAsync"/> and logs how many were new.</summary>
    public async Task<int> AddScannedAsync(string root, IReadOnlyList<ScanCandidate> chosen, CancellationToken ct)
    {
        var added = chosen.Count == 0 ? 0 : await AddAsync(chosen.Select(c => c.Path), ct);
        Log(Path.GetFileName(Path.TrimEndingDirectorySeparator(root)), added == 0 ? SyncText.Scan_NothingNew : TextFormat.Plural(added, SyncText.Scan_AddedOne, SyncText.Scan_AddedOther), ActivityKind.Info);
        Notify();
        return added;
    }

    /// <summary>
    /// Takes a repository off the board (the folder stays); the activity log says so, with its path (review 0.4.0, A10).
    /// After what runs there: an operation of a repository no longer on the board was neither waited for at exit nor
    /// kept apart from the same repository added again with a gate of its own (review 1.3.0, A15).
    /// </summary>
    public async Task RemoveAsync(RepoState repo, CancellationToken ct)
    {
        await repo.Gate.WaitAsync(ct);
        try
        {
            ImmutableInterlocked.Update(ref _repos, list => list.Remove(repo));
        }
        finally
        {
            repo.Gate.Release();
        }

        Log(repo.Name, TextFormat.Format(SyncText.RemovedFromBoard, repo.Path), ActivityKind.Info);
        await SaveAsync(ct);
        Notify();
    }

    /// <summary>Auto-pull without auto-fetch makes no sense: switching one keeps the pair consistent (ADR 0003).</summary>
    public Task SetAutoFetchAsync(RepoState repo, bool on, CancellationToken ct) =>
        UpdateEntryAsync(repo, repo.Entry with { AutoFetch = on, AutoPull = on && repo.Entry.AutoPull }, ct);

    /// <inheritdoc cref="SetAutoFetchAsync"/>
    public Task SetAutoPullAsync(RepoState repo, bool on, CancellationToken ct) =>
        UpdateEntryAsync(repo, repo.Entry with { AutoPull = on, AutoFetch = on || repo.Entry.AutoFetch }, ct);

    public async Task SetAutoSyncMinutesAsync(int minutes, CancellationToken ct)
    {
        _autoSyncMinutes = BoardConfig.Intervals.Contains(minutes) ? minutes : BoardConfig.DefaultAutoSyncMinutes;
        await SaveAsync(ct);
        Notify();
    }

    /// <summary>
    /// From any thread: the update check saves which version it announced from the thread pool while the user may switch a
    /// setting – read and change under one lock, or one of the two is lost (Review WP-10).
    /// </summary>
    public async Task UpdateSettingsAsync(Func<AppSettings, AppSettings> change, CancellationToken ct)
    {
        lock (_settingsLock)
        {
            _settings = change(_settings);
        }

        await SaveAsync(ct);
        Notify();
    }

    /// <summary>
    /// RepoBoard is ending (review 0.5.0, A5): auto-sync starts nothing more, so <see cref="WaitUntilIdleAsync"/> only waits
    /// for what already runs. Not saved, not logged – unlike a pause.
    /// </summary>
    public void BeginClosing() => _closing = true;

    /// <summary>The repository or worktree whose operation runs now, if any (the first one found).</summary>
    public RepoState? Working =>
        _repos.FirstOrDefault(r => r.Busy is not null) ?? _repos.SelectMany(r => r.Worktrees).FirstOrDefault(w => w.Busy is not null);

    /// <summary>
    /// Waits until no operation runs, at most <paramref name="max"/>; true if none runs. On the real clock: the host ends the
    /// app after it – a git ended mid-checkout left a half-updated worktree and index.lock (review 0.5.0, A5).
    /// </summary>
    public async Task<bool> WaitUntilIdleAsync(TimeSpan max, CancellationToken ct)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (Working is not null)
        {
            if (waited.Elapsed >= max)
            {
                return false;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), ct);
        }

        return true;
    }

    public void SetAutoSyncPaused(bool paused)
    {
        if (_autoSyncPaused == paused)
        {
            return;
        }

        _autoSyncPaused = paused;
        Log(AppPaths.AppFolderName, paused ? SyncText.AutoSync_Paused : SyncText.AutoSync_Resumed, ActivityKind.Info);
        Notify();
    }

    private async Task UpdateEntryAsync(RepoState repo, RepoEntry entry, CancellationToken ct)
    {
        SetEntry(repo, entry);
        await SaveAsync(ct);
        Notify();
    }

    private static void SetEntry(RepoState repo, RepoEntry entry)
    {
        var switchedOn = (entry.AutoFetch && !repo.Entry.AutoFetch) || (entry.AutoPull && !repo.Entry.AutoPull);
        repo.Entry = entry;
        if (switchedOn)
        {
            repo.LastAutoSync = null; // due on the next tick, not after a whole interval
            repo.LastAutoError = null; // the same failure days later is news again (review 0.5.0, A16)
        }

        if (!entry.AutoPull)
        {
            repo.AutoPullBlocked = null;
        }
    }

    /// <summary>Not over a file this version could not read (newer, locked): the change holds until the app ends.</summary>
    private async Task SaveAsync(CancellationToken ct)
    {
        if (!_canSave)
        {
            return;
        }

        await _saveGate.WaitAsync(ct);
        try
        {
            await store.SaveAsync(new BoardConfig { Repos = [.. _repos.Select(r => r.Entry)], Groups = _groups, AutoSyncMinutes = _autoSyncMinutes, Settings = _settings }, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log(AppPaths.AppFolderName, TextFormat.Format(CoreText.Config_NotSaved, store.File, ex.Message), ActivityKind.Error);
        }
        finally
        {
            _saveGate.Release();
        }
    }

    // ---------- reading the state ----------

    public async Task SetWantsDetailsAsync(RepoState repo, bool wants, CancellationToken ct)
    {
        repo.WantsDetails = wants;
        if (wants)
        {
            await RefreshAsync(repo, ct);
        }
        else
        {
            repo.Details = null;
            repo.LogLength = LogLength;
            Notify();
        }
    }

    /// <summary>
    /// What the opened row's history shows (WP-09): <paramref name="length"/> commits (clamped to <see cref="MaxLogLength"/>),
    /// of HEAD only or of all branches. Read again right away – or, while an operation runs, when it ends.
    /// </summary>
    public async Task SetLogAsync(RepoState repo, int length, bool all, CancellationToken ct)
    {
        repo.LogLength = Math.Clamp(length, LogLength, MaxLogLength);
        repo.LogAll = all;
        // Waits like a click: a status read under way may have read the history already and would keep the old one, up to
        // two minutes for a quiet watched repository (review 0.4.0, A13).
        await repo.Gate.WaitAsync(ct);
        try
        {
            await RefreshCoreAsync(repo, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            repo.Error = TextFormat.Format(SyncText.OperationFailed, SyncText.Op_Status, ex.Message);
            repo.StatusFailed = true;
        }
        finally
        {
            repo.Gate.Release();
            Notify();
        }
    }

    /// <summary>The repositories first – that reads their lists of worktrees –, then every worktree.</summary>
    public Task RefreshAllAsync(CancellationToken ct) => RefreshManyAsync(_ => true, ct);

    /// <summary>
    /// The status tick (WP-03, ADR 0011): every repository and worktree no file watcher sees, and the watched ones whose
    /// last status is <see cref="WatchedRefresh"/> old – a fallback for an event the watcher missed.
    /// </summary>
    public Task RefreshStaleAsync(CancellationToken ct) => RefreshManyAsync(IsStale, ct);

    /// <summary>The repositories first – that reads their lists of worktrees –, then the worktrees; each only if <paramref name="which"/>.</summary>
    private async Task RefreshManyAsync(Func<RepoState, bool> which, CancellationToken ct)
    {
        await EachAsync(_repos.Where(which), MaxParallelReads, RefreshAsync, ct);
        await EachAsync(_repos.SelectMany(r => r.Worktrees).Where(which), MaxParallelReads, RefreshAsync, ct);
    }

    /// <summary>How often the tick reads a repository a file watcher sees (decision of the user, 2026-11-21).</summary>
    public static readonly TimeSpan WatchedRefresh = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How old a status of a repository no watcher sees must be for the tick to read it again: half a tick, so a status just
    /// read by someone else – at the start the window's activation and the watchers' first reads – is not read a second
    /// time right after (review 0.4.0, A14).
    /// </summary>
    public static readonly TimeSpan UnwatchedRefresh = TimeSpan.FromSeconds(10);

    /// <summary>A repository whose last status failed is read on every tick, as without a watcher.</summary>
    private bool IsStale(RepoState repo) =>
        repo.StatusFailed || repo.StatusReadAt is not { } read || time.GetElapsedTime(read) >= (repo.Watched ? WatchedRefresh : UnwatchedRefresh);

    /// <summary>
    /// After a fetch or pull: the worktrees share the refs, their ahead and behind changed too – at most
    /// <see cref="MaxParallelReads"/> at once: 25 Claude worktrees started 25 git status per fetch (review 0.5.0, A17).
    /// </summary>
    private Task RefreshWorktreesAsync(RepoState repo, CancellationToken ct, RepoState? except = null) =>
        EachAsync(repo.Worktrees.Where(w => w != except), MaxParallelReads, RefreshAsync, ct, readOnly: true);

    /// <summary>
    /// Reads the status again; skipped while an operation runs on the repository (it refreshes when done). False when
    /// skipped – the file watcher tries again (review WP-03).
    /// </summary>
    public async Task<bool> RefreshAsync(RepoState repo, CancellationToken ct)
    {
        if (!await repo.Gate.WaitAsync(0, ct))
        {
            return false;
        }

        try
        {
            await RefreshCoreAsync(repo, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One repository's surprise must not stop the status – and auto-sync – of all the others (review WP-04).
            repo.Error = TextFormat.Format(SyncText.OperationFailed, SyncText.Op_Status, ex.Message);
            repo.StatusFailed = true;
        }
        finally
        {
            repo.Gate.Release();
            Notify();
        }

        return true;
    }

    private async Task RefreshCoreAsync(RepoState repo, CancellationToken ct)
    {
        // Set only once the status is read: a failed read does not hide the change a watcher saw (review WP-03).
        var started = time.GetTimestamp();
        // A folder that lost its .git counts as missing too: git would find the repository around it and show – and
        // auto-sync, commit – that one (review 0.4.0, A6).
        if (!IsRepository(repo.Path))
        {
            repo.StatusReadAt = started;
            repo.StatusFailed = false;
            repo.Missing = true;
            repo.Status = null;
            repo.GitDir = null;
            repo.Worktrees = [];
            return;
        }

        repo.Missing = false;
        repo.GitDir ??= await git.GitDirAsync(repo.Path, ct);
        var (status, result) = await ReadStatusAsync(repo.Path, ct);
        if (status is null)
        {
            repo.Error = TextFormat.Format(SyncText.OperationFailed, SyncText.Op_Status, result.Message);
            repo.StatusFailed = true;
            return;
        }

        // "Ahead" counts against the upstream only: whether a push goes to another remote (a fork) is asked where "ahead"
        // alone would switch the push button off – for the status shown, not for the ones the gates and "Update all" check
        // (code review, push off in a fork; N1, N2).
        if (status is { Branch: { } branch, HasUpstream: true, UpstreamGone: false, Ahead: 0, IsInitial: false })
        {
            status = status with { PushesElsewhere = await PushesElsewhereAsync(repo, branch, ct) };
        }

        repo.Status = status;
        repo.StatusReadAt = started;
        repo.StatusFailed = false;
        if (repo.GitDir is { } dir)
        {
            repo.LastFetch = GitClient.LastFetchIn(dir);
            repo.Unfinished = OperationInfo.Read(dir);
        }

        if (!repo.IsWorktree)
        {
            await ReadWorktreesAsync(repo, ct);
        }

        if (repo.WantsDetails)
        {
            var branches = await git.BranchesAsync(repo.Path, status.Branch, ct);
            var (log, more) = status.IsInitial ? ([], false) : await git.LogAsync(repo.Path, repo.LogLength, repo.LogAll, ct);
            // Unknown (null) keeps amend off as pushed does, with its own reason (review 0.4.0, A38).
            var onRemote = status.IsInitial ? true : await git.IsOnRemoteAsync(repo.Path, "HEAD", ct);
            // The stash is the repository's: every worktree shows the same list (WP-06).
            var stashes = await git.StashesAsync(repo.Path, ct) ?? [];
            repo.Details = new RepoDetails(branches, log, CommitGraph.Build(log), more, onRemote, stashes);
        }
    }

    /// <summary>How long a read of the push target counts without a change of the repository's configuration.</summary>
    private static readonly TimeSpan PushTargetAge = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Whether <paramref name="branch"/> pushes elsewhere (a fork) – asked again only for another branch, a changed
    /// configuration of the repository, or after <see cref="PushTargetAge"/> (the user's own configuration and includes):
    /// asked on every status read, it cost about as much as the status itself (measured: 53 ms beside 63 ms; review
    /// 1.3.0, A19). Only the configuration changes the answer.
    /// </summary>
    private async Task<bool> PushesElsewhereAsync(RepoState repo, string branch, CancellationToken ct)
    {
        var configs = ConfigWrite(repo.MainRepo?.GitDir ?? repo.GitDir, repo.GitDir);
        var now = time.GetUtcNow();
        if (repo.PushTarget is { } known && known.Branch == branch && known.Configs == configs && now - known.At < PushTargetAge)
        {
            return known.PushesElsewhere;
        }

        var value = await git.PushesElsewhereAsync(repo.Path, branch, ct);
        repo.PushTarget = new PushTargetRead(branch, configs, now, value);
        return value;

        // The repository's config and the worktree's config.worktree: the newest write of both.
        static DateTime ConfigWrite(string? common, string? own)
        {
            var latest = DateTime.MinValue;
            foreach (var file in new[] { common is null ? null : Path.Combine(common, "config"), own is null ? null : Path.Combine(own, "config.worktree") })
            {
                if (file is not null && File.Exists(file) && File.GetLastWriteTimeUtc(file) is var written && written > latest)
                {
                    latest = written;
                }
            }

            return latest;
        }
    }

    /// <summary>
    /// The status as the board shows it. A clone of an empty repository has no commit, and git writes no ahead/behind for it –
    /// even once a colleague pushed the first commit. Then it is that far behind, and auto-pull and "Update all" bring it
    /// (review 0.4.0, A18; code review WP-11, M1).
    /// </summary>
    private async Task<(RepoStatus? Status, GitResult Result)> ReadStatusAsync(string path, CancellationToken ct)
    {
        var (status, result) = await git.StatusAsync(path, ct);
        if (status is { IsInitial: true, Upstream: { } upstream } && await git.CountAsync(path, upstream, ct) is > 0 and var behind)
        {
            status = status with { Behind = behind };
        }

        return (status, result);
    }

    /// <summary>
    /// The diff of one changed file for the opened row. Only reads: it does not wait for the repository's gate and leaves
    /// <see cref="RepoState.Error"/> alone – a failure is shown in place of the diff. Runs on the thread pool: the UI calls it
    /// from the renderer's context, where reading and parsing a large diff would stall the window (review WP-05).
    /// </summary>
    public Task<(FileDiff? Diff, string? Error)> DiffAsync(RepoState repo, FileChange change, bool staged, CancellationToken ct) =>
        ReadDiffAsync(() => git.DiffAsync(repo.Path, change, staged, ct), ct);

    /// <summary>A diff read on the thread pool; a failure as the text shown in its place.</summary>
    private static async Task<(FileDiff? Diff, string? Error)> ReadDiffAsync(Func<Task<(FileDiff? Diff, GitResult Result)>> read, CancellationToken ct)
    {
        try
        {
            var (diff, result) = await Task.Run(read, ct);
            return diff is not null ? (diff, null) : (null, TextFormat.Format(SyncText.OperationFailed, SyncText.Op_Diff, result.Message));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, TextFormat.Format(SyncText.OperationFailed, SyncText.Op_Diff, ex.Message));
        }
    }

    /// <summary>
    /// One commit of the history with its files (WP-09) and whether HEAD contains it. Only reads, like <see cref="DiffAsync"/>:
    /// no gate, a failure is shown in place of the details.
    /// </summary>
    public async Task<(CommitDetails? Commit, string? Error)> CommitDetailsAsync(RepoState repo, string id, CancellationToken ct)
    {
        try
        {
            return await Task.Run(async () =>
            {
                var (commit, result) = await git.CommitDetailsAsync(repo.Path, id, ct);
                if (commit is null)
                {
                    return (null, TextFormat.Format(SyncText.OperationFailed, SyncText.Op_Show, result.Message));
                }

                var inHead = repo.Status is { IsInitial: false } && await git.IsAncestorAsync(repo.Path, commit.Id, "HEAD", ct) == true;
                return ((CommitDetails?)(commit with { InHead = inHead }), (string?)null);
            }, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, TextFormat.Format(SyncText.OperationFailed, SyncText.Op_Show, ex.Message));
        }
    }

    /// <summary>
    /// Whether HEAD already has the change of <paramref name="commit"/> (<see cref="GitClient.IsAppliedAsync"/>), for the
    /// cherry-pick button. Read after the details are shown: <c>git cherry</c> computes a patch id for every commit of HEAD
    /// since the fork point, which takes a while for an old branch (review WP-09). Only reads.
    /// </summary>
    public Task<bool> IsAppliedAsync(RepoState repo, CommitDetails commit, CancellationToken ct) =>
        commit.InHead || commit.IsMerge || repo.Status is not { IsInitial: false }
            ? Task.FromResult(false)
            : Task.Run(async () => await git.IsAppliedAsync(repo.Path, commit, ct) == true, ct);

    /// <summary>The diff of one file of a commit (WP-09); only reads, on the thread pool (as <see cref="DiffAsync"/>).</summary>
    public Task<(FileDiff? Diff, string? Error)> CommitDiffAsync(RepoState repo, CommitDetails commit, CommitFile file, CancellationToken ct) =>
        ReadDiffAsync(() => git.CommitDiffAsync(repo.Path, commit, file, ct), ct);

    /// <summary>The whole message of HEAD, to start an amend from (WP-09); null if there is none.</summary>
    public Task<string?> HeadMessageAsync(RepoState repo, CancellationToken ct) =>
        repo.Status is { IsInitial: false } ? Task.Run(() => git.MessageAsync(repo.Path, "HEAD", ct), ct) : Task.FromResult<string?>(null);

    // ---------- plumbing ----------

    private async Task<bool> RunAsync(RepoState repo, string label, bool network, Func<CancellationToken, Task<GitResult>> operation,
        Func<ActivityNote?>? success, CancellationToken ct)
    {
        // RepoBoard ending starts nothing more – a click, "Fetch all" in the tray, a group's fetch: the exit waits only for
        // what runs, and what started meanwhile was cut off after the wait (review 1.3.0, A4). Also after waiting for the
        // gate and the network: the exit may have begun meanwhile.
        if (_closing)
        {
            return false;
        }

        await repo.Gate.WaitAsync(ct);
        bool succeeded;
        try
        {
            succeeded = await RunLockedAsync(repo, label, network,
                c => _closing ? Task.FromResult(GitResult.Failed(SyncText.Update_Closing)) : operation(c), success, auto: false, ct);
        }
        finally
        {
            repo.Gate.Release();
            Notify();
        }

        // The refs are shared: after a fetch, pull or push in a repository or one of its worktrees, all of them changed.
        if (network)
        {
            if (repo.MainRepo is { } main)
            {
                await RefreshAsync(main, ct);
            }

            await RefreshWorktreesAsync(repo.MainRepo ?? repo, ct, except: repo);
        }

        return succeeded;
    }

    private async Task<bool> RunLockedAsync(RepoState repo, string label, bool network, Func<CancellationToken, Task<GitResult>> operation,
        Func<ActivityNote?>? success, bool auto, CancellationToken ct)
    {
        repo.Busy = label;
        Notify();
        GitResult result;
        try
        {
            if (Directory.Exists(repo.Path) && !IsRepository(repo.Path))
            {
                // Without its .git git would find the repository around the folder and work there (review 0.4.0, A6). A
                // folder that is gone altogether is git's to report – removing a worktree whose folder is gone runs in its
                // repository.
                result = GitResult.Failed(TextFormat.Format(SyncText.NotARepository, repo.Path));
            }
            else
            {
                if (network)
                {
                    // Always the family first, then a slot of the network: one order, no two waiting for each other.
                    await repo.FamilyNetwork.WaitAsync(ct);
                    try
                    {
                        await _network.WaitAsync(ct);
                    }
                    catch
                    {
                        repo.FamilyNetwork.Release();
                        throw;
                    }
                }

                try
                {
                    result = await operation(ct);
                }
                finally
                {
                    if (network)
                    {
                        _network.Release();
                        repo.FamilyNetwork.Release();
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            result = GitResult.Failed(ex.Message);
        }

        var error = result.Success ? null : TextFormat.Format(SyncText.OperationFailed, label, result.Message);
        // The same failure on every auto-sync (offline, sign-in needed, a pull local changes keep out) is logged once, not
        // every few minutes – compared with the last one auto-sync logged, which a successful fetch in between does not
        // clear (review 0.4.0, A2).
        // Without its numbers: curl names the milliseconds it waited ("after 2077 ms"), so every tick offline was news – an
        // entry and a notification each time (review 1.3.0, A7, reproduced). The row still shows git's own message.
        var failure = error is null ? null : FailureKey(error);
        var repeated = auto && failure is not null && failure == repo.LastAutoError;
        if (auto && failure is not null)
        {
            repo.LastAutoError = failure;
        }

        repo.Error = error;
        try
        {
            await RefreshCoreAsync(repo, ct);
        }
        finally
        {
            repo.Busy = null;
        }

        var note = error is not null ? new ActivityNote(error, ActivityKind.Error) : success?.Invoke();
        if (note is { } n && !repeated)
        {
            Log(repo.Name, n.Text, n.Kind, auto, repo.Path);
        }

        return result.Success;
    }

    /// <summary>A failure as auto-sync compares it with the last one: its text without the numbers in it.</summary>
    internal static string FailureKey(string error) => Digits().Replace(error, "#");

    [System.Text.RegularExpressions.GeneratedRegex(@"\d+")]
    private static partial System.Text.RegularExpressions.Regex Digits();

    private async Task<ActivityNote> PulledTextAsync(string repo, string? before, CancellationToken ct)
    {
        var (status, _) = await git.StatusAsync(repo, ct);
        if (status?.Head is not { } after || after == before)
        {
            return new(SyncText.AlreadyUpToDate, ActivityKind.Info);
        }

        var count = before is null ? null : await git.CountAsync(repo, $"{before}..{after}", ct);
        return new(count is { } n
            ? TextFormat.Format(SyncText.Pulled, Commits(n), status.Branch)
            : TextFormat.Format(SyncText.Updated, status.Branch), ActivityKind.Pulled);
    }

    private void Log(string repo, string text, ActivityKind kind, bool auto = false, string? path = null) =>
        Activity.Add(new ActivityEntry(time.GetLocalNow(), repo, text, kind, auto, path));

    private static ActivityNote? Info(string text) => new ActivityNote(text, ActivityKind.Info);

    private void Notify() => Changed?.Invoke();

    private static string Commits(int n) => TextFormat.Plural(n, SyncText.CommitsOne, SyncText.CommitsOther);

    /// <summary>What a successful operation tells the activity log.</summary>
    private readonly record struct ActivityNote(string Text, ActivityKind Kind);
}
