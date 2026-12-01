using RepoBoard.Core.IO;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Repos;

/// <summary>What loading the config found, and whether it may be written.</summary>
/// <param name="Problem">What to tell the user, null if all is well.</param>
/// <param name="CanSave">False for a file of a newer RepoBoard or one that could not be read: saving would destroy it.</param>
public sealed record ConfigLoad(BoardConfig Config, string? Problem, bool CanSave);

/// <summary>
/// Reads and writes <see cref="AppPaths.ConfigFile"/> (FerretSharp's rules for own JSON files: write atomically, read
/// versioned, never overwrite a file this version cannot read).
/// </summary>
public sealed class ConfigStore(string file, TimeProvider time)
{
    public string File => file;

    public async Task<ConfigLoad> LoadAsync(CancellationToken ct)
    {
        var read = await VersionedJsonFile.ReadAsync<BoardConfig>(file, BoardConfig.CurrentVersion, JsonFiles.Options, ct, normalize: Normalize);
        switch (read.State)
        {
            case JsonFileState.Ok:
                return new(read.Document!, null, true);
            case JsonFileState.Missing:
            case JsonFileState.Empty:
                return new(new BoardConfig(), null, true);
            case JsonFileState.Newer:
                return new(new BoardConfig(), TextFormat.Format(CoreText.Config_Newer, file), false);
            case JsonFileState.Broken:
                try
                {
                    var copy = VersionedJsonFile.KeepCopy(file, time.GetLocalNow());
                    return new(new BoardConfig(), TextFormat.Format(CoreText.Config_Broken, file, read.Error?.Message, copy), true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return new(new BoardConfig(), TextFormat.Format(CoreText.Config_Unreadable, file, ex.Message), false);
                }

            default:
                return new(new BoardConfig(), TextFormat.Format(CoreText.Config_Unreadable, file, read.Error?.Message), false);
        }
    }

    /// <summary>
    /// The saved settings before the app starts (WP-28: the UI language is set before anything renders), without the side
    /// effects of <see cref="LoadAsync"/>: a file that cannot be used gives the defaults and is left alone – the board's load
    /// keeps a copy and reports it. Never throws: it runs in <c>Program.Main</c> before the log exists, where an exception
    /// ended RepoBoard without a word (code review WP-28: a path with a NUL character made <c>Normalize</c> throw).
    /// </summary>
    public static async Task<AppSettings> ReadSettingsAsync(string file, CancellationToken ct)
    {
        try
        {
            var read = await VersionedJsonFile.ReadAsync<BoardConfig>(file, BoardConfig.CurrentVersion, JsonFiles.Options, ct, normalize: Normalize);
            return read.State == JsonFileState.Ok ? read.Document!.Settings : new AppSettings();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new AppSettings();
        }
    }

    public Task SaveAsync(BoardConfig config, CancellationToken ct) =>
        AtomicJsonFile.WriteAsync(file, config with { Version = BoardConfig.CurrentVersion }, JsonFiles.Options, ct);

    /// <summary>
    /// A file edited by hand: no null entries, no empty paths, each repository once, each group once with a usable name and a
    /// color of the palette or none, a repository only in a group that exists (else in none), a sane interval and settings.
    /// </summary>
    private static BoardConfig Normalize(BoardConfig config)
    {
        List<RepoGroup> groups = [.. (config.Groups ?? []).OfType<RepoGroup>()
            .Select(g => RepoGroup.Clean(g.Name) is { } name
                ? g with { Name = name, Color = g.Color is { } color && Enum.IsDefined(color) ? color : null }
                : null)
            .OfType<RepoGroup>()
            .DistinctBy(g => g.Name, RepoGroup.Names)];
        return config with
        {
            Repos = [.. (config.Repos ?? []).OfType<RepoEntry>()
                .Where(r => !string.IsNullOrWhiteSpace(r.Path) && Path.IsPathFullyQualified(r.Path))
                // Kept as the full path: one written by hand with "/" or ".." is the same repository a scan finds (review 0.4.0, A23).
                .Select(r => r with
                {
                    Path = Paths.Full(r.Path),
                    // The group's own spelling: "work" by hand finds "Work".
                    Group = groups.FirstOrDefault(g => RepoGroup.Names.Equals(g.Name, RepoGroup.Clean(r.Group)))?.Name,
                })
                .DistinctBy(r => r.Path, Paths.Comparer)],
            Groups = groups,
            AutoSyncMinutes = BoardConfig.Intervals.Contains(config.AutoSyncMinutes) ? config.AutoSyncMinutes : BoardConfig.DefaultAutoSyncMinutes,
            Settings = config.Settings is { } settings
                ? settings with
                {
                    Notifications = Enum.IsDefined(settings.Notifications) ? settings.Notifications : new AppSettings().Notifications,
                    UpdateCheckHours = AppSettings.UpdateCheckIntervals.Contains(settings.UpdateCheckHours) ? settings.UpdateCheckHours : AppSettings.DefaultUpdateCheckHours,
                    ColorScheme = Enum.IsDefined(settings.ColorScheme) ? settings.ColorScheme : ColorScheme.System,
                    Language = Enum.IsDefined(settings.Language) ? settings.Language : UiLanguage.System,
                }
                : new AppSettings(),
        };
    }
}
