using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Repos;

namespace RepoBoard.Core.Tests.Repos;

/// <summary>The repository list on disk: never lost, never overwritten when this version cannot read it.</summary>
public sealed class ConfigStoreTests : IDisposable
{
    private readonly TestFolder _folder = new();
    private readonly FakeTimeProvider _time = new();
    private readonly ConfigStore _store;

    public ConfigStoreTests() => _store = new ConfigStore(_folder.Combine("config.json"), _time);

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_missing_file_gives_the_decided_defaults()
    {
        var load = await _store.LoadAsync(Ct);

        Assert.Empty(load.Config.Repos);
        Assert.Equal(5, load.Config.AutoSyncMinutes);
        Assert.True(load.Config.Settings.CloseToTray);
        Assert.Equal(NotificationLevel.PullsAndProblems, load.Config.Settings.Notifications);
        Assert.False(load.Config.Settings.TrayHintShown);
        Assert.True(load.Config.Settings.CheckForUpdates); // WP-10: automatic, like FerretSharp
        Assert.Equal(4, load.Config.Settings.UpdateCheckHours);
        Assert.Null(load.Config.Settings.UpdateNotified);
        Assert.True(load.CanSave);
        Assert.Null(load.Problem);
    }

    [Fact]
    public async Task The_list_round_trips()
    {
        var config = new BoardConfig
        {
            Repos = [new RepoEntry(_folder.Combine("a"), AutoFetch: true), new RepoEntry(_folder.Combine("b"), true, true)],
            AutoSyncMinutes = 15,
            Settings = new AppSettings
            {
                CloseToTray = false, Notifications = NotificationLevel.Problems, TrayHintShown = true,
                CheckForUpdates = false, UpdateCheckHours = 24, UpdateNotified = "0.2.0",
            },
        };

        await _store.SaveAsync(config, Ct);
        var load = await _store.LoadAsync(Ct);

        Assert.Equal(config.Repos, load.Config.Repos);
        Assert.Equal(15, load.Config.AutoSyncMinutes);
        Assert.Equal(config.Settings, load.Config.Settings);
    }

    [Fact]
    public async Task A_file_of_a_newer_version_is_not_overwritten()
    {
        File.WriteAllText(_store.File, """{ "version": 99, "repos": [] }""");

        var load = await _store.LoadAsync(Ct);

        Assert.False(load.CanSave);
        Assert.NotNull(load.Problem);
    }

    [Fact]
    public async Task A_broken_file_is_kept_as_a_copy_before_the_list_starts_empty()
    {
        File.WriteAllText(_store.File, "{ not json");

        var load = await _store.LoadAsync(Ct);

        Assert.True(load.CanSave);
        Assert.Empty(load.Config.Repos);
        var copy = Assert.Single(Directory.GetFiles(_folder.Path, "config.json.bad-*"));
        Assert.Equal("{ not json", File.ReadAllText(copy));
    }

    /// <summary>
    /// A file edited by hand: null entries, empty and relative paths, a repository twice, an interval not offered, a
    /// notification level that does not exist, an update interval not offered.
    /// </summary>
    [Fact]
    public async Task A_hand_edited_file_is_cleaned_up_on_reading()
    {
        var path = _folder.Combine("a").Replace("\\", "\\\\", StringComparison.Ordinal);
        File.WriteAllText(_store.File, $$"""
            { "version": 1, "autoSyncMinutes": 7, "settings": { "notifications": 9, "closeToTray": false, "updateCheckHours": 3 }, "repos": [
              null, { "path": "" }, { "path": "relative" }, { "path": "{{path}}", "autoFetch": true }, { "path": "{{path}}" } ] }
            """);

        var load = await _store.LoadAsync(Ct);

        var entry = Assert.Single(load.Config.Repos);
        Assert.True(entry.AutoFetch);
        Assert.Equal(5, load.Config.AutoSyncMinutes);
        Assert.Equal(new AppSettings { CloseToTray = false }, load.Config.Settings);
    }

    [Fact]
    public async Task A_file_from_before_the_settings_gets_the_defaults()
    {
        File.WriteAllText(_store.File, """{ "version": 1, "repos": [], "settings": null }""");

        var load = await _store.LoadAsync(Ct);

        Assert.Equal(new AppSettings(), load.Config.Settings);
    }

    /// <summary>What each state of the file means for saving (CLAUDE.md §2: a file this version cannot read is never overwritten; review 0.4.0, C3).</summary>
    [Theory]
    [InlineData("null", true)]                                   // empty: nothing to lose
    [InlineData("{ \"version\": 99, \"repos\": [] }", false)]     // newer: may hold what this version does not know
    [InlineData("{ broken", true)]                               // broken: kept as a copy first
    [InlineData("﻿{ \"version\": 1, \"repos\": [] }", true)] // a BOM is read past
    public async Task Each_state_of_the_file_says_whether_it_may_be_saved(string content, bool canSave)
    {
        await File.WriteAllTextAsync(_store.File, content, Ct);

        Assert.Equal(canSave, (await _store.LoadAsync(Ct)).CanSave);
    }

    [Fact]
    public async Task A_file_that_is_no_utf8_is_broken_and_kept()
    {
        await File.WriteAllBytesAsync(_store.File, [(byte)'{', 0xFF, 0xFE, (byte)'}'], Ct);

        var load = await _store.LoadAsync(Ct);

        Assert.True(load.CanSave);
        Assert.NotNull(load.Problem);
        Assert.Single(Directory.GetFiles(_folder.Path, "config.json.bad-*"));

        await _store.LoadAsync(Ct); // the same file again: the copy kept before is reused
        Assert.Single(Directory.GetFiles(_folder.Path, "config.json.bad-*"));
    }

    /// <summary>
    /// A broken file whose copy cannot be written is not saved over: without its copy it would be gone (review 0.5.0, C6 – the
    /// path had no test). Here a folder stands where the copy would go.
    /// </summary>
    [Fact]
    public async Task A_broken_file_whose_copy_fails_is_never_saved_over()
    {
        await File.WriteAllTextAsync(_store.File, "{ broken", Ct);
        Directory.CreateDirectory($"{_store.File}.bad-{_time.GetLocalNow():yyyyMMdd-HHmmss}");

        var load = await _store.LoadAsync(Ct);

        Assert.False(load.CanSave);
        Assert.NotNull(load.Problem);
    }

    /// <summary>A file another program holds (a backup, a virus scanner) is not read and not saved over (Windows only: elsewhere locks are advisory).</summary>
    [Fact]
    public async Task A_file_held_by_another_program_is_not_saved_over()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "File locks are advisory outside Windows.");
        await File.WriteAllTextAsync(_store.File, "{ \"version\": 1, \"repos\": [] }", Ct);

        ConfigLoad load;
        using (new FileStream(_store.File, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            load = await _store.LoadAsync(Ct);
        }

        Assert.False(load.CanSave);
        Assert.NotNull(load.Problem);
    }

    public void Dispose() => _folder.Dispose();
}
