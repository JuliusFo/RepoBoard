using System.Text.RegularExpressions;
using RepoBoard.Core.Repos;
using RepoBoard.Testing;
using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

/// <summary>A group's color (decision of the user, 2026-12-01): every color of the palette has a name and a token in both modes.</summary>
public sealed class GroupColorsTests
{
    [Fact]
    public void Every_color_has_a_name_of_its_own() =>
        Assert.Equal(GroupColors.All.Count, GroupColors.All.Select(GroupColors.Name).Where(n => n.Length > 0).Distinct().Count());

    /// <summary>
    /// A color added to the enum without CSS would show as no color at all, and one without a dark value fails the CSS rule.
    /// The attribute is what the rules name – a wrong one has no rule (the test of the attribute alone went in here; review
    /// 1.3.0, C13) –, and "none" has none.
    /// </summary>
    [Fact]
    public void Every_color_has_a_rule_and_a_token_in_the_light_and_the_dark_mode()
    {
        Assert.Null(GroupColors.Attribute(null));
        var css = File.ReadAllText(Path.Combine(Repository.Root, "src", "RepoBoard.UI", "wwwroot", "css", "repoboard.css"));
        var dark = css[css.IndexOf("@media (prefers-color-scheme: dark)", StringComparison.Ordinal)..];
        var light = css[..css.IndexOf("@media (prefers-color-scheme: dark)", StringComparison.Ordinal)];
        foreach (var color in GroupColors.All.Select(c => GroupColors.Attribute(c)))
        {
            var token = $"--group-{color}:";
            Assert.Matches(new Regex(Regex.Escape(token) + @" #[0-9a-f]{6};"), light);
            Assert.Matches(new Regex(Regex.Escape(token) + @" #[0-9a-f]{6};"), dark[..dark.IndexOf("\n}", StringComparison.Ordinal)]);
            Assert.Contains($"[data-color=\"{color}\"] {{ --group-color: var(--group-{color}); }}", css, StringComparison.Ordinal);
        }
    }
}
