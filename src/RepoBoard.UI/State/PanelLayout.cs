namespace RepoBoard.UI.State;

/// <summary>
/// How the user left the opened rows' sections, for every repository while the app runs (WP-06): not saved in the
/// configuration – after a start the sections are as at first. Read and changed on the renderer's thread only.
/// </summary>
public sealed class PanelLayout
{
    private bool _stashOpen;

    /// <summary>Raised after a section opened or closed: other opened rows draw it the same way (E2E WP-06).</summary>
    public event Action? Changed;

    /// <summary>Whether the stash section is open; closed at first, so the list of changes keeps its room.</summary>
    public bool StashOpen
    {
        get => _stashOpen;
        set
        {
            if (_stashOpen != value)
            {
                _stashOpen = value;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>
    /// The working copy at the left of the detail view (WP-29) is folded to a narrow strip, so a commit's files and diff get
    /// the width. Only the detail view reads it; it opens again as it was left.
    /// </summary>
    public bool ChangesFolded { get; set; }
}
