using RepoBoard.Core.Board;

namespace RepoBoard.UI.State;

/// <summary>
/// Ticks in a list: what <paramref name="ticked"/> says at first, then the user's; an item <paramref name="canPick"/> refuses
/// is never selected, whatever a click or a stale checkbox says. One implementation for the scan, the branch clean-up and the
/// worktree dialog – three copies had drifted, only one of them kept refused items out (review 0.5.0, B9).
/// </summary>
public sealed class PickSelection<T>(IReadOnlyList<T> items, Func<T, bool> ticked, Func<T, bool>? canPick = null) where T : notnull
{
    private readonly Func<T, bool> _canPick = canPick ?? (_ => true);
    private readonly HashSet<T> _selected = [.. items.Where(i => ticked(i) && (canPick?.Invoke(i) ?? true))];

    public IReadOnlyList<T> Items => items;

    public bool IsSelected(T item) => _selected.Contains(item);

    public void Toggle(T item)
    {
        if (_canPick(item) && !_selected.Remove(item))
        {
            _selected.Add(item);
        }
    }

    /// <summary>The ticked ones, in the order of the list.</summary>
    public IReadOnlyList<T> Selected => [.. items.Where(_selected.Contains)];
}

/// <summary>
/// The worktree dialog's ticks (WP-04, WP-08): the worktrees to remove and, for each, whether its branch goes too. A branch
/// counts only while its worktree is ticked – the user sees its box closed then (review 0.5.0, B9: the rule lived untested
/// in the component).
/// </summary>
public sealed class WorktreeSelection(IReadOnlyList<WorktreeCandidate> candidates)
{
    private readonly PickSelection<WorktreeCandidate> _worktrees = new(candidates, c => c.Ticked, c => c.CanRemove);
    private readonly PickSelection<WorktreeCandidate> _branches = new(candidates, c => c.BranchTicked, c => c.CanDeleteBranch);

    public IReadOnlyList<WorktreeCandidate> Candidates => candidates;

    public bool IsSelected(WorktreeCandidate candidate) => _worktrees.IsSelected(candidate);

    public void Toggle(WorktreeCandidate candidate) => _worktrees.Toggle(candidate);

    /// <summary>The branch box: ticked, and open only while its worktree is ticked.</summary>
    public bool IsBranchSelected(WorktreeCandidate candidate) => _branches.IsSelected(candidate);

    public bool CanToggleBranch(WorktreeCandidate candidate) => candidate.CanDeleteBranch && IsSelected(candidate);

    public void ToggleBranch(WorktreeCandidate candidate)
    {
        if (CanToggleBranch(candidate))
        {
            _branches.Toggle(candidate);
        }
    }

    /// <summary>The worktrees to remove, in the board's order.</summary>
    public IReadOnlyList<WorktreeCandidate> Selected => _worktrees.Selected;

    /// <summary>Those whose branch goes too: only of a ticked worktree – unticking it takes its branch's tick with it.</summary>
    public IReadOnlyList<RepoState> WithBranch => [.. Selected.Where(c => c.CanDeleteBranch && _branches.IsSelected(c)).Select(c => c.Worktree)];
}
