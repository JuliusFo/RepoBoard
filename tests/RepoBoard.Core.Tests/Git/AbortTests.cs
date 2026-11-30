using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Tests.Git;

/// <summary>
/// Abort and skip of a stopped merge, rebase, cherry-pick or revert (WP-07, ADR 0015) against real git – apart from merge and
/// rebase: xUnit runs a class's tests one after the other, and together they took 85 s of the Core run (review 0.5.0, C12).
/// </summary>
public sealed class AbortTests : BoardGitTest
{
    [Fact]
    public async Task Abort_goes_back_only_for_the_operation_and_files_the_question_named()
    {
        Diverge();
        var before = Head();
        File.WriteAllText(Mine("new.txt"), "untracked, stays");
        var repo = await OpenMineAsync();
        Assert.False(await _board.MergeAsync(repo, Branch(repo, "feature"), Ct));
        var key = repo.Unfinished!.Key;
        var files = (await _board.DiscardedFilesAsync(repo, Ct))!;
        Assert.Equal(["a.txt"], files);

        // Another session went on meanwhile: a new conflicted or changed file, or another operation.
        Assert.False(await _board.AbortAsync(repo, key, [], Ct));
        Assert.Contains(SyncText.Operation_FilesChanged, repo.Error, StringComparison.Ordinal);
        Assert.False(await _board.AbortAsync(repo, "Merge:0000", files, Ct));
        Assert.NotNull(repo.Unfinished);

        Assert.True(await _board.AbortAsync(repo, key, files, Ct), repo.Error);

        Assert.Null(repo.Unfinished);
        Assert.Equal(before, Head());
        Assert.Equal("main", File.ReadAllText(Mine("a.txt")));
        Assert.Equal("untracked, stays", File.ReadAllText(Mine("new.txt")));
    }

    /// <summary>
    /// Review 0.5.0, A6 (reproduced): "git cherry-pick A B" in the terminal, A resolved and continued, B stops. An abort goes
    /// back to before A – A' and its resolution leave the branch. The question names it, the key holds where the sequence
    /// started, and the activity log keeps where the branch was.
    /// </summary>
    [Fact]
    public async Task Abort_of_a_sequence_names_the_commits_it_takes_and_where_the_branch_was()
    {
        GitSandbox.Git(_git.Mine, "switch", "-c", "feature");
        GitSandbox.Commit(_git.Mine, "a.txt", "A");
        GitSandbox.Commit(_git.Mine, "a.txt", "B");
        GitSandbox.Git(_git.Mine, "switch", "main");
        GitSandbox.Commit(_git.Mine, "a.txt", "main");
        var before = Head();
        Assert.False(GitSandbox.TryGit(_git.Mine, "cherry-pick", "feature~1", "feature"));
        File.WriteAllText(Mine("a.txt"), "resolved");
        GitSandbox.Git(_git.Mine, "add", "a.txt");
        Assert.False(GitSandbox.TryGit(_git.Mine, "-c", "core.editor=:", "cherry-pick", "--continue")); // B stops too
        var made = Head();
        var repo = await OpenMineAsync();

        var info = Assert.IsType<OperationInfo>(repo.Unfinished);
        Assert.Equal(before, info.SequenceStart);
        Assert.Equal(["a.txt: A"], await _board.AbortedCommitsAsync(repo, Ct));
        var files = (await _board.DiscardedFilesAsync(repo, Ct))!;

        Assert.True(await _board.AbortAsync(repo, info.Key, files, Ct), repo.Error);

        Assert.Equal(before, Head());
        Assert.Contains(_board.Activity.Entries, e => e.Text == TextFormat.Format(SyncText.Aborted_Commits, SyncText.Operation_CherryPick,
            TextFormat.Plural(1, SyncText.CommitsOne, SyncText.CommitsOther), made[..7], made));
    }

    /// <summary>
    /// Review 0.5.0, C4: "a new file the user staged stays" was tested for a merge only – what the operation brings is read
    /// differently for each kind (AddedByAsync), and a mixed-up range there would count the user's file as the operation's
    /// and delete it, or keep the operation's. Each kind stops at a conflict with its own new file (brought.txt) staged; the
    /// user stages mine.txt; after abort or skip mine.txt is untracked and kept, brought.txt follows the operation.
    /// </summary>
    [Theory]
    [InlineData(GitOperation.CherryPick, false)]
    [InlineData(GitOperation.CherryPick, true)]
    [InlineData(GitOperation.Revert, false)]
    [InlineData(GitOperation.Revert, true)]
    [InlineData(GitOperation.Rebase, false)]
    [InlineData(GitOperation.Rebase, true)]
    public async Task Abort_and_skip_keep_a_new_file_staged_meanwhile_for_every_operation(GitOperation kind, bool skip)
    {
        void CommitBoth(string a, string message)
        {
            File.WriteAllText(Mine("a.txt"), a);
            File.WriteAllText(Mine("brought.txt"), "brought");
            GitSandbox.Git(_git.Mine, "add", "-A");
            GitSandbox.Git(_git.Mine, "commit", "-m", message);
        }

        switch (kind)
        {
            case GitOperation.Revert:
                GitSandbox.Commit(_git.Mine, "brought.txt", "brought");
                File.WriteAllText(Mine("a.txt"), "c");
                GitSandbox.Git(_git.Mine, "rm", "-q", "brought.txt");
                GitSandbox.Git(_git.Mine, "commit", "-am", "drop brought.txt"); // reverting it brings brought.txt back
                GitSandbox.Commit(_git.Mine, "a.txt", "d");
                Assert.False(GitSandbox.TryGit(_git.Mine, "revert", "--no-edit", "HEAD~1"));
                break;
            case GitOperation.CherryPick:
                GitSandbox.Git(_git.Mine, "switch", "-c", "feature");
                CommitBoth("feature", "feature");
                GitSandbox.Git(_git.Mine, "switch", "main");
                GitSandbox.Commit(_git.Mine, "a.txt", "main");
                Assert.False(GitSandbox.TryGit(_git.Mine, "cherry-pick", "feature"));
                break;
            default:
                GitSandbox.Git(_git.Mine, "switch", "-c", "feature");
                CommitBoth("feature", "feature");
                GitSandbox.Git(_git.Mine, "switch", "main");
                GitSandbox.Commit(_git.Mine, "a.txt", "main");
                GitSandbox.Git(_git.Mine, "switch", "feature");
                Assert.False(GitSandbox.TryGit(_git.Mine, "rebase", "main"));
                break;
        }

        var repo = await OpenMineAsync();
        Assert.Equal(kind, repo.Operation);
        File.WriteAllText(Mine("mine.txt"), "my new work");
        Assert.True(await _board.StageAsync(repo, ["mine.txt"], Ct), repo.Error);
        var files = (await _board.DiscardedFilesAsync(repo, Ct))!;
        var key = repo.Unfinished!.Key;

        Assert.True(skip ? await _board.SkipAsync(repo, key, files, Ct) : await _board.AbortAsync(repo, key, files, Ct), repo.Error);

        Assert.Equal("my new work", File.ReadAllText(Mine("mine.txt")));
        Assert.Contains(repo.Status!.Changes, c => c is { Path: "mine.txt", Untracked: true });
        // The operation's own file goes with it – except where an abort of a rebase goes back to the branch that has it.
        Assert.Equal(kind == GitOperation.Rebase && !skip, File.Exists(Mine("brought.txt")));
    }

    /// <summary>
    /// Review WP-07: git resets every staged file on an abort – a new file the user staged meanwhile ("Stage all") would be
    /// deleted. It stays; a new file the merge itself brought goes with it.
    /// </summary>
    [Fact]
    public async Task Abort_keeps_a_new_file_staged_meanwhile_but_not_the_operations_own()
    {
        GitSandbox.Git(_git.Mine, "switch", "-c", "feature");
        GitSandbox.Commit(_git.Mine, "a.txt", "feature");
        GitSandbox.Commit(_git.Mine, "brought.txt", "from the branch");
        GitSandbox.Git(_git.Mine, "switch", "main");
        GitSandbox.Commit(_git.Mine, "a.txt", "main");
        var repo = await OpenMineAsync();
        Assert.False(await _board.MergeAsync(repo, Branch(repo, "feature"), Ct));
        File.WriteAllText(Mine("mine.txt"), "my new work");
        Assert.True(await _board.StageAsync(repo, ["mine.txt"], Ct), repo.Error);
        var files = (await _board.DiscardedFilesAsync(repo, Ct))!;
        Assert.Equal(["a.txt"], files); // neither new file goes back as the user's work

        Assert.True(await _board.AbortAsync(repo, repo.Unfinished!.Key, files, Ct), repo.Error);

        Assert.Equal("my new work", File.ReadAllText(Mine("mine.txt")));
        Assert.Contains(repo.Status!.Changes, c => c is { Path: "mine.txt", Untracked: true });
        Assert.False(File.Exists(Mine("brought.txt")));
    }

    /// <summary>
    /// Second review pass WP-07: a new file of the merge the user adapted and staged goes back too – the question names it; a
    /// new file of the user's edited again after staging does not stop the abort ("rm --cached" refused it without -f).
    /// </summary>
    [Fact]
    public async Task Abort_names_an_adapted_file_of_the_merge_and_keeps_a_new_file_edited_after_staging()
    {
        GitSandbox.Git(_git.Mine, "switch", "-c", "feature");
        GitSandbox.Commit(_git.Mine, "a.txt", "feature");
        GitSandbox.Commit(_git.Mine, "brought.txt", "from the branch");
        GitSandbox.Git(_git.Mine, "switch", "main");
        GitSandbox.Commit(_git.Mine, "a.txt", "main");
        var repo = await OpenMineAsync();
        Assert.False(await _board.MergeAsync(repo, Branch(repo, "feature"), Ct));
        File.WriteAllText(Mine("brought.txt"), "adapted");
        File.WriteAllText(Mine("mine.txt"), "staged");
        Assert.True(await _board.StageAsync(repo, ["brought.txt", "mine.txt"], Ct), repo.Error);
        File.WriteAllText(Mine("mine.txt"), "edited after staging");
        var files = (await _board.DiscardedFilesAsync(repo, Ct))!;
        Assert.Equal(["a.txt", "brought.txt", "mine.txt"], files);

        Assert.True(await _board.AbortAsync(repo, repo.Unfinished!.Key, files, Ct), repo.Error);

        Assert.Equal("edited after staging", File.ReadAllText(Mine("mine.txt")));
        Assert.False(File.Exists(Mine("brought.txt")));
    }

    /// <summary>Review WP-07: a commit made in the terminal while the question was open would be dropped by the abort.</summary>
    [Fact]
    public async Task Abort_of_a_rebase_keeps_out_once_a_commit_was_made_meanwhile()
    {
        Diverge(commits: 2);
        GitSandbox.Git(_git.Mine, "switch", "feature");
        var repo = await OpenMineAsync();
        Assert.False(await _board.RebaseAsync(repo, Branch(repo, "main"), Ct));
        var asked = repo.Unfinished!.Key;
        File.WriteAllText(Mine("a.txt"), "resolved in the terminal");
        GitSandbox.Git(_git.Mine, "add", "a.txt");
        GitSandbox.Git(_git.Mine, "commit", "-q", "-m", "committed in the terminal");

        Assert.False(await _board.AbortAsync(repo, asked, [], Ct));

        Assert.Contains(TextFormat.Format(SyncText.Operation_Changed, SyncText.Operation_Rebase), repo.Error, StringComparison.Ordinal);
        Assert.Equal("committed in the terminal", GitSandbox.Git(_git.Mine, "log", "-1", "--format=%s").Trim());
    }
}
