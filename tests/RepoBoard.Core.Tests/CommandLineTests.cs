using System.Globalization;
using RepoBoard.Core.Repos;

namespace RepoBoard.Core.Tests;

public sealed class CommandLineTests
{
    [Theory]
    [InlineData("de-DE", new string[0], UiLanguage.System, "de")]
    [InlineData("en-US", new string[0], UiLanguage.System, "en")]
    [InlineData("fr-FR", new string[0], UiLanguage.System, "en")] // neither language: English
    [InlineData("de-DE", new string[0], UiLanguage.English, "en")] // WP-28: the setting before Windows
    [InlineData("fr-FR", new string[0], UiLanguage.German, "de")]
    [InlineData("de-DE", new[] { "--lang=en" }, UiLanguage.German, "en")] // --lang before the setting
    [InlineData("en-US", new[] { "--LANG=DE" }, UiLanguage.System, "de")]
    [InlineData("de-DE", new[] { "--lang=fr" }, UiLanguage.English, "en")] // an unknown --lang is no override
    public void The_UI_language_follows_lang_then_the_setting_then_Windows(string windows, string[] args, UiLanguage setting, string expected) =>
        Assert.Equal(expected, CommandLine.UiCulture(args, setting, CultureInfo.GetCultureInfo(windows)).Name);

    /// <summary><c>--theme</c> read where <c>--lang</c> is (review 1.3.0, B7); another value is no override.</summary>
    [Theory]
    [InlineData(new[] { "--theme=dark" }, ColorScheme.Dark)]
    [InlineData(new[] { "--THEME=Light" }, ColorScheme.Light)]
    [InlineData(new[] { "--theme=blue" }, null)]
    [InlineData(new string[0], null)]
    public void The_theme_of_the_session_comes_from_the_command_line(string[] args, ColorScheme? expected) =>
        Assert.Equal(expected, CommandLine.ThemeOverride(args));

    [Theory]
    [InlineData(new[] { "--minimized" }, true)]
    [InlineData(new[] { "--lang=de", "--MINIMIZED" }, true)]
    [InlineData(new[] { "--minimized=no" }, false)] // a switch, not an option with a value
    [InlineData(new string[0], false)]
    public void A_switch_is_there_or_not(string[] args, bool expected) =>
        Assert.Equal(expected, CommandLine.Has(args, CommandLine.Minimized));

    /// <summary>ADR 0019: the GPU over RDP unless switched off; a restart into an update keeps the switch.</summary>
    [Theory]
    [InlineData(new string[0], true)]
    [InlineData(new[] { "--RDP-SOFTWARE" }, false)]
    [InlineData(new[] { "--rdp-software=no" }, true)] // a switch, not an option with a value
    public void The_GPU_renders_in_a_remote_session_unless_switched_off(string[] args, bool expected)
    {
        Assert.Equal(expected, CommandLine.GpuInRemoteSession(args));
        Assert.Equal(expected, CommandLine.GpuInRemoteSession(CommandLine.Restart(args)));
    }

    [Fact]
    public void An_option_takes_its_first_value() =>
        Assert.Equal(@"C:\a", CommandLine.ValueOf([@"--data-dir=C:\a", @"--data-dir=C:\b"], CommandLine.DataDir));

    /// <summary>WP-10: the new version starts on the same data folder, with full paths, and shows its window.</summary>
    [Fact]
    public void A_restart_keeps_the_options_with_full_paths_and_drops_the_tray_start()
    {
        var restart = CommandLine.Restart(["--minimized", "--data-dir=scratch", "--lang=de", "--update-source=feed", "--EXIT", "--data-dir="]);

        Assert.Equal(
            ["--data-dir=" + Path.GetFullPath("scratch"), "--lang=de", "--update-source=" + Path.GetFullPath("feed"), "--data-dir="],
            restart);
    }
}
