using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.UI.Resources;
using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

public sealed class BoardFilterTests
{
    private static RepoState Repo(string name) => new(new RepoEntry(Path.Combine(Path.GetTempPath(), name)));

    private static RepoStatus Status(string? branch = "main", string? upstream = "origin/main", int ahead = 0, int behind = 0, bool changed = false) =>
        new(branch, "abc", upstream, ahead, behind, changed ? [new FileChange("a.txt", null, '.', 'M', false, false)] : []);

    /// <summary>Each chip asks one question; a never pushed branch counts as ahead (everything on it is only local).</summary>
    [Theory]
    [InlineData(BoardFilterKind.All, "clean,changed,behind,ahead,unpushed,detached,new")]
    [InlineData(BoardFilterKind.Changes, "changed")]
    [InlineData(BoardFilterKind.Behind, "behind")]
    [InlineData(BoardFilterKind.Ahead, "ahead,unpushed")]
    public void A_chip_shows_the_repositories_that_answer_its_question(BoardFilterKind kind, string expected)
    {
        var repos = new Dictionary<string, RepoStatus>
        {
            ["clean"] = Status(),
            ["changed"] = Status(changed: true),
            ["behind"] = Status(behind: 2),
            ["ahead"] = Status(ahead: 1),
            ["unpushed"] = Status(upstream: null),
            ["detached"] = Status(branch: null, upstream: null),
            ["new"] = Status(upstream: null) with { Head = null }, // no commit yet: nothing to push (review 0.4.0, A26)
        }.Select(p => WithStatus(Repo(p.Key), p.Value));

        Assert.Equal(expected, string.Join(',', BoardFilter.Visible(repos, kind, "").Select(r => r.Name)));
    }

    /// <summary>
    /// Push is off only when the status says there is nothing to push, and its tooltip names why (code review); a gone
    /// upstream can be pushed again, and a branch that pushes to another remote (a fork) is not measured by "ahead".
    /// </summary>
    [Theory]
    [InlineData("unread", null)]
    [InlineData("ahead", null)]
    [InlineData("unpushed", null)]
    [InlineData("gone", null)]
    [InlineData("fork", null)]
    [InlineData("clean", "nothing")]
    [InlineData("behind", "nothing")]
    [InlineData("detached", "detached")]
    [InlineData("new", "no commit")]
    public void Push_is_off_when_there_is_nothing_to_push_and_says_why(string state, string? reason)
    {
        var status = state switch
        {
            "unread" => null,
            "ahead" => Status(ahead: 1),
            "unpushed" => Status(upstream: null),
            "gone" => Status() with { UpstreamGone = true },
            "fork" => Status() with { PushesElsewhere = true },
            "clean" => Status(),
            "behind" => Status(behind: 3),
            "detached" => Status(branch: null, upstream: null),
            _ => Status(upstream: null) with { Head = null },
        };
        var expected = reason switch
        {
            null => null,
            "nothing" => BoardText.Push_Nothing_Hint,
            "detached" => BoardText.Push_Detached_Hint,
            _ => BoardText.Push_NoCommit_Hint,
        };

        Assert.Equal(expected, BoardFilter.PushOffReason(status));
    }

    [Theory]
    [InlineData("ferret", true)] // name
    [InlineData("FEATURE/x", true)] // branch, any case
    [InlineData("other", false)]
    [InlineData("  ", true)]
    public void The_search_looks_at_name_path_and_branch(string search, bool found) =>
        Assert.Equal(found, BoardFilter.MatchesSearch(search, WithStatus(Repo("FerretSharp"), Status(branch: "feature/x"))));

    /// <summary>
    /// WP-04: a worktree answers the chips like a repository; its repository shows with it, the worktree even in a closed
    /// group. The search does not look at a worktree's path – it holds its repository's, and every worktree would open.
    /// </summary>
    [Theory]
    [InlineData(BoardFilterKind.All, "", false, "repo:", 1)]
    [InlineData(BoardFilterKind.All, "", true, "repo:wt-clean,wt-changed", 1)]
    [InlineData(BoardFilterKind.Changes, "", false, "repo:wt-changed", 1)]
    [InlineData(BoardFilterKind.Changes, "", true, "repo:wt-clean,wt-changed", 1)]
    [InlineData(BoardFilterKind.Behind, "", false, "", 0)]
    [InlineData(BoardFilterKind.AutoSync, "", false, "", 0)]
    [InlineData(BoardFilterKind.All, "wt-ch", false, "repo:wt-changed", 1)]
    [InlineData(BoardFilterKind.All, "repo", false, "repo:", 1)]
    public void Worktrees_answer_the_chips_and_the_search(BoardFilterKind kind, string search, bool groupOpen, string expected, int count)
    {
        var repo = WithStatus(Repo("repo"), Status());
        repo.Worktrees =
        [
            WithStatus(new RepoState(new RepoEntry(Path.Combine(repo.Path, ".claude", "worktrees", "wt-clean")), repo), Status(branch: "a")),
            WithStatus(new RepoState(new RepoEntry(Path.Combine(repo.Path, "..", "wt-changed")), repo), Status(branch: "b", changed: true)),
        ];

        var rows = BoardFilter.Visible([repo], kind, search)
            .Select(r => $"{r.Name}:{string.Join(',', BoardFilter.VisibleWorktrees(r, groupOpen, kind, search).Select(w => w.Name))}");

        Assert.Equal(expected, string.Join(';', rows));
        Assert.Equal(kind == BoardFilterKind.All ? 1 : count, BoardFilter.Count([repo], kind));
    }

    /// <summary>
    /// Review WP-04 #12: only the rows the table shows count as shown – the shell closes the others, or they kept reading
    /// branches and history unseen (review 0.4.0, C7): not the worktrees of a repository the search hides, nor a repository
    /// in a folded group with its worktrees (review 1.3.0, B2 – the old check knew no groups).
    /// </summary>
    [Fact]
    public void Only_the_rows_the_table_shows_are_shown()
    {
        var shown = WithStatus(Repo("shown"), Status());
        var hidden = WithStatus(Repo("hidden"), Status());
        var folded = WithStatus(new RepoState(new RepoEntry(Path.Combine(Path.GetTempPath(), "shown-folded"), Group: "Folded")), Status());
        shown.Worktrees = [WithStatus(new RepoState(new RepoEntry(Path.Combine(shown.Path, "..", "shown-wt")), shown), Status(branch: "a"))];
        hidden.Worktrees = [WithStatus(new RepoState(new RepoEntry(Path.Combine(hidden.Path, "..", "hidden-wt")), hidden), Status(branch: "b"))];
        folded.Worktrees = [WithStatus(new RepoState(new RepoEntry(Path.Combine(folded.Path, "..", "folded-wt")), folded), Status(branch: "c"))];
        var sections = BoardSections.Of([shown, hidden, folded], [new RepoGroup("Folded", Collapsed: true)], BoardFilterKind.All, "", ungroupedOpen: true);
        var searched = BoardSections.Of([shown, hidden], [], BoardFilterKind.All, "shown", ungroupedOpen: true);

        var rows = BoardSections.ShownRows(sections, _ => true, BoardFilterKind.All, "");
        var found = BoardSections.ShownRows(searched, _ => true, BoardFilterKind.All, "shown");

        Assert.Equal(["hidden", "hidden-wt", "shown", "shown-wt"], rows.Select(r => r.Name).Order());
        Assert.Equal(["shown", "shown-wt"], found.Select(r => r.Name).Order());
    }

    private static RepoState WithStatus(RepoState repo, RepoStatus status)
    {
        repo.Status = status; // set by the board only (internal, visible to the tests)
        return repo;
    }
}
