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
}
