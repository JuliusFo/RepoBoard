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
}
