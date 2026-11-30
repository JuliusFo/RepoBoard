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
