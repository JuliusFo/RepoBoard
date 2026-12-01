using RepoBoard.Core.Git;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Tests.Git;

/// <summary>The one place git starts (ADR 0002): what it puts in git's environment, its time limit, and its failures (review 0.4.0, C2).</summary>
public sealed class GitRunnerTests : IDisposable
{
    private readonly GitSandbox _git = new();

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Dictionary<string, string?> Environment(GitCallMode mode) =>
        GitRunner.EnvironmentFor(mode).ToDictionary(e => e.Name, e => e.Value, StringComparer.Ordinal);

    /// <summary>CLAUDE.md §2: what runs in the background never asks for credentials – it fails and says so once.</summary>
    [Fact]
    public void The_background_never_asks_and_a_click_may()
    {
        var background = Environment(GitCallMode.Background);
        Assert.Equal("never", background["GCM_INTERACTIVE"]);
        Assert.Equal("never", background["SSH_ASKPASS_REQUIRE"]);
        Assert.Equal("", background["GIT_ASKPASS"]); // empty: git does not fall back to core.askPass
        Assert.Equal("0", background["GIT_TERMINAL_PROMPT"]);

        var click = Environment(GitCallMode.Interactive);
        Assert.False(click.ContainsKey("GCM_INTERACTIVE"));
        Assert.Equal("0", click["GIT_TERMINAL_PROMPT"]);
        Assert.Equal("0", click["GIT_OPTIONAL_LOCKS"]);
        Assert.Equal(":", click["GIT_EDITOR"]); // "--continue" never waits for an editor (WP-07)
    }

    /// <summary>Review 0.4.0, A20: a hook's or terminal's git variables point every call at their repository.</summary>
    [Theory]
    [InlineData(GitCallMode.Background)]
    [InlineData(GitCallMode.Interactive)]
    public void A_parent_s_repository_never_reaches_git(GitCallMode mode)
    {
        var environment = Environment(mode);

        // Review 0.5.0, A21: the rest of git rev-parse --local-env-vars and the pathspec switches too.
        foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_CONFIG_PARAMETERS", "GIT_CONFIG_COUNT",
                     "GIT_CONFIG", "GIT_SHALLOW_FILE", "GIT_LITERAL_PATHSPECS", "GIT_GLOB_PATHSPECS", "GIT_ICASE_PATHSPECS" })
        {
            Assert.True(environment.TryGetValue(name, out var value) && value is null, name);
        }
    }

    /// <summary>What <see cref="GitRunner.EnvironmentFor"/> says arrives in git – an empty variable included.</summary>
    [Fact]
    public async Task The_environment_reaches_git()
    {
        var result = await new GitRunner().RunAsync(_git.Mine, ["-c", "alias.env=!env", "env"], GitCallMode.Background,
            GitRunner.LocalTimeout, null, Ct);

        Assert.True(result.Success, result.Error);
        var lines = result.Output.Split('\n', StringSplitOptions.TrimEntries);
        Assert.Contains("GIT_ASKPASS=", lines);
        Assert.Contains("GCM_INTERACTIVE=never", lines);
    }

    /// <summary>
    /// Review 0.5.0, A2 (reproduced): a repository's own core.protectNTFS=false let a pull write .git./hooks/post-merge into
    /// .git/hooks and run it. git reads the protection as on in every call, whatever the repository says.
    /// </summary>
    [Fact]
    public async Task The_repository_cannot_turn_off_the_protection_of_the_git_folder()
    {
        GitSandbox.Git(_git.Mine, "config", "core.protectNTFS", "false");

        var result = await new GitRunner().RunAsync(_git.Mine, ["config", "--get", "core.protectNTFS"], GitCallMode.Background,
            GitRunner.LocalTimeout, null, Ct);

        Assert.Equal("true", result.Output.Trim());
    }

    /// <summary>Review 0.4.0, A21: the message names the command, not its arguments – they may hold a whole commit message.</summary>
    [Fact]
    public async Task A_call_without_an_answer_is_cut_off_and_names_its_command()
    {
        var started = DateTime.UtcNow;
        var result = await new GitRunner().RunAsync(_git.Mine, ["-c", "alias.wait=!sleep 20", "wait"],
            GitCallMode.Interactive, TimeSpan.FromMilliseconds(300), null, Ct);

        Assert.False(result.Success);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15));
        Assert.StartsWith("git wait:", result.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Review 1.3.0, A18: a hook that leaves a program running (<c>npm run watch &amp;</c>) keeps git's output open after git
    /// ended – the call waited for that program, held the gate up to the time limit and then reported a pull that worked
    /// as failed. git's end is the end of the call.
    /// </summary>
    [Fact]
    public async Task A_program_a_hook_leaves_running_does_not_hold_the_call()
    {
        var started = DateTime.UtcNow;
        var runner = new GitRunner();
        var result = await runner.RunAsync(_git.Mine, ["-c", "alias.bg=!sleep 20 & echo started", "bg"],
            GitCallMode.Interactive, TimeSpan.FromSeconds(60), null, Ct);

        Assert.True(result.Success, result.Message);
        Assert.Equal("started", result.Output.Trim());
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10), $"{DateTime.UtcNow - started}");
        // Nor do its readers wait for that program: each kept a pool thread for as long as it ran (code review R3).
        await Wait.UntilAsync(() => runner.Reading == 0, "the readers of the call ended");
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15), $"readers ended after {DateTime.UtcNow - started}");
    }

    [Theory]
    [InlineData(new[] { "commit", "-m", "text" }, "commit")]
    [InlineData(new[] { "--literal-pathspecs", "add", "-A", "--", "a" }, "add")]
    [InlineData(new[] { "-c", "x=y", "status" }, "status")]
    public void The_command_is_the_first_word_that_is_no_option(string[] args, string command) =>
        Assert.Equal(command, GitRunner.Command(args));

    [Fact]
    public async Task A_missing_git_and_a_missing_folder_say_which()
    {
        var noGit = await new GitRunner("git-that-does-not-exist").RunAsync(_git.Mine, ["status"], GitCallMode.Interactive,
            GitRunner.LocalTimeout, null, Ct);
        Assert.Equal(SyncText.GitMissing, noGit.Message);

        var gone = Path.Combine(_git.Root, "gone");
        var noFolder = await new GitRunner().RunAsync(gone, ["status"], GitCallMode.Interactive, GitRunner.LocalTimeout, null, Ct);
        Assert.Equal(TextFormat.Format(SyncText.FolderMissing, gone), noFolder.Message); // review 0.4.0, A17: not "git was not found"
    }

    public void Dispose() => _git.Dispose();
}
