namespace RepoBoard.UI.State;

/// <summary>
/// "This row takes the focus and comes into view" – after a click on a notification, or back from the detail view (WP-29).
/// A row focuses when its number changes (<c>RepoRow.ScrollRequest</c>); the request goes out with one render only: a row
/// drawn anew later (search, filter, a group folded and opened) starts at 0 and took the focus again, out of the search
/// field (code review WP-29, M1). Page state only (the shell's), on the renderer's thread.
/// </summary>
public sealed class FocusRequest<T> where T : class
{
    private T? _target;
    private int _count;

    /// <summary>Asks <paramref name="target"/>'s row to take the focus with the next render.</summary>
    public void Ask(T target)
    {
        _target = target;
        _count++;
    }

    /// <summary>The number for <paramref name="row"/>'s <c>ScrollRequest</c>: 0 unless the request is out for it.</summary>
    public int For(T row) => ReferenceEquals(row, _target) ? _count : 0;

    /// <summary>After the render that carried the request: no row drawn later takes it up.</summary>
    public void Delivered() => _target = null;
}
