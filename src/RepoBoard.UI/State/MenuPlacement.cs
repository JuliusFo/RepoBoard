namespace RepoBoard.UI.State;

/// <summary>
/// Where a menu opens and how large the window is – <c>PopoverMenu</c> keeps the menu inside it (WP-27, from FerretSharp's
/// <c>MenuPlacement</c>).
/// </summary>
public sealed record MenuPlacement(double X, double Y, double ViewportWidth, double ViewportHeight)
{
    /// <summary>Distance a menu keeps from the edges of the window.</summary>
    public const double Margin = 8;

    /// <summary>
    /// Below the mouse: the menu ends at the mouse (a "⋯" at the right of a row opens leftwards) and starts
    /// <paramref name="shiftY"/> below it, never closer than <see cref="Margin"/> to the left edge.
    /// </summary>
    public static MenuPlacement Below(double clientX, double clientY, double menuWidth, double shiftY, double viewportWidth, double viewportHeight) =>
        new(Math.Max(Margin, clientX - menuWidth), clientY + shiftY, viewportWidth, viewportHeight);

    /// <summary>The menu's left and top as the page places it: inside the window by <see cref="Margin"/>.</summary>
    public (double Left, double Top) Clamped(double width, double estimatedHeight) =>
        (Math.Max(Margin, Math.Min(X, ViewportWidth - width - Margin)), Math.Max(Margin, Math.Min(Y, ViewportHeight - estimatedHeight - Margin)));
}
