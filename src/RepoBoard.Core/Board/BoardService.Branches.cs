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
        }, () =>
        {
            // The activity log lives only while RepoBoard runs, and branch -D deletes the branch's reflog: the log file keeps
            // the id for its 14 days (ADR 0017, review 0.5.0, A10).
            logger?.LogInformation("Deleted branch {Branch} in {Repo} at {Commit}; to get it back: git branch {Branch} {Commit}",
                confirmed.Name, repo.Path, confirmed.Tip, confirmed.Name, confirmed.Tip);
            return Info(TextFormat.Format(SyncText.Branch_Deleted, confirmed.Name, confirmed.Tip[..7], confirmed.Tip));
        }, ct);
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
        }, () =>
        {
            logger?.LogInformation("Deleted {RemoteBranch} on its remote in {Repo} at {Commit}; to push it again: git push {Remote} {Commit}:refs/heads/{Branch}",
                confirmed.Name, repo.Path, confirmed.Tip, confirmed.Remote, confirmed.Tip, confirmed.Branch);
            return Info(TextFormat.Format(SyncText.Branch_RemoteDeleted, confirmed.Name, confirmed.Tip[..7], confirmed.Remote, confirmed.Tip,
                confirmed.Branch));
        }, ct);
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
        var at = context.Worktrees?.FirstOrDefault(w => w.Branch == name && !(leaving is not null && Paths.Same(w.Path, leaving)))?.Path;
        if (at is not null)
        {
            block = Paths.Same(at, repo.Path) ? BranchBlock.Current : BranchBlock.CheckedOut;
        }

        return new BranchCandidate(repo, name, tip ?? "", info?.Upstream, info?.Gone ?? false, merge, onlyHere ?? 0, block, at);
    }
}
