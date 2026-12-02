using RepoBoard.Core.Board;

namespace RepoBoard.UI.State;

/// <summary>The tabs at the right of the detail view (WP-29): a file's diff, the history with a commit, branches, stash.</summary>
public enum RepoPageTab
{
    Diff,
    History,
    Branches,
    Stash,
}

public static class RepoPageTabs
{
    /// <summary>
    /// The tab the detail view opens with: the diff while there is something to look at in the working copy (changes, an
    /// unfinished merge or rebase – the case the view was made for), else the history.
    /// </summary>
    public static RepoPageTab Initial(RepoState repo) =>
        repo.Unfinished is not null || repo.Status is { IsClean: false } ? RepoPageTab.Diff : RepoPageTab.History;
}
