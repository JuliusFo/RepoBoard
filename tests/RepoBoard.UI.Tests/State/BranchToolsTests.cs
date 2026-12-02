using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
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

    private static RemoteBranchCandidate RemoteBranch(int onlyHere, bool isDefault = false) =>
        new(Repo, "origin/feat", "origin", "feat", new string('b', 40), onlyHere, isDefault);

    public static TheoryData<RemoteBranchCandidate, string, string> RemoteQuestions => new()
    {
        { RemoteBranch(0), TextFormat.Format(BoardText.Branch_DeleteRemoteText, "origin/feat"), BoardText.Branch_DeleteRemoteConfirm },
        // Its commits go with the remote-tracking branch: said, with "Delete anyway" (code review WP-08).
        { RemoteBranch(2), TextFormat.Format(BoardText.Branch_DeleteRemoteText_Loses, "origin/feat", Commits(2)), BoardText.Branch_DeleteAnyway },
        { RemoteBranch(0, isDefault: true), TextFormat.Format(SyncText.Branch_RemoteDefault, "origin/feat"), "" },
    };

    [Theory]
    [MemberData(nameof(RemoteQuestions))]
    public void The_question_before_deleting_on_the_remote_says_what_it_loses(RemoteBranchCandidate branch, string text, string confirm) =>
        Assert.Equal((text, confirm), BranchTools.DeleteRemoteQuestion(branch));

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

    private static BranchInfo Listed(string name, bool isRemote = false) => new(name, false, isRemote, null, 0, 0, false, null);

    [Fact]
    public void The_branch_search_finds_names_that_contain_it_case_ignored_in_the_order_of_the_list()
    {
        BranchInfo main = Listed("main"), login = Listed("feat/Login"), remoteLogin = Listed("origin/feat/login", isRemote: true),
            remoteMain = Listed("origin/main", isRemote: true);
        IReadOnlyList<BranchInfo> all = [main, login, remoteLogin, remoteMain];

        Assert.Same(all, BranchTools.Matching(all, ""));
        Assert.Same(all, BranchTools.Matching(all, "   "));
        Assert.Equal([login, remoteLogin], BranchTools.Matching(all, " LOGIN "));
        Assert.Equal([remoteLogin, remoteMain], BranchTools.Matching(all, "origin/"));
        Assert.Empty(BranchTools.Matching(all, "nothing"));
    }

    [Fact]
    public void A_local_branch_named_like_a_remote_one_gets_a_row_key_of_its_own() =>
        Assert.NotEqual(BranchTools.Key(Listed("origin/feat")), BranchTools.Key(Listed("origin/feat", isRemote: true)));
}
