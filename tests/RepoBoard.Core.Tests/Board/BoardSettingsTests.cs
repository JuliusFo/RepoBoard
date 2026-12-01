using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;

namespace RepoBoard.Core.Tests.Board;

/// <summary>The settings beside the board: changed from the page and from the update check on the thread pool.</summary>
public sealed class BoardSettingsTests : IDisposable
{
    private readonly TestFolder _folder = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    /// <summary>
    /// CLAUDE.md §2: a config of a newer RepoBoard stays as it is, whatever the user switches – without the board's check the
    /// first click wrote over it (review 0.4.0, C3).
    /// </summary>
    [Fact]
    public async Task A_config_of_a_newer_version_is_never_saved_over()
    {
        var time = new FakeTimeProvider();
        var file = _folder.Combine("config.json");
        const string newer = "{ \"version\": 99, \"repos\": [ { \"path\": \"/somewhere\", \"newThing\": 1 } ] }";
        await File.WriteAllTextAsync(file, newer, Ct);
        var board = Boards.New(_folder.Path, time);
        await board.LoadAsync(Ct);

        await board.UpdateSettingsAsync(s => s with { CloseToTray = !s.CloseToTray }, Ct);
        await board.SetAutoSyncMinutesAsync(15, Ct);

        Assert.Equal(newer, await File.ReadAllTextAsync(file, Ct));
        Assert.Equal(15, board.AutoSyncMinutes); // holds until the app ends
    }

    /// <summary>
    /// Review 1.3.0, C3: a save that fails (a scanner or OneDrive holds the file) reaches every group and order action –
    /// it says so in the activity log and keeps the change for this run, never throwing into the click. The folder of the
    /// file is a file here, which fails on Linux too.
    /// </summary>
    [Fact]
    public async Task A_save_that_fails_is_said_and_the_change_holds()
    {
        var time = new FakeTimeProvider();
        File.WriteAllText(_folder.Combine("blocked"), "a file where the folder would be");
        var board = new BoardService(new GitClient(new GitRunner()), new ConfigStore(_folder.Combine("blocked", "config.json"), time), time);
        await board.LoadAsync(Ct);

        var problem = await board.AddGroupAsync("Work", Ct);

        Assert.Null(problem);
        Assert.Equal(["Work"], board.Groups.Select(g => g.Name));
        Assert.Single(board.Activity.Entries, e => e.Kind == ActivityKind.Error && e.Text.Contains("config.json", StringComparison.Ordinal));
    }

    /// <summary>
    /// Review WP-10: the update check saves the announced version from the thread pool while the user switches a setting.
    /// The second change must see the first, or the first is lost.
    /// </summary>
    [Fact]
    public async Task Two_changes_at_once_both_stay()
    {
        var time = new FakeTimeProvider();
        var board = Boards.New(_folder.Path, time);
        using var firstReading = new ManualResetEventSlim();
        using var firstMayFinish = new ManualResetEventSlim();

        var first = Task.Run(() => board.UpdateSettingsAsync(s =>
        {
            firstReading.Set();
            firstMayFinish.Wait(TimeSpan.FromSeconds(10), Ct);
            return s with { UpdateNotified = "0.2.0" };
        }, Ct), Ct);
        Assert.True(firstReading.Wait(TimeSpan.FromSeconds(10), Ct));
        string? seen = "not run";
        var second = Task.Run(() => board.UpdateSettingsAsync(s =>
        {
            seen = s.UpdateNotified;
            return s with { CloseToTray = false };
        }, Ct), Ct);
        // The second change reads what the first wrote: without the lock it read the settings before it (review 0.5.0, C9 –
        // "not done yet after a second" could also pass unlocked on a slow machine).
        await Task.WhenAny(second, Task.Delay(TimeSpan.FromSeconds(1), Ct));
        firstMayFinish.Set();
        await Task.WhenAll(first, second);

        Assert.Equal("0.2.0", seen);
        Assert.Equal(("0.2.0", false), (board.Settings.UpdateNotified, board.Settings.CloseToTray));
    }
}
