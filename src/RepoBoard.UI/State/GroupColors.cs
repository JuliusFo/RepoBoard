using RepoBoard.Core.Repos;
using RepoBoard.UI.Resources;

namespace RepoBoard.UI.State;

/// <summary>
/// A group's color in the UI (decision of the user, 2026-12-01): its name in the menu and its <c>data-color</c>, which
/// <c>repoboard.css</c> maps to the token <c>--group-…</c> with a light and a dark value.
/// </summary>
public static class GroupColors
{
    /// <summary>The palette in the order the menu offers it.</summary>
    public static IReadOnlyList<GroupColor> All { get; } = Enum.GetValues<GroupColor>();

    /// <summary>The value of <c>data-color</c>; null for none, so Blazor leaves the attribute out.</summary>
    public static string? Attribute(GroupColor? color) => color?.ToString().ToLowerInvariant();

    public static string Name(GroupColor color) => color switch
    {
        GroupColor.Blue => BoardText.GroupColor_Blue,
        GroupColor.Green => BoardText.GroupColor_Green,
        GroupColor.Orange => BoardText.GroupColor_Orange,
        GroupColor.Red => BoardText.GroupColor_Red,
        GroupColor.Purple => BoardText.GroupColor_Purple,
        GroupColor.Teal => BoardText.GroupColor_Teal,
        GroupColor.Pink => BoardText.GroupColor_Pink,
        GroupColor.Gray => BoardText.GroupColor_Gray,
        _ => throw new ArgumentOutOfRangeException(nameof(color), color, null),
    };
}
