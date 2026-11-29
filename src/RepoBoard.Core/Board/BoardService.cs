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
public sealed class BoardService(GitClient git, ConfigStore store, TimeProvider time, ILogger<BoardService>? logger = null,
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
    private ImmutableList<RepoState> _repos = [];
    private int _autoSyncMinutes = BoardConfig.DefaultAutoSyncMinutes;
    private AppSettings _settings = new();
    private volatile bool _autoSyncPaused;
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
        _repos = [.. load.Config.Repos.Select(e => new RepoState(e)).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];
        if (load.Problem is { } problem)
        {
            Log(AppPaths.AppFolderName, problem, ActivityKind.Error);
        }

        Notify();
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
            if (await MainOfLinkedWorktreeAsync(root, ct) is { } main && !SamePath(main, root))
            {
                (worktree, root) = (root, main);
            }

            var repo = new RepoState(new RepoEntry(root));
            var exists = false;
            ImmutableInterlocked.Update(ref _repos, list =>
            {
                exists = list.Any(r => SamePath(r.Path, root));
                return exists ? list : [.. list.Add(repo).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];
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
            await Task.WhenAll(added.Select(async r =>
            {
                await RefreshAsync(r, ct);
                await RefreshWorktreesAsync(r, ct);
            }));
        }

        return added.Count;
    }

    /// <summary>
    /// The repositories below <paramref name="root"/> that are not on the board yet, read without git (review 0.4.0, A9):
    /// a repository's configuration and hooks run with every git call RepoBoard makes there, so the user ticks first.
    /// </summary>
    public Task<IReadOnlyList<ScanCandidate>> ScanAsync(string root, CancellationToken ct) => Task.Run(() =>
        (IReadOnlyList<ScanCandidate>)[.. RepoScanner.Candidates(root)
            .Where(c => !_repos.Any(r => Paths.Same(r.Path, c.Board)))
            .DistinctBy(c => Paths.Full(c.Board), Paths.Comparer)], ct);

    /// <summary>Adds the repositories the user ticked from <see cref="ScanAsync"/> and logs how many were new.</summary>
    public async Task<int> AddScannedAsync(string root, IReadOnlyList<ScanCandidate> chosen, CancellationToken ct)
    {
        var added = chosen.Count == 0 ? 0 : await AddAsync(chosen.Select(c => c.Path), ct);
        Log(Path.GetFileName(Path.TrimEndingDirectorySeparator(root)), added == 0 ? SyncText.Scan_NothingNew : TextFormat.Plural(added, SyncText.Scan_AddedOne, SyncText.Scan_AddedOther), ActivityKind.Info);
        Notify();
        return added;
    }

    /// <summary>Takes a repository off the board (the folder stays); the activity log says so, with its path (review 0.4.0, A10).</summary>
    public async Task RemoveAsync(RepoState repo, CancellationToken ct)
    {
        ImmutableInterlocked.Update(ref _repos, list => list.Remove(repo));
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
        var switchedOn = (entry.AutoFetch && !repo.Entry.AutoFetch) || (entry.AutoPull && !repo.Entry.AutoPull);
        repo.Entry = entry;
        if (switchedOn)
        {
            repo.LastAutoSync = null; // due on the next tick, not after a whole interval
        }

        if (!entry.AutoPull)
        {
            repo.AutoPullBlocked = null;
        }

        await SaveAsync(ct);
        Notify();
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
            await store.SaveAsync(new BoardConfig { Repos = [.. _repos.Select(r => r.Entry)], AutoSyncMinutes = _autoSyncMinutes, Settings = _settings }, ct);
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

    /// <summary>After a fetch or pull in a repository: its worktrees share the refs, their ahead and behind changed too.</summary>
    private Task RefreshWorktreesAsync(RepoState repo, CancellationToken ct, RepoState? except = null) =>
        Task.WhenAll(repo.Worktrees.Where(w => w != except).Select(w => RefreshAsync(w, ct)));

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
        var (status, result) = await git.StatusAsync(repo.Path, ct);
        if (status is null)
        {
            repo.Error = TextFormat.Format(SyncText.OperationFailed, SyncText.Op_Status, result.Message);
            repo.StatusFailed = true;
            return;
        }

        // A clone of an empty repository has no commit, and git writes no ahead/behind for it – even once a colleague pushed
        // the first commit. Then it is that far behind, and auto-pull brings it (review 0.4.0, A18).
        if (status is { IsInitial: true, Upstream: { } upstream } && await git.CountAsync(repo.Path, upstream, ct) is > 0 and var behind)
        {
            status = status with { Behind = behind };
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

    // ---------- operations (clicks) ----------

    /// <summary>
    /// "Fetch all" – the button on the page and the tray's menu. No more at once than the network takes: one waiting in line
    /// would hold its repository's gate meanwhile (review 0.4.0, A3); a missing one has nothing to fetch (A17).
    /// </summary>
    public Task FetchAllAsync(CancellationToken ct) => EachAsync(_repos.Where(r => !r.Missing), MaxParallelNetwork, FetchAsync, ct);

    /// <summary>
    /// <paramref name="work"/> for each repository, <paramref name="parallel"/> at once. Each runs to its end with the caller's
    /// token: <c>Parallel.ForEachAsync</c> cancels its own token at the first failure, and that killed git in every other
    /// repository – a fast-forward mid-checkout, leaving <c>index.lock</c> behind (second review pass R1). A failure stays in
    /// its repository's row and goes to the log with its stack trace – nobody else sees it now (code review R1).
    /// </summary>
    /// <param name="readOnly">The work only reads for a dialog (branch clean-up, WP-08): a failure goes to the log only, the
    /// row's status stays as it is.</param>
    private Task EachAsync<T>(IEnumerable<RepoState> repos, int parallel, Func<RepoState, CancellationToken, Task<T>> work, CancellationToken ct,
        bool readOnly = false) =>
        Parallel.ForEachAsync(repos, new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct }, async (repo, _) =>
        {
            try
            {
                await work(repo, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogError(ex, "Operation failed in {Repo}", repo.Path);
                if (readOnly)
                {
                    return;
                }

                repo.Error = TextFormat.Format(SyncText.OperationFailed, SyncText.Op_Status, ex.Message);
                repo.StatusFailed = true;
                Notify();
            }
        });

    public Task<bool> FetchAsync(RepoState repo, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_Fetch, network: true, c => git.FetchAsync(repo.Path, GitCallMode.Interactive, c),
            () => Info(repo.Status is { HasUpstream: true, Behind: > 0 } s
                ? TextFormat.Format(SyncText.Fetched_Behind, Commits(s.Behind), s.Upstream)
                : SyncText.Fetched_UpToDate),
            ct);

    public async Task<bool> PullAsync(RepoState repo, CancellationToken ct)
    {
        var before = repo.Status?.Head;
        ActivityNote? pulled = null;
        return await RunAsync(repo, SyncText.Op_Pull, network: true, async c =>
        {
            var result = await git.PullAsync(repo.Path, c);
            pulled = result.Success ? await PulledTextAsync(repo.Path, before, c) : null;
            return result;
        }, () => pulled, ct);
    }

    public Task<bool> PushAsync(RepoState repo, CancellationToken ct)
    {
        var setUpstream = repo.Status is { HasUpstream: false, IsDetached: false };
        return RunAsync(repo, SyncText.Op_Push, network: true, c => git.PushAsync(repo.Path, setUpstream, c),
            () => Info(setUpstream
                ? TextFormat.Format(SyncText.PushedWithUpstream, repo.Status?.Upstream)
                : TextFormat.Format(SyncText.Pushed, repo.Status?.Branch)),
            ct);
    }

    /// <summary>Stages <paramref name="paths"/>; all changes when empty.</summary>
    public Task<bool> StageAsync(RepoState repo, IReadOnlyList<string> paths, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_Stage, network: false,
            c => paths.Count == 0 ? git.StageAllAsync(repo.Path, c) : git.StageAsync(repo.Path, paths, c), null, ct);

    /// <summary>
    /// Unstages <paramref name="paths"/>; all when empty. A staged rename is unstaged with its original path, or the index
    /// would keep the old path's deletion and lose the new file (review WP-25).
    /// </summary>
    public Task<bool> UnstageAsync(RepoState repo, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var originals = repo.Status?.Changes
            .Where(c => c.IsStaged && c.OriginalPath is not null && paths.Contains(c.Path))
            .Select(c => c.OriginalPath!) ?? [];
        IReadOnlyList<string> all = paths.Count == 0 ? ["."] : [.. paths, .. originals];
        return RunAsync(repo, SyncText.Op_Unstage, network: false,
            c => git.UnstageAsync(repo.Path, all, repo.Status?.IsInitial == true, c), null, ct);
    }

    /// <summary>
    /// Stages (or, from the staged side, unstages) one hunk of <paramref name="diff"/> or the selected lines in it (WP-25,
    /// ADR 0012). Writes only to the index. Inside the repository's gate the diff is read again: if it is not the one the
    /// user sees (the file changed since), nothing is staged and the new status brings the current diff; a patch is built
    /// only from the file's own text (<c>--no-textconv</c>) – a diff driver's text in the index would replace the file, a
    /// git-crypt secret with its plain text (review WP-25).
    /// </summary>
    /// <param name="lines">Indexes of the selected lines in the hunk; null for the whole hunk.</param>
    public Task<bool> StageHunkAsync(RepoState repo, FileChange change, FileDiff diff, bool staged, int hunk,
        IReadOnlySet<int>? lines, CancellationToken ct)
    {
        var label = (staged, lines is null) switch
        {
            (false, true) => SyncText.Op_StageHunk,
            (false, false) => SyncText.Op_StageLines,
            (true, true) => SyncText.Op_UnstageHunk,
            (true, false) => SyncText.Op_UnstageLines,
        };
        // On the thread pool: the click comes from the renderer's context, and reading, parsing and comparing a large diff
        // twice would stall the window (as in DiffAsync; second review pass WP-25).
        return RunAsync(repo, label, network: false, c => Task.Run(() => StageHunkCoreAsync(repo, change, diff, staged, hunk, lines, c), c),
            null, ct);
    }

    private async Task<GitResult> StageHunkCoreAsync(RepoState repo, FileChange change, FileDiff diff, bool staged, int hunk,
        IReadOnlySet<int>? lines, CancellationToken c)
    {
        // Unstaging a rename as a whole would take the rename back too: the patch keeps it and takes out the hunk.
        var patch = HunkPatch.Build(change.Path, diff, hunk, lines, reverse: staged, wholeFile: !(staged && change.OriginalPath is not null));
        var (current, read) = await git.DiffAsync(repo.Path, change, staged, c);
        if (current is null)
        {
            return read;
        }

        if (!current.SameAs(diff))
        {
            return GitResult.Failed(SyncText.Hunk_Changed);
        }

        if (patch.Kind == HunkPatchKind.Patch)
        {
            var (own, readOwn) = await git.DiffAsync(repo.Path, change, staged, c, textconv: false);
            if (own is null)
            {
                return readOwn;
            }

            if (!own.SameAs(diff))
            {
                return GitResult.Failed(SyncText.Hunk_DiffDriver);
            }
        }

        return patch.Kind switch
        {
            HunkPatchKind.Patch => await git.ApplyToIndexAsync(repo.Path, patch, reverse: staged, c),
            HunkPatchKind.WholeFile => staged
                ? await git.UnstageAsync(repo.Path, [change.Path], repo.Status?.IsInitial == true, c)
                : await git.StageAsync(repo.Path, [change.Path], c),
            HunkPatchKind.Nothing => new GitResult(0, "", ""),
            HunkPatchKind.Incomplete => GitResult.Failed(SyncText.Hunk_Incomplete),
            HunkPatchKind.NotUtf8 => GitResult.Failed(SyncText.Hunk_NotUtf8),
            HunkPatchKind.SpecialFile => GitResult.Failed(SyncText.Hunk_SpecialFile),
            HunkPatchKind.TwoFiles => GitResult.Failed(SyncText.Hunk_TwoFiles),
            _ => GitResult.Failed(SyncText.Hunk_SplitsLastLine),
        };
    }

    /// <summary>
    /// Commits what is staged; with nothing staged, everything (like "commit all" elsewhere). With <paramref name="amend"/>
    /// (WP-09) the staged changes and the message replace the last commit instead – nothing is staged on top. Checked inside
    /// the gate right before: no remote branch has that commit (it would need a force push), no merge or rebase is under
    /// way (a stopped rebase would take the next commit's changes into it), and HEAD is still
    /// <paramref name="expectedHead"/>, the commit whose message the user started from – another session may have committed
    /// meanwhile (review WP-09).
    /// </summary>
    public Task<bool> CommitAsync(RepoState repo, string message, bool push, CancellationToken ct, bool amend = false,
        string? expectedHead = null)
    {
        var stageAll = !amend && repo.Status is { Staged: 0 };
        var setUpstream = repo.Status is { HasUpstream: false, IsDetached: false };
        var label = (amend, push) switch
        {
            (false, false) => SyncText.Op_Commit,
            (false, true) => SyncText.Op_CommitPush,
            (true, false) => SyncText.Op_Amend,
            (true, true) => SyncText.Op_AmendPush,
        };
        var note = (amend, push) switch
        {
            (false, false) => SyncText.Committed,
            (false, true) => SyncText.CommittedAndPushed,
            (true, false) => SyncText.Amended,
            (true, true) => SyncText.AmendedAndPushed,
        };
        return RunAsync(repo, label, network: push, async c =>
        {
            if (stageAll && await git.StageAllAsync(repo.Path, c) is { Success: false } staged)
            {
                return staged;
            }

            GitResult committed;
            if (amend)
            {
                if (await AmendBlockerAsync(repo, expectedHead, c) is { } blocked)
                {
                    return blocked;
                }

                committed = await git.AmendAsync(repo.Path, message, c);
            }
            else
            {
                committed = await git.CommitAsync(repo.Path, message, c);
            }

            return !committed.Success || !push ? committed : await git.PushAsync(repo.Path, setUpstream, c);
        }, () => Info(TextFormat.Format(note, CommitMessage.Subject(message))), ct);
    }

    /// <summary>Why the last commit must not be amended right now (inside the gate); null if it may.</summary>
    private async Task<GitResult?> AmendBlockerAsync(RepoState repo, string? expectedHead, CancellationToken c)
    {
        var gitDir = await git.GitDirAsync(repo.Path, c);
        if (gitDir is null)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        if (GitClient.OperationIn(gitDir) is { } running)
        {
            return GitResult.Failed(TextFormat.Format(SyncText.Pick_Operation, PullCheck.Name(running)));
        }

        if (expectedHead is not null && await git.CommitOfAsync(repo.Path, "HEAD", c) != expectedHead)
        {
            return GitResult.Failed(SyncText.Amend_HeadMoved);
        }

        return PickCheck.OnRemote(await git.IsOnRemoteAsync(repo.Path, "HEAD", c)) is { } pushed ? GitResult.Failed(pushed) : null;
    }

    /// <summary>A new commit that undoes <paramref name="commit"/> (WP-09); see <see cref="PickAsync"/>.</summary>
    public Task<bool> RevertAsync(RepoState repo, CommitDetails commit, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_Revert, network: false, c => PickAsync(repo, commit, revert: true, c),
            () => Info(TextFormat.Format(SyncText.Reverted, commit.ShortId, commit.Subject)), ct);

    /// <summary>Applies <paramref name="commit"/> onto HEAD as a new commit (WP-09); see <see cref="PickAsync"/>.</summary>
    public Task<bool> CherryPickAsync(RepoState repo, CommitDetails commit, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_CherryPick, network: false, c => PickAsync(repo, commit, revert: false, c),
            () => Info(TextFormat.Format(SyncText.CherryPicked, commit.ShortId, commit.Subject, repo.Status?.Branch ?? "HEAD")), ct);

    /// <summary>
    /// Revert or cherry-pick (WP-09, ADR 0013), checked inside the gate right before git runs: no unfinished operation, no
    /// staged, changed or conflicted file (so that a later abort of a stopped one loses nothing of the user's; new files
    /// may stay – git refuses to overwrite one), no ignored file at a path of the commit (git overwrites those without a
    /// word; review WP-09), not a merge commit, a revert only of a commit HEAD contains and a cherry-pick only of one it
    /// does not, nor its change (<see cref="GitClient.IsAppliedAsync"/>). If git stops – at a conflict, or with a
    /// cherry-pick that came out empty – the operation stays unfinished, never aborted or skipped on its own (decision of
    /// the user, 2026-11-22); the row offers to continue, skip or abort it (WP-07).
    /// </summary>
    private async Task<GitResult> PickAsync(RepoState repo, CommitDetails commit, bool revert, CancellationToken c)
    {
        if (commit.IsMerge)
        {
            return GitResult.Failed(SyncText.Pick_Merge);
        }

        var (status, read) = await git.StatusAsync(repo.Path, c);
        if (status is null)
        {
            return read;
        }

        var gitDir = await git.GitDirAsync(repo.Path, c);
        if (gitDir is null)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        if (PickCheck.Before(commit.IsMerge, status, GitClient.OperationIn(gitDir)) is { } before)
        {
            return GitResult.Failed(before);
        }

        var inHead = await git.IsAncestorAsync(repo.Path, commit.Id, "HEAD", c);
        if (inHead is null)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        // An empty revert fails without leaving anything behind; an empty cherry-pick would stay unfinished (E2E WP-09).
        var applied = !revert && !inHead.Value && await git.IsAppliedAsync(repo.Path, commit, c) == true;
        if (PickCheck.Side(revert, inHead.Value, applied) is { } side)
        {
            return GitResult.Failed(side);
        }

        string[] paths = [.. commit.Files.SelectMany(f => f.OriginalPath is { } from ? [from, f.Path] : new[] { f.Path }).Distinct()];
        if (await IgnoredInTheWayAsync(repo, paths, c) is { } blocked)
        {
            return blocked;
        }

        var result = revert ? await git.RevertAsync(repo.Path, commit.Id, c) : await git.CherryPickAsync(repo.Path, commit.Id, c);
        if (result.Success || GitClient.OperationIn(gitDir) is null)
        {
            return result;
        }

        // Stopped without a conflict and with nothing to commit (the worktree was clean before): the change is already in
        // HEAD in another form, as after a squash merge – "git cherry" only knows 1:1 copies (review WP-09).
        var (after, _) = await git.StatusAsync(repo.Path, c);
        return GitResult.Failed(!revert && after is { Conflicts: 0 } && after.Changes.All(f => f.Untracked)
            ? SyncText.CherryPick_Empty
            : TextFormat.Format(SyncText.Operation_Stopped, result.Message));
    }

    /// <summary>
    /// An ignored file git would overwrite without a word (review WP-09): at one of <paramref name="paths"/> – a commit's, or
    /// those a merge or rebase changes (WP-07) –, also inside an ignored folder where a file is needed (the path as pathspec
    /// finds the folder's files), or where a folder is needed (<c>foo</c> for <c>foo/bar</c>; second review pass). For a
    /// folder only a file of exactly that name counts: an ignored folder above a path (<c>node_modules</c>) is no obstacle.
    /// Null if nothing is in the way.
    /// </summary>
    private async Task<GitResult?> IgnoredInTheWayAsync(RepoState repo, IReadOnlyList<string> paths, CancellationToken c)
    {
        // Only folders where a file lies in the worktree: mostly none, so git is asked for few of them.
        string[] files = [.. paths.SelectMany(Folders).Distinct().Where(f => File.Exists(Path.Combine(repo.Path, f)))];
        if (paths.Count == 0)
        {
            return null; // without a pathspec git would list every ignored file
        }

        var ignored = await git.IgnoredAmongAsync(repo.Path, [.. paths, .. files], c);
        if (ignored is null)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        var hit = ignored.FirstOrDefault(i => files.Contains(i)
            || paths.Any(p => i == p || i.StartsWith(p + "/", StringComparison.Ordinal)));
        return hit is null ? null : GitResult.Failed(TextFormat.Format(SyncText.Pick_Ignored, hit));

        // "a/b/c" → "a", "a/b" (git writes paths with "/" on every platform).
        static IEnumerable<string> Folders(string path)
        {
            for (var i = path.IndexOf('/'); i > 0; i = path.IndexOf('/', i + 1))
            {
                yield return path[..i];
            }
        }
    }

    // ---------- merge, rebase and unfinished operations (WP-07, ADR 0015) ----------

    /// <summary>Merges <paramref name="branch"/> into the current branch; see <see cref="StartAsync"/>.</summary>
    public Task<bool> MergeAsync(RepoState repo, BranchInfo branch, CancellationToken ct)
    {
        var head = repo.Status?.Head;
        return RunAsync(repo, SyncText.Op_Merge, network: false, c => StartAsync(repo, branch, rebase: false, c),
            () => Info(repo.Status?.Head == head ? SyncText.AlreadyUpToDate
                : TextFormat.Format(SyncText.Merged, branch.Name, repo.Status?.Branch ?? "HEAD")), ct);
    }

    /// <summary>Rebases the current branch onto <paramref name="branch"/>; see <see cref="StartAsync"/>.</summary>
    public Task<bool> RebaseAsync(RepoState repo, BranchInfo branch, CancellationToken ct)
    {
        var head = repo.Status?.Head;
        return RunAsync(repo, SyncText.Op_Rebase, network: false, c => StartAsync(repo, branch, rebase: true, c),
            () => Info(repo.Status?.Head == head ? SyncText.AlreadyUpToDate
                : TextFormat.Format(SyncText.Rebased, repo.Status?.Branch ?? "HEAD", branch.Name)), ct);
    }

    /// <summary>
    /// Merge or rebase (WP-07, ADR 0015), checked inside the gate right before git runs – as a revert or cherry-pick (ADR 0013):
    /// a branch checked out, at least one commit, no unfinished operation, no staged, changed or conflicted file (so that an
    /// abort of a stopped one loses nothing of the user's; new files may stay – git refuses to overwrite one), no ignored file
    /// git would overwrite where the merge or rebase changes something. A rebase also only rewrites commits no remote has
    /// (pushing them again would need a force push, which RepoBoard never does). If git stops at a conflict the operation
    /// stays unfinished; the row shows it with "Continue" and "Abort".
    /// </summary>
    private async Task<GitResult> StartAsync(RepoState repo, BranchInfo branch, bool rebase, CancellationToken c)
    {
        var (status, read) = await git.StatusAsync(repo.Path, c);
        if (status is null)
        {
            return read;
        }

        var gitDir = await git.GitDirAsync(repo.Path, c);
        if (gitDir is null)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        if (GitClient.OperationIn(gitDir) is { } running)
        {
            return GitResult.Failed(TextFormat.Format(SyncText.Pick_Operation, PullCheck.Name(running)));
        }

        if (status.IsInitial)
        {
            return GitResult.Failed(SyncText.Pick_Initial);
        }

        if (status.IsDetached)
        {
            return GitResult.Failed(SyncText.Blocker_Detached);
        }

        if (status.Changes.Any(f => !f.Untracked))
        {
            return GitResult.Failed(SyncText.Pick_Changes);
        }

        var branchRef = GitClient.RefOf(branch);
        if (await git.CommitOfAsync(repo.Path, branchRef, c) is not { } target)
        {
            return GitResult.Failed(TextFormat.Format(SyncText.Merge_BranchGone, branch.Name));
        }

        if (rebase)
        {
            var pushed = await git.CountPushedToRewriteAsync(repo.Path, branchRef, c);
            if (pushed is null)
            {
                return GitResult.Failed(SyncText.Pick_Unknown);
            }

            if (pushed > 0)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.Rebase_Pushed, Commits(pushed.Value)));
            }
        }

        var paths = await git.ChangedPathsAsync(repo.Path, branchRef, mergeBase: !rebase, c);
        if (paths is null)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        if (await IgnoredInTheWayAsync(repo, paths, c) is { } blocked)
        {
            return blocked;
        }

        GitResult result;
        if (rebase)
        {
            result = await git.RebaseAsync(repo.Path, branchRef, c);
        }
        else
        {
            // The short name makes git's message "Merge branch 'feature'" – unless a tag of that name exists: git resolves the
            // tag first, even on the same commit ("Merge tag …", and an annotated tag forces a merge commit; review WP-07).
            var name = await git.IsBranchNameAsync(repo.Path, branch.Name, c)
                && await git.CommitOfAsync(repo.Path, branch.Name, c) == target
                && await git.RefExistsAsync(repo.Path, "refs/tags/" + branch.Name, c) == false
                    ? branch.Name
                    : branchRef;
            result = await git.MergeAsync(repo.Path, name, c);
        }

        return result.Success || GitClient.OperationIn(gitDir) is null
            ? result
            : GitResult.Failed(TextFormat.Format(SyncText.Operation_Stopped, result.Message));
    }

    /// <summary>
    /// Goes on with the unfinished operation once every conflict is resolved (WP-07): commits the index with git's message, a
    /// rebase replays the commits still to come. Checked inside the gate: it is still <paramref name="expected"/>, no
    /// conflict is left, and for a rebase nothing is changed outside the index (git would refuse). If git stops again – the
    /// next commit of a rebase conflicts too – the row shows the new step.
    /// </summary>
    public Task<bool> ContinueAsync(RepoState repo, GitOperation expected, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_Continue, network: false, async c =>
        {
            var (info, status, gitDir, failed) = await UnfinishedAsync(repo, c);
            if (failed is not null)
            {
                return failed;
            }

            if (info.Kind != expected)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.Operation_Changed, PullCheck.Name(expected)));
            }

            if (status.Conflicts > 0)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.Continue_Conflicts, status.Conflicts));
            }

            if (info.Kind == GitOperation.Rebase && status.Changes.Any(f => !f.Untracked && f.WorkTree != '.'))
            {
                return GitResult.Failed(SyncText.Continue_Unstaged);
            }

            var result = await git.ContinueAsync(repo.Path, info.Kind, c);
            if (result.Success || GitClient.OperationIn(gitDir) is null)
            {
                return result;
            }

            // Nothing left to commit (the resolution kept none of the commit's changes): another "Continue" fails the same way,
            // only "Skip" ends it – a merge commits even then (review WP-07).
            var (after, _) = await git.StatusAsync(repo.Path, c);
            // Only with nothing changed at all: a resolution the user unstaged again wants staging, not skipping (second review pass).
            return GitResult.Failed(info.Kind != GitOperation.Merge && after is { Conflicts: 0 } && after.Changes.All(f => f.Untracked)
                ? SyncText.Continue_Empty
                : TextFormat.Format(SyncText.Operation_Stopped, result.Message));
        }, () => Info(TextFormat.Format(SyncText.Continued, PullCheck.Name(expected))), ct);

    /// <summary>
    /// Ends the unfinished operation and goes back to the state before it (ADR 0015): what was resolved is lost, so the UI
    /// asks first, listing the changed files (<see cref="DiscardedFilesAsync"/>). Checked inside the gate: it is still the
    /// operation the question named (<paramref name="expectedKey"/>, <see cref="OperationInfo.Key"/>) and the changed files
    /// are still <paramref name="expectedFiles"/> – another session may have gone on meanwhile (review WP-04).
    /// </summary>
    public Task<bool> AbortAsync(RepoState repo, string expectedKey, IReadOnlyCollection<string> expectedFiles, CancellationToken ct)
    {
        var name = repo.Operation is { } op ? PullCheck.Name(op) : "";
        return RunAsync(repo, SyncText.Op_Abort, network: false,
            c => DiscardAsync(repo, expectedKey, expectedFiles, skip: false, c),
            () => Info(TextFormat.Format(SyncText.Aborted, name)), ct);
    }

    /// <summary>
    /// Leaves out the commit a rebase, cherry-pick or revert stopped at and goes on (ADR 0015): what was resolved for it is
    /// lost. Checked as <see cref="AbortAsync"/>.
    /// </summary>
    public Task<bool> SkipAsync(RepoState repo, string expectedKey, IReadOnlyCollection<string> expectedFiles, CancellationToken ct)
    {
        var commit = repo.Unfinished is { } info ? info.Subject ?? info.Commit?[..Math.Min(7, info.Commit.Length)] ?? "" : "";
        return RunAsync(repo, SyncText.Op_Skip, network: false,
            c => DiscardAsync(repo, expectedKey, expectedFiles, skip: true, c),
            () => Info(TextFormat.Format(SyncText.Skipped, commit)), ct);
    }

    /// <summary>
    /// The files an abort or skip of the unfinished operation may put back, for its question (<see cref="AbortAsync"/>,
    /// <see cref="SkipAsync"/>); null if none runs or git fails. Only reads, on the thread pool.
    /// </summary>
    public Task<IReadOnlyList<string>?> DiscardedFilesAsync(RepoState repo, CancellationToken ct) => Task.Run(async () =>
    {
        var (info, status, _, failed) = await UnfinishedAsync(repo, ct);
        return failed is null ? await DiscardedCoreAsync(repo, info, status, ct) : null;
    }, ct);

    /// <summary>
    /// Every change but a new file: an untracked one git leaves alone, and a new file staged as it is in the worktree is one
    /// of the user's – <see cref="KeepNewFilesAsync"/> unstages it first, so it stays (review WP-07) – or the operation's own,
    /// which goes with it; listed only if the user changed it from the version the operation brings (second review pass).
    /// </summary>
    private async Task<IReadOnlyList<string>?> DiscardedCoreAsync(RepoState repo, OperationInfo info, RepoStatus status, CancellationToken c)
    {
        static bool StagedNew(FileChange f) => f is { Index: 'A', WorkTree: '.', Conflict: false };

        var listed = status.Changes.Where(f => !f.Untracked && !StagedNew(f)).Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var staged = status.Changes.Where(StagedNew).Select(f => f.Path).ToList();
        if (staged.Count > 0 && info.Commit is { } commit && await git.AddedByAsync(repo.Path, info.Kind, commit, c) is { } brought)
        {
            // Without what the operation brings, KeepNewFilesAsync keeps every staged new file: none of them goes back.
            var own = staged.Intersect(brought, StringComparer.Ordinal).ToList();
            if (own.Count > 0)
            {
                if (await git.DifferFromIncomingAsync(repo.Path, info.Kind, commit, own, c) is not { } changed)
                {
                    return null;
                }

                listed.UnionWith(changed);
            }
        }

        return [.. listed.Order(StringComparer.Ordinal)];
    }

    private async Task<GitResult> DiscardAsync(RepoState repo, string expectedKey, IReadOnlyCollection<string> expectedFiles, bool skip,
        CancellationToken c)
    {
        var (info, status, gitDir, failed) = await UnfinishedAsync(repo, c);
        if (failed is not null)
        {
            return failed;
        }

        if (info.Key != expectedKey)
        {
            return GitResult.Failed(TextFormat.Format(SyncText.Operation_Changed, PullCheck.Name(info.Kind)));
        }

        if (await DiscardedCoreAsync(repo, info, status, c) is not { } files)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        if (!files.SequenceEqual(expectedFiles.Distinct().Order(StringComparer.Ordinal)))
        {
            return GitResult.Failed(SyncText.Operation_FilesChanged);
        }

        if (await KeepNewFilesAsync(repo, info, c) is { } kept)
        {
            return kept;
        }

        if (!skip)
        {
            return await git.AbortAsync(repo.Path, info.Kind, c);
        }

        var result = await git.SkipAsync(repo.Path, info.Kind, c);
        return result.Success || GitClient.OperationIn(gitDir) is null
            ? result
            : GitResult.Failed(TextFormat.Format(SyncText.Operation_Stopped, result.Message));
    }

    /// <summary>
    /// Before an abort or skip (review WP-07): a new file the user staged during the operation would be deleted with it – git
    /// resets every staged file (<c>reset --merge</c>, a rebase <c>reset --hard</c>). Staged new files the operation itself
    /// does not bring are unstaged first: untracked, git leaves them alone (or refuses rather than overwrite them). If git
    /// cannot tell what the operation brings, every staged new file is unstaged – a leftover file rather than a lost one.
    /// Null if nothing failed.
    /// </summary>
    private async Task<GitResult?> KeepNewFilesAsync(RepoState repo, OperationInfo info, CancellationToken c)
    {
        var added = await git.AddedInIndexAsync(repo.Path, c);
        if (added is null)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        if (added.Count == 0)
        {
            return null;
        }

        var brought = info.Commit is { } commit && GitClient.IsCommitId(commit)
            ? await git.AddedByAsync(repo.Path, info.Kind, commit, c) ?? []
            : [];
        var mine = added.Except(brought, StringComparer.Ordinal).ToList();
        return mine.Count == 0 ? null : await git.UntrackAsync(repo.Path, mine, c) is { Success: false } failed ? failed : null;
    }

    /// <summary>The unfinished operation and the status, both read fresh inside the gate; a failure if there is none.</summary>
    private async Task<(OperationInfo Info, RepoStatus Status, string GitDir, GitResult? Failed)> UnfinishedAsync(RepoState repo,
        CancellationToken c)
    {
        var gitDir = await git.GitDirAsync(repo.Path, c);
        if (gitDir is null)
        {
            return (null!, null!, "", GitResult.Failed(SyncText.Pick_Unknown));
        }

        if (OperationInfo.Read(gitDir) is not { } info)
        {
            return (null!, null!, gitDir, GitResult.Failed(SyncText.Operation_Gone));
        }

        var (status, read) = await git.StatusAsync(repo.Path, c);
        return status is null ? (null!, null!, gitDir, read) : (info, status, gitDir, null);
    }

    /// <summary>Stages a conflicted file as resolved (WP-07); the UI asks first if git still finds conflict markers in it.</summary>
    public Task<bool> MarkResolvedAsync(RepoState repo, string path, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_MarkResolved, network: false, c => git.StageAsync(repo.Path, [path], c),
            () => Info(TextFormat.Format(SyncText.Resolved, path)), ct);

    /// <summary>True if git still finds conflict markers in a conflicted file; null if it cannot tell. Only reads.</summary>
    public Task<bool?> HasConflictMarkersAsync(RepoState repo, string path, CancellationToken ct) =>
        Task.Run(() => git.HasConflictMarkersAsync(repo.Path, path, ct), ct);

    // ---------- discard and stash (WP-06, ADR 0016) ----------

    /// <summary>
    /// Discards the unstaged changes of <paramref name="files"/> (ADR 0016, the exception to CLAUDE.md §2): changed tracked
    /// files into a new stash entry, from where "Apply" brings them back; new files to the recycle bin. The UI asks first and
    /// lists the files. Checked inside the gate with a fresh status: each file still has an unstaged change "Discard" offers
    /// (<see cref="StashCheck.CanDiscard"/>) – another session may have committed or staged it meanwhile (review WP-04).
    /// What a file holds by then goes into the entry or the recycle bin with it: nothing is lost unseen.
    /// </summary>
    public Task<bool> DiscardChangesAsync(RepoState repo, IReadOnlyList<string> files, CancellationToken ct)
    {
        ActivityNote? note = null;
        return RunAsync(repo, SyncText.Op_Discard, network: false, async c =>
        {
            var (result, done) = await DiscardChangesCoreAsync(repo, files, c);
            note = done;
            return result;
        }, () => note, ct);
    }

    private async Task<(GitResult Result, ActivityNote? Note)> DiscardChangesCoreAsync(RepoState repo, IReadOnlyList<string> files,
        CancellationToken c)
    {
        if (files.Count == 0)
        {
            return (GitResult.Failed(SyncText.Discard_Nothing), null);
        }

        var (status, read) = await git.StatusAsync(repo.Path, c);
        if (status is null)
        {
            return (read, null);
        }

        var offered = status.Changes.Where(StashCheck.CanDiscard).ToDictionary(f => f.Path, StringComparer.Ordinal);
        if (files.Any(f => !offered.ContainsKey(f)))
        {
            return (GitResult.Failed(SyncText.Operation_FilesChanged), null);
        }

        if (StashCheck.Discard(status, files) is { } blocked)
        {
            return (GitResult.Failed(blocked), null);
        }

        var tracked = files.Where(f => !offered[f].Untracked).Distinct(StringComparer.Ordinal).ToList();
        var untracked = files.Where(f => offered[f].Untracked).Distinct(StringComparer.Ordinal).ToList();

        // What the recycle bin needs is checked before anything is stashed: a discard happens whole or not at all, as far as
        // RepoBoard can tell beforehand.
        var root = Paths.Full(repo.Path);
        List<string> full = [];
        foreach (var path in untracked)
        {
            var file = Paths.Full(Path.Combine(root, path));
            if (!Paths.IsUnder(file, root) || Paths.Same(file, root))
            {
                return (GitResult.Failed(TextFormat.Format(SyncText.Discard_NotInRepo, path)), null);
            }

            // Windows drops a dot or space at the end of a name when it opens one: "foo." would send "foo" beside it to the
            // recycle bin (code review WP-06). Only a path that stays exactly as git wrote it goes there.
            if (!string.Equals(file, Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)), StringComparison.Ordinal))
            {
                return (GitResult.Failed(TextFormat.Format(SyncText.Discard_OddName, path)), null);
            }

            full.Add(file);
        }

        if (full.Count > 0 && recycleBin is null)
        {
            return (GitResult.Failed(SyncText.Discard_NoRecycleBin), null);
        }

        string? message = null;
        if (tracked.Count > 0)
        {
            var (failed, stashedAs) = await DiscardTrackedAsync(repo, tracked, c);
            if (failed is not null)
            {
                return (failed, null);
            }

            message = stashedAs;
        }

        if (full.Count > 0 && await recycleBin!.RecycleAsync(full, c) is { } recycleFailed)
        {
            var text = message is null
                ? TextFormat.Format(SyncText.Discard_RecycleFailed, recycleFailed)
                : TextFormat.Format(SyncText.Discard_RecycleFailedAfterStash, recycleFailed, message);
            return (GitResult.Failed(text), null);
        }

        var done = message is not null
            ? full.Count == 0 ? TextFormat.Format(SyncText.Discarded_Stashed, message) : TextFormat.Format(SyncText.Discarded_Both, message)
            : full.Count == 0 ? SyncText.Discarded_Restored
            : tracked.Count > 0 ? SyncText.Discarded_RestoredAndRecycled // tracked ones went back from the index (second review pass WP-06)
            : SyncText.Discarded_Recycled;
        return (new GitResult(0, "", ""), Info(done));
    }

    /// <summary>
    /// Puts the tracked files back to their staged version; returns the message of the stash entry that keeps their changes
    /// (null if none was needed) or the failure. A file whose worktree content is HEAD's goes back from the index without an
    /// entry – <c>stash push</c> would find nothing to put back and fail halfway; what it loses is in the last commit. The
    /// others go into one entry. git changes the index before it puts the files back: if it fails after that, the index goes
    /// back to how it was (code review WP-06).
    /// </summary>
    private async Task<(GitResult? Failed, string? Message)> DiscardTrackedAsync(RepoState repo, IReadOnlyList<string> tracked,
        CancellationToken c)
    {
        if (await git.ChangedFromHeadAsync(repo.Path, c) is not { } changed || await git.IndexTreeAsync(repo.Path, c) is not { } index)
        {
            return (GitResult.Failed(SyncText.Pick_Unknown), null);
        }

        var top = await git.StashTopAsync(repo.Path, c);
        List<string> restore = [.. tracked.Where(f => !changed.Contains(f))];
        List<string> stash = [.. tracked.Where(changed.Contains)];
        if (restore.Count > 0 && await git.RestoreFromIndexAsync(repo.Path, restore, c) is { Success: false } restoreFailed)
        {
            return (restoreFailed, null);
        }

        if (stash.Count == 0)
        {
            return (null, null);
        }

        var message = TextFormat.Format(SyncText.Discard_StashMessage, TextCut.Cut(string.Join(", ", stash), 120));
        var stashed = await git.DiscardIntoStashAsync(repo.Path, message, stash, c);
        // CancellationToken.None from here: a click elsewhere must not stop the index going back.
        var saved = await git.StashTopAsync(repo.Path, CancellationToken.None) is { } now && now != top;
        if (stashed.Success)
        {
            return saved ? (null, message) : (GitResult.Failed(SyncText.Stash_NothingSaved), null);
        }

        if (await git.IndexTreeAsync(repo.Path, CancellationToken.None) is { } after && after == index)
        {
            return (saved ? GitResult.Failed(TextFormat.Format(SyncText.Discard_FailedEntryLeft, stashed.Message, message)) : stashed, null);
        }

        var back = await git.ReadIndexTreeAsync(repo.Path, index, CancellationToken.None);
        return (GitResult.Failed(!back.Success ? TextFormat.Format(SyncText.Discard_IndexNotRestored, stashed.Message, back.Message)
            : saved ? TextFormat.Format(SyncText.Discard_FailedEntryLeft, stashed.Message, message)
            : TextFormat.Format(SyncText.Discard_Failed, stashed.Message)), null);
    }

    /// <summary>
    /// Stashes every change (<paramref name="includeUntracked"/>: new files too) with <paramref name="message"/> (git's own
    /// "WIP on …" if empty). The index and the files go back to HEAD; "Apply" brings them back.
    /// </summary>
    public Task<bool> StashAsync(RepoState repo, string message, bool includeUntracked, CancellationToken ct)
    {
        var text = message.Trim();
        return RunAsync(repo, SyncText.Op_Stash, network: false, async c =>
            {
                var (status, read) = await git.StatusAsync(repo.Path, c);
                if (status is null)
                {
                    return read;
                }

                if (await git.GitDirAsync(repo.Path, c) is not { } gitDir)
                {
                    return GitResult.Failed(SyncText.Pick_Unknown);
                }

                if (StashCheck.Create(status, GitClient.OperationIn(gitDir), includeUntracked) is { } blocked)
                {
                    return GitResult.Failed(blocked);
                }

                // git succeeds without saving anything when nothing it can keep changed (a submodule's files): compared by
                // the top of the list, not trusted from the exit code (code review WP-06).
                var top = await git.StashTopAsync(repo.Path, c);
                var stashed = await git.StashAsync(repo.Path, text, includeUntracked, c);
                return !stashed.Success || await git.StashTopAsync(repo.Path, CancellationToken.None) is { } now && now != top
                    ? stashed
                    : GitResult.Failed(SyncText.Stash_NothingSaved);
            },
            () => Info(text.Length == 0 ? SyncText.Stashed : TextFormat.Format(SyncText.StashedAs, text)), ct);
    }

    /// <summary>
    /// Applies a stash entry to the worktree; <paramref name="pop"/> drops it afterwards – only once git applied it without a
    /// conflict, as <c>stash pop</c> does. The entry is the one the page showed (by its commit, wherever it is in the list
    /// now). On a conflict the entry stays and the files show as conflicts of the opened row.
    /// </summary>
    public Task<bool> ApplyStashAsync(RepoState repo, StashEntry entry, bool pop, CancellationToken ct) =>
        RunAsync(repo, pop ? SyncText.Op_PopStash : SyncText.Op_ApplyStash, network: false, async c =>
            {
                var (status, read) = await git.StatusAsync(repo.Path, c);
                if (status is null)
                {
                    return read;
                }

                if (await git.GitDirAsync(repo.Path, c) is not { } gitDir)
                {
                    return GitResult.Failed(SyncText.Pick_Unknown);
                }

                if (StashCheck.Apply(status, GitClient.OperationIn(gitDir)) is { } blocked)
                {
                    return GitResult.Failed(blocked);
                }

                if ((await FindStashAsync(repo, entry.Id, c)).Failed is { } gone)
                {
                    return gone;
                }

                // git overwrites an ignored file where the entry brings one, as revert and merge do (code review WP-06).
                if (await git.StashFilesAsync(repo.Path, entry.Id, c) is not { } files)
                {
                    return GitResult.Failed(SyncText.Pick_Unknown);
                }

                if (await IgnoredInTheWayAsync(repo, files, c) is { } ignored)
                {
                    return ignored;
                }

                var applied = await git.ApplyStashAsync(repo.Path, entry.Id, c);
                if (!applied.Success)
                {
                    var (after, _) = await git.StatusAsync(repo.Path, c);
                    return after is { Conflicts: > 0 } ? GitResult.Failed(SyncText.Stash_ApplyConflicts) : applied;
                }

                if (!pop)
                {
                    return applied;
                }

                // Found again: another session may have stashed while git applied, and the entry moved down.
                var (position, failed) = await FindStashAsync(repo, entry.Id, c);
                var dropped = failed ?? await git.DropStashAsync(repo.Path, position, c);
                return dropped.Success ? dropped : GitResult.Failed(TextFormat.Format(SyncText.Stash_PopNotDropped, dropped.Message));
            },
            () => Info(TextFormat.Format(pop ? SyncText.StashPopped : SyncText.StashApplied, entry.Message)), ct);

    /// <summary>
    /// Drops a stash entry (ADR 0016): its changes are lost to RepoBoard, so the UI asks first and lists its files. Checked
    /// inside the gate: the entry is still in the list – by its commit, at whatever position it has now.
    /// </summary>
    public Task<bool> DropStashAsync(RepoState repo, StashEntry entry, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_DropStash, network: false, async c =>
            {
                var (position, failed) = await FindStashAsync(repo, entry.Id, c);
                return failed ?? await git.DropStashAsync(repo.Path, position, c);
            },
            () => Info(TextFormat.Format(SyncText.StashDropped, entry.Message)), ct);

    /// <summary>The files of a stash entry, for its list and the question before a drop; null if git fails. Only reads.</summary>
    public Task<IReadOnlyList<string>?> StashFilesAsync(RepoState repo, StashEntry entry, CancellationToken ct) =>
        Task.Run(() => git.StashFilesAsync(repo.Path, entry.Id, ct), ct);

    /// <summary>Where the entry with commit <paramref name="id"/> is in the stash list now; a failure if it is gone.</summary>
    private async Task<(int Position, GitResult? Failed)> FindStashAsync(RepoState repo, string id, CancellationToken c) =>
        await git.StashesAsync(repo.Path, c) is not { } list ? (-1, GitResult.Failed(SyncText.Pick_Unknown))
        : list.FirstOrDefault(e => e.Id == id) is { } found ? (found.Position, null)
        : (-1, GitResult.Failed(SyncText.Stash_Gone));

    /// <summary>
    /// A local branch by name; a remote one ("upstream/main") as a new local branch that tracks exactly it. git's guess from
    /// the bare name took the local "main" of origin, a local branch of the same name, or failed on two remotes (review
    /// 0.4.0, A5); now git refuses clearly when the local name is taken.
    /// </summary>
    public Task<bool> SwitchAsync(RepoState repo, BranchInfo branch, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_Switch, network: false, async c =>
        {
            if (!branch.IsRemote)
            {
                return await CheckedAsync(repo, branch.Name, git.SwitchAsync, c);
            }

            if (GitClient.LocalNameOf(branch.Name, await git.RemotesAsync(repo.Path, c)) is not { } local)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.InvalidBranchName, branch.Name));
            }

            return await git.IsBranchNameAsync(repo.Path, branch.Name, c)
                ? await CheckedAsync(repo, local, (path, name, token) => git.SwitchTrackingAsync(path, name, branch.Name, token), c)
                : GitResult.Failed(TextFormat.Format(SyncText.InvalidBranchName, branch.Name));
        }, () => Info(TextFormat.Format(SyncText.Switched, repo.Status?.Branch ?? branch.Name)), ct);

    public Task<bool> CreateBranchAsync(RepoState repo, string name, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_CreateBranch, network: false, c => CheckedAsync(repo, name, git.CreateBranchAsync, c),
            () => Info(TextFormat.Format(SyncText.BranchCreated, name)), ct);

    /// <summary>A branch name typed by the user or read from a ref goes to git only once git accepts it as one.</summary>
    private async Task<GitResult> CheckedAsync(RepoState repo, string name, Func<string, string, CancellationToken, Task<GitResult>> run, CancellationToken ct) =>
        await git.IsBranchNameAsync(repo.Path, name, ct)
            ? await run(repo.Path, name, ct)
            : GitResult.Failed(TextFormat.Format(SyncText.InvalidBranchName, name));

    public void ClearError(RepoState repo)
    {
        repo.Error = null;
        Notify();
    }

    /// <summary>A failure outside git: a program that does not start, a dialog that fails.</summary>
    public void ReportError(string source, string text)
    {
        Log(source, text, ActivityKind.Error);
        Notify();
    }

    // ---------- auto-sync (ADR 0003) ----------

    /// <summary>
    /// Syncs every repository whose interval has passed; nothing while paused. Called by <see cref="AutoSyncService"/> on
    /// each tick.
    /// </summary>
    public async Task AutoSyncDueAsync(CancellationToken ct)
    {
        if (_autoSyncPaused)
        {
            return;
        }

        var now = time.GetUtcNow();
        var interval = TimeSpan.FromMinutes(_autoSyncMinutes);
        var due = _repos.Where(r => r.AutoSyncOn && !r.Missing && (r.LastAutoSync is null || now - r.LastAutoSync >= interval)).ToList();
        if (due.Count == 0)
        {
            return;
        }

        Interlocked.Increment(ref _autoSyncRuns);
        try
        {
            // No more at once than the network takes, one slot left for a click: a repository waiting in line would hold its
            // gate (spinner, commit locked, no status) for as long as the others take – minutes offline (review 0.4.0, A3).
            // Each sets its LastAutoSync when it starts, so the next intervals spread out by themselves.
            await EachAsync(due, MaxParallelNetwork - 1, async (repo, token) =>
            {
                await AutoSyncAsync(repo, token);
                return true;
            }, ct);
        }
        finally
        {
            Interlocked.Decrement(ref _autoSyncRuns);
            AutoSyncRunEnded?.Invoke();
        }
    }

    /// <summary>
    /// Fetch, then – with auto-pull and only if <see cref="PullCheck"/> finds nothing against it – fast-forward. Never a
    /// merge commit or rebase; changed files stay, git refuses if the fast-forward would touch them.
    /// </summary>
    public async Task AutoSyncAsync(RepoState repo, CancellationToken ct)
    {
        if (!await repo.Gate.WaitAsync(0, ct))
        {
            return; // busy: the next tick tries again
        }

        try
        {
            await AutoSyncLockedAsync(repo, ct);
        }
        finally
        {
            repo.Gate.Release();
            Notify();
        }

        await RefreshWorktreesAsync(repo, ct);
    }

    private async Task AutoSyncLockedAsync(RepoState repo, CancellationToken ct)
    {
        repo.LastAutoSync = time.GetUtcNow();
        var behindBefore = repo.Status?.Behind ?? 0;
        var fetched = await RunLockedAsync(repo, SyncText.Op_AutoFetch, network: true,
            c => git.FetchAsync(repo.Path, GitCallMode.Background, c),
            () => repo.Status is { HasUpstream: true } s && s.Behind > behindBefore && !repo.Entry.AutoPull
                ? new ActivityNote(TextFormat.Format(SyncText.NewOnUpstream, Commits(s.Behind), s.Upstream), ActivityKind.NewCommits)
                : null,
            auto: true, ct);
        if (!fetched)
        {
            return; // the reason a pull was skipped stays: a flaky network must not log it again after every fetch (A2)
        }

        if (!repo.Entry.AutoPull || repo.Status is not { Behind: > 0 } status)
        {
            repo.AutoPullBlocked = null;
            repo.LastAutoError = null;
            return;
        }

        var blocker = PullCheck.Blocker(status, repo.Operation);
        if (blocker is not null && blocker != repo.AutoPullBlocked)
        {
            Log(repo.Name, TextFormat.Format(SyncText.AutoPullSkipped, blocker), ActivityKind.Skipped, auto: true, repo.Path);
        }

        repo.AutoPullBlocked = blocker;
        if (blocker is not null)
        {
            repo.LastAutoError = null;
            return;
        }

        var before = status.Head;
        ActivityNote? pulled = null;
        if (await RunLockedAsync(repo, SyncText.Op_AutoPull, network: true, async c =>
            {
                var result = await git.FastForwardAsync(repo.Path, GitCallMode.Background, c);
                pulled = result.Success ? await PulledTextAsync(repo.Path, before, c) : null;
                return result;
            }, () => pulled, auto: true, ct))
        {
            repo.LastAutoError = null;
        }
    }

    // ---------- deleting branches (WP-08, ADR 0017) ----------

    /// <summary>
    /// What deleting the local branch <paramref name="branch"/> would mean, read now: whether it may go and which of its
    /// commits only it has. For the question before a single deletion; only reads.
    /// </summary>
    public Task<BranchCleanup> InspectBranchAsync(RepoState repo, BranchInfo branch, CancellationToken ct) => Task.Run(async () =>
    {
        if (branch.IsRemote)
        {
            throw new ArgumentException("Only a local branch is inspected.", nameof(branch));
        }

        var context = await BranchContextAsync(repo, ct);
        return new BranchCleanup(repo, context.DefaultBranch, [await BranchCandidateAsync(repo, branch.Name, branch, context, null, ct)]);
    }, ct);

    /// <summary>
    /// The local branches of <paramref name="repo"/> that look done: upstream gone, contained in the remote's default branch,
    /// or with all their changes in it (a squash merge). The default branch's own local branch and a branch on its very commit
    /// (just created) are not listed. Only reads.
    /// </summary>
    public Task<BranchCleanup> FindBranchCleanupAsync(RepoState repo, CancellationToken ct) => Task.Run(async () =>
    {
        var context = await BranchContextAsync(repo, ct);
        var candidates = new List<BranchCandidate>();
        foreach (var branch in await git.BranchesAsync(repo.Path, null, ct))
        {
            if (branch.IsRemote || branch.Name == context.DefaultName)
            {
                continue;
            }

            var candidate = await BranchCandidateAsync(repo, branch.Name, branch, context, null, ct);
            if (candidate.Gone || (candidate.Merge != BranchMerge.Unmerged && candidate.Tip != context.DefaultCommit))
            {
                candidates.Add(candidate);
            }
        }

        return new BranchCleanup(repo, context.DefaultBranch, candidates);
    }, ct);

    /// <summary>
    /// <see cref="FindBranchCleanupAsync"/> over every repository on the board (decision of the user, 2026-11-29), at most
    /// <see cref="MaxParallelReads"/> at once: the repositories with something to clean up or with an origin but no
    /// origin/HEAD, in the board's order. Repositories that share their refs – a linked worktree added before WP-04 – are read
    /// once, as the main worktree if it is on the board. A repository git fails in is left out; the log says why.
    /// </summary>
    public async Task<IReadOnlyList<BranchCleanup>> FindAllBranchCleanupAsync(CancellationToken ct)
    {
        var repos = _repos.Where(r => !r.Missing && IsRepository(r.Path)).ToList();
        var commonDirs = new System.Collections.Concurrent.ConcurrentDictionary<RepoState, string?>();
        await EachAsync(repos, MaxParallelReads, async (repo, c) => commonDirs[repo] = await git.CommonDirAsync(repo.Path, c), ct, readOnly: true);

        // One repository per git folder, the main worktree where it is on the board – its gate then deletes, and its row is
        // read again – else the first in the board's order (code review WP-08).
        var chosen = repos.Where(r => commonDirs.GetValueOrDefault(r) is not { } dir
            || ReferenceEquals(r, repos.Where(o => commonDirs.GetValueOrDefault(o) is { } other && Paths.Same(other, dir))
                .OrderByDescending(o => Path.GetDirectoryName(Paths.Full(dir)) is { } top && Paths.Same(top, o.Path))
                .First())).ToList();

        var found = new System.Collections.Concurrent.ConcurrentDictionary<RepoState, (BranchCleanup Cleanup, bool HasOrigin)>();
        await EachAsync(chosen, MaxParallelReads, async (repo, c) => found[repo] =
            (await FindBranchCleanupAsync(repo, c), (await git.RemotesAsync(repo.Path, c)).Contains("origin")), ct, readOnly: true);

        // A repository with an origin but no origin/HEAD stays in the list without candidates: its note says why nothing
        // merged can be found there, as for one repository.
        return [.. chosen.Where(found.ContainsKey).Select(r => found[r])
            .Where(f => f.Cleanup.Candidates.Count > 0 || (f.Cleanup.DefaultBranch is null && f.HasOrigin))
            .Select(f => f.Cleanup)];
    }

    /// <summary>Deletes branches one after the other, each checked again first (<see cref="DeleteBranchAsync"/>).</summary>
    public async Task DeleteBranchesAsync(IReadOnlyList<BranchCandidate> confirmed, CancellationToken ct)
    {
        foreach (var candidate in confirmed)
        {
            await DeleteBranchAsync(candidate, ct);
        }
    }

    /// <summary>
    /// Deletes a local branch the user confirmed (ADR 0017). Checked again inside the gate right before git runs: still on the
    /// commit the question showed, checked out nowhere, and no more of its commits only on it than the question named – a
    /// session may have committed meanwhile (review WP-04). The activity log keeps its commit id and how to get it back.
    /// </summary>
    public Task<bool> DeleteBranchAsync(BranchCandidate confirmed, CancellationToken ct)
    {
        var repo = confirmed.Repo;
        return RunAsync(repo, SyncText.Op_DeleteBranch, network: false, async c =>
        {
            if (!await git.IsBranchNameAsync(repo.Path, confirmed.Name, c))
            {
                return GitResult.Failed(TextFormat.Format(SyncText.InvalidBranchName, confirmed.Name));
            }

            var context = await BranchContextAsync(repo, c);
            var now = await BranchCandidateAsync(repo, confirmed.Name, null, context, null, c);
            if (now.Block is not null)
            {
                return GitResult.Failed(BranchBlockText(now));
            }

            if (now.Tip != confirmed.Tip)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.Branch_Moved, confirmed.Name));
            }

            // Only commits it would lose that the question did not name. More commits only on it alone are no loss when their
            // changes are in the default branch: a twin on the same squash-merged commit, deleted just before (code review WP-08).
            if (now.LosesCommits && (!confirmed.LosesCommits || now.OnlyHere > confirmed.OnlyHere))
            {
                return GitResult.Failed(TextFormat.Format(SyncText.Branch_MoreOnlyHere, confirmed.Name, Commits(now.OnlyHere)));
            }

            // branch -D takes no old value: between this check and git a ref update from elsewhere could slip in. Nothing commits
            // on a branch no worktree has checked out; what is left is an update-ref of another tool within milliseconds
            // (accepted, ADR 0017; code review WP-08).
            return await git.DeleteBranchAsync(repo.Path, confirmed.Name, c);
        }, () => Info(TextFormat.Format(SyncText.Branch_Deleted, confirmed.Name, confirmed.Tip[..7], confirmed.Tip)), ct);
    }

    /// <summary>
    /// What deleting the remote branch <paramref name="branch"/> (<c>origin/feat</c>) on its remote would mean, read now: its
    /// commit, the commits only it has, whether it is the remote's default branch. For the question; only reads. The
    /// problem instead when git cannot tell (code review WP-08).
    /// </summary>
    public Task<(RemoteBranchCandidate? Candidate, string? Problem)> InspectRemoteBranchAsync(RepoState repo, BranchInfo branch,
        CancellationToken ct) => Task.Run(async () =>
    {
        if (!branch.IsRemote)
        {
            throw new ArgumentException("Only a remote branch is deleted on its remote.", nameof(branch));
        }

        return await ReadRemoteBranchAsync(repo, branch.Name, ct);
    }, ct);

    private async Task<(RemoteBranchCandidate? Candidate, string? Problem)> ReadRemoteBranchAsync(RepoState repo, string fullName,
        CancellationToken ct)
    {
        var name = GitClient.LocalNameOf(fullName, await git.RemotesAsync(repo.Path, ct));
        if (name is null || !await git.IsBranchNameAsync(repo.Path, name, ct))
        {
            return (null, TextFormat.Format(SyncText.InvalidBranchName, fullName));
        }

        var remote = fullName[..^(name.Length + 1)];
        if (await git.CommitOfAsync(repo.Path, "refs/remotes/" + fullName, ct) is not { } tip)
        {
            return (null, TextFormat.Format(SyncText.Merge_BranchGone, fullName));
        }

        if (await git.CountOnlyOnRemoteAsync(repo.Path, fullName, ct) is not { } onlyHere)
        {
            return (null, TextFormat.Format(SyncText.Branch_Block_Unknown, fullName));
        }

        var isDefault = await git.DefaultBranchOfAsync(repo.Path, remote, ct) == fullName;
        return (new RemoteBranchCandidate(repo, fullName, remote, name, tip, onlyHere, isDefault), null);
    }

    /// <summary>
    /// Deletes a remote branch on its remote, interactively – the user may need to sign in. Checked inside the gate right
    /// before git runs (ADR 0017, code review WP-08): still on the commit the question showed – a fetch may have brought
    /// someone's commits meanwhile – and no more commits only on it than the question named; never the remote's default
    /// branch, and when no local <c>HEAD</c> names it (a remote from <c>remote add</c>) the server is asked. The push carries
    /// a lease on that same commit.
    /// </summary>
    public Task<bool> DeleteRemoteBranchAsync(RemoteBranchCandidate confirmed, CancellationToken ct)
    {
        var repo = confirmed.Repo;
        return RunAsync(repo, SyncText.Op_DeleteRemoteBranch, network: true, async c =>
        {
            var (now, problem) = await ReadRemoteBranchAsync(repo, confirmed.Name, c);
            if (now is null)
            {
                return GitResult.Failed(problem!);
            }

            if (now.IsDefault)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.Branch_RemoteDefault, confirmed.Name));
            }

            if (now.Tip != confirmed.Tip)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.Branch_Moved, confirmed.Name));
            }

            if (now.OnlyHere > confirmed.OnlyHere)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.Branch_MoreOnlyHere, confirmed.Name, Commits(now.OnlyHere)));
            }

            // Always the server too: a remote from "remote add" has no local HEAD, and a local one can be stale – after the
            // server renamed master to main it still names the deleted origin/master (second review pass WP-08). It is a network
            // round trip right before the push anyway.
            var serverDefault = await git.ServerDefaultBranchAsync(repo.Path, now.Remote, c);
            if (serverDefault is null)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.Branch_RemoteDefaultUnknown, now.Remote));
            }

            if (serverDefault == now.Branch)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.Branch_RemoteDefault, confirmed.Name));
            }

            return await git.DeleteRemoteBranchAsync(repo.Path, now.Remote, now.Branch, confirmed.Tip, c);
        }, () => Info(TextFormat.Format(SyncText.Branch_RemoteDeleted, confirmed.Name, confirmed.Tip[..7], confirmed.Remote, confirmed.Tip,
            confirmed.Branch)), ct);
    }

    /// <summary>The question's sentence for a remote branch that must stay, or null.</summary>
    public static string? RemoteBlockText(RemoteBranchCandidate candidate) =>
        candidate.IsDefault ? TextFormat.Format(SyncText.Branch_RemoteDefault, candidate.Name) : null;

    /// <summary>What stops a deletion, as a sentence – also the reason the question shows.</summary>
    public static string BranchBlockText(BranchCandidate candidate) => candidate.Block switch
    {
        BranchBlock.Current => TextFormat.Format(SyncText.Branch_Block_Current, candidate.Name),
        BranchBlock.CheckedOut => TextFormat.Format(SyncText.Branch_Block_CheckedOut, candidate.Name, candidate.CheckedOutAt),
        _ => TextFormat.Format(SyncText.Branch_Block_Unknown, candidate.Name),
    };

    /// <summary>
    /// What a branch's candidate is measured against: the remote's default branch, and which worktree has which branch checked
    /// out (null if git could not tell – every branch is <see cref="BranchBlock.Unknown"/> then).
    /// </summary>
    private sealed record BranchContext(string? DefaultBranch, string? DefaultCommit, string? DefaultName,
        IReadOnlyList<WorktreeInfo>? Worktrees);

    private async Task<BranchContext> BranchContextAsync(RepoState repo, CancellationToken ct)
    {
        var target = await git.DefaultBranchAsync(repo.Path, ct);
        var commit = target is null ? null : await git.CommitOfAsync(repo.Path, "refs/remotes/" + target, ct);
        var name = target?[(target.IndexOf('/', StringComparison.Ordinal) + 1)..]; // origin/main -> main
        if (await git.WorktreesAsync(repo.Path, ct) is not { } worktrees)
        {
            return new BranchContext(target, commit, name, null);
        }

        // A worktree in the middle of a rebase is detached for "worktree list", but git still refuses to delete the branch it
        // rebases: that one counts as checked out there (code review WP-08). Never on another host's share (review 0.4.0, A9).
        var list = new List<WorktreeInfo>(worktrees.Count);
        foreach (var worktree in worktrees)
        {
            var rebasing = worktree.Branch is null && !worktree.IsBare && (!Paths.IsShare(worktree.Path) || Paths.IsShare(repo.Path))
                && Directory.Exists(worktree.Path) && await git.GitDirAsync(worktree.Path, ct) is { } gitDir
                    ? OperationInfo.Read(gitDir)?.Branch
                    : null;
            list.Add(rebasing is null ? worktree : worktree with { Branch = rebasing });
        }

        return new BranchContext(target, commit, name, list);
    }

    /// <param name="info">The branch as the list read it (upstream, gone); null when only the check inside the gate needs it.</param>
    /// <param name="leaving">A worktree about to be removed with its branch: that it has the branch checked out does not count.</param>
    private async Task<BranchCandidate> BranchCandidateAsync(RepoState repo, string name, BranchInfo? info, BranchContext context,
        string? leaving, CancellationToken ct)
    {
        var tip = await git.CommitOfAsync(repo.Path, "refs/heads/" + name, ct);
        var onlyHere = tip is null ? null : await git.CountOnlyOnAsync(repo.Path, name, ct);
        var merge = BranchMerge.Unmerged;
        if (tip is not null && context.DefaultCommit is { } target)
        {
            if (await git.IsAncestorAsync(repo.Path, tip, target, ct) == true)
            {
                merge = BranchMerge.Merged;
            }
            else if (onlyHere > 0 && await git.IsContentInAsync(repo.Path, tip, target, ct) == true)
            {
                merge = BranchMerge.ContentMerged;
            }
        }

        BranchBlock? block = tip is null || onlyHere is null || context.Worktrees is null ? BranchBlock.Unknown : null;
        var at = context.Worktrees?.FirstOrDefault(w => w.Branch == name && !(leaving is not null && SamePath(w.Path, leaving)))?.Path;
        if (at is not null)
        {
            block = SamePath(at, repo.Path) ? BranchBlock.Current : BranchBlock.CheckedOut;
        }

        return new BranchCandidate(repo, name, tip ?? "", info?.Upstream, info?.Gone ?? false, merge, onlyHere ?? 0, block, at);
    }

    // ---------- worktrees (WP-04, ADR 0010) ----------

    /// <summary>
    /// What removing <paramref name="worktree"/> would mean, read now: whether it may go, the ignored files git would delete
    /// with it, and whether its branch could go too (WP-08). For the question before a single removal; only reads.
    /// </summary>
    public Task<WorktreeCandidate> InspectWorktreeAsync(RepoState worktree, CancellationToken ct) => Task.Run(async () =>
    {
        var main = worktree.MainRepo ?? throw new ArgumentException("Only a linked worktree can be removed.", nameof(worktree));
        var branches = (await git.BranchesAsync(main.Path, null, ct)).Where(b => !b.IsRemote).ToDictionary(b => b.Name, StringComparer.Ordinal);
        return await InspectAsync(worktree, null, await StatusOfAsync(worktree, ct), await BranchContextAsync(main, ct), branches, ct);
    }, ct);

    /// <summary>
    /// The worktrees of <paramref name="repo"/> that look done (decision of the user): branch merged into the remote's
    /// default branch, upstream gone, detached on a commit the default branch contains, folder gone. A worktree on the
    /// default branch's very commit, or on a branch never pushed, is not merged but new – a session that just started
    /// (proposal, not confirmed). Only reads.
    /// </summary>
    public Task<WorktreeCleanup> FindCleanupAsync(RepoState repo, CancellationToken ct) => Task.Run(async () =>
    {
        var target = await git.DefaultBranchAsync(repo.Path, ct);
        // The full ref: a local branch called "origin/main" wins over the remote branch for a short name (second review pass WP-08).
        var targetCommit = target is null ? null : await git.CommitOfAsync(repo.Path, "refs/remotes/" + target, ct);
        var targetName = target?[(target.IndexOf('/', StringComparison.Ordinal) + 1)..]; // origin/main -> main
        var branches = (await git.BranchesAsync(repo.Path, null, ct)).Where(b => !b.IsRemote).ToDictionary(b => b.Name, StringComparer.Ordinal);
        var context = await BranchContextAsync(repo, ct);
        var candidates = new List<WorktreeCandidate>();
        foreach (var worktree in repo.Worktrees)
        {
            var status = await StatusOfAsync(worktree, ct);
            var branch = status is not null ? status.Branch : worktree.Worktree?.Branch;
            var head = status is not null ? status.Head : worktree.Worktree?.Head;
            var info = branch is null ? null : branches.GetValueOrDefault(branch);
            WorktreeReason? reason = null;
            if (!Directory.Exists(worktree.Path))
            {
                reason = WorktreeReason.FolderMissing;
            }
            else if (info is { Gone: true })
            {
                reason = WorktreeReason.UpstreamGone;
            }
            // A branch never pushed whose commit the default branch contains has nothing of its own yet – a session that
            // started before the default branch moved on – rather than being merged. The default branch's own worktree
            // ("main" behind origin/main) is never done (review WP-04).
            else if (targetCommit is not null && head is not null && head != targetCommit
                && (branch is null || (info?.Upstream is { } upstream && upstream != target && branch != targetName))
                && await git.IsAncestorAsync(repo.Path, head, targetCommit, ct) == true)
            {
                reason = branch is null ? WorktreeReason.DetachedMerged : WorktreeReason.Merged;
            }

            if (reason is not null)
            {
                candidates.Add(await InspectAsync(worktree, reason, status, context, branches, ct));
            }
        }

        return new WorktreeCleanup(target, candidates);
    }, ct);

    /// <summary>A worktree folder that lost its .git has no status of its own – git would answer for the repository around it (second review pass R1).</summary>
    private async Task<RepoStatus?> StatusOfAsync(RepoState worktree, CancellationToken ct) =>
        IsRepository(worktree.Path) ? (await git.StatusAsync(worktree.Path, ct)).Status : null;

    /// <param name="context">The main repository's default branch and worktrees, for the worktree's branch (WP-08).</param>
    /// <param name="branches">The main repository's local branches by name.</param>
    private async Task<WorktreeCandidate> InspectAsync(RepoState worktree, WorktreeReason? reason, RepoStatus? status,
        BranchContext context, IReadOnlyDictionary<string, BranchInfo> branches, CancellationToken ct)
    {
        if (await BlockAsync(worktree, status, ct) is { } block)
        {
            return new(worktree, reason, block, []);
        }

        // Its branch, as it would be once the worktree is gone: whether it may go too (WP-08, decision of the user).
        var branchName = status is not null ? status.Branch : worktree.Worktree?.Branch;
        var branch = branchName is not null && branches.TryGetValue(branchName, out var info)
            ? await BranchCandidateAsync(worktree.MainRepo!, branchName, info, context, worktree.Path, ct)
            : null;
        if (!Directory.Exists(worktree.Path))
        {
            return new(worktree, reason, null, [], branch);
        }

        // Without the list of what git would delete unasked, no removal (ADR 0010).
        return await git.IgnoredAsync(worktree.Path, ct) is { } ignored
            ? new(worktree, reason, null, ignored, branch)
            : new(worktree, reason, WorktreeBlock.Unknown, []);
    }

    /// <summary>
    /// Why <paramref name="worktree"/> must stay right now, or null. Asked when the question opens and again just before git
    /// removes it (review WP-04: a rebase started in between, a detached HEAD's own commits).
    /// </summary>
    private async Task<WorktreeBlock?> BlockAsync(RepoState worktree, RepoStatus? status, CancellationToken ct)
    {
        if (worktree.Worktree?.IsLocked == true)
        {
            return WorktreeBlock.Locked;
        }

        string? detachedHead;
        if (Directory.Exists(worktree.Path))
        {
            if (status is null || await git.GitDirAsync(worktree.Path, ct) is not { } gitDir)
            {
                return WorktreeBlock.Unknown;
            }

            if (!status.IsClean)
            {
                return WorktreeBlock.Changes;
            }

            if (GitClient.OperationIn(gitDir) is not null)
            {
                return WorktreeBlock.Operation;
            }

            detachedHead = status.IsDetached ? status.Head : null;
        }
        else
        {
            detachedHead = worktree.Worktree is { Branch: null, Head: { } head } ? head : null;
        }

        // A detached HEAD may hold commits no branch has; its reflog goes with the worktree, and with it the last trace.
        return detachedHead is not null && await git.CountUnreferencedAsync(worktree.MainRepo!.Path, detachedHead, ct) is not 0
            ? WorktreeBlock.UnreferencedCommits
            : null;
    }

    /// <summary>What stops a removal, as a sentence – also the reason the question shows.</summary>
    public static string BlockText(WorktreeBlock block) => block switch
    {
        WorktreeBlock.Changes => SyncText.Worktree_Block_Changes,
        WorktreeBlock.Locked => SyncText.Worktree_Block_Locked,
        WorktreeBlock.Operation => SyncText.Worktree_Block_Operation,
        WorktreeBlock.UnreferencedCommits => SyncText.Worktree_Block_UnreferencedCommits,
        _ => SyncText.Worktree_Block_Unknown,
    };

    /// <summary>
    /// Removes linked worktrees one after the other – folder and git's data, never with <c>--force</c> (ADR 0010). Each is
    /// checked again first: whatever the question showed, one that must stay now stays, and so does one with an ignored file
    /// the user has not seen. Its branch stays unless the user ticked it (<paramref name="withBranch"/>, WP-08).
    /// </summary>
    /// <param name="withBranch">The worktrees whose branch goes too – only one that loses no commits
    /// (<see cref="WorktreeCandidate.CanDeleteBranch"/>), checked again as <see cref="DeleteBranchAsync"/>.</param>
    public async Task RemoveWorktreesAsync(IReadOnlyList<WorktreeCandidate> confirmed, CancellationToken ct,
        IReadOnlyCollection<RepoState>? withBranch = null)
    {
        foreach (var candidate in confirmed)
        {
            await RemoveWorktreeAsync(candidate, ct, withBranch?.Contains(candidate.Worktree) == true);
        }
    }

    /// <inheritdoc cref="RemoveWorktreesAsync"/>
    public async Task<bool> RemoveWorktreeAsync(WorktreeCandidate confirmed, CancellationToken ct, bool withBranch = false)
    {
        var worktree = confirmed.Worktree;
        if (worktree.MainRepo is not { } main)
        {
            throw new ArgumentException("Only a linked worktree can be removed.", nameof(confirmed));
        }

        if (withBranch && !confirmed.CanDeleteBranch)
        {
            throw new ArgumentException("Only a branch that loses no commits goes with its worktree.", nameof(withBranch));
        }

        var branch = withBranch ? null : worktree.Status?.Branch ?? worktree.Worktree?.Branch;
        var removed = await RunAsync(worktree, SyncText.Op_RemoveWorktree, network: false, async c =>
        {
            if (await BlockAsync(worktree, await StatusOfAsync(worktree, c), c) is { } block)
            {
                return GitResult.Failed(BlockText(block));
            }

            if (Directory.Exists(worktree.Path)
                && (await git.IgnoredAsync(worktree.Path, c) is not { } ignored || ignored.Except(confirmed.Ignored, StringComparer.Ordinal).Any()))
            {
                return GitResult.Failed(SyncText.Worktree_IgnoredChanged);
            }

            return await git.RemoveWorktreeAsync(main.Path, worktree.Path, c);
        }, () => Info(branch is null
            ? TextFormat.Format(SyncText.Worktree_Removed, worktree.Path)
            : TextFormat.Format(SyncText.Worktree_RemovedBranchStays, worktree.Path, branch)), ct);

        if (removed)
        {
            main.RemoveWorktree(worktree);
            Notify();
            if (withBranch)
            {
                await DeleteBranchAsync(confirmed.Branch!, ct); // refreshes the main repository
            }
            else
            {
                await RefreshAsync(main, ct);
            }
        }

        return removed;
    }

    /// <summary>
    /// The main worktree when <paramref name="root"/> is a linked worktree; null otherwise. Only a linked worktree's git
    /// folder holds <c>commondir</c>: for a submodule or a separate git folder, git lists the git folder itself as the main
    /// worktree (review WP-04) – also for a linked worktree of those, so the main worktree must be a work tree itself (second
    /// review pass).
    /// </summary>
    private async Task<string?> MainOfLinkedWorktreeAsync(string root, CancellationToken ct) =>
        await git.GitDirAsync(root, ct) is { } gitDir && File.Exists(Path.Combine(gitDir, "commondir"))
        && await git.WorktreesAsync(root, ct) is [{ IsBare: false } main, ..] && Path.Exists(Path.Combine(main.Path, ".git"))
            ? main.Path
            : null;

    /// <summary>
    /// The linked worktrees of a repository on the board, keeping the state of those it knew. Only for the main worktree: a
    /// linked one added before WP-04 shows none.
    /// </summary>
    private async Task ReadWorktreesAsync(RepoState repo, CancellationToken ct)
    {
        var known = repo.Worktrees;
        if (await git.WorktreesAsync(repo.Path, ct) is not { } list)
        {
            return; // keep the last list
        }

        if (list is not [{ IsBare: false } main, ..] || !SamePath(main.Path, repo.Path))
        {
            repo.ReplaceWorktrees(known, []);
            return;
        }

        // A worktree on a network share of another host only for a repository on a share itself: every status there would
        // send a sign-in to that host, and the entry came from a file in the repository, not from the user (review 0.4.0, A9).
        ImmutableList<RepoState> next = [.. list.Skip(1).Where(w => !w.IsBare && (!Paths.IsShare(w.Path) || Paths.IsShare(repo.Path))).Select(info =>
        {
            var worktree = known.FirstOrDefault(w => SamePath(w.Path, info.Path)) ?? new RepoState(new RepoEntry(info.Path), repo);
            worktree.Worktree = info;
            return worktree;
        })];

        // The same worktrees keep the same list: the file watchers rebuild their map only when it changed (review WP-03).
        if (!next.SequenceEqual(known))
        {
            repo.ReplaceWorktrees(known, next);
        }
    }

    /// <summary>A worktree root: <c>.git</c> as a folder, or as a file in a linked worktree or submodule.</summary>
    private static bool IsRepository(string path) => Path.Exists(Path.Combine(path, ".git"));

    private static bool SamePath(string a, string b) => Paths.Same(a, b);


    // ---------- plumbing ----------

    private async Task<bool> RunAsync(RepoState repo, string label, bool network, Func<CancellationToken, Task<GitResult>> operation,
        Func<ActivityNote?>? success, CancellationToken ct)
    {
        await repo.Gate.WaitAsync(ct);
        bool succeeded;
        try
        {
            succeeded = await RunLockedAsync(repo, label, network, operation, success, auto: false, ct);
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
        var repeated = auto && error is not null && error == repo.LastAutoError;
        if (auto && error is not null)
        {
            repo.LastAutoError = error;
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
