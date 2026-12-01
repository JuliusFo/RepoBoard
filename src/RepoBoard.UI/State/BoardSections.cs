using RepoBoard.Core.Board;
using RepoBoard.Core.Repos;

namespace RepoBoard.UI.State;

/// <summary>
/// One part of the table (WP-11): a group under its header, or the repositories in none. Without groups the board is one
/// section without a header, as before.
/// </summary>
/// <param name="Group">Null for the repositories in no group.</param>
/// <param name="Members">Every repository in it, whatever the filter shows: what its header's actions work on.</param>
/// <param name="Shown">The rows the table shows under the header.</param>
/// <param name="Open">Not collapsed: every member the filter finds shows.</param>
/// <param name="HasHeader">Groups exist: every section has its header, also the one of the repositories in none.</param>
public sealed record BoardSection(RepoGroup? Group, IReadOnlyList<RepoState> Members, IReadOnlyList<RepoState> Shown, bool Open, bool HasHeader)
{
    /// <summary>Identifies the section across renders (a group's name, or none).</summary>
    public string Key => Group?.Name ?? "";
}

/// <summary>
/// Where a dragged repository was dropped (dom.js resolves with the target's data-drop): onto a header – <see cref="Path"/>
/// null, <see cref="Group"/> the group's name or null for the repositories in none – or onto a repository's row, before or
/// <see cref="After"/> it (decision of the user, 2026-12-01).
/// </summary>
public sealed record RepoDrop(string? Group, string? Path, bool After);

/// <summary>How the board falls into sections, and what a drop on a section's header or a repository's row does.</summary>
public static class BoardSections
{
    /// <summary>What a drop on the header of the repositories in none names (data-drop).</summary>
    public const string NoGroup = "none";

    /// <summary>What a drop on a section's header names (data-drop): "g:" and the group's name, or "none".</summary>
    public static string HeaderDrop(string? group) => group is null ? NoGroup : "g:" + group;

    /// <summary>What a drop on a repository's row names (data-drop, with data-drop-sides): "r:" and its path.</summary>
    public static string RowDrop(RepoState repo) => "r:" + repo.Path;

    /// <summary>What dom.js resolved with after dragging a repository; null for nothing it knows.</summary>
    public static RepoDrop? ParseRepoDrop(string? drop) => drop switch
    {
        NoGroup => new(null, null, false),
        ['g', ':', .. var group] => new(group, null, false),
        [('<' or '>') and var side, 'r', ':', _, ..] => new(null, drop[3..], side == '>'),
        _ => null,
    };

    /// <summary>
    /// Every repository in the order the board shows them – the groups in their order, then the ones in none – whatever a
    /// filter or folded group hides: the list of "Update all" (code review feat/repo-order; the board's list itself mixes
    /// the groups).
    /// </summary>
    public static IReadOnlyList<RepoState> BoardOrder(IReadOnlyList<RepoState> repos, IReadOnlyList<RepoGroup> groups) =>
        [.. Of(repos, groups, BoardFilterKind.All, "", ungroupedOpen: true).SelectMany(s => s.Members)];

    /// <summary>
    /// Every row the table shows – the repositories of the open sections and the worktree rows under them. An opened row
    /// not among them is closed: hidden, it would read branches and history with every status (review WP-04) – also in a
    /// folded group, which the old <c>BoardFilter.ShownWorktrees</c> did not know (review 1.3.0, B2).
    /// </summary>
    public static IReadOnlySet<RepoState> ShownRows(IReadOnlyList<BoardSection> sections, Func<RepoState, bool> worktreesOpen,
        BoardFilterKind kind, string search)
    {
        var repos = sections.SelectMany(s => s.Shown).ToList();
        return repos.Concat(repos.SelectMany(r => BoardFilter.VisibleWorktrees(r, worktreesOpen(r), kind, search))).ToHashSet();
    }

    /// <summary>Its repositories are in the order of their names already ("Sort by name" of a group's menu has nothing to do).</summary>
    public static bool IsSortedByName(IReadOnlyList<RepoState> members) =>
        members.Zip(members.Skip(1)).All(p => StringComparer.OrdinalIgnoreCase.Compare(p.First.Name, p.Second.Name) <= 0);

    /// <summary>
    /// The sections in the board's order: the groups as the user ordered them, then the repositories in none. A collapsed
    /// section shows only what a chip or the search narrows to (as a closed worktree group, WP-04); a section the chip or
    /// search leaves empty is not shown. An empty group shows while nothing narrows – it is where a repository can be
    /// dropped; so does the header of the repositories in none, where one is dropped to take it out of its group.
    /// </summary>
    public static IReadOnlyList<BoardSection> Of(IReadOnlyList<RepoState> repos, IReadOnlyList<RepoGroup> groups, BoardFilterKind kind, string search,
        bool ungroupedOpen)
    {
        if (groups.Count == 0)
        {
            return [new BoardSection(null, repos, [.. BoardFilter.Visible(repos, kind, search)], true, false)];
        }

        var narrowed = BoardFilter.IsNarrowed(kind, search);
        var sections = new List<BoardSection>();
        foreach (var group in groups)
        {
            Add(group, [.. repos.Where(r => RepoGroup.Names.Equals(r.Entry.Group, group.Name))], !group.Collapsed);
        }

        // A group not in the list cannot happen after the configuration is read; if it did, the repository shows here.
        Add(null, [.. repos.Where(r => r.Entry.Group is null || !groups.Any(g => RepoGroup.Names.Equals(g.Name, r.Entry.Group)))], ungroupedOpen);
        return sections;

        void Add(RepoGroup? group, IReadOnlyList<RepoState> members, bool open)
        {
            IReadOnlyList<RepoState> shown = open || narrowed ? [.. BoardFilter.Visible(members, kind, search)] : [];
            if (!narrowed || shown.Count > 0)
            {
                sections.Add(new BoardSection(group, members, shown, open, true));
            }
        }
    }

    /// <summary>
    /// Where a group dragged onto <paramref name="target"/>'s header goes, as an index in the list without it (what
    /// <c>BoardService.MoveGroupAsync</c> takes): right before it, where the line shows – dragged down it landed after the
    /// target while the line stood above (review 1.3.0, A22). Onto the repositories in none (null): to the end. -1 if
    /// <paramref name="dragged"/> is unknown.
    /// </summary>
    public static int MoveIndex(IReadOnlyList<RepoGroup> groups, string dragged, string? target)
    {
        if (RepoGroup.Find(groups, dragged) is null)
        {
            return -1;
        }

        var rest = groups.Where(g => !RepoGroup.Names.Equals(g.Name, dragged)).ToList();
        var index = RepoGroup.IndexIn(rest, target);
        return index < 0 ? rest.Count : index;
    }

    /// <summary>
    /// The facts in the head of a group's menu (WP-27): how many of its repositories have local changes, are behind their
    /// upstream, have auto-fetch on.
    /// </summary>
    public static (int Changes, int Behind, int AutoSync) Facts(IReadOnlyList<RepoState> members) =>
        (members.Count(r => r.Status is { IsClean: false }), members.Count(r => r.Status is { Behind: > 0 }), members.Count(r => r.Entry.AutoFetch));

    /// <summary>The auto-sync switch of a header: on when every member's is, mixed when some are.</summary>
    public static (bool On, bool Mixed) Switch(IReadOnlyList<RepoState> members, Func<RepoEntry, bool> of)
    {
        var on = members.Count(r => of(r.Entry));
        return (members.Count > 0 && on == members.Count, on > 0 && on < members.Count);
    }
}
