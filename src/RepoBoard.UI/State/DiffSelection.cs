using RepoBoard.Core.Git;

namespace RepoBoard.UI.State;

/// <summary>The file whose diff the opened row shows: its path and which side of the index.</summary>
public sealed record DiffTarget(string Path, bool Staged);

/// <summary>
/// A click on a file of the list: its diff. By mouse the focus goes to the diff (Esc closes it); by keyboard – ↑ ↓, Enter –
/// it stays in the list, so the next key reaches the next file (WP-29).
/// </summary>
public sealed record FilePick(DiffTarget Target, bool ByMouse);

/// <summary>Keeps the diff of the opened row on its file while the status changes underneath (WP-05).</summary>
public static class DiffSelection
{
    /// <summary>
    /// The target after a click on a file: its diff. A mouse click on the file whose diff <paramref name="shown"/> closes it.
    /// <paramref name="shown"/> is null while no diff shows – in the detail view another tab (the file is still marked in the
    /// list, and a click on it to go back showed an empty tab, code review WP-29, M2). ↑ ↓ and Enter never close: ↑ onto the
    /// marked file closed its diff.
    /// </summary>
    public static DiffTarget? Pick(DiffTarget? shown, FilePick pick) => pick.ByMouse && shown == pick.Target ? null : pick.Target;

    /// <summary>
    /// The change <paramref name="target"/> points at in <paramref name="status"/>, and the side to show. Staging or
    /// unstaging moves a file to the other side – the diff follows it there. A file that is in neither list any more
    /// (committed, reverted) ends the selection: null.
    /// </summary>
    public static (FileChange Change, bool Staged)? Resolve(DiffTarget? target, RepoStatus? status)
    {
        if (target is null || status is null)
        {
            return null;
        }

        var same = status.Changes.FirstOrDefault(c => c.Path == target.Path && (target.Staged ? c.IsStaged : c.IsUnstaged));
        if (same is not null)
        {
            return (same, target.Staged);
        }

        var other = status.Changes.FirstOrDefault(c => c.Path == target.Path && (target.Staged ? c.IsUnstaged : c.IsStaged));
        return other is not null ? (other, !target.Staged) : null;
    }

    /// <summary>
    /// The target to keep after a new status (review WP-05): on the side the diff followed to, so a click on the marked
    /// file closes it and a later change does not send it back; none once the file is in neither list, so it never opens
    /// again by itself. Without a status (a failed read) the target stays.
    /// </summary>
    public static DiffTarget? Next(DiffTarget? target, RepoStatus? status)
    {
        if (target is null || status is null)
        {
            return target;
        }

        return Resolve(target, status) is { } resolved ? target with { Staged = resolved.Staged } : null;
    }
}
