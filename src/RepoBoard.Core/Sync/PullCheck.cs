using RepoBoard.Core.Git;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Sync;

/// <summary>When auto-pull keeps out (ADR 0003): only a plain fast-forward of a branch that has only fallen behind.</summary>
public static class PullCheck
{
    /// <summary>Why the fast-forward must not run, as text for the user; null if nothing speaks against it.</summary>
    public static string? Blocker(RepoStatus status, GitOperation? running) =>
        status.IsDetached ? SyncText.Blocker_Detached
        : !status.HasUpstream ? SyncText.Blocker_NoUpstream
        : running is { } op ? TextFormat.Format(SyncText.Blocker_Operation, OperationText.Name(op))
        : status.Conflicts > 0 ? SyncText.Blocker_Conflicts
        : status.Ahead > 0 ? TextFormat.Format(SyncText.Blocker_Diverged, status.Ahead, status.Behind)
        : null;

    /// <summary>
    /// A local change git would refuse to overwrite on the way to the upstream (WP-11, "Update all"): a changed, staged or
    /// new file at one of the <paramref name="incoming"/> paths, or a file where one needs a folder and the other way round.
    /// The first such path, null if none – the update then leaves the repository alone with this reason instead of failing
    /// on git's refusal (decision of the user, 2026-11-30). Compared as the file system does (<paramref name="comparison"/>:
    /// on Windows a new <c>readme.md</c> is in the way of <c>README.md</c>); a submodule's own commits are not – git moves
    /// only its recorded commit (both reproduced, code review WP-11, K2).
    /// </summary>
    public static string? LocalChangeInTheWay(RepoStatus status, IReadOnlyList<string> incoming, StringComparison comparison = StringComparison.Ordinal) =>
        status.Changes
            .Where(c => !c.Submodule)
            .SelectMany(c => c.OriginalPath is { } original ? new[] { c.Path, original } : [c.Path])
            .FirstOrDefault(local => incoming.Any(path => string.Equals(path, local, comparison)
                || path.StartsWith(local + "/", comparison)
                || local.StartsWith(path + "/", comparison)));
}
