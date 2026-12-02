using RepoBoard.Core;
using RepoBoard.Core.Resources;
using RepoBoard.UI.Resources;

namespace RepoBoard.UI.State;

/// <summary>The sections of the settings page (WP-28), in the order of the list at the left.</summary>
public enum SettingsPart { Appearance, General, AutoSync, Repos, Branches, Updates }

/// <summary>The rows of the settings page; the page asks the filter by these keys.</summary>
public enum SettingKey
{
    ColorScheme,
    Language,
    CloseToTray,
    Autostart,
    Notifications,
    AutoSyncInterval,
    AutoSyncPause,
    Scan,
    CleanUpBranches,
    Version,
    CheckForUpdates,
    UpdateCheckInterval,
}

/// <summary>One row of the settings page as the search sees it.</summary>
/// <param name="Words">What the row shows besides label and hint (the options of a choice, the label of a button).</param>
/// <param name="Button">The button of an action row (<c>SettingsAction</c>); null for a choice (code review R3: it was the
/// first of the words).</param>
public sealed record SettingsEntry(SettingKey Key, SettingsPart Part, string Label, string Hint, IReadOnlyList<string> Words, string? Button = null);

/// <summary>
/// Everything the settings page shows, for its search (WP-28, from FerretSharp WP-34): one list, so a row the page shows
/// cannot be missing from the search (<c>SettingsCatalogTests</c> checks every <see cref="SettingKey"/>).
/// </summary>
public static class SettingsCatalog
{
    /// <summary>The options in the notes about <c>--theme</c> and <c>--lang</c>.</summary>
    public const string ThemeOption = "--theme";

    public const string LanguageOption = "--lang";

    // Properties, not static fields: the texts would keep the language of the first access.
    public static IReadOnlyList<(SettingsPart Part, string Label)> Parts =>
    [
        (SettingsPart.Appearance, SettingsText.Part_Appearance),
        (SettingsPart.General, SettingsText.Part_General),
        (SettingsPart.AutoSync, SettingsText.Part_AutoSync),
        (SettingsPart.Repos, SettingsText.Part_Repos),
        (SettingsPart.Branches, SettingsText.Part_Branches),
        (SettingsPart.Updates, SettingsText.Part_Updates),
    ];

    public static string LabelOf(SettingsPart part) => Parts.First(p => p.Part == part).Label;

    /// <summary>
    /// The rows as the page shows them now: "Check automatically" and its interval only for an installed RepoBoard (the
    /// page shows neither in a build).
    /// </summary>
    public static IReadOnlyList<SettingsEntry> Entries(bool installed)
    {
        List<SettingsEntry> entries =
        [
            new(SettingKey.ColorScheme, SettingsPart.Appearance, SettingsText.ColorScheme, SettingsText.ColorScheme_Hint, Labels(SettingsOptions.ColorSchemes)),
            new(SettingKey.Language, SettingsPart.Appearance, SettingsText.Language, SettingsText.Language_Hint, Labels(SettingsOptions.Languages)),
            new(SettingKey.CloseToTray, SettingsPart.General, SettingsText.CloseToTray, SettingsText.CloseToTray_Hint, []),
            new(SettingKey.Autostart, SettingsPart.General, SettingsText.Autostart, SettingsText.Autostart_Hint, []),
            new(SettingKey.Notifications, SettingsPart.General, SettingsText.Notifications, SettingsText.Notifications_Hint, Labels(SettingsOptions.Notifications)),
            new(SettingKey.AutoSyncInterval, SettingsPart.AutoSync, SettingsText.Interval, SettingsText.Interval_Hint, Labels(SettingsOptions.AutoSyncIntervals)),
            new(SettingKey.AutoSyncPause, SettingsPart.AutoSync, SettingsText.Pause, SettingsText.Pause_Hint, []),
            new(SettingKey.Scan, SettingsPart.Repos, SettingsText.Scan, BoardText.Scan_Hint, [BoardText.Scan], BoardText.Scan),
            new(SettingKey.CleanUpBranches, SettingsPart.Branches, SettingsText.CleanUp, BoardText.Branches_CleanUpAll_Hint, [BoardText.Branches_CleanUp], BoardText.Branches_CleanUp),
            new(SettingKey.Version, SettingsPart.Updates, TextFormat.Format(UpdateText.Version, AppVersion.Current),
                installed ? UpdateText.VersionInstalled : UpdateText.VersionNotInstalled, []),
        ];
        if (installed)
        {
            entries.Add(new(SettingKey.CheckForUpdates, SettingsPart.Updates, UpdateText.CheckAutomatically, UpdateText.CheckAutomatically_Hint, []));
            entries.Add(new(SettingKey.UpdateCheckInterval, SettingsPart.Updates, UpdateText.Interval, UpdateText.Interval_Hint, Labels(SettingsOptions.UpdateIntervals)));
        }

        return entries;
    }

    /// <summary>
    /// The entry of <paramref name="key"/>: a row of the page shows its label, hint and button from here, so the search
    /// finds what the row shows – the texts stood twice, and a new hint in the row left the search with the old words
    /// (review 1.3.0, B6).
    /// </summary>
    public static SettingsEntry Of(SettingKey key) => Entries(installed: true).First(e => e.Key == key);

    private static string[] Labels<T>(IReadOnlyList<(T Value, string Label)> options) => [.. options.Select(o => o.Label)];
}

/// <summary>
/// What the settings page shows for a search (WP-28, from FerretSharp WP-34), worked out once per query: without a query the
/// selected section with all its rows; with one every section with a matching row, and only those rows.
/// </summary>
public sealed class SettingsFilter
{
    private readonly HashSet<SettingKey> _matching = [];
    private readonly HashSet<SettingsPart> _parts = [];

    public SettingsFilter(SettingsSearch search, IReadOnlyList<SettingsEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(entries);
        Search = search;
        foreach (var entry in entries.Where(e => search.Matches([e.Label, e.Hint, SettingsCatalog.LabelOf(e.Part), .. e.Words])))
        {
            _matching.Add(entry.Key);
            _parts.Add(entry.Part);
        }
    }

    public SettingsSearch Search { get; }

    public bool IsActive => Search.IsActive;

    /// <summary>A search that matches nothing at all.</summary>
    public bool IsEmpty => IsActive && _parts.Count == 0;

    /// <summary>Whether the section shows: the selected one without a search, else one with a matching row.</summary>
    public bool ShowsSection(SettingsPart part, SettingsPart selected) => IsActive ? _parts.Contains(part) : part == selected;

    /// <summary>A row shows: always without a search, else if it matches.</summary>
    public bool Shows(SettingKey key) => !IsActive || _matching.Contains(key);

    /// <summary>The class that hides a row and its notes that do not match the search (<c>class="settings-row @…"</c>).</summary>
    public string HideClass(SettingKey key) => Shows(key) ? "" : "no-match";
}
