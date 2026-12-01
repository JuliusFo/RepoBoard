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
        Assert.Equal(ColorScheme.System, load.Config.Settings.ColorScheme); // WP-28: as Windows until chosen
        Assert.Equal(UiLanguage.System, load.Config.Settings.Language);
        Assert.True(load.CanSave);
        Assert.Null(load.Problem);
    }

    [Fact]
    public async Task The_list_round_trips()
    {
        var config = new BoardConfig
        {
            Repos = [new RepoEntry(_folder.Combine("a"), AutoFetch: true, Group: "Work"), new RepoEntry(_folder.Combine("b"), true, true)],
            Groups = [new RepoGroup("Work"), new RepoGroup("Private", Collapsed: true)],
            AutoSyncMinutes = 15,
            Settings = new AppSettings
            {
                CloseToTray = false, Notifications = NotificationLevel.Problems, TrayHintShown = true,
                CheckForUpdates = false, UpdateCheckHours = 24, UpdateNotified = "0.2.0",
                ColorScheme = ColorScheme.Dark, Language = UiLanguage.German,
            },
        };

        await _store.SaveAsync(config, Ct);
        var load = await _store.LoadAsync(Ct);

        Assert.Equal(config.Repos, load.Config.Repos);
        Assert.Equal(config.Groups, load.Config.Groups);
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
    /// notification level that does not exist, an update interval not offered, a color scheme and a language that do not
    /// exist (WP-28).
    /// </summary>
    [Fact]
    public async Task A_hand_edited_file_is_cleaned_up_on_reading()
    {
        var path = _folder.Combine("a").Replace("\\", "\\\\", StringComparison.Ordinal);
        File.WriteAllText(_store.File, $$"""
            { "version": 1, "autoSyncMinutes": 7, "settings": { "notifications": 9, "closeToTray": false, "updateCheckHours": 3, "colorScheme": 7, "language": 5 }, "repos": [
              null, { "path": "" }, { "path": "relative" }, { "path": "{{path}}", "autoFetch": true }, { "path": "{{path}}" } ] }
            """);

        var load = await _store.LoadAsync(Ct);

        var entry = Assert.Single(load.Config.Repos);
        Assert.True(entry.AutoFetch);
        Assert.Equal(5, load.Config.AutoSyncMinutes);
        Assert.Equal(new AppSettings { CloseToTray = false }, load.Config.Settings);
    }

    /// <summary>
    /// Code review WP-28: reading the settings at start never throws – a repository path with a NUL character made the
    /// clean-up throw, and in <c>Program.Main</c> RepoBoard ended before its log existed. The board's load reports it.
    /// </summary>
    [Fact]
    public async Task Reading_the_settings_at_start_never_throws()
    {
        var path = (_folder.Combine("a") + "\0b").Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\0", "\\u0000", StringComparison.Ordinal);
        await File.WriteAllTextAsync(_store.File, $$"""{ "version": 2, "repos": [ { "path": "{{path}}" } ], "settings": { "language": "german" } }""", Ct);

        var settings = await ConfigStore.ReadSettingsAsync(_store.File, Ct);

        Assert.Equal(UiLanguage.System, settings.Language);
    }

    /// <summary>
    /// Code review WP-28: a name the enum does not know (<c>"de"</c> as on the command line) takes the default of that
    /// setting – before, it made the whole file broken, and the board started empty. An object or a list in its place too.
    /// </summary>
    [Theory]
    [InlineData("\"loud\"", "\"auto\"", "\"de\"")]
    [InlineData("null", "{ \"mode\": \"dark\" }", "[ \"de\" ]")]
    public async Task An_unknown_value_of_a_setting_takes_its_default_and_keeps_the_list(string notifications, string colorScheme, string language)
    {
        var path = _folder.Combine("a").Replace("\\", "\\\\", StringComparison.Ordinal);
        File.WriteAllText(_store.File, $$"""
            { "version": 2, "settings": { "notifications": {{notifications}}, "colorScheme": {{colorScheme}}, "language": {{language}}, "closeToTray": false },
              "repos": [ { "path": "{{path}}" } ] }
            """);

        var load = await _store.LoadAsync(Ct);

        Assert.Null(load.Problem);
        Assert.Single(load.Config.Repos);
        Assert.Equal(new AppSettings { CloseToTray = false }, load.Config.Settings);
    }

    /// <summary>
    /// Groups edited by hand (WP-11): null and nameless ones dropped, names trimmed, a name twice (in any case) kept once, a
    /// repository in a group that does not exist in none, one in "work" in "Work".
    /// </summary>
    [Fact]
    public async Task Hand_edited_groups_are_cleaned_up_on_reading()
    {
        var a = _folder.Combine("a").Replace("\\", "\\\\", StringComparison.Ordinal);
        var b = _folder.Combine("b").Replace("\\", "\\\\", StringComparison.Ordinal);
        File.WriteAllText(_store.File, $$"""
            { "version": 2, "groups": [ null, { "name": " " }, { "name": " Work ", "collapsed": true }, { "name": "WORK" }, { "name": "Private" } ],
              "repos": [ { "path": "{{a}}", "group": "work" }, { "path": "{{b}}", "group": "Gone" } ] }
            """);

        var load = await _store.LoadAsync(Ct);

        Assert.Equal([new RepoGroup("Work", Collapsed: true), new RepoGroup("Private")], load.Config.Groups);
        Assert.Equal(["Work", null], load.Config.Repos.Select(r => r.Group));
    }

    /// <summary>
    /// A group's color (decision of the user, 2026-12-01): written as its name, left out when there is none; a name the
    /// palette does not know, a number outside it, an object or a list in its place reads as none and keeps the group.
    /// </summary>
    [Fact]
    public async Task A_groups_color_is_written_as_its_name_and_an_unknown_one_reads_as_none()
    {
        await _store.SaveAsync(new BoardConfig { Groups = [new RepoGroup("Work", Color: GroupColor.Purple), new RepoGroup("Private")] }, Ct);
        var written = await File.ReadAllTextAsync(_store.File, Ct);
        Assert.Contains("\"color\": \"purple\"", written, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(written, "\"color\""));

        File.WriteAllText(_store.File, """
            { "version": 2, "groups": [ { "name": "A", "color": "magenta" }, { "name": "B", "color": 99 }, { "name": "C", "color": { "r": 1 } },
              { "name": "D", "color": [ "red" ] }, { "name": "E", "color": "TEAL" }, { "name": "F", "color": 0 }, { "name": "G", "color": null } ] }
            """);

        var load = await _store.LoadAsync(Ct);

        Assert.Null(load.Problem);
        Assert.Equal(
            [null, null, null, null, GroupColor.Teal, GroupColor.Blue, null],
            load.Config.Groups.Select(g => g.Color));
        Assert.Equal(["A", "B", "C", "D", "E", "F", "G"], load.Config.Groups.Select(g => g.Name));
    }

    /// <summary>
    /// WP-11: a file of RepoBoard 1.0 (version 1) reads as one without groups and is saved as version 2 – which RepoBoard 1.0
    /// then reads as newer and never saves over, so the groups are not lost by going back.
    /// </summary>
    [Fact]
    public async Task A_file_of_version_1_reads_without_groups_and_is_saved_as_version_2()
    {
        var path = _folder.Combine("a").Replace("\\", "\\\\", StringComparison.Ordinal);
        File.WriteAllText(_store.File, $$"""{ "version": 1, "repos": [ { "path": "{{path}}", "autoFetch": true } ] }""");

        var load = await _store.LoadAsync(Ct);
        await _store.SaveAsync(load.Config, Ct);

        Assert.Empty(load.Config.Groups);
        Assert.Null(Assert.Single(load.Config.Repos).Group);
        Assert.Contains("\"version\": 2", File.ReadAllText(_store.File), StringComparison.Ordinal);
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

    /// <summary>
    /// WP-28: the start reads the settings for the UI language before the board loads – a file it cannot use gives the
    /// defaults and is left alone (no copy: the board's load keeps one and reports it).
    /// </summary>
    [Theory]
    [InlineData("""{ "version": 2, "settings": { "language": "german", "colorScheme": "dark" } }""", UiLanguage.German)]
    [InlineData("""{ "version": 99, "settings": { "language": "german" } }""", UiLanguage.System)] // newer
    [InlineData("{ broken", UiLanguage.System)]
    [InlineData(null, UiLanguage.System)] // missing
    public async Task The_start_reads_the_settings_without_touching_the_file(string? content, UiLanguage expected)
    {
        if (content is not null)
        {
            await File.WriteAllTextAsync(_store.File, content, Ct);
        }

        var settings = await ConfigStore.ReadSettingsAsync(_store.File, Ct);

        Assert.Equal(expected, settings.Language);
        Assert.Equal(content is null ? [] : [_store.File], Directory.GetFiles(_folder.Path));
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
