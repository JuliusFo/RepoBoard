namespace RepoBoard.Core.Board;

/// <summary>How far the remote's default branch has a local branch already (WP-08, ADR 0017).</summary>
public enum BranchMerge
{
    /// <summary>Contained in the default branch: every commit of it is there.</summary>
    Merged,

    /// <summary>Not contained, but merging it would change nothing – its changes are there, as after a squash merge.</summary>
    ContentMerged,

    /// <summary>Neither, or there is no default branch to measure against.</summary>
    Unmerged,
}

/// <summary>Why a branch is not deleted: it is shown, never deleted.</summary>
public enum BranchBlock
{
    /// <summary>It is the branch of the row it was asked from.</summary>
    Current,

    /// <summary>Another worktree has it checked out (<see cref="BranchCandidate.CheckedOutAt"/>); git refuses.</summary>
    CheckedOut,

    /// <summary>git could not tell its commit or which of its commits only it has.</summary>
    Unknown,
}

/// <summary>One local branch and what deleting it would mean.</summary>
/// <param name="Repo">The repository on the board it was found in.</param>
/// <param name="Tip">Its commit when it was read: the board deletes it only while it is still there.</param>
/// <param name="Gone">Its upstream was deleted on the remote, as after a merged pull request.</param>
/// <param name="Upstream">Its upstream (<c>origin/feat</c>), gone or not; null if it was never pushed.</param>
/// <param name="OnlyHere">Commits no other branch, remote branch or tag has – only the commit id keeps them once it is deleted.</param>
/// <param name="CheckedOutAt">The worktree that has it checked out (<see cref="BranchBlock.CheckedOut"/>).</param>
public sealed record BranchCandidate(RepoState Repo, string Name, string Tip, string? Upstream, bool Gone, BranchMerge Merge,
    int OnlyHere, BranchBlock? Block, string? CheckedOutAt = null)
{
    public bool CanDelete => Block is null;

    /// <summary>
    /// Deleting it loses commits that are nowhere else – neither on another ref nor, by content, in the default branch: a
    /// question of its own (decision of the user, 2026-11-29).
    /// </summary>
    public bool LosesCommits => OnlyHere > 0 && Merge != BranchMerge.ContentMerged;

    /// <summary>
    /// Ticked when clean-up opens: its remote side is gone (as for worktrees, WP-04) and nothing is lost. A merged branch
    /// whose upstream still exists may be a long-lived one (<c>develop</c>): listed, not ticked (proposal, not confirmed).
    /// </summary>
    public bool Ticked => CanDelete && Gone && !LosesCommits;
}

/// <summary>What branch clean-up found in one repository.</summary>
/// <param name="DefaultBranch">The remote's default branch (<c>origin/main</c>) merged branches are measured against; null without <c>origin/HEAD</c>.</param>
public sealed record BranchCleanup(RepoState Repo, string? DefaultBranch, IReadOnlyList<BranchCandidate> Candidates);
