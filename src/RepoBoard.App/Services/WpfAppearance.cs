using System.Globalization;
using System.Windows;
using RepoBoard.Core;
using RepoBoard.Core.Repos;
using RepoBoard.UI.State;

namespace RepoBoard.App.Services;

/// <summary>
/// Color scheme and language for the settings page (WP-28): the window's <see cref="WindowTheme"/>, the command line and the
/// language Windows had before <c>Program.Main</c> set the saved one.
/// </summary>
public sealed class WpfAppearance(WindowTheme theme, IReadOnlyList<string> args, CultureInfo windowsLanguage) : IAppearance
{
    public string? ThemeOverride => theme.SessionOverride switch
    {
        true => "dark",
        false => "light",
        null => null,
    };

    public string? LanguageOverride => CommandLine.LanguageOverride(args)?.Name;

    public CultureInfo CultureOf(UiLanguage language) => CommandLine.CultureOf(language, windowsLanguage);

    public async Task ApplyAsync(ColorScheme scheme) =>
        await Application.Current.Dispatcher.InvokeAsync(() => theme.SetScheme(scheme));
}
