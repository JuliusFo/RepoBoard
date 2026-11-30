using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.UI.Resources;
using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

/// <summary>The question before a discard says where the changes go (WP-06, ADR 0016).</summary>
public sealed class StashToolsTests
{
    private static readonly FileChange Changed = new("a.txt", null, '.', 'M', false, false);
    private static readonly FileChange New = new("c.txt", null, '.', '?', true, false);

    public static TheoryData<FileChange[], string> Cases => new()
    {
        { [Changed], BoardText.Discard_TextStash },
        { [New], BoardText.Discard_TextRecycle },
        { [Changed, New], BoardText.Discard_TextBoth },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_question_names_the_stash_list_the_recycle_bin_or_both(FileChange[] files, string expected) =>
        Assert.Equal(expected, StashTools.DiscardText(files));

    /// <summary>
    /// Tracked files go into a stash entry, which a file marked with "git add -N" keeps out; new files alone go to the recycle
    /// bin. Asked once per kind, not per file (review 0.5.0, A14).
    /// </summary>
    [Fact]
    public void Only_tracked_files_need_a_stash_entry()
    {
        var marked = new FileChange("n.txt", null, '.', 'A', false, false);
        var repo = Repo([Changed, New, marked]);

        Assert.Equal(TextFormat.Format(SyncText.Stash_IntentToAdd, "n.txt"), StashTools.DiscardBlocker(repo, tracked: true));
        Assert.Null(StashTools.DiscardBlocker(repo, tracked: false));
        Assert.Equal(SyncText.Pick_Unknown, StashTools.DiscardBlocker(new RepoState(new RepoEntry("/r")), tracked: false));
    }

    private static RepoState Repo(IReadOnlyList<FileChange> changes) =>
        new(new RepoEntry("/r")) { Status = new RepoStatus("main", "abc", "origin/main", 0, 0, changes) };
}
