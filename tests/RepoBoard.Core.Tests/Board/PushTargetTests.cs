using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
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

    public void Dispose() => _git.Dispose();
}
