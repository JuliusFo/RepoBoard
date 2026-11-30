using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

/// <summary>Direction controls in a diff or commit text are shown, not obeyed (review 0.4.0, A24).</summary>
public sealed class VisibleTextTests
{
    [Fact]
    public void Direction_controls_are_shown_as_code_points()
    {
        Assert.Equal("if (role != \"admin⟨U+202E⟩ ⟨U+2066⟩// is user⟨U+2069⟩ ⟨U+2066⟩\")",
            VisibleText.Of("if (role != \"admin‮ ⁦// is user⁩ ⁦\")"));
        Assert.Equal("a⟨U+200F⟩b⟨U+061C⟩c", VisibleText.Of("a‏b؜c"));
        // Review 0.5.0, A30: what shows as nothing – a branch that looks like "main".
        Assert.Equal("ma⟨U+200B⟩in ⟨U+2060⟩⟨U+FEFF⟩", VisibleText.Of("ma​in ⁠﻿"));
        // Code review R2: more that shows as nothing – a soft hyphen, a Hangul filler, an invisible operator.
        Assert.Equal("a⟨U+00AD⟩b⟨U+3164⟩c⟨U+2062⟩", VisibleText.Of("a­bㅤc⁢"));
    }

    [Theory]
    [InlineData("plain code();")]
    [InlineData("می‌خواهم 👩‍💻")] // the joiners belong to Persian script and emoji
    [InlineData("Umlaute äöü und مرحبا")] // right-to-left letters themselves are text, not controls
    public void Other_text_stays_as_it_is(string text) => Assert.Same(text, VisibleText.Of(text));
}
