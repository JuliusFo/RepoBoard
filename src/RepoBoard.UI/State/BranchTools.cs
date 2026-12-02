using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Resources;
using RepoBoard.UI.Resources;

namespace RepoBoard.UI.State;

/// <summary>
/// What deleting branches shows (WP-08, ADR 0017): the question before one branch, the lines of clean-up. The board checks
/// everything again inside the gate; this is the text for what it found when the question opened. And which branches the
/// search of the branch list finds.
/// </summary>
public static class BranchTools
{
    /// <summary>
    /// The branches of the list whose name contains the search, case ignored, in the order of the list; all of them for an
    /// empty search. The name with its remote (<c>origin/feat</c>), so "origin/" finds the remote ones.
    /// </summary>
    public static IReadOnlyList<BranchInfo> Matching(IReadOnlyList<BranchInfo> branches, string search)
    {
        var text = search.Trim();
        return text.Length == 0 ? branches : [.. branches.Where(b => b.Name.Contains(text, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>
    /// The <c>@key</c> of a row of the branch list, so that a focused button stays with its branch when the search or a new
    /// branch moves the rows (code review). A local branch may be called "origin/feat" like the remote one, hence the prefix.
    /// </summary>
    public static string Key(BranchInfo branch) => (branch.IsRemote ? "r:" : "l:") + branch.Name;

    /// <summary>The question before deleting one local branch; without a confirm button (empty) when it must stay.</summary>
    public static (string Text, string Confirm) DeleteQuestion(BranchCandidate branch, string? defaultBranch)
    {
        if (!branch.CanDelete)
        {
            return (BoardService.BranchBlockText(branch), "");
        }

        var name = branch.Name;
        return branch switch
        {
            { LosesCommits: true } => (TextFormat.Format(BoardText.Branch_DeleteText_Loses, name, Commits(branch.OnlyHere)), BoardText.Branch_DeleteAnyway),
            { OnlyHere: > 0 } => (TextFormat.Format(BoardText.Branch_DeleteText_Content, name, Commits(branch.OnlyHere), defaultBranch), BoardText.Branch_DeleteConfirm),
            _ => (TextFormat.Format(BoardText.Branch_DeleteText_Safe, name), BoardText.Branch_DeleteConfirm),
        };
    }

    /// <summary>
    /// The question before deleting a remote branch on its remote: whether commits of it are nowhere else (they go with the
    /// remote-tracking branch, code review WP-08); without a confirm button (empty) for the remote's default branch.
    /// </summary>
    public static (string Text, string Confirm) DeleteRemoteQuestion(RemoteBranchCandidate branch) =>
        BoardService.RemoteBlockText(branch) is { } block ? (block, "")
        : branch.LosesCommits ? (TextFormat.Format(BoardText.Branch_DeleteRemoteText_Loses, branch.Name, Commits(branch.OnlyHere)), BoardText.Branch_DeleteAnyway)
        : (TextFormat.Format(BoardText.Branch_DeleteRemoteText, branch.Name), BoardText.Branch_DeleteRemoteConfirm);

    /// <summary>Why clean-up lists a branch, and what deleting it means – one short line each; a warning for commits it loses.</summary>
    public static IReadOnlyList<(string Text, bool Warn)> Lines(BranchCandidate branch, string? defaultBranch)
    {
        var lines = new List<(string, bool)>();
        if (branch.Gone)
        {
            lines.Add((TextFormat.Format(BoardText.Branch_UpstreamGone, branch.Upstream), false));
        }

        switch (branch.Merge)
        {
            case BranchMerge.Merged:
                lines.Add((TextFormat.Format(BoardText.Branch_MergedInto, defaultBranch), false));
                break;
            case BranchMerge.ContentMerged:
                lines.Add((TextFormat.Format(BoardText.Branch_ContentIn, defaultBranch), false));
                break;
        }

        if (branch.LosesCommits)
        {
            lines.Add((TextFormat.Format(BoardText.Branch_OnlyHere, Commits(branch.OnlyHere)), true));
        }

        return lines;
    }

    /// <summary>The line of a branch that loses commits in the second question: its name and how many.</summary>
    public static string LosingLine(BranchCandidate branch) =>
        TextFormat.Format(BoardText.BranchCleanup_LosingLine, branch.Repo.Name, branch.Name, Commits(branch.OnlyHere));

    private static string Commits(int n) => TextFormat.Plural(n, SyncText.CommitsOne, SyncText.CommitsOther);
}

/// <summary>
/// Which branches clean-up deletes: what <see cref="BranchCandidate.Ticked"/> says at first, then the user's ticks; one that
/// must stay is never selected. Those that lose commits need a second question (decision of the user, 2026-11-29).
/// </summary>
public sealed class BranchSelection(IReadOnlyList<BranchCleanup> cleanups)
{
    private readonly PickSelection<BranchCandidate> _ticks = new([.. cleanups.SelectMany(c => c.Candidates)], c => c.Ticked, c => c.CanDelete);

    public IReadOnlyList<BranchCleanup> Cleanups => cleanups;

    public bool IsSelected(BranchCandidate branch) => _ticks.IsSelected(branch);

    public void Toggle(BranchCandidate branch) => _ticks.Toggle(branch);

    /// <summary>The ticked ones, in the order of the list.</summary>
    public IReadOnlyList<BranchCandidate> Selected => _ticks.Selected;

    /// <summary>The ticked ones that lose commits: the second question names them.</summary>
    public IReadOnlyList<BranchCandidate> Losing => [.. Selected.Where(b => b.LosesCommits)];
}
