using System.Globalization;
using RepoBoard.Core.Repos;
using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

/// <summary>
/// The settings page's search (WP-28, from FerretSharp WP-34): every row is in the catalog, a query shows the matching rows
/// of every section, and the note under the language.
/// </summary>
public sealed class SettingsCatalogTests
{
    /// <summary>A row missing from the catalog would vanish with every search; one per part keeps the list at the left honest.</summary>
    [Fact]
    public void Every_row_and_every_section_is_in_the_catalog()
    {
        var entries = SettingsCatalog.Entries(installed: true);

        Assert.Equal(Enum.GetValues<SettingKey>(), entries.Select(e => e.Key).Order());
        Assert.Equal(Enum.GetValues<SettingsPart>(), entries.Select(e => e.Part).Distinct().Order());
        Assert.Equal(Enum.GetValues<SettingsPart>(), SettingsCatalog.Parts.Select(p => p.Part));
        // The rows take their texts from here (review 1.3.0, B6): an action row has its button, and the search finds it.
        Assert.All(entries.Where(e => e.Key is SettingKey.Scan or SettingKey.CleanUpBranches), e => Assert.Contains(e.Button!, e.Words));
    }

    /// <summary>A build shows neither "Check automatically" nor its interval: the search must not find them (FerretSharp WP-34 review).</summary>
    [Fact]
    public void A_build_has_no_update_checks_to_find()
    {
        var filter = new SettingsFilter(new SettingsSearch("automatisch"), SettingsCatalog.Entries(installed: false));

        Assert.True(filter.IsEmpty);
    }

    /// <summary>
    /// Every word somewhere in label, hint, section or options; case and accents ignored, placeholders not matched; the
    /// German texts (the tests' UI culture).
    /// </summary>
    [Theory]
    [InlineData("dunkel", new[] { SettingKey.ColorScheme })] // an option of the choice
    [InlineData("15 min", new[] { SettingKey.AutoSyncInterval })] // code review WP-28: the intervals' options too
    [InlineData("DEUTSCH", new[] { SettingKey.Language })]
    [InlineData("infobereich", new[] { SettingKey.CloseToTray, SettingKey.Autostart })]
    [InlineData("zuruck", new SettingKey[0])] // in no row: nothing matches
    [InlineData("auto-sync pausieren", new[] { SettingKey.AutoSyncPause })] // words in any row text, together
    [InlineData("branches aufraumen", new[] { SettingKey.CleanUpBranches })] // "aufräumen" without the umlaut
    [InlineData("darstellung", new[] { SettingKey.ColorScheme, SettingKey.Language })] // the section's name
    [InlineData("{0}", new SettingKey[0])]
    public void A_query_finds_the_rows_with_all_its_words(string query, SettingKey[] expected)
    {
        var filter = new SettingsFilter(new SettingsSearch(query), SettingsCatalog.Entries(installed: true));

        Assert.Equal(expected, Enum.GetValues<SettingKey>().Where(filter.Shows));
        Assert.Equal(expected.Length == 0, filter.IsEmpty);
    }

    [Fact]
    public void Without_a_query_the_selected_section_shows_with_every_row()
    {
        var filter = new SettingsFilter(new SettingsSearch("  "), SettingsCatalog.Entries(installed: true));

        Assert.False(filter.IsActive);
        Assert.Equal([SettingsPart.AutoSync], Enum.GetValues<SettingsPart>().Where(p => filter.ShowsSection(p, SettingsPart.AutoSync)));
        Assert.All(Enum.GetValues<SettingKey>(), k => Assert.Equal("", filter.HideClass(k)));
    }

    [Fact]
    public void With_a_query_every_section_with_a_match_shows_and_the_other_rows_hide()
    {
        var filter = new SettingsFilter(new SettingsSearch("windows"), SettingsCatalog.Entries(installed: true));

        Assert.Equal([SettingsPart.Appearance, SettingsPart.General],
            Enum.GetValues<SettingsPart>().Where(p => filter.ShowsSection(p, SettingsPart.Updates)));
        Assert.Equal("no-match", filter.HideClass(SettingKey.CloseToTray));
        Assert.Equal("", filter.HideClass(SettingKey.Autostart));
    }

    /// <summary>
    /// The note under the language: <c>--lang</c> wins; else "after a restart" while the chosen language is not the one shown –
    /// "As Windows" on a German Windows is German.
    /// </summary>
    [Theory]
    [InlineData(UiLanguage.German, "de", null, LanguageNote.None)]
    [InlineData(UiLanguage.English, "de", null, LanguageNote.AfterRestart)]
    [InlineData(UiLanguage.System, "de", null, LanguageNote.None)] // Windows is German here
    [InlineData(UiLanguage.System, "en", null, LanguageNote.AfterRestart)]
    [InlineData(UiLanguage.German, "de", "en", LanguageNote.Forced)]
    public void The_note_under_the_language(UiLanguage chosen, string shown, string? forced, LanguageNote expected) =>
        Assert.Equal(expected, SettingsOptions.LanguageNoteOf(chosen, CultureInfo.GetCultureInfo(shown), new GermanWindows(forced)));

    private sealed class GermanWindows(string? languageOverride) : IAppearance
    {
        public string? ThemeOverride => null;

        public string? LanguageOverride => languageOverride;

        public CultureInfo CultureOf(UiLanguage language) => Core.CommandLine.CultureOf(language, CultureInfo.GetCultureInfo("de-DE"));

        public Task ApplyAsync(ColorScheme scheme) => Task.CompletedTask;
    }
}
