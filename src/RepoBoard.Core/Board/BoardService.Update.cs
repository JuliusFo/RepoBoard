using System.Collections.Concurrent;
using System.Collections.Immutable;
using RepoBoard.Core.Git;
using RepoBoard.Core.IO;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.Core.Sync;

namespace RepoBoard.Core.Board;

/// <summary>What "Update all" did with one repository (WP-11).</summary>
public enum UpdateOutcome
{
    /// <summary>Fast-forwarded to its upstream.</summary>
    Updated,

    /// <summary>Fetched; nothing new on the upstream.</summary>
    UpToDate,

    /// <summary>Left alone for a reason <see cref="PullCheck"/> gives, an ignored file or a local change in the way.</summary>
    Skipped,

    /// <summary>git failed: the fetch (offline, a sign-in), or the fast-forward for another reason.</summary>
    Failed,
}

/// <param name="Text">What happened, for the list: commits pulled, the reason it was skipped, git's message.</param>
public sealed record UpdateResult(RepoState Repo, UpdateOutcome Outcome, string Text);

public sealed partial class BoardService
{
    // ---------- fetch and update many (WP-11) ----------

    /// <summary>"Fetch" of a group: like "Fetch all" (<see cref="FetchAllAsync"/>), for these repositories.</summary>
    public Task FetchManyAsync(IEnumerable<RepoState> repos, CancellationToken ct) =>
        EachAsync(repos.Where(r => !r.Missing && !r.IsWorktree), MaxParallelNetwork, FetchAsync, ct);

    /// <summary>
    /// "Update all" – of the board or of a group: each repository fetched and fast-forwarded by the rules of a pull
    /// (<see cref="PullCheck"/>, nothing ignored in the way; ADR 0003) and only where no local change is in the way, the
    /// others left alone with the reason. No more at once
    /// than the network takes (as <see cref="FetchAllAsync"/>). The results in the order of <paramref name="repos"/>.
    /// </summary>
    public async Task<IReadOnlyList<UpdateResult>> UpdateManyAsync(IEnumerable<RepoState> repos, CancellationToken ct)
    {
        List<RepoState> list = [.. repos.Where(r => !r.IsWorktree)];
        var results = new ConcurrentDictionary<RepoState, UpdateResult>();
        await EachAsync(list, MaxParallelNetwork, async (repo, c) => results[repo] = await UpdateAsync(repo, c), ct);
        // A surprise EachAsync caught has no result: its row shows the failure.
        return [.. list.Select(r => results.TryGetValue(r, out var result)
            ? result
            : new UpdateResult(r, UpdateOutcome.Failed, r.Error ?? SyncText.Pick_Unknown))];
    }

    private async Task<UpdateResult> UpdateAsync(RepoState repo, CancellationToken ct)
    {
        if (repo.Missing)
        {
            return new(repo, UpdateOutcome.Skipped, SyncText.Update_Missing);
        }

        UpdateResult? outcome = null;
        bool succeeded;
        await repo.Gate.WaitAsync(ct);
        try
        {
            // Decided before a network slot is taken (code review WP-11, K3): RepoBoard ending starts nothing more – the exit
            // waits only for what runs (review 0.5.0, A5; code review WP-11, M2) –, and without a branch or upstream there is
            // nothing to fetch for. A folder that lost its .git since the last status gets no git call: git would read the
            // repository around it (review 0.4.0, A6; code review WP-11, K-a).
            var missing = !_closing && !IsRepository(repo.Path);
            var (first, _) = _closing || missing ? (null, null!) : await git.StatusAsync(repo.Path, ct);
            var early = _closing ? SyncText.Update_Closing
                : missing ? SyncText.Update_Missing
                : first is { IsDetached: true } ? SyncText.Blocker_Detached
                : first is { HasUpstream: false } ? SyncText.Blocker_NoUpstream
                : null;
            if (early is not null)
            {
                if (missing)
                {
                    // The row says so too, not only the list: no git call for a folder without .git (code review WP-11, K-d).
                    await RefreshCoreAsync(repo, ct);
                }

                Log(repo.Name, TextFormat.Format(SyncText.Update_Skipped, early), ActivityKind.Skipped, path: repo.Path);
                return new(repo, UpdateOutcome.Skipped, early);
            }

            succeeded = await RunLockedAsync(repo, SyncText.Op_Update, network: true, async c =>
            {
                // The wait for a network slot can outlast the start of the exit: no fetch then – it may ask for credentials,
                // and the exit waits for it (code review WP-11, K-b).
                if (_closing)
                {
                    outcome = new(repo, UpdateOutcome.Skipped, SyncText.Update_Closing);
                    return Ok;
                }

                if (await git.UpstreamRemoteAsync(repo.Path, c) is not { } remote)
                {
                    outcome = new(repo, UpdateOutcome.Skipped, SyncText.Blocker_NoUpstream);
                    return Ok;
                }

                var fetched = await git.FetchRemoteAsync(repo.Path, remote, GitCallMode.Interactive, c);
                if (!fetched.Success)
                {
                    return fetched;
                }

                var (plan, failed) = await PullPlanAsync(repo, c);
                if (plan is null)
                {
                    return failed!;
                }

                if (plan.UpToDate)
                {
                    outcome = new(repo, UpdateOutcome.UpToDate, SyncText.AlreadyUpToDate);
                    return Ok;
                }

                var (status, upstream) = (plan.Status, plan.Upstream);
                var blocker = _closing ? SyncText.Update_Closing : plan.Blocker;

                // A local change in the way: git would refuse anyway, and the change stays – said as a reason, not as a
                // failure (decision of the user, 2026-11-30). A change elsewhere does not keep the update out.
                if (blocker is null && await git.PathsToAsync(repo.Path, upstream!, c) is { } incoming
                    && PullCheck.LocalChangeInTheWay(status, incoming, Paths.Comparison) is { } changed)
                {
                    blocker = TextFormat.Format(SyncText.Update_LocalChange, changed);
                }

                // Once more right before: the exit may have begun during the checks above (code review WP-11, K-c).
                blocker ??= _closing ? SyncText.Update_Closing : null;
                if (blocker is not null)
                {
                    outcome = new(repo, UpdateOutcome.Skipped, blocker);
                    return Ok;
                }

                // HEAD as it was right before, read inside the gate: an auto-pull in between is not counted (code review WP-11, K1).
                var before = status.Head;
                // Once started, only git's own time limit ends it (review 0.5.0, A5).
                var result = await git.FastForwardAsync(repo.Path, upstream!, GitCallMode.Interactive, CancellationToken.None);
                if (result.Success)
                {
                    var pulled = await PulledTextAsync(repo.Path, before, CancellationToken.None);
                    outcome = new(repo, pulled.Kind == ActivityKind.Pulled ? UpdateOutcome.Updated : UpdateOutcome.UpToDate, pulled.Text);
                }

                return result;
            }, () => outcome switch
            {
                { Outcome: UpdateOutcome.Skipped } skipped => new ActivityNote(TextFormat.Format(SyncText.Update_Skipped, skipped.Text), ActivityKind.Skipped),
                { Outcome: UpdateOutcome.Updated } updated => new ActivityNote(updated.Text, ActivityKind.Pulled),
                { } other => Info(other.Text),
                null => null,
            }, auto: false, ct);
        }
        finally
        {
            repo.Gate.Release();
            Notify();
        }

        // As after any click with the network: the worktrees share the refs (RunAsync).
        await RefreshWorktreesAsync(repo, ct);
        return succeeded && outcome is not null
            ? outcome
            : new(repo, UpdateOutcome.Failed, repo.Error ?? SyncText.Pick_Unknown);
    }

    private static readonly GitResult Ok = new(0, "", "");

    /// <summary>What a pull would do now – read inside the gate, after the fetch (<see cref="PullPlanAsync"/>).</summary>
    /// <param name="Upstream">The upstream's commit the fast-forward goes to; null when it must not run.</param>
    /// <param name="Blocker">Why it must not run, for the user; null if nothing speaks against it.</param>
    private sealed record PullPlan(RepoStatus Status, string? Upstream, string? Blocker)
    {
        /// <summary>Nothing new on the upstream, and nothing wrong with it.</summary>
        public bool UpToDate => Blocker is null && Upstream is null;
    }

    /// <summary>
    /// The one check of a fast-forward to the upstream for Pull, auto-pull and "Update all" (ADR 0003, ADR 0018): the
    /// status as the board reads it (a clone of an empty repository counts what the first push brought; review 0.4.0, A18),
    /// an upstream deleted after its pull request (nothing to update from, not "up to date"; code review WP-11, M1),
    /// <see cref="PullCheck"/> with the operation as it is now – another session may have started a revert or rebase –,
    /// and no ignored file on the way (<see cref="CheckFastForwardAsync"/>). The click had none but the last: it
    /// fast-forwarded under a stopped revert (review 1.3.0, A5, reproduced). The result of the status read if it fails.
    /// </summary>
    private async Task<(PullPlan? Plan, GitResult? Failed)> PullPlanAsync(RepoState repo, CancellationToken c,
        GitCallMode mode = GitCallMode.Interactive)
    {
        var (status, read) = await ReadStatusAsync(repo.Path, c);
        if (status is null)
        {
            return (null, read);
        }

        if (status.UpstreamGone)
        {
            return (new(status, null, TextFormat.Format(SyncText.Update_UpstreamGone, status.Upstream)), null);
        }

        // Nothing new: up to date, also with commits of its own (not "diverged").
        if (status.Behind == 0)
        {
            return (new(status, null, null), null);
        }

        var running = repo.GitDir is { } dir ? OperationInfo.Read(dir)?.Kind : repo.Operation;
        if (PullCheck.Blocker(status, running) is { } blocker)
        {
            return (new(status, null, blocker), null);
        }

        var (upstream, blocked) = await CheckFastForwardAsync(repo, c, mode);
        return (new(status, blocked is null ? upstream : null, blocked?.Message), null);
    }
}
