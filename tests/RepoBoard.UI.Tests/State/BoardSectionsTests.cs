using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

/// <summary>How the board falls into sections by group (WP-11), and what dragging and the header's switches mean.</summary>
public sealed class BoardSectionsTests
{
    private static RepoState Repo(string name, string? group = null, bool autoFetch = false) =>
        new(new RepoEntry(Path.Combine(Path.GetTempPath(), name), AutoFetch: autoFetch, Group: group));

    private static readonly RepoState[] Repos = [Repo("api", "Work"), Repo("tools"), Repo("web", "Work"), Repo("blog", "Private")];

    private static string Shape(IEnumerable<BoardSection> sections) =>
        string.Join(" | ", sections.Select(s => $"{s.Group?.Name ?? "-"}{(s.Open ? "" : " (closed)")}: {string.Join(",", s.Shown.Select(r => r.Name))}"));

    [Fact]
    public void Without_groups_the_board_is_one_section_without_a_header()
    {
        var section = Assert.Single(BoardSections.Of(Repos, [], BoardFilterKind.All, "", ungroupedOpen: false));

        Assert.False(section.HasHeader);
        Assert.Equal(4, section.Shown.Count); // the ungrouped switch means nothing without groups
    }

    /// <summary>
    /// The groups in the user's order, then the repositories in none; a folded section hides its rows but keeps its members
    /// (its header's actions work on them); an empty group still shows – it is where a repository is dropped.
    /// </summary>
    [Fact]
    public void Groups_show_in_their_order_folded_ones_without_rows_and_the_others_last()
    {
        RepoGroup[] groups = [new("Private", Collapsed: true), new("Work"), new("Empty")];

        var sections = BoardSections.Of(Repos, groups, BoardFilterKind.All, "", ungroupedOpen: true);

        Assert.Equal("Private (closed):  | Work: api,web | Empty:  | -: tools", Shape(sections));
        Assert.Single(sections[0].Members);
        Assert.All(sections, s => Assert.True(s.HasHeader));
        // "Update all" lists in this order, folded ones too – not in the list's, which mixes the groups (code review feat/repo-order).
        Assert.Equal(["blog", "api", "web", "tools"], BoardSections.BoardOrder(Repos, groups).Select(r => r.Name));
    }

    /// <summary>A search shows its hits also in a folded section (as in a closed worktree group) and leaves out sections without any.</summary>
    [Theory]
    [InlineData("blog", "Private (closed): blog")]
    [InlineData("ools", "- (closed): tools")]
    [InlineData("nothing", "")]
    public void A_search_shows_its_hits_in_folded_sections_and_hides_sections_without_any(string search, string expected)
    {
        RepoGroup[] groups = [new("Private", Collapsed: true), new("Work"), new("Empty")];

        Assert.Equal(expected, Shape(BoardSections.Of(Repos, groups, BoardFilterKind.All, search, ungroupedOpen: false)));
    }

    /// <summary>
    /// A dragged group lands right before the one it is dropped on, where the line shows – dragged down it landed after it
    /// (review 1.3.0, A22); onto "no group" to the end. The index is one in the list without the dragged group.
    /// </summary>
    [Theory]
    [InlineData("C", "A", 0)]
    [InlineData("A", "C", 1)] // B, A, C
    [InlineData("A", "b", 0)] // right before B is where it is
    [InlineData("A", null, 2)]
    [InlineData("Gone", "A", -1)]
    public void A_dragged_group_lands_before_the_one_it_is_dropped_on(string dragged, string? target, int index) =>
        Assert.Equal(index, BoardSections.MoveIndex([new("A"), new("B"), new("C")], dragged, target));

    /// <summary>
    /// A dragged repository (decision of the user, 2026-12-01): onto a header into that group or none, onto a row before or
    /// after it – dom.js puts the side in front of the row's data-drop. Anything else drops nothing.
    /// </summary>
    [Theory]
    [InlineData("g:Work", true, "Work", null, false)]
    [InlineData("none", true, null, null, false)]
    [InlineData("<r:/repos/api", true, null, "/repos/api", false)]
    [InlineData(">r:/repos/api", true, null, "/repos/api", true)]
    [InlineData("r:/repos/api", false, null, null, false)] // a row without its side
    [InlineData("<r:", false, null, null, false)]
    [InlineData("<g:Work", false, null, null, false)]
    [InlineData("", false, null, null, false)]
    [InlineData(null, false, null, null, false)]
    public void A_dropped_repository_goes_into_the_group_or_before_or_after_the_row(string? drop, bool drops, string? group, string? path, bool after) =>
        Assert.Equal(drops ? new RepoDrop(group, path, after) : null, BoardSections.ParseRepoDrop(drop));

    /// <summary>
    /// What a header and a row put in data-drop is what the drop reads (review 1.3.0, C6): with the literals above only, a
    /// changed prefix in RowDrop left every drop on a row without effect, and the tests green.
    /// </summary>
    [Fact]
    public void What_a_header_and_a_row_name_is_what_a_drop_reads()
    {
        var repo = Repo("api");

        Assert.Equal(new RepoDrop("Work", null, false), BoardSections.ParseRepoDrop(BoardSections.HeaderDrop("Work")));
        Assert.Equal(new RepoDrop(null, null, false), BoardSections.ParseRepoDrop(BoardSections.HeaderDrop(null)));
        Assert.Equal(new RepoDrop(null, repo.Path, true), BoardSections.ParseRepoDrop(">" + BoardSections.RowDrop(repo)));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("api", true)]
    [InlineData("api,Blog,web", true)] // without case
    [InlineData("web,api", false)]
    public void A_group_is_sorted_by_name_when_its_names_ascend(string names, bool sorted) =>
        Assert.Equal(sorted, BoardSections.IsSortedByName([.. names.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(n => Repo(n))]));

    /// <summary>The head of a group's menu (WP-27): changed, behind and auto-fetch counted; a repository without a status yet counts for neither.</summary>
    [Fact]
    public void The_facts_of_a_group_count_changes_behind_and_auto_fetch()
    {
        RepoState[] members = [Repo("a", autoFetch: true), Repo("b"), Repo("c", autoFetch: true), Repo("d")];
        members[0].Status = new RepoStatus("main", "abc", "origin/main", 0, 2, [new FileChange("a.txt", null, '.', 'M', false, false)]);
        members[1].Status = new RepoStatus("main", "abc", "origin/main", 0, 1, []);
        members[2].Status = new RepoStatus("main", "abc", "origin/main", 3, 0, []);

        Assert.Equal((1, 2, 2), BoardSections.Facts(members));
    }

    [Theory]
    [InlineData("", false, false)]
    [InlineData("ab", true, false)]
    [InlineData("a", false, true)]
    [InlineData("-", false, false)]
    public void The_switch_of_a_header_is_on_for_all_and_mixed_for_some(string on, bool expectedOn, bool mixed)
    {
        RepoState[] members = on == "-" ? [] : [Repo("a", autoFetch: on.Contains('a')), Repo("b", autoFetch: on.Contains('b'))];

        Assert.Equal((expectedOn, mixed), BoardSections.Switch(members, e => e.AutoFetch));
    }
}
