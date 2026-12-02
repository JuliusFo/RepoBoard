namespace RepoBoard.UI.State;

/// <summary>
/// Who looks at a repository's details – branches, history, stash, which the board reads only while someone does
/// (<c>RepoState.WantsDetails</c>): its opened row, or the detail view (WP-29). Both can show the same repository; closing
/// one must not stop the reading for the other. Each change returns the repositories whose want changed, for the shell to
/// tell the board. Page state only (the shell's), on the renderer's thread.
/// </summary>
public sealed class DetailsDemand<T> where T : class
{
    private readonly HashSet<T> _rows = [];

    /// <summary>The repository of the detail view; null while the board shows.</summary>
    public T? Page { get; private set; }

    /// <summary>The opened rows.</summary>
    public IReadOnlyCollection<T> Rows => _rows;

    public bool IsRowOpen(T repo) => _rows.Contains(repo);

    public bool Wants(T repo) => _rows.Contains(repo) || ReferenceEquals(Page, repo);

    /// <summary>Opens the row, or closes it if open.</summary>
    public IReadOnlyList<(T Repo, bool Wants)> ToggleRow(T repo) => _rows.Contains(repo) ? CloseRow(repo) : OpenRow(repo);

    public IReadOnlyList<(T Repo, bool Wants)> OpenRow(T repo) => Change(repo, () => _rows.Add(repo));

    public IReadOnlyList<(T Repo, bool Wants)> CloseRow(T repo) => Change(repo, () => _rows.Remove(repo));

    /// <summary>Shows <paramref name="repo"/> in the detail view – null goes back to the board.</summary>
    public IReadOnlyList<(T Repo, bool Wants)> ShowPage(T? repo)
    {
        if (ReferenceEquals(Page, repo))
        {
            return [];
        }

        var before = Page;
        var changes = new List<(T, bool)>();
        if (before is not null)
        {
            changes.AddRange(Change(before, () => Page = null));
        }

        if (repo is not null)
        {
            changes.AddRange(Change(repo, () => Page = repo));
        }

        return changes;
    }

    private List<(T Repo, bool Wants)> Change(T repo, Action change)
    {
        var before = Wants(repo);
        change();
        var after = Wants(repo);
        return before == after ? [] : [(repo, after)];
    }
}
