using RepoBoard.Core.Board;
using RepoBoard.Core.Repos;
using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

/// <summary>
/// The worktree dialog's ticks (WP-04, WP-08), out of the component (review 0.5.0, B9): a worktree whose upstream is gone is
/// ticked with its branch, a blocked one never; the branch goes only with its worktree.
/// </summary>
public sealed class WorktreeSelectionTests
{
    private static readonly RepoState Main = new(new RepoEntry("/r"));

    private static WorktreeCandidate Candidate(string name, WorktreeReason? reason, WorktreeBlock? block = null, bool gone = true, int onlyHere = 0)
    {
        var worktree = new RepoState(new RepoEntry("/w/" + name), Main);
        var branch = new BranchCandidate(Main, name, new string('a', 40), "origin/" + name, gone, BranchMerge.Unmerged, onlyHere, null);
        return new WorktreeCandidate(worktree, reason, block, [], branch);
    }

    [Fact]
    public void A_branch_goes_only_with_its_worktree_and_a_blocked_worktree_never()
    {
        var gone = Candidate("gone", WorktreeReason.UpstreamGone);
        var merged = Candidate("merged", WorktreeReason.Merged, gone: false);
        var changed = Candidate("changed", WorktreeReason.UpstreamGone, WorktreeBlock.Changes);
        var losing = Candidate("losing", WorktreeReason.UpstreamGone, onlyHere: 1);
        var selection = new WorktreeSelection([gone, merged, changed, losing]);

        Assert.Equal([gone, losing], selection.Selected); // merged is listed, not ticked; changed stays
        Assert.Equal([gone.Worktree], selection.WithBranch); // losing keeps its branch: it has commits of its own

        selection.Toggle(changed); // a stale checkbox
        Assert.False(selection.IsSelected(changed));
        selection.ToggleBranch(losing);
        Assert.False(selection.IsBranchSelected(losing));

        selection.Toggle(gone);
        Assert.False(selection.CanToggleBranch(gone));
        Assert.Empty(selection.WithBranch); // the branch's tick went with its worktree
        selection.Toggle(gone);
        Assert.Equal([gone.Worktree], selection.WithBranch);
    }
}
