using System.Globalization;
using System.Text;

namespace RepoBoard.UI.State;

/// <summary>
/// Text from a repository as it is, not as it looks: the browser lets Unicode's direction controls (U+202A–U+202E,
/// U+2066–U+2069, the marks U+200E/U+200F/U+061C) reorder a line, so a diff or commit message could show other code than
/// git applies ("Trojan Source", CVE-2021-42574; reproduced in the WebView's engine, review 0.4.0, A24). They are shown
/// as <c>⟨U+202E⟩</c> – only on the screen: the diff a patch is built from keeps them. So are characters that show as
/// nothing at all (U+200B, U+2060, U+FEFF and more, see <see cref="IsHidden"/>): a branch "ma⟨U+200B⟩in" looked like "main"
/// (review 0.5.0, A30). The joiners U+200C/U+200D stay – Persian script and emoji sequences need them.
/// </summary>
public static class VisibleText
{
    public static string Of(string text)
    {
        if (!text.Any(IsHidden))
        {
            return text;
        }

        var visible = new StringBuilder(text.Length + 16);
        foreach (var c in text)
        {
            if (IsHidden(c))
            {
                visible.Append("⟨U+").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture)).Append('⟩');
            }
            else
            {
                visible.Append(c);
            }
        }

        return visible.ToString();
    }

    /// <summary>Direction controls and characters that show as nothing (also U+00AD, U+034F, the Hangul fillers, U+180E, U+2061–U+2064; code review R2).</summary>
    private static bool IsHidden(char c) =>
        c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' or '\u200E' or '\u200F' or '\u061C' or '\u200B' or '\u2060'
            or '\uFEFF' or '\u00AD' or '\u034F' or '\u115F' or '\u1160' or '\u3164' or '\uFFA0' or '\u180E' or >= '\u2061' and <= '\u2064';
}
