using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.Core.Sync;

namespace RepoBoard.Core.Tests.Git;

/// <summary>A sandbox with a board and the helpers the history and pick tests share (review 0.5.0, C12).</summary>
public abstract class BoardGitTest : IDisposable
{
    private protected readonly GitSandbox _git = new();
    private protected readonly GitClient _client = new(new GitRunner());
    private protected readonly FakeTimeProvider _time = new();
    private protected readonly BoardService _board;

    protected BoardGitTest() =>
        _board = Boards.New(_git.Root, _time);

    private protected CancellationToken Ct => TestContext.Current.CancellationToken;

    private protected string Mine(string path) => Path.Combine(_git.Mine, path);

    private protected string Head(string rev = "HEAD") => GitSandbox.Git(_git.Mine, "rev-parse", rev).Trim();

    private protected async Task<RepoState> OpenMineAsync()
    {
        await _board.AddAsync([_git.Mine], Ct);
        var repo = _board.Repos.Single();
        await _board.SetWantsDetailsAsync(repo, true, Ct);
        return repo;
    }

    private protected async Task<CommitDetails> DetailsAsync(RepoState repo, string rev)
    {
        var (commit, error) = await _board.CommitDetailsAsync(repo, Head(rev), Ct);
        Assert.True(commit is not null, error);
        return commit;
    }

    /// <summary>A branch "feature" off main with one commit, Mine back on main.</summary>
    private protected string Feature(string file = "f.txt", string content = "feature")
    {
        GitSandbox.Git(_git.Mine, "switch", "-c", "feature");
        GitSandbox.Commit(_git.Mine, file, content);
        var id = Head();
        GitSandbox.Git(_git.Mine, "switch", "main");
        return id;
    }

    public void Dispose() => _git.Dispose();
}
