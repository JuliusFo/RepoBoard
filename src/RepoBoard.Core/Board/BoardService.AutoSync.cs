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

        try
        {
            // A run offline takes minutes: what the user paused, switched off or removed meanwhile stays alone – the list of
            // due repositories was made before (review 0.5.0, A9, reproduced).
            if (_autoSyncPaused || _closing || !repo.AutoSyncOn || !_repos.Contains(repo))
            {
                return;
            }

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
        // A push of a worktree waiting for a sign-in, or "Fetch all" on every slot: waiting here held this repository's gate
        // meanwhile – "Auto-fetch" for minutes, commit locked, no status (review 0.5.0, A15). Not due-marked: the next tick
        // tries again. A slot taken right after this look only means the old wait.
        if (repo.FamilyNetwork.CurrentCount == 0 || _network.CurrentCount == 0)
        {
            return;
        }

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
        string? upstream = null;
        if (blocker is null)
        {
            // An ignored file on the way: skipped like any other reason, never overwritten in the background (review 0.5.0, A4).
            (upstream, var blocked) = await CheckFastForwardAsync(repo, ct);
            blocker = blocked?.Message;
        }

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
                // Once started, only git's own time limit ends it: the stop at exit cancelled it at once, and git ended mid-checkout
                // left a half-updated worktree and index.lock (review 0.5.0, A5). Waiting for the gate and the network stays cancellable.
                var result = await git.FastForwardAsync(repo.Path, upstream!, GitCallMode.Background, CancellationToken.None);
                pulled = result.Success ? await PulledTextAsync(repo.Path, before, CancellationToken.None) : null;
                return result;
            }, () => pulled, auto: true, ct))
        {
            repo.LastAutoError = null;
        }
    }
}
