using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.IO;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Tests.Board;

/// <summary>Discarding changes and the stash (WP-06, ADR 0016) against real git.</summary>
public sealed class StashTests : IDisposable
{
    private readonly GitSandbox _git = new();
    private readonly GitClient _client = new(new GitRunner());
    private readonly FakeTimeProvider _time = new();
    private readonly FakeRecycleBin _bin;
    private readonly BoardService _board;

    public StashTests()
    {
        _bin = new FakeRecycleBin(Path.Combine(_git.Root, "recycled"));
        _board = NewBoard(_bin);
    }

    private BoardService NewBoard(IRecycleBin? bin) =>
        new(_client, new ConfigStore(Path.Combine(_git.Root, "config.json"), _time), _time, recycleBin: bin);

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Mine(string path) => Path.Combine(_git.Mine, path);

    private string Read(string path) => File.ReadAllText(Mine(path));

    private IReadOnlyList<string> StashList() =>
        GitSandbox.Git(_git.Mine, "stash", "list", "--format=%gs").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static async Task<RepoState> OpenAsync(BoardService board, string path, CancellationToken ct)
    {
        await board.AddAsync([path], ct);
        var repo = board.Repos.Single();
        await board.SetWantsDetailsAsync(repo, true, ct);
        return repo;
    }

    private Task<RepoState> OpenMineAsync() => OpenAsync(_board, _git.Mine, Ct);

    [Fact]
    public async Task Discard_puts_files_back_keeps_the_changes_in_the_stash_and_apply_brings_them_back()
    {
        GitSandbox.Commit(_git.Mine, "b.txt", "b");
        GitSandbox.Commit(_git.Mine, "d.txt", "d");
        GitSandbox.Commit(_git.Mine, "[e].txt", "brackets");
        GitSandbox.Commit(_git.Mine, "e.txt", "e");
        File.WriteAllText(Mine("b.txt"), "b changed");
        File.Delete(Mine("d.txt"));
        File.WriteAllText(Mine("[e].txt"), "brackets changed");
        File.WriteAllText(Mine("e.txt"), "e stays changed"); // "[e].txt" as a pattern would match it (review WP-05)
        File.WriteAllText(Mine("c.txt"), "new");
        var repo = await OpenMineAsync();

        Assert.True(await _board.DiscardChangesAsync(repo, ["b.txt", "d.txt", "[e].txt", "c.txt"], Ct), repo.Error);

        Assert.Equal("b", Read("b.txt"));
        Assert.Equal("d", Read("d.txt"));
        Assert.Equal("brackets", Read("[e].txt"));
        Assert.Equal("e stays changed", Read("e.txt"));
        Assert.False(File.Exists(Mine("c.txt")));
        Assert.Equal([Path.GetFullPath(Mine("c.txt"))], _bin.Recycled);
        var message = Assert.Single(repo.Details!.Stashes).Message;
        Assert.EndsWith(TextFormat.Format(SyncText.Discard_StashMessage, "b.txt, d.txt, [e].txt"), message, StringComparison.Ordinal);
        Assert.Equal(["[e].txt", "b.txt", "d.txt"], await _board.StashFilesAsync(repo, repo.Details.Stashes[0], Ct));
        Assert.Contains(_board.Activity.Entries, e => e.Text == TextFormat.Format(SyncText.Discarded_Both, TextFormat.Format(SyncText.Discard_StashMessage, "b.txt, d.txt, [e].txt")));

        Assert.True(await _board.ApplyStashAsync(repo, repo.Details.Stashes[0], pop: false, Ct), repo.Error);

        Assert.Equal("b changed", Read("b.txt"));
        Assert.False(File.Exists(Mine("d.txt")));
        Assert.Equal("brackets changed", Read("[e].txt"));
        Assert.Single(repo.Details!.Stashes); // apply keeps the entry
    }

    [Fact]
    public async Task A_partly_staged_file_goes_back_to_its_staged_version()
    {
        File.WriteAllText(Mine("a.txt"), "staged\n");
        GitSandbox.Git(_git.Mine, "add", "a.txt");
        File.WriteAllText(Mine("a.txt"), "staged\nmore\n");
        var repo = await OpenMineAsync();

        Assert.True(await _board.DiscardChangesAsync(repo, ["a.txt"], Ct), repo.Error);

        Assert.Equal("staged\n", Read("a.txt"));
        Assert.Equal("a.txt", GitSandbox.Git(_git.Mine, "diff", "--cached", "--name-only").Trim()); // the index stays
        Assert.Equal(["a.txt"], await _board.StashFilesAsync(repo, Assert.Single(repo.Details!.Stashes), Ct));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)] // the note names both (second review pass WP-06)
    [InlineData(false, false, true)] // git listed a.txt as changed without autoRefreshIndex (second review pass WP-06)
    public async Task A_file_whose_content_is_heads_goes_back_from_the_index_without_losing_the_staged_version(bool withChangedFile,
        bool withNewFile, bool autoRefreshOff)
    {
        // Staged and changed back to HEAD's content, added and deleted: "stash push" alone found nothing to put back, failed
        // after it had staged them, and the staged version was gone (code review WP-06, reproduced).
        if (autoRefreshOff)
        {
            GitSandbox.Git(_git.Mine, "config", "diff.autoRefreshIndex", "false");
        }

        GitSandbox.Commit(_git.Mine, "b.txt", "b");
        File.WriteAllText(Mine("a.txt"), "staged");
        File.WriteAllText(Mine("n.txt"), "new staged");
        GitSandbox.Git(_git.Mine, "add", "a.txt", "n.txt");
        File.WriteAllText(Mine("a.txt"), "one"); // HEAD's content (GitSandbox commits "a.txt" with "one")
        File.Delete(Mine("n.txt"));
        List<string> files = ["a.txt", "n.txt"];
        if (withChangedFile)
        {
            File.WriteAllText(Mine("b.txt"), "b changed");
            files.Add("b.txt");
        }

        if (withNewFile)
        {
            File.WriteAllText(Mine("c.txt"), "new");
            files.Add("c.txt");
        }

        var repo = await OpenMineAsync();

        Assert.True(await _board.DiscardChangesAsync(repo, files, Ct), repo.Error);

        Assert.Equal("staged", Read("a.txt"));
        Assert.Equal("new staged", Read("n.txt"));
        Assert.Equal(["a.txt", "n.txt"], GitSandbox.Git(_git.Mine, "diff", "--cached", "--name-only").Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal("b", Read("b.txt"));
        if (withChangedFile)
        {
            // Only the file that held something of its own is discarded into the entry.
            var message = Assert.Single(repo.Details!.Stashes).Message;
            Assert.EndsWith(TextFormat.Format(SyncText.Discard_StashMessage, "b.txt"), message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(StashList());
            var note = withNewFile ? SyncText.Discarded_RestoredAndRecycled : SyncText.Discarded_Restored;
            Assert.Contains(_board.Activity.Entries, e => e.Text == note);
        }
    }

    /// <summary>
    /// git changes the index before it puts the files back: failing after that, the index goes back – with the flags of its
    /// entries, or a sparse checkout shows every file outside the cone as deleted (second review pass WP-06).
    /// </summary>
    [Fact]
    public async Task A_stash_that_fails_halfway_puts_the_index_back_with_its_flags()
    {
        GitSandbox.Commit(_git.Mine, "b.txt", "b");
        GitSandbox.Commit(_git.Mine, "s.txt", "skipped");
        GitSandbox.Git(_git.Mine, "update-index", "--skip-worktree", "s.txt");
        File.WriteAllText(Mine("b.txt"), "b changed");
        // Stages what changed, as "stash push" does first, and then fails.
        var board = new BoardService(new GitClient(new StashPushGit(repo => { GitSandbox.Git(repo, "add", "-u"); return false; })),
            new ConfigStore(Path.Combine(_git.Root, "config.json"), _time), _time, recycleBin: _bin);
        var repo = await OpenAsync(board, _git.Mine, Ct);

        Assert.False(await board.DiscardChangesAsync(repo, ["b.txt"], Ct));

        Assert.Contains(TextFormat.Format(SyncText.Discard_Failed, "stash push failed"), repo.Error, StringComparison.Ordinal);
        Assert.Equal("", GitSandbox.Git(_git.Mine, "diff", "--cached", "--name-only").Trim());
        Assert.Equal("b changed", Read("b.txt"));
        Assert.StartsWith("S ", GitSandbox.Git(_git.Mine, "ls-files", "-v", "s.txt"), StringComparison.Ordinal);
    }

    /// <summary>git can succeed and save nothing: the top of the list decides, not the exit code (code review WP-06).</summary>
    [Fact]
    public async Task A_stash_that_saves_nothing_is_not_reported_as_done()
    {
        File.WriteAllText(Mine("a.txt"), "changed");
        var board = new BoardService(new GitClient(new StashPushGit(_ => true)),
            new ConfigStore(Path.Combine(_git.Root, "config.json"), _time), _time, recycleBin: _bin);
        var repo = await OpenAsync(board, _git.Mine, Ct);

        Assert.False(await board.StashAsync(repo, "wip", includeUntracked: false, Ct));
        Assert.Contains(SyncText.Stash_NothingSaved, repo.Error, StringComparison.Ordinal);

        Assert.False(await board.DiscardChangesAsync(repo, ["a.txt"], Ct));
        Assert.Contains(SyncText.Stash_NothingSaved, repo.Error, StringComparison.Ordinal);
        Assert.Equal("changed", Read("a.txt"));
        Assert.Empty(StashList());
    }

    /// <summary>A submodule's own changes stay in the submodule: neither offered to discard nor "nothing to stash" (code review WP-06).</summary>
    [Fact]
    public async Task A_changed_submodule_is_not_discarded_and_stash_says_why()
    {
        GitSandbox.Git(_git.Mine, "-c", "protocol.file.allow=always", "submodule", "add", _git.Remote, "lib");
        GitSandbox.Git(_git.Mine, "commit", "-m", "submodule");
        File.WriteAllText(Path.Combine(_git.Mine, "lib", "a.txt"), "changed in the submodule");
        var repo = await OpenMineAsync();

        var lib = Assert.Single(repo.Status!.Changes);
        Assert.True(lib.Submodule);
        Assert.False(StashCheck.CanDiscard(lib));
        Assert.False(await _board.StashAsync(repo, "", includeUntracked: true, Ct));
        Assert.Contains(SyncText.Stash_OnlySubmodule, repo.Error, StringComparison.Ordinal);
        Assert.Empty(StashList());
    }

    [Fact]
    public async Task Discard_works_with_the_users_apply_whitespace_error()
    {
        // git puts the files back with "apply -R": HEAD's trailing space counted as an error and the staged version was lost
        // (code review WP-06, reproduced).
        GitSandbox.Git(_git.Mine, "config", "apply.whitespace", "error");
        GitSandbox.Commit(_git.Mine, "w.txt", "x  \n");
        File.WriteAllText(Mine("w.txt"), "y\n");
        var repo = await OpenMineAsync();

        Assert.True(await _board.DiscardChangesAsync(repo, ["w.txt"], Ct), repo.Error);

        Assert.Equal("x  \n", Read("w.txt"));
        Assert.Single(repo.Details!.Stashes);
    }

    [Fact]
    public async Task Discard_leaves_a_new_file_alone_whose_name_windows_would_change()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows drops a dot at the end of a name.");
        File.WriteAllText(@"\\?\" + Mine("foo."), "dot");
        File.WriteAllText(Mine("foo"), "beside");
        var repo = await OpenMineAsync();

        // "foo." became "foo" on the way to the recycle bin (code review WP-06, reproduced with GetFullPath).
        Assert.False(await _board.DiscardChangesAsync(repo, ["foo."], Ct));

        Assert.Contains(TextFormat.Format(SyncText.Discard_OddName, "foo."), repo.Error, StringComparison.Ordinal);
        Assert.Equal("beside", Read("foo"));
        Assert.Empty(_bin.Recycled);
    }

    [Fact]
    public async Task Apply_refuses_to_overwrite_an_ignored_file()
    {
        File.WriteAllText(Mine("gen.txt"), "stashed");
        GitSandbox.Git(_git.Mine, "add", "gen.txt");
        var repo = await OpenMineAsync();
        Assert.True(await _board.StashAsync(repo, "gen", includeUntracked: false, Ct), repo.Error);
        File.AppendAllText(Path.Combine(_git.Mine, ".git", "info", "exclude"), "gen.txt\n");
        File.WriteAllText(Mine("gen.txt"), "mine, ignored");
        await _board.RefreshAsync(repo, Ct);

        // git would overwrite it without a word (code review WP-06; checked without the board's check).
        Assert.False(await _board.ApplyStashAsync(repo, repo.Details!.Stashes[0], pop: true, Ct));

        Assert.Contains(TextFormat.Format(SyncText.Pick_Ignored, "gen.txt"), repo.Error, StringComparison.Ordinal);
        Assert.Equal("mine, ignored", Read("gen.txt"));
        Assert.Single(repo.Details!.Stashes);
    }

    [Fact]
    public async Task Discard_refuses_when_a_file_changed_since_the_question()
    {
        File.WriteAllText(Mine("a.txt"), "changed");
        File.WriteAllText(Mine("c.txt"), "new");
        var repo = await OpenMineAsync();
        GitSandbox.Git(_git.Mine, "add", "c.txt"); // another session staged it meanwhile

        Assert.False(await _board.DiscardChangesAsync(repo, ["a.txt", "c.txt"], Ct));

        Assert.Contains(SyncText.Operation_FilesChanged, repo.Error, StringComparison.Ordinal);
        Assert.Equal("changed", Read("a.txt"));
        Assert.True(File.Exists(Mine("c.txt")));
        Assert.Empty(StashList());
        Assert.Empty(_bin.Recycled);
    }

    [Fact]
    public async Task Without_a_recycle_bin_nothing_is_discarded()
    {
        var board = NewBoard(null);
        File.WriteAllText(Mine("a.txt"), "changed");
        File.WriteAllText(Mine("c.txt"), "new");
        var repo = await OpenAsync(board, _git.Mine, Ct);

        Assert.False(await board.DiscardChangesAsync(repo, ["a.txt", "c.txt"], Ct));

        Assert.Contains(SyncText.Discard_NoRecycleBin, repo.Error, StringComparison.Ordinal);
        Assert.Equal("changed", Read("a.txt")); // not stashed first: all or nothing
        Assert.True(File.Exists(Mine("c.txt")));
        Assert.Empty(StashList());
    }

    [Fact]
    public async Task Stash_with_new_files_and_pop_brings_everything_back()
    {
        File.WriteAllText(Mine("a.txt"), "changed");
        File.WriteAllText(Mine("c.txt"), "new");
        var repo = await OpenMineAsync();

        Assert.True(await _board.StashAsync(repo, "  wip  ", includeUntracked: true, Ct), repo.Error);

        Assert.True(repo.Status!.IsClean);
        var entry = Assert.Single(repo.Details!.Stashes);
        Assert.Equal("On main: wip", entry.Message);
        Assert.Equal(["a.txt", "c.txt"], await _board.StashFilesAsync(repo, entry, Ct));

        Assert.True(await _board.ApplyStashAsync(repo, entry, pop: true, Ct), repo.Error);

        Assert.Equal("changed", Read("a.txt"));
        Assert.Equal("new", Read("c.txt"));
        Assert.Empty(repo.Details!.Stashes);
    }

    [Fact]
    public async Task Stash_without_new_files_says_so_instead_of_saving_nothing()
    {
        File.WriteAllText(Mine("c.txt"), "new");
        var repo = await OpenMineAsync();

        // git itself would succeed with "No local changes to save" and save nothing.
        Assert.False(await _board.StashAsync(repo, "", includeUntracked: false, Ct));

        Assert.Contains(SyncText.Stash_OnlyNew, repo.Error, StringComparison.Ordinal);
        Assert.Empty(StashList());
    }

    [Fact]
    public async Task Drop_takes_the_entry_the_page_showed_even_after_the_list_moved()
    {
        File.WriteAllText(Mine("a.txt"), "first");
        var repo = await OpenMineAsync();
        Assert.True(await _board.StashAsync(repo, "first", includeUntracked: false, Ct), repo.Error);
        var shown = repo.Details!.Stashes[0];
        File.WriteAllText(Mine("a.txt"), "second");
        GitSandbox.Git(_git.Mine, "stash", "push", "-m", "second"); // another session: "first" is stash@{1} now

        Assert.True(await _board.DropStashAsync(repo, shown, Ct), repo.Error);

        Assert.Equal(["On main: second"], StashList());
        Assert.False(await _board.DropStashAsync(repo, shown, Ct));
        Assert.Contains(SyncText.Stash_Gone, repo.Error, StringComparison.Ordinal);
        Assert.Equal(["On main: second"], StashList());
    }

    [Fact]
    public async Task Pop_with_a_conflict_keeps_the_entry()
    {
        File.WriteAllText(Mine("a.txt"), "stashed");
        var repo = await OpenMineAsync();
        Assert.True(await _board.StashAsync(repo, "mine", includeUntracked: false, Ct), repo.Error);
        GitSandbox.Commit(_git.Mine, "a.txt", "committed");
        await _board.RefreshAsync(repo, Ct);
        var entry = repo.Details!.Stashes[0];

        Assert.False(await _board.ApplyStashAsync(repo, entry, pop: true, Ct));

        Assert.Contains(SyncText.Stash_ApplyConflicts, repo.Error, StringComparison.Ordinal);
        Assert.Equal(1, repo.Status!.Conflicts);
        Assert.Single(repo.Details!.Stashes);
        // With the conflict open, applying again keeps out with a reason.
        Assert.False(await _board.ApplyStashAsync(repo, entry, pop: false, Ct));
        Assert.Contains(SyncText.StashApply_Conflicts, repo.Error, StringComparison.Ordinal);
    }

    public void Dispose() => _git.Dispose();

    /// <summary>Runs git, but "stash push" only calls <paramref name="push"/>: true is git's success, false its failure.</summary>
    private sealed class StashPushGit(Func<string, bool> push) : GitRunner
    {
        public override Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args, GitCallMode mode, TimeSpan timeout,
            string? input, CancellationToken cancellationToken)
        {
            var at = args.ToList().IndexOf("stash");
            return at >= 0 && at + 1 < args.Count && args[at + 1] == "push"
                ? Task.FromResult(push(workingDirectory) ? new GitResult(0, "", "") : new GitResult(1, "", "stash push failed"))
                : base.RunAsync(workingDirectory, args, mode, timeout, input, cancellationToken);
        }
    }

    /// <summary>Moves the files into a folder of the test, as the system's recycle bin would keep them.</summary>
    private sealed class FakeRecycleBin(string folder) : IRecycleBin
    {
        public List<string> Recycled { get; } = [];

        public Task<string?> RecycleAsync(IReadOnlyList<string> files, CancellationToken ct)
        {
            Directory.CreateDirectory(folder);
            foreach (var file in files)
            {
                File.Move(file, Path.Combine(folder, Recycled.Count + "-" + Path.GetFileName(file)));
                Recycled.Add(file);
            }

            return Task.FromResult<string?>(null);
        }
    }
}
