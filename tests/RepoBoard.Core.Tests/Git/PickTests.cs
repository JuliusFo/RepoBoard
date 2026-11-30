using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.Core.Sync;

namespace RepoBoard.Core.Tests.Git;

/// <summary>
/// Revert and cherry-pick (WP-09, ADR 0013) against real git – apart from the history: xUnit runs a class's tests one after the
/// other, and the history class alone took 67 s of the Core run (review 0.5.0, C12).
/// </summary>
public sealed class PickTests : BoardGitTest
{
    [Fact]
    public async Task Revert_adds_a_commit_that_undoes_one_of_the_branch()
    {
        GitSandbox.Commit(_git.Mine, "b.txt", "oops");
        var repo = await OpenMineAsync();
        var commit = await DetailsAsync(repo, "HEAD");

        Assert.True(await _board.RevertAsync(repo, commit, Ct));

        Assert.Equal(commit.Id, Head("HEAD~1"));
        Assert.False(File.Exists(Mine("b.txt")));
        Assert.Null(repo.Error);
    }

    [Fact]
    public async Task Cherry_pick_brings_a_commit_of_another_branch_onto_the_current_one()
    {
        Feature();
        // Main moves on: picked onto the feature's own parent within the same second, git would make the very same commit.
        GitSandbox.Commit(_git.Mine, "b.txt", "on main");
        var before = Head();
        var repo = await OpenMineAsync();
        var commit = await DetailsAsync(repo, "feature");
        Assert.False(commit.InHead);

        Assert.True(await _board.CherryPickAsync(repo, commit, Ct));

        Assert.Equal("feature", File.ReadAllText(Mine("f.txt")));
        Assert.Equal(before, Head("HEAD~1")); // a new commit with the same change on top of main
    }

    [Fact]
    public async Task A_change_picked_before_is_not_picked_again()
    {
        Feature();
        GitSandbox.Commit(_git.Mine, "b.txt", "on main");
        var repo = await OpenMineAsync();
        var commit = await DetailsAsync(repo, "feature");
        Assert.True(await _board.CherryPickAsync(repo, commit, Ct));
        var picked = Head();

        commit = await DetailsAsync(repo, "feature");
        Assert.True(await _board.IsAppliedAsync(repo, commit, Ct));
        Assert.False(await _board.CherryPickAsync(repo, commit, Ct));

        // git would have stopped with an empty pick and left it unfinished (E2E WP-09).
        Assert.Null(repo.Operation);
        Assert.Equal(picked, Head());
        Assert.Contains(SyncText.CherryPick_Applied, repo.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each with the board's own reason: git itself refuses "staged", "merge" and "not in head" and leaves "in head" as an
    /// unfinished cherry-pick – a test that only wanted "some error" stayed green without the board's checks (review 0.4.0, C4).
    /// </summary>
    public static TheoryData<string, bool, string> Refusals => new()
    {
        { "changed", true, SyncText.Pick_Changes },
        { "staged", true, SyncText.Pick_Changes },
        { "merge", true, SyncText.Pick_Merge },
        { "not in head", true, SyncText.Revert_NotInHead },
        { "in head", false, SyncText.CherryPick_InHead },
        { "operation", true, OperationText.Running(GitOperation.Merge) },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task Revert_and_cherry_pick_keep_out_where_they_could_mix_with_work(string situation, bool revert, string reason)
    {
        var feature = Feature();
        GitSandbox.Commit(_git.Mine, "b.txt", "on main");
        var repo = await OpenMineAsync();
        var commit = await DetailsAsync(repo, situation == "not in head" ? "feature" : "HEAD");
        switch (situation)
        {
            case "changed":
                File.WriteAllText(Mine("a.txt"), "work in progress");
                break;
            case "staged":
                File.WriteAllText(Mine("a.txt"), "work in progress");
                GitSandbox.Git(_git.Mine, "add", "a.txt");
                break;
            case "merge":
                GitSandbox.Git(_git.Mine, "merge", "--no-edit", "--no-ff", "feature");
                commit = await DetailsAsync(repo, "HEAD");
                break;
            case "operation":
                File.WriteAllText(Path.Combine(_git.Mine, ".git", "MERGE_HEAD"), feature + "\n");
                break;
        }

        var before = Head();
        var a = File.ReadAllText(Mine("a.txt"));

        Assert.False(revert ? await _board.RevertAsync(repo, commit, Ct) : await _board.CherryPickAsync(repo, commit, Ct));

        Assert.Equal(before, Head());
        Assert.Equal(a, File.ReadAllText(Mine("a.txt")));
        Assert.Contains(reason, repo.Error, StringComparison.Ordinal);
        Assert.Equal(situation == "operation" ? GitOperation.Merge : null, repo.Operation); // no pick left unfinished
    }

    [Fact]
    public async Task New_files_do_not_keep_a_revert_out()
    {
        GitSandbox.Commit(_git.Mine, "b.txt", "oops");
        File.WriteAllText(Mine("untracked.txt"), "mine");
        var repo = await OpenMineAsync();

        Assert.True(await _board.RevertAsync(repo, await DetailsAsync(repo, "HEAD"), Ct));
        Assert.Equal("mine", File.ReadAllText(Mine("untracked.txt")));
    }

    [Fact]
    public async Task A_conflict_leaves_the_cherry_pick_unfinished_and_says_how_to_go_on()
    {
        Feature("a.txt", "feature's line");
        GitSandbox.Commit(_git.Mine, "a.txt", "main's line");
        var repo = await OpenMineAsync();
        var commit = await DetailsAsync(repo, "feature");

        Assert.False(await _board.CherryPickAsync(repo, commit, Ct));

        Assert.Equal(GitOperation.CherryPick, repo.Operation);
        Assert.Equal(commit.Id, repo.Unfinished!.Commit);
        Assert.Equal(1, repo.Status!.Conflicts);
        Assert.Contains(SyncText.Operation_Stopped.Split(':')[0], repo.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_ignored_file_at_a_path_of_the_commit_keeps_revert_and_cherry_pick_out(bool revert)
    {
        // Review WP-09: git counts ignored files as expendable and overwrote the user's .env without a word.
        File.WriteAllText(Mine(".gitignore"), ".env\n");
        GitSandbox.Git(_git.Mine, "add", ".gitignore");
        GitSandbox.Git(_git.Mine, "commit", "-m", "ignore .env");
        if (revert)
        {
            File.WriteAllText(Mine(".env"), "SECRET=old");
            GitSandbox.Git(_git.Mine, "add", "-f", ".env");
            GitSandbox.Git(_git.Mine, "commit", "-m", "track .env");
            GitSandbox.Git(_git.Mine, "rm", "-q", "--cached", ".env");
            GitSandbox.Git(_git.Mine, "commit", "-m", "stop tracking .env");
        }
        else
        {
            GitSandbox.Git(_git.Mine, "switch", "-c", "feature");
            File.WriteAllText(Mine(".env"), "SECRET=theirs");
            GitSandbox.Git(_git.Mine, "add", "-f", ".env");
            GitSandbox.Git(_git.Mine, "commit", "-m", "add .env");
            GitSandbox.Git(_git.Mine, "switch", "main");
        }

        File.WriteAllText(Mine(".env"), "SECRET=mine");
        var before = Head();
        var repo = await OpenMineAsync();
        var commit = await DetailsAsync(repo, revert ? "HEAD" : "feature");

        Assert.False(revert ? await _board.RevertAsync(repo, commit, Ct) : await _board.CherryPickAsync(repo, commit, Ct));

        Assert.Equal("SECRET=mine", File.ReadAllText(Mine(".env")));
        Assert.Equal(before, Head());
        Assert.Contains(".env", repo.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_ignored_file_where_the_commit_needs_a_folder_keeps_the_cherry_pick_out()
    {
        // Second review pass WP-09: the file "foo" became a folder for "foo/bar" and was gone.
        File.WriteAllText(Mine(".gitignore"), "foo\nnode_modules/\n");
        GitSandbox.Git(_git.Mine, "add", ".gitignore");
        GitSandbox.Git(_git.Mine, "commit", "-m", "ignore");
        GitSandbox.Git(_git.Mine, "switch", "-c", "feature");
        Directory.CreateDirectory(Mine("foo"));
        File.WriteAllText(Mine(Path.Combine("foo", "bar")), "theirs");
        GitSandbox.Git(_git.Mine, "add", "-f", "foo/bar");
        GitSandbox.Git(_git.Mine, "commit", "-m", "add foo/bar");
        GitSandbox.Git(_git.Mine, "switch", "main");
        File.WriteAllText(Mine("foo"), "mine");
        var before = Head();
        var repo = await OpenMineAsync();

        Assert.False(await _board.CherryPickAsync(repo, await DetailsAsync(repo, "feature"), Ct));

        Assert.Equal("mine", File.ReadAllText(Mine("foo")));
        Assert.Equal(before, Head());
        Assert.Contains("foo", repo.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_ignored_folder_above_the_commits_paths_is_no_obstacle()
    {
        File.WriteAllText(Mine(".gitignore"), "build/\n");
        GitSandbox.Git(_git.Mine, "add", ".gitignore");
        GitSandbox.Git(_git.Mine, "commit", "-m", "ignore");
        GitSandbox.Git(_git.Mine, "switch", "-c", "feature");
        Directory.CreateDirectory(Mine("build"));
        File.WriteAllText(Mine(Path.Combine("build", "kept.txt")), "tracked on purpose");
        GitSandbox.Git(_git.Mine, "add", "-f", "build/kept.txt");
        GitSandbox.Git(_git.Mine, "commit", "-m", "add build/kept.txt");
        GitSandbox.Git(_git.Mine, "switch", "main");
        GitSandbox.Commit(_git.Mine, "b.txt", "main moves on");
        Directory.CreateDirectory(Mine("build"));
        File.WriteAllText(Mine(Path.Combine("build", "output.dll")), "local build output");
        var repo = await OpenMineAsync();

        Assert.True(await _board.CherryPickAsync(repo, await DetailsAsync(repo, "feature"), Ct), repo.Error);

        Assert.Equal("local build output", File.ReadAllText(Mine(Path.Combine("build", "output.dll"))));
    }

    [Fact]
    public async Task Git_itself_keeps_a_new_file_that_a_cherry_pick_would_bring()
    {
        Feature("f.txt", "theirs");
        File.WriteAllText(Mine("f.txt"), "mine, not ignored");
        var before = Head();
        var repo = await OpenMineAsync();

        Assert.False(await _board.CherryPickAsync(repo, await DetailsAsync(repo, "feature"), Ct));

        Assert.Equal("mine, not ignored", File.ReadAllText(Mine("f.txt")));
        Assert.Equal(before, Head());
        Assert.Null(repo.Operation);
    }

    [Fact]
    public async Task A_cherry_pick_that_comes_out_empty_after_a_squash_says_so()
    {
        // Review WP-09: two commits squashed into one have another patch id than each of them, "git cherry" does not see it.
        var first = Feature();
        GitSandbox.Git(_git.Mine, "switch", "feature");
        GitSandbox.Commit(_git.Mine, "g.txt", "second");
        GitSandbox.Git(_git.Mine, "switch", "main");
        GitSandbox.Git(_git.Mine, "merge", "--squash", "feature");
        GitSandbox.Git(_git.Mine, "commit", "-m", "squashed feature");
        var repo = await OpenMineAsync();
        var commit = await DetailsAsync(repo, first);
        Assert.False(await _board.IsAppliedAsync(repo, commit, Ct));

        Assert.False(await _board.CherryPickAsync(repo, commit, Ct));

        Assert.Equal(GitOperation.CherryPick, repo.Operation); // never skipped on its own (decision of the user)
        Assert.Contains(SyncText.CherryPick_Empty, repo.Error, StringComparison.Ordinal);

        // "Skip", as the message says (WP-07).
        Assert.True(await _board.SkipAsync(repo, repo.Unfinished!.Key, [], Ct), repo.Error);
        Assert.Null(repo.Operation);
    }

}
