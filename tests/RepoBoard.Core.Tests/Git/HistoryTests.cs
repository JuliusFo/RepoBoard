using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.Core.Sync;

namespace RepoBoard.Core.Tests.Git;

/// <summary>History, commit details and the commit tools (WP-09, ADR 0013) against real git.</summary>
public sealed class HistoryTests : BoardGitTest
{
    /// <summary>
    /// Review 0.4.0, A7: git writes the old separators (0x1E, 0x1F) in a subject and an author's name as they are – a
    /// stranger's commit added a made-up commit to the history and shifted its own fields, and its details did not open.
    /// </summary>
    [Fact]
    public async Task Separators_in_a_commit_s_text_neither_add_entries_nor_shift_fields()
    {
        var fake = new string('f', 40);
        GitSandbox.Git(_git.Mine, "commit", "--allow-empty", "--author=Ev\u001fil <e@x.invalid>",
            "-m", $"harmless\u001e{fake}\u001ffffffff\u001f\u001fMallory\u001f1 second ago\u001fHEAD -> main, tag: v9.9.9\u001fspoofed");
        var repo = await OpenMineAsync();

        var log = repo.Details!.Log;
        Assert.Equal(2, log.Count); // the sandbox's first commit and this one
        Assert.DoesNotContain(log, c => c.Id == fake || c.Author == "Mallory");
        Assert.Equal(("Ev\u001fil", Head()), (log[0].Author, log[0].Id));
        Assert.StartsWith("harmless", log[0].Subject, StringComparison.Ordinal);
        Assert.Equal("Ev\u001fil", (await DetailsAsync(repo, "HEAD")).Author);
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef01234567", true)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", true)] // SHA-256
    [InlineData("0123abcd", false)]     // short: a branch "0123abcd" would win (review WP-09)
    [InlineData("0123456789abcdef0123456789abcdef0123456", false)]
    [InlineData("-abcdef", false)]      // an option
    [InlineData("HEAD~1", false)]       // a revision, not an id
    [InlineData("a..b0", false)]        // a range
    [InlineData("0123ABCD", false)]     // git writes ids in lower case
    public void Only_hex_ids_are_commit_ids(string id, bool valid) => Assert.Equal(valid, GitClient.IsCommitId(id));

    [Fact]
    public async Task The_log_tells_whether_more_follows_and_shows_other_branches_on_request()
    {
        GitSandbox.Commit(_git.Mine, "b.txt", "two");
        GitSandbox.Commit(_git.Mine, "c.txt", "three");
        var feature = Feature();
        File.WriteAllText(Mine("HEAD"), "a file named like a ref"); // must not make the revision ambiguous

        var (two, more) = await _client.LogAsync(_git.Mine, 2, all: false, Ct);
        var (three, none) = await _client.LogAsync(_git.Mine, 3, all: false, Ct);
        var (all, _) = await _client.LogAsync(_git.Mine, 10, all: true, Ct);

        Assert.Equal((2, true), (two.Count, more));
        Assert.Equal((3, false), (three.Count, none));
        Assert.Equal(Head(), two[0].Id);
        Assert.Equal([Head("HEAD~1")], two[0].Parents);
        Assert.DoesNotContain(three, c => c.Id == feature);
        Assert.Equal(feature, all[0].Id); // newest first, the feature's commit before main's
    }

    [Fact]
    public async Task Details_have_the_whole_message_and_every_kind_of_file()
    {
        File.WriteAllText(Mine("b.txt"), "to delete");
        File.WriteAllText(Mine("old name.txt"), string.Join('\n', Enumerable.Range(1, 20).Select(n => $"line {n}")));
        GitSandbox.Git(_git.Mine, "add", "-A");
        GitSandbox.Git(_git.Mine, "commit", "-m", "prepare");
        GitSandbox.Git(_git.Mine, "mv", "old name.txt", "new näme.txt");
        GitSandbox.Git(_git.Mine, "rm", "-q", "b.txt");
        File.WriteAllText(Mine("a.txt"), "changed");
        File.WriteAllText(Mine("c.txt"), "new");
        GitSandbox.Git(_git.Mine, "add", "-A");
        GitSandbox.Git(_git.Mine, "commit", "-m", "Subject line\n\nBody with\u001f a separator.");
        var repo = await OpenMineAsync();

        var commit = await DetailsAsync(repo, "HEAD");

        Assert.Equal("Subject line", commit.Subject);
        Assert.Equal("Subject line\n\nBody with\u001f a separator.", commit.Message);
        Assert.Equal(("Test", "test@example.invalid"), (commit.Author, commit.AuthorEmail));
        Assert.Equal([Head("HEAD~1")], commit.Parents);
        Assert.Contains("main", commit.Refs, StringComparison.Ordinal);
        Assert.True(commit.InHead);
        Assert.Equal(
            [new CommitFile("a.txt", null, 'M'), new CommitFile("b.txt", null, 'D'), new CommitFile("c.txt", null, 'A'),
             new CommitFile("new näme.txt", "old name.txt", 'R')],
            commit.Files.OrderBy(f => f.Path, StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_files_diff_is_against_the_parent_and_a_rename_is_one_file()
    {
        File.WriteAllText(Mine("old.txt"), string.Join('\n', Enumerable.Range(1, 20).Select(n => $"line {n}")) + "\n");
        GitSandbox.Git(_git.Mine, "add", "-A");
        GitSandbox.Git(_git.Mine, "commit", "-m", "prepare");
        GitSandbox.Git(_git.Mine, "mv", "old.txt", "new.txt");
        File.WriteAllText(Mine("new.txt"), string.Join('\n', Enumerable.Range(1, 20).Select(n => n == 5 ? "line five" : $"line {n}")) + "\n");
        GitSandbox.Git(_git.Mine, "add", "-A");
        GitSandbox.Git(_git.Mine, "commit", "-m", "rename");
        var repo = await OpenMineAsync();
        var commit = await DetailsAsync(repo, "HEAD");

        var (diff, error) = await _board.CommitDiffAsync(repo, commit, commit.Files.Single(), Ct);

        Assert.True(diff is not null, error);
        Assert.False(diff.IsTwoFiles);
        var hunk = Assert.Single(diff.Hunks);
        Assert.Equal(["line 5"], hunk.Lines.Where(l => l.Kind == DiffLineKind.Removed).Select(l => l.Text));
        Assert.Equal(["line five"], hunk.Lines.Where(l => l.Kind == DiffLineKind.Added).Select(l => l.Text));
    }

    [Fact]
    public async Task A_root_commit_shows_its_files_as_added_and_a_merge_what_it_brought()
    {
        var feature = Feature();
        GitSandbox.Commit(_git.Mine, "m.txt", "main");
        GitSandbox.Git(_git.Mine, "merge", "--no-edit", "--no-ff", "feature");
        var repo = await OpenMineAsync();

        var root = await DetailsAsync(repo, "HEAD~2");
        var merge = await DetailsAsync(repo, "HEAD");

        Assert.True(root.IsRoot);
        Assert.Equal([new CommitFile("a.txt", null, 'A')], root.Files);
        Assert.True(merge.IsMerge);
        Assert.Equal(feature, merge.Parents[1]);
        Assert.Equal([new CommitFile("f.txt", null, 'A')], merge.Files); // against the first parent
        var (diff, _) = await _board.CommitDiffAsync(repo, merge, merge.Files[0], Ct);
        Assert.Equal(["feature"], diff!.Hunks.Single().Lines.Select(l => l.Text));
    }

    [Fact]
    public async Task A_file_above_the_limit_is_not_read()
    {
        File.WriteAllText(Mine("big.txt"), new string('x', (int)FileDiff.MaxFileBytes + 1));
        GitSandbox.Git(_git.Mine, "add", "-A");
        GitSandbox.Git(_git.Mine, "commit", "-m", "big");
        var repo = await OpenMineAsync();
        var commit = await DetailsAsync(repo, "HEAD");

        var (diff, _) = await _board.CommitDiffAsync(repo, commit, commit.Files.Single(), Ct);

        Assert.True(diff!.IsTooLarge);
    }

    [Fact]
    public async Task The_opened_row_reads_more_and_all_branches_with_a_graph()
    {
        for (var i = 0; i < 20; i++)
        {
            GitSandbox.Git(_git.Mine, "commit", "-q", "--allow-empty", "-m", $"n {i}"); // one process each, not add + commit (review 0.4.0, C14)
        }

        var repo = await OpenMineAsync();
        Assert.Equal((BoardService.LogLength, true), (repo.Details!.Log.Count, repo.Details.HasMore));
        Assert.Equal(repo.Details.Log.Count, repo.Details.Graph.Count);

        var feature = Feature();
        GitSandbox.Commit(_git.Mine, "n.txt", "after the feature forked");
        await _board.SetLogAsync(repo, BoardService.LogLength + BoardService.LogStep, all: true, Ct);

        Assert.Equal((23, false), (repo.Details.Log.Count, repo.Details.HasMore));
        Assert.Contains(repo.Details.Log, c => c.Id == feature);
        Assert.Contains(repo.Details.Graph, r => r.Width == 2); // the feature beside main

        await _board.SetWantsDetailsAsync(repo, false, Ct);
        Assert.Equal((BoardService.LogLength, true), (repo.LogLength, repo.LogAll)); // "all" stays, the length does not
    }

    /// <summary>
    /// Review 0.4.0, A13: "all branches" while a status read held the gate – the read was skipped, the box was ticked and the
    /// history still showed HEAD only, up to two minutes for a quiet repository.
    /// </summary>
    [Fact]
    public async Task All_branches_while_a_status_is_read_shows_once_the_read_is_done()
    {
        var feature = Feature();
        var repo = await OpenMineAsync();
        Assert.DoesNotContain(repo.Details!.Log, c => c.Id == feature);

        await repo.Gate.WaitAsync(Ct); // a status read of the file watcher
        var set = _board.SetLogAsync(repo, BoardService.LogLength, all: true, Ct);
        Assert.False(set.IsCompleted);
        repo.Gate.Release();
        await set;

        Assert.Contains(repo.Details!.Log, c => c.Id == feature);
    }

    // ---------- amend ----------

    [Fact]
    public async Task Amend_replaces_an_unpushed_commit_with_the_staged_changes_and_new_message()
    {
        GitSandbox.Commit(_git.Mine, "b.txt", "first");
        var before = Head();
        var repo = await OpenMineAsync();
        Assert.False(repo.Details!.HeadOnRemote);
        Assert.Equal("b.txt: first", await _board.HeadMessageAsync(repo, Ct));
        File.WriteAllText(Mine("b.txt"), "second");
        File.WriteAllText(Mine("c.txt"), "not staged");
        GitSandbox.Git(_git.Mine, "add", "b.txt");

        Assert.True(await _board.CommitAsync(repo, "Better message", push: false, Ct, amend: true));

        Assert.NotEqual(before, Head());
        Assert.Equal(Head("origin/main"), Head("HEAD~1")); // replaced, not added
        Assert.Equal("Better message", GitSandbox.Git(_git.Mine, "log", "-1", "--format=%B").Trim());
        Assert.Equal("second", GitSandbox.Git(_git.Mine, "show", "HEAD:b.txt"));
        Assert.Contains(repo.Status!.Changes, c => c.Path == "c.txt" && c.Untracked); // nothing staged on top
    }

    [Fact]
    public async Task Amend_refuses_a_pushed_commit()
    {
        var repo = await OpenMineAsync(); // HEAD is origin/main
        Assert.True(repo.Details!.HeadOnRemote);
        var before = Head();

        Assert.False(await _board.CommitAsync(repo, "Rewrite history", push: false, Ct, amend: true));

        Assert.Equal(before, Head());
        Assert.Contains(SyncText.Amend_Pushed, repo.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Amend_keeps_out_when_another_commit_came_since_its_message_was_filled_in()
    {
        GitSandbox.Commit(_git.Mine, "b.txt", "mine");
        var filledIn = Head();
        var repo = await OpenMineAsync();
        GitSandbox.Commit(_git.Mine, "c.txt", "another session"); // review WP-09
        var other = Head();

        Assert.False(await _board.CommitAsync(repo, "b.txt: mine, better", push: false, Ct, amend: true, expectedHead: filledIn));

        Assert.Equal(other, Head());
        Assert.Equal("c.txt: another session", GitSandbox.Git(_git.Mine, "log", "-1", "--format=%s").Trim());
        Assert.Contains(SyncText.Amend_HeadMoved, repo.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Amend_keeps_out_while_a_rebase_is_stopped()
    {
        GitSandbox.Commit(_git.Mine, "b.txt", "mine");
        var before = Head();
        var repo = await OpenMineAsync();
        Directory.CreateDirectory(Path.Combine(_git.Mine, ".git", "rebase-merge")); // review WP-09: git would amend

        Assert.False(await _board.CommitAsync(repo, "rewritten", push: false, Ct, amend: true, expectedHead: before));

        Assert.Equal(before, Head());
        Assert.NotNull(repo.Error);
    }

    [Fact]
    public void Paths_go_to_git_in_batches_below_the_command_line_limit()
    {
        string[] paths = [.. Enumerable.Range(0, 1000).Select(i => $"folder/file-{i:D4}.txt")];

        var batches = GitClient.Batches(paths, 2000).ToList();

        Assert.Equal(paths, batches.SelectMany(b => b));
        Assert.All(batches, b => Assert.True(b.Sum(p => p.Length + 1) <= 2000));
        Assert.Equal([["a very long path"]], GitClient.Batches(["a very long path"], 5)); // one path is never split off
    }
}
