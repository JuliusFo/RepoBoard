using RepoBoard.Core.Board;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.UI.Resources;
using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

/// <summary>What deleting branches asks and lists (WP-08, ADR 0017).</summary>
public sealed class BranchToolsTests
{
    private static readonly RepoState Repo = new(new RepoEntry(Path.Combine(Path.GetTempPath(), "repo")));

    private static BranchCandidate Branch(string name, bool gone, BranchMerge merge, int onlyHere, BranchBlock? block = null) =>
        new(Repo, name, new string('a', 40), "origin/" + name, gone, merge, onlyHere, block);

    private static readonly BranchCandidate Merged = Branch("merged", gone: true, BranchMerge.Merged, 0);
    private static readonly BranchCandidate Squashed = Branch("squashed", gone: true, BranchMerge.ContentMerged, 2);
    private static readonly BranchCandidate Abandoned = Branch("abandoned", gone: true, BranchMerge.Unmerged, 1);
    private static readonly BranchCandidate Alive = Branch("alive", gone: false, BranchMerge.Merged, 0);
    private static readonly BranchCandidate Current = Branch("current", gone: true, BranchMerge.Merged, 0, BranchBlock.Current);

    private static string Commits(int n) => TextFormat.Plural(n, SyncText.CommitsOne, SyncText.CommitsOther);

    public static TheoryData<BranchCandidate, string, string> Questions => new()
    {
        { Merged, TextFormat.Format(BoardText.Branch_DeleteText_Safe, "merged"), BoardText.Branch_DeleteConfirm },
        { Squashed, TextFormat.Format(BoardText.Branch_DeleteText_Content, "squashed", Commits(2), "origin/main"), BoardText.Branch_DeleteConfirm },
        // Commits that are nowhere else: its own question and button (decision of the user, 2026-11-29).
        { Abandoned, TextFormat.Format(BoardText.Branch_DeleteText_Loses, "abandoned", Commits(1)), BoardText.Branch_DeleteAnyway },
        // A branch that must stay: why, and no button to go on.
        { Current, TextFormat.Format(SyncText.Branch_Block_Current, "current"), "" },
    };

    [Theory]
    [MemberData(nameof(Questions))]
    public void The_question_says_what_deleting_the_branch_loses(BranchCandidate branch, string text, string confirm) =>
        Assert.Equal((text, confirm), BranchTools.DeleteQuestion(branch, "origin/main"));

    [Fact]
    public void Clean_up_says_why_a_branch_is_listed_and_warns_of_commits_it_loses()
    {
        Assert.Equal([(TextFormat.Format(BoardText.Branch_UpstreamGone, "origin/squashed"), false),
                (TextFormat.Format(BoardText.Branch_ContentIn, "origin/main"), false)],
            BranchTools.Lines(Squashed, "origin/main"));
        Assert.Equal([(TextFormat.Format(BoardText.Branch_UpstreamGone, "origin/abandoned"), false),
                (TextFormat.Format(BoardText.Branch_OnlyHere, Commits(1)), true)],
            BranchTools.Lines(Abandoned, "origin/main"));
        Assert.Equal([(TextFormat.Format(BoardText.Branch_MergedInto, "origin/main"), false)], BranchTools.Lines(Alive, "origin/main"));
    }

    [Fact]
    public void Clean_up_ticks_what_is_gone_and_loses_nothing_and_asks_again_for_what_loses_commits()
    {
        var selection = new BranchSelection([new BranchCleanup(Repo, "origin/main", [Merged, Squashed, Abandoned, Alive, Current])]);

        Assert.Equal([Merged, Squashed], selection.Selected);
        Assert.Empty(selection.Losing);

        selection.Toggle(Current); // must stay: never selected
        selection.Toggle(Abandoned);
        selection.Toggle(Merged);

        Assert.Equal([Squashed, Abandoned], selection.Selected);
        Assert.Equal([Abandoned], selection.Losing);
        Assert.Equal(TextFormat.Format(BoardText.BranchCleanup_LosingLine, "repo", "abandoned", Commits(1)), BranchTools.LosingLine(Abandoned));
    }
}
