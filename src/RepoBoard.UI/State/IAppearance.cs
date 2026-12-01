using System.Globalization;
using RepoBoard.Core.Repos;

namespace RepoBoard.UI.State;

/// <summary>
/// Color scheme and language as the host has them (WP-28): it owns the window, the WebView and the start. Implemented in
/// <c>RepoBoard.App</c>; the settings themselves are saved through <c>BoardService.UpdateSettingsAsync</c>.
/// </summary>
public interface IAppearance
{
    /// <summary><c>dark</c> or <c>light</c> when <c>--theme</c> forces the scheme for this session; null otherwise.</summary>
    string? ThemeOverride { get; }

    /// <summary><c>en</c> or <c>de</c> when <c>--lang</c> forces the language for this session; null otherwise.</summary>
    string? LanguageOverride { get; }

    /// <summary>The language <paramref name="language"/> shows from the next start (System: Windows' language), without <c>--lang</c>.</summary>
    CultureInfo CultureOf(UiLanguage language);

    /// <summary>Shows <paramref name="scheme"/> at once in the window and the page (unless <c>--theme</c> forces one); from any thread.</summary>
    Task ApplyAsync(ColorScheme scheme);
}
