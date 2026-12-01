using System.Collections.Immutable;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.Core.Sync;
using RepoBoard.Core.IO;
using Microsoft.Extensions.Logging;

namespace RepoBoard.Core.Board;

public sealed partial class BoardService
{
    // ---------- auto-sync (ADR 0003) ----------

    /// <summary>
    /// Syncs every repository whose interval has passed; nothing while paused. Called by <see cref="AutoSyncService"/> on
    /// each tick.
    /// </summary>
    public async Task AutoSyncDueAsync(CancellationToken ct)
    {
        if (_autoSyncPaused || _closing)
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

        bool fetched;
        try
        {
            // A run offline takes minutes: what the user paused, switched off or removed meanwhile stays alone – the list of
            // due repositories was made before (review 0.5.0, A9, reproduced).
            if (_autoSyncPaused || _closing || !repo.AutoSyncOn || !_repos.Contains(repo))
            {
                return;
            }

            fetched = await AutoSyncLockedAsync(repo, ct);
        }
        finally
        {
            repo.Gate.Release();
            Notify();
        }

        // Only after a fetch: skipped for a busy family or network, it read every worktree on every tick (review 1.3.0, A16).
        if (fetched)
        {
            await RefreshWorktreesAsync(repo, ct);
        }
    }

    /// <summary>Fetch and, with auto-pull, fast-forward; false if nothing was fetched (skipped for the network).</summary>
    private async Task<bool> AutoSyncLockedAsync(RepoState repo, CancellationToken ct)
    {
        // A push of a worktree waiting for a sign-in, or "Fetch all" on every slot: waiting here held this repository's gate
        // meanwhile – "Auto-fetch" for minutes, commit locked, no status (review 0.5.0, A15). Not due-marked: the next tick
        // tries again. A slot taken right after this look only means the old wait.
        if (repo.FamilyNetwork.CurrentCount == 0 || _network.CurrentCount == 0)
        {
            return false;
        }

        repo.LastAutoSync = time.GetUtcNow();
        var behindBefore = repo.Status?.Behind ?? 0;
        // With auto-pull the upstream's remote first and alone: with fetch --all a second remote that did not answer failed
        // the fetch, and the fast-forward never ran (review 1.3.0, A6, reproduced). The others come after it.
        // Asked only of a folder that is a repository: without its .git git read the repository around it (review 0.4.0, A6;
        // code review R3) – RunLockedAsync then says it is none.
        var remote = repo.Entry.AutoPull && IsRepository(repo.Path) ? await git.UpstreamRemoteAsync(repo.Path, ct) : null;
        var fetched = await RunLockedAsync(repo, SyncText.Op_AutoFetch, network: true,
            c => remote is null ? git.FetchAsync(repo.Path, GitCallMode.Background, c) : git.FetchRemoteAsync(repo.Path, remote, GitCallMode.Background, c),
            () => repo.Status is { HasUpstream: true } s && s.Behind > behindBefore && !repo.Entry.AutoPull
                ? new ActivityNote(TextFormat.Format(SyncText.NewOnUpstream, Commits(s.Behind), s.Upstream), ActivityKind.NewCommits)
                : null,
            auto: true, ct);
        if (!fetched)
        {
            return true; // the reason a pull was skipped stays: a flaky network must not log it again after every fetch (A2)
        }

        if (!repo.Entry.AutoPull || repo.Status is not { Behind: > 0 })
        {
            repo.AutoPullBlocked = null;
        }
        else if (!await AutoPullAsync(repo, ct))
        {
            return true; // its failure is the last one now
        }

        // The other remotes, for the board – the pull above did not wait for them; a failure is said once (LastAutoError).
        // Only those: --all fetched the upstream's remote a second time with every tick (code review R3) – and only those
        // --all fetches, not one the user took out with skipFetchAll (second pass).
        if (remote is not null && !_closing
            && (await git.RemotesForAllAsync(repo.Path, ct)).Where(r => r != remote).ToList() is { Count: > 0 } others
            && !await RunLockedAsync(repo, SyncText.Op_AutoFetch, network: true, c => git.FetchRemotesAsync(repo.Path, others, GitCallMode.Background, c),
                null, auto: true, ct))
        {
            return true;
        }

        repo.LastAutoError = null; // all went well: the same failure later is news again
        return true;
    }

    /// <summary>The fast-forward of auto-pull, if <see cref="PullPlanAsync"/> finds nothing against it; false if git failed.</summary>
    private async Task<bool> AutoPullAsync(RepoState repo, CancellationToken ct)
    {
        // An ignored file on the way, a revert another session stopped: skipped like any other reason, never overwritten in
        // the background (review 0.5.0, A4). Read now, not from the last status.
        var (plan, failed) = await PullPlanAsync(repo, ct, GitCallMode.Background);
        var blocker = plan is null ? failed!.Message : plan.Blocker;
        if (plan is { UpToDate: true })
        {
            repo.AutoPullBlocked = null;
            return true;
        }

        if (blocker is not null && blocker != repo.AutoPullBlocked)
        {
            Log(repo.Name, TextFormat.Format(SyncText.AutoPullSkipped, blocker), ActivityKind.Skipped, auto: true, repo.Path);
        }

        repo.AutoPullBlocked = blocker;
        // The exit began during the checks – the gate is held but no operation shows, so the exit did not wait for it: no
        // fast-forward starts now (review 1.3.0, A14).
        if (blocker is not null || _closing)
        {
            return true;
        }

        var before = plan!.Status.Head;
        ActivityNote? pulled = null;
        return await RunLockedAsync(repo, SyncText.Op_AutoPull, network: true, async c =>
            {
                // Once started, only git's own time limit ends it: the stop at exit cancelled it at once, and git ended mid-checkout
                // left a half-updated worktree and index.lock (review 0.5.0, A5). Waiting for the gate and the network stays cancellable.
                var result = await git.FastForwardAsync(repo.Path, plan.Upstream!, GitCallMode.Background, CancellationToken.None);
                pulled = result.Success ? await PulledTextAsync(repo.Path, before, CancellationToken.None) : null;
                return result;
            }, () => pulled, auto: true, ct);
    }
}
