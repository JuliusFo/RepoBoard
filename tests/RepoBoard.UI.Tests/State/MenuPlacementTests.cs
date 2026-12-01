using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

/// <summary>Where a menu opens (WP-27, code review K3): inside the window by the margin, a "⋯" opens leftwards from the mouse.</summary>
public sealed class MenuPlacementTests
{
    /// <summary>A 300×200 menu in a 1000×700 window: as asked where it fits, pushed in at the right and bottom edges.</summary>
    [Theory]
    [InlineData(100, 100, 100, 100)]
    [InlineData(900, 100, 692, 100)] // right edge: 1000 − 300 − 8
    [InlineData(100, 650, 100, 492)] // bottom edge: 700 − 200 − 8
    [InlineData(-20, -5, 8, 8)]
    public void A_menu_stays_inside_the_window(double x, double y, double left, double top) =>
        Assert.Equal((left, top), new MenuPlacement(x, y, 1000, 700).Clamped(300, 200));

    /// <summary>Below the mouse, ending at it; a "⋯" near the left edge keeps the margin.</summary>
    [Theory]
    [InlineData(900, 590)]
    [InlineData(200, 8)]
    public void Below_the_mouse_the_menu_ends_at_it(double clientX, double x)
    {
        var at = MenuPlacement.Below(clientX, 50, 310, 10, 1000, 700);

        Assert.Equal(new MenuPlacement(x, 60, 1000, 700), at);
    }
}
