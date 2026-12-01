using System.Globalization;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.UI.Resources;

namespace RepoBoard.UI.State;

/// <summary>The values to choose from on the settings page, with their labels (WP-28, as FerretSharp's).</summary>
public static class SettingsOptions
{
    public static IReadOnlyList<(bool On, string Label)> OnOff => [(true, SettingsText.On), (false, SettingsText.Off)];

    public static IReadOnlyList<(ColorScheme Scheme, string Label)> ColorSchemes =>
        [(ColorScheme.System, SettingsText.ColorScheme_System), (ColorScheme.Light, SettingsText.ColorScheme_Light), (ColorScheme.Dark, SettingsText.ColorScheme_Dark)];

    /// <summary>Each language under its own name, in every UI language (as FerretSharp).</summary>
    public static IReadOnlyList<(UiLanguage Language, string Label)> Languages =>
        [(UiLanguage.System, SettingsText.Language_System), (UiLanguage.English, "English"), (UiLanguage.German, "Deutsch")];

    /// <summary>The language an option is written in, for its <c>lang</c> attribute; null for "As Windows" (the page's).</summary>
    public static string? LangOf(UiLanguage language) => language switch
    {
        UiLanguage.English => "en",
        UiLanguage.German => "de",
        _ => null,
    };

    public static IReadOnlyList<(NotificationLevel Level, string Label)> Notifications =>
    [
        (NotificationLevel.PullsAndProblems, BoardText.Notify_PullsAndProblems),
        (NotificationLevel.Problems, BoardText.Notify_Problems),
        (NotificationLevel.Off, BoardText.Notify_Off),
    ];

    public static IReadOnlyList<(int Minutes, string Label)> AutoSyncIntervals =>
        [.. BoardConfig.Intervals.Select(m => (m, TextFormat.Format(SettingsText.Interval_Minutes, m)))];

    public static IReadOnlyList<(int Hours, string Label)> UpdateIntervals =>
        [.. AppSettings.UpdateCheckIntervals.Select(h => (h, State.UpdateIntervals.Label(h)))];

    /// <summary>
    /// The note under the language (WP-28): what <c>--lang</c> forces, else that the chosen language waits for a restart;
    /// null when the page already shows it. <paramref name="current"/> is the language the page shows.
    /// </summary>
    public static LanguageNote LanguageNoteOf(UiLanguage chosen, CultureInfo current, IAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(appearance);
        if (appearance.LanguageOverride is not null)
        {
            return LanguageNote.Forced;
        }

        return appearance.CultureOf(chosen).TwoLetterISOLanguageName == current.TwoLetterISOLanguageName ? LanguageNote.None : LanguageNote.AfterRestart;
    }
}

/// <summary>What the settings page says under the language (<see cref="SettingsOptions.LanguageNoteOf"/>).</summary>
public enum LanguageNote { None, AfterRestart, Forced }
