namespace RepoBoard.UI.State;

/// <summary>
/// What the user typed into a repository's view and has not used yet: the new branch's name, the branch search, the stash
/// message. Held by the view (the opened row, the detail view), not by the section that shows the field: a section that
/// gives way to a diff or another tab is drawn anew, and the text was gone – before WP-29 the row held it (code review
/// WP-29, K3). Page state only, on the renderer's thread.
/// </summary>
public sealed class RepoDrafts
{
    public string NewBranch { get; set; } = "";

    public string BranchSearch { get; set; } = "";

    public string StashMessage { get; set; } = "";

    /// <summary>"With new files" for the next stash.</summary>
    public bool StashUntracked { get; set; }
}
