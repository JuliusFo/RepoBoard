using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

public sealed class RepoPageTabsTests
{
    /// <summary>
    /// The detail view opens on the diff while the working copy has something to look at – changes, an unfinished merge
    /// even with every conflict resolved – and on the history of a clean one (WP-29).
    /// </summary>
    [Theory]
    [InlineData(false, null, RepoPageTab.History)]
    [InlineData(true, null, RepoPageTab.Diff)]
    [InlineData(false, GitOperation.Merge, RepoPageTab.Diff)]
    public void The_view_opens_where_there_is_something_to_see(bool changed, GitOperation? operation, RepoPageTab expected)
    {
        var repo = new RepoState(new RepoEntry(Path.Combine(Path.GetTempPath(), "page")))
        {
            Status = new RepoStatus("main", "abc", "origin/main", 0, 0, changed ? [new FileChange("a.txt", null, '.', 'M', false, false)] : []),
            Unfinished = operation is { } kind ? new OperationInfo(kind, "k", null, null, null, null, null) : null,
        };

        Assert.Equal(expected, RepoPageTabs.Initial(repo));
    }
}
