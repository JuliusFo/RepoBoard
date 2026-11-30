using RepoBoard.Core.Git;

namespace RepoBoard.Core.Tests.Git;

/// <summary>
/// Commands that write commits and may sign each of them, or reset the worktree, run with <see cref="GitRunner.CommitTimeout"/>:
/// a gpg passphrase in pinentry ran into the 30 s of a local call, which ends git halfway (WP-07). No test held it (review
/// 0.5.0, C11) – a git that only records the time limit of each call.
/// </summary>
public sealed class GitClientTimeoutTests
{
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Merge_rebase_continue_skip_and_abort_have_the_time_of_a_commit()
    {
        var git = new RecordingGit();
        var client = new GitClient(git);
        var id = new string('a', 40);

        await client.MergeAsync("/r", "feature", Ct);
        await client.RebaseAsync("/r", id, Ct);
        await client.ContinueAsync("/r", GitOperation.Rebase, Ct);
        await client.SkipAsync("/r", GitOperation.CherryPick, Ct);
        await client.AbortAsync("/r", GitOperation.Merge, Ct);

        Assert.Equal(5, git.Calls.Count);
        Assert.All(git.Calls, call => Assert.Equal(GitRunner.CommitTimeout, call.Timeout));
    }

    /// <summary>Review 0.5.0, D1: the version git names, on every platform – and nothing from an answer that is no version.</summary>
    [Theory]
    [InlineData("git version 2.41.0.windows.1\n", "2.41.0")]
    [InlineData("git version 2.39.2 (Apple Git-143)\n", "2.39.2")]
    [InlineData("git version 2.56.1\n", "2.56.1")]
    [InlineData("git version 3.0\n", "3.0.0")]
    [InlineData("", null)]
    [InlineData("'git' is not recognized", null)]
    public void The_version_is_read_from_what_git_says(string output, string? expected) =>
        Assert.Equal(expected, GitClient.ParseVersion(output)?.ToString(3));

    /// <summary>Review 0.5.0, D1 (the user's decision): an older git than RepoBoard needs is named in the activity log at start.</summary>
    [Fact]
    public async Task An_older_git_is_named_at_start()
    {
        using var folder = new TestFolder();
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var board = new RepoBoard.Core.Board.BoardService(new GitClient(new OldGit()), new RepoBoard.Core.Repos.ConfigStore(folder.Combine("config.json"), time), time);

        await board.LoadAsync(Ct);
        await board.CheckGitAsync(Ct);

        var entry = Assert.Single(board.Activity.Entries);
        Assert.Equal(RepoBoard.Core.Resources.TextFormat.Format(RepoBoard.Core.Resources.SyncText.Git_TooOld, "2.39.2", "2.40"), entry.Text);
    }

    private sealed class OldGit : GitRunner
    {
        public override Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args, GitCallMode mode, TimeSpan timeout,
            string? input, CancellationToken cancellationToken) =>
            Task.FromResult(new GitResult(0, args[0] == "--version" ? "git version 2.39.2\n" : "", ""));
    }

    private sealed class RecordingGit : GitRunner
    {
        public List<(string Command, TimeSpan Timeout)> Calls { get; } = [];

        public override Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args, GitCallMode mode, TimeSpan timeout,
            string? input, CancellationToken cancellationToken)
        {
            Calls.Add((Command(args), timeout));
            return Task.FromResult(new GitResult(0, "", ""));
        }
    }
}
