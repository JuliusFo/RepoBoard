using RepoBoard.Core.Git;
using RepoBoard.Core.Resources;
using RepoBoard.Core.Sync;

namespace RepoBoard.Core.Board;

/// <summary>
/// When discarding and the stash keep out (WP-06, ADR 0016), as text for the user; null if nothing speaks against it. One set
/// of rules for the page's buttons (from the last status) and the board's check inside the gate (from a status read right
/// before), as <see cref="PickCheck"/>.
/// </summary>
public static class StashCheck
{
    /// <summary>
    /// A change "Discard" offers: an unstaged change of a tracked file or a new file. Not a conflict (resolve it first), not
    /// a repository of its own inside the worktree – its history would go to the recycle bin with it –, not a submodule: git
    /// keeps nothing of it in a stash entry and still succeeds (code review WP-06).
    /// </summary>
    public static bool CanDiscard(FileChange file) =>
        file.IsUnstaged && !file.Conflict && !file.IsNestedRepository && !file.Submodule;

    /// <summary>
    /// What speaks against discarding <paramref name="files"/>: tracked ones go into a stash entry – git keeps one only on top
    /// of a commit and cannot write it while a conflict is open or a file is marked with <c>git add -N</c>. New files alone go
    /// to the recycle bin and need neither.
    /// </summary>
    public static string? Discard(RepoStatus status, IEnumerable<string> files)
    {
        var tracked = status.Changes.Where(c => !c.Untracked).Select(c => c.Path).ToHashSet(StringComparer.Ordinal);
        return files.Any(tracked.Contains) ? DiscardTracked(status) : null;
    }

    /// <summary>
    /// What speaks against discarding when a tracked file is among them; new files alone need nothing. The page asks this once
    /// per render – asking per file looked each path up in the whole status (review 0.5.0, A14).
    /// </summary>
    public static string? DiscardTracked(RepoStatus status) =>
        status.IsInitial ? SyncText.Pick_Initial
        : status.Conflicts > 0 ? SyncText.Stash_Conflicts
        : IntentToAdd(status);

    /// <summary>What speaks against stashing the changes (<paramref name="includeUntracked"/>: new files too).</summary>
    public static string? Create(RepoStatus status, GitOperation? running, bool includeUntracked)
    {
        // A submodule's own changes do not go into the entry (only a staged commit of it does); a repository of its own
        // inside the worktree neither: git would succeed and save nothing (code review WP-06).
        var tracked = status.Changes.Any(c => !c.Untracked && (!c.Submodule || c.IsStaged));
        var untracked = status.Changes.Any(c => c.Untracked && !c.IsNestedRepository);
        return status.IsInitial ? SyncText.Pick_Initial
            : running is { } op ? TextFormat.Format(SyncText.Pick_Operation, PullCheck.Name(op))
            : status.Conflicts > 0 ? SyncText.Stash_Conflicts
            : IntentToAdd(status) is { } marked ? marked
            : tracked ? null
            : includeUntracked && untracked ? null
            : untracked ? SyncText.Stash_OnlyNew
            : status.Changes.Any(c => c.Submodule) ? SyncText.Stash_OnlySubmodule // not "no changes" (second review pass WP-06)
            : SyncText.Stash_Nothing;
    }

    /// <summary>What speaks against applying (or popping) a stash entry; git itself refuses to overwrite a local change.</summary>
    public static string? Apply(RepoStatus status, GitOperation? running) =>
        running is { } op ? TextFormat.Format(SyncText.Pick_Operation, PullCheck.Name(op))
        : status.Conflicts > 0 ? SyncText.StashApply_Conflicts // its own text: Stash_Conflicts speaks of creating one (E2E WP-06)
        : null;

    private static string? IntentToAdd(RepoStatus status) =>
        status.Changes.FirstOrDefault(c => c.IsIntentToAdd) is { } file ? TextFormat.Format(SyncText.Stash_IntentToAdd, file.Path) : null;
}
