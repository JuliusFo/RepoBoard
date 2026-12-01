using RepoBoard.Core.Git;
using RepoBoard.Testing;

namespace RepoBoard.Core.Tests.Git;

/// <summary>
/// "Ahead" counts against the upstream only; a branch that pushes to another remote (a fork) must not look like one with
/// nothing to push (code review: the push button was off there although a push would send commits).
/// </summary>
public sealed class PushTargetTests : IDisposable
{
    private readonly GitSandbox _git = new();
    private readonly GitClient _client = new(new GitRunner());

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

        var (status, result) = await _client.StatusAsync(_git.Mine, Ct);

        Assert.True(status is { Ahead: 0, HasUpstream: true }, result.Message);
        Assert.Equal(elsewhere, status.PushesElsewhere);
    }

    public void Dispose() => _git.Dispose();
}
