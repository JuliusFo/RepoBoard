using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Testing;

namespace RepoBoard.Core.Tests.Board;

/// <summary>
/// "Ahead" counts against the upstream only; a branch that pushes to another remote (a fork) must not look like one with
/// nothing to push (code review: the push button was off there although a push would send commits). The board asks when
/// it reads the status it shows, not every status a gate reads (second pass, N1).
/// </summary>
public sealed class PushTargetTests : IDisposable
{
    private readonly GitSandbox _git = new();
    private readonly BoardService _board;

    public PushTargetTests() => _board = Boards.New(_git.Root, new FakeTimeProvider());

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("fork", null, true)] // remote.pushDefault
    [InlineData(null, "fork", true)] // branch.main.pushRemote
    [InlineData("fork", "origin", false)] // the branch's own setting wins
    public async Task A_branch_that_pushes_to_another_remote_says_so(string? pushDefault, string? pushRemote, bool elsewhere)
    {
        var fork = Path.Combine(_git.Root, "fork.git");
        GitSandbox.Git(_git.Root, "init", "--bare", "-b", "main", fork);
        GitSandbox.Git(_git.Mine, "remote", "add", "fork", fork);
        if (pushDefault is not null)
        {
            GitSandbox.Git(_git.Mine, "config", "remote.pushDefault", pushDefault);
        }

        if (pushRemote is not null)
        {
            GitSandbox.Git(_git.Mine, "config", "branch.main.pushRemote", pushRemote);
        }

        await _board.AddAsync([_git.Mine], Ct);
        var repo = Assert.Single(_board.Repos);
        await _board.RefreshAsync(repo, Ct);

        Assert.True(repo.Status is { Ahead: 0, HasUpstream: true }, repo.Error);
        Assert.Equal(elsewhere, repo.Status.PushesElsewhere);
    }

    /// <summary>
    /// Review 1.3.0, A19 (measured: 53 ms beside 63 ms for the status): asked on every status read, the push target
    /// doubled the cost of reading one. Only the configuration changes it: asked again when that changes.
    /// </summary>
    [Fact]
    public async Task The_push_target_is_asked_again_only_when_the_configuration_changes()
    {
        GitSandbox.Git(_git.Mine, "remote", "add", "fork", Path.Combine(_git.Root, "fork.git"));
        var runner = new AskCounter();
        var time = new FakeTimeProvider();
        var board = new BoardService(new GitClient(runner), new ConfigStore(Path.Combine(_git.Root, "count.json"), time), time);
        await board.AddAsync([_git.Mine], Ct);
        var repo = Assert.Single(board.Repos);

        await board.RefreshAsync(repo, Ct);
        await board.RefreshAsync(repo, Ct);
        var asked = runner.Asked;
        GitSandbox.Git(_git.Mine, "config", "remote.pushDefault", "fork");
        File.SetLastWriteTimeUtc(Path.Combine(_git.Mine, ".git", "config"), DateTime.UtcNow.AddMinutes(1)); // a newer write for sure
        await board.RefreshAsync(repo, Ct);

        Assert.Equal(1, asked);
        Assert.Equal(2, runner.Asked);
        Assert.True(repo.Status!.PushesElsewhere);
    }

    private sealed class AskCounter : GitRunner
    {
        private int _asked;

        public int Asked => _asked;

        public override Task<GitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args, GitCallMode mode, TimeSpan timeout,
            string? input, CancellationToken cancellationToken)
        {
            if (args.Any(a => a.Contains("%(push:remotename)", StringComparison.Ordinal)))
            {
                Interlocked.Increment(ref _asked);
            }

            return base.RunAsync(workingDirectory, args, mode, timeout, input, cancellationToken);
        }
    }

    public void Dispose() => _git.Dispose();
}
