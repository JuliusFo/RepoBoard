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

        // A rebase replays every commit of the branch: an ignored file at a path only one of them touches was lost (review
        // 0.5.0, A3). Both look at the commit read above – the ref may move meanwhile (a fetch of the repository's family).
        var paths = rebase ? await git.ReplayedPathsAsync(repo.Path, target, c) : await git.MergedPathsAsync(repo.Path, target, c);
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
            result = await git.RebaseAsync(repo.Path, target, c); // the commit checked, not the name (review 0.5.0, A19)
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
        (string Head, int Count)? dropped = null;
        return RunAsync(repo, SyncText.Op_Abort, network: false, async c =>
            {
                var (result, lost) = await DiscardAsync(repo, expectedKey, expectedFiles, skip: false, c);
                dropped = lost;
                return result;
            },
            // A sequence's commits leave the branch: where it was, to get them back (review 0.5.0, A6, the user's decision).
            () => Info(dropped is var (head, count)
                ? TextFormat.Format(SyncText.Aborted_Commits, name, Commits(count), head[..7], head)
                : TextFormat.Format(SyncText.Aborted, name)), ct);
    }

    /// <summary>
    /// The subjects of the commits an abort takes off the branch: those a cherry-pick or revert of several commits already
    /// made (<c>sequencer/head..HEAD</c>; review 0.5.0, A6) – empty for any other operation, null if git fails. For the
    /// question; the key of the operation (<see cref="OperationInfo.Key"/>) holds HEAD and the start, so the gate finds the
    /// same commits. Only reads, on the thread pool.
    /// </summary>
    public Task<IReadOnlyList<string>?> AbortedCommitsAsync(RepoState repo, CancellationToken ct) => Task.Run(async () =>
    {
        var (info, _, _, failed) = await UnfinishedAsync(repo, ct);
        return failed is null ? await AbortedCoreAsync(repo, info, ct) : null;
    }, ct);

    private async Task<IReadOnlyList<string>?> AbortedCoreAsync(RepoState repo, OperationInfo info, CancellationToken c) =>
        info.SequenceStart is { } start ? await git.SubjectsSinceAsync(repo.Path, start, c) : [];

    /// <summary>
    /// Leaves out the commit a rebase, cherry-pick or revert stopped at and goes on (ADR 0015): what was resolved for it is
    /// lost. Checked as <see cref="AbortAsync"/>.
    /// </summary>
    public Task<bool> SkipAsync(RepoState repo, string expectedKey, IReadOnlyCollection<string> expectedFiles, CancellationToken ct)
    {
        var commit = repo.Unfinished is { } info ? info.Subject ?? info.Commit?[..Math.Min(7, info.Commit.Length)] ?? "" : "";
        return RunAsync(repo, SyncText.Op_Skip, network: false,
            async c => (await DiscardAsync(repo, expectedKey, expectedFiles, skip: true, c)).Result,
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

    /// <summary>
    /// Abort or skip after the checks inside the gate; for an abort also where HEAD was and how many commits of a sequence
    /// left the branch (null if none).
    /// </summary>
    private async Task<(GitResult Result, (string Head, int Count)? Dropped)> DiscardAsync(RepoState repo, string expectedKey,
        IReadOnlyCollection<string> expectedFiles, bool skip, CancellationToken c)
    {
        var (info, status, gitDir, failed) = await UnfinishedAsync(repo, c);
        if (failed is not null)
        {
            return (failed, null);
        }

        if (info.Key != expectedKey)
        {
            return (GitResult.Failed(TextFormat.Format(SyncText.Operation_Changed, PullCheck.Name(info.Kind))), null);
        }

        if (await DiscardedCoreAsync(repo, info, status, c) is not { } files)
        {
            return (GitResult.Failed(SyncText.Pick_Unknown), null);
        }

        if (!files.SequenceEqual(expectedFiles.Distinct().Order(StringComparer.Ordinal)))
        {
            return (GitResult.Failed(SyncText.Operation_FilesChanged), null);
        }

        // The commits a sequence already made: the key holds HEAD and the start, so these are the ones the question named.
        IReadOnlyList<string>? lost = skip ? [] : await AbortedCoreAsync(repo, info, c);
        var head = await git.CommitOfAsync(repo.Path, "HEAD", c);
        if (lost is null || (lost.Count > 0 && head is null))
        {
            return (GitResult.Failed(SyncText.Pick_Unknown), null);
        }

        if (await KeepNewFilesAsync(repo, info, c) is { } kept)
        {
            return (kept, null);
        }

        if (!skip)
        {
            return (await git.AbortAsync(repo.Path, info.Kind, c), lost.Count > 0 ? (head!, lost.Count) : null);
        }

        var result = await git.SkipAsync(repo.Path, info.Kind, c);
        return (result.Success || GitClient.OperationIn(gitDir) is null
            ? result
            : GitResult.Failed(TextFormat.Format(SyncText.Operation_Stopped, result.Message)), null);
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
}
