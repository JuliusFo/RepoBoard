using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Tests.Board;

/// <summary>
/// What the tests of deleting branches share (WP-08, ADR 0017): a sandbox, a board with a log, branches merged and deleted
/// by the colleague. Three classes, run side by side – as one class of fourteen tests in a row, it decided the time of the
/// whole run (review 1.3.0, C4).
/// </summary>
public abstract class BranchTestBase : IDisposable
{
    private protected readonly GitSandbox _git = new();
    private protected readonly FakeTimeProvider _time = new();
    private protected readonly InfoLog _log = new();
    private protected readonly BoardService _board;

    private protected BranchTestBase() =>
        _board = new BoardService(new GitClient(new GitRunner()), new ConfigStore(Path.Combine(_git.Root, "config.json"), _time), _time, _log);

    /// <summary>What the board writes to the log file (Serilog in the app).</summary>
    private protected sealed class InfoLog : Microsoft.Extensions.Logging.ILogger<BoardService>
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _messages = new();

        public IReadOnlyList<string> Messages => [.. _messages];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter) => _messages.Enqueue(formatter(state, exception));
    }

    private protected CancellationToken Ct => TestContext.Current.CancellationToken;

    private protected async Task<RepoState> AddMineAsync()
    {
        await _board.AddAsync([_git.Mine], Ct);
        return _board.Repos.Single();
    }

    /// <summary>A branch of <see cref="GitSandbox.Mine"/> from origin/main with one commit of its own; pushed unless said so.</summary>
    private protected string Branch(string name, string file = "", bool push = true)
    {
        GitSandbox.Git(_git.Mine, "switch", "-c", name, "origin/main");
        GitSandbox.Commit(_git.Mine, file.Length > 0 ? file : name + ".txt", name);
        if (push)
        {
            GitSandbox.Git(_git.Mine, "push", "-u", "origin", name);
        }

        GitSandbox.Git(_git.Mine, "switch", "main");
        return GitSandbox.Git(_git.Mine, "rev-parse", name).Trim();
    }

    /// <summary>The colleague merges <paramref name="name"/> into main on the remote: a merge commit, or a squash merge.</summary>
    private protected void TheyMerge(string name, bool squash = false)
    {
        GitSandbox.Git(_git.Theirs, "pull", "--ff-only");
        if (squash)
        {
            GitSandbox.Git(_git.Theirs, "merge", "--squash", "origin/" + name);
            GitSandbox.Git(_git.Theirs, "commit", "-m", "squash " + name);
        }
        else
        {
            GitSandbox.Git(_git.Theirs, "merge", "--no-ff", "--no-edit", "origin/" + name);
        }

        GitSandbox.Git(_git.Theirs, "push");
    }

    /// <summary>The colleague deletes the branch on the remote, as after a merged pull request.</summary>
    private protected void TheyDelete(string name)
    {
        GitSandbox.Git(_git.Theirs, "push", "origin", "--delete", name);
    }

    private protected void Fetch() => GitSandbox.Git(_git.Mine, "fetch", "--prune");

    private protected bool Exists(string name) => GitSandbox.TryGit(_git.Mine, "rev-parse", "--verify", "--quiet", "refs/heads/" + name);

    private protected bool OnRemote(string name) => GitSandbox.Git(_git.Remote, "branch", "--list", name).Trim().Length > 0;

    private protected async Task<BranchCandidate> AskAsync(RepoState repo, string name) =>
        Assert.Single((await _board.InspectBranchAsync(repo, new BranchInfo(name, false, false, null, 0, 0, false, null), Ct)).Candidates);

    private protected static BranchInfo Remote(string name) => new(name, false, true, null, 0, 0, false, null);

    private protected async Task<RemoteBranchCandidate> AskRemoteAsync(RepoState repo, string name)
    {
        var (candidate, problem) = await _board.InspectRemoteBranchAsync(repo, Remote(name), Ct);
        Assert.Null(problem);
        return candidate!;
    }

    public void Dispose()
    {
        _git.Dispose();
        GC.SuppressFinalize(this);
    }
}
