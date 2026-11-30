using RepoBoard.Core.Git;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Board;

/// <summary>
/// When merge, rebase and continue keep out (WP-07, ADR 0015), as text for the user; null if nothing speaks against it.
/// One set of rules for the page's buttons (<c>OperationTools</c>, from the last status) and the board's check inside the
/// gate – as <see cref="PickCheck"/> and <see cref="StashCheck"/>; the two copies were tested each on its own, so a new rule
/// in one of them stayed green (review 0.5.0, B3).
/// </summary>
public static class OperationCheck
{
    /// <summary>
    /// What speaks against merging into or rebasing the current branch: an unfinished operation, no commit, no branch, a
    /// staged, changed or conflicted file – an abort of a stopped one must lose nothing of the user's. New files may stay
    /// (git refuses to overwrite one). Whether a rebase rewrites pushed commits only git can tell.
    /// </summary>
    public static string? Start(RepoStatus status, GitOperation? running) =>
        running is { } op ? OperationText.Running(op)
        : status.IsInitial ? SyncText.Pick_Initial
        : status.IsDetached ? SyncText.Blocker_Detached
        : status.Changes.Any(c => !c.Untracked) ? SyncText.Pick_Changes
        : null;

    /// <summary>What speaks against "Continue": a conflict left; for a rebase a change outside the index (git refuses it).</summary>
    public static string? Continue(OperationInfo info, RepoStatus status) =>
        status.Conflicts > 0 ? TextFormat.Format(SyncText.Continue_Conflicts, status.Conflicts)
        : info.Kind == GitOperation.Rebase && status.Changes.Any(c => !c.Untracked && c.WorkTree != '.') ? SyncText.Continue_Unstaged
        : null;
}
