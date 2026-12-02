namespace RepoBoard.UI.State;

/// <summary>
/// A question before an action that loses work or cannot be undone (WP-06, WP-07, WP-08) and that action, which carries what
/// the board checks again when it runs (ADR 0015, ADR 0016, ADR 0017): the key of the operation, the files, the stash entry,
/// the branch as it was read. The action travels with the question: a switch over a kind ran "mark resolved" for any kind it
/// did not list (review 0.5.0, B10). <paramref name="Act"/> is null for a question that only says why the action cannot go.
/// </summary>
/// <param name="Danger">The action loses work: a red button (all but "mark resolved" with markers left).</param>
/// <param name="Back">"Back" instead of "Cancel": beside "Abort merge", "Cancel" would read as the same thing (E2E WP-07).</param>
public sealed record RepoQuestion(string Title, string Text, string Confirm, IReadOnlyList<string>? Files, Func<Task>? Act,
    bool Danger = true, bool Back = false);

/// <summary>
/// The open question of a repository's view – the opened row or the detail view (WP-29) – shared by its sections, shown by
/// one dialog. Read and changed on the renderer's thread only.
/// </summary>
public sealed class RepoQuestions
{
    private int _asked;

    /// <summary>The question shown; null while none is.</summary>
    public RepoQuestion? Open { get; private set; }

    /// <summary>Raised after a question opened or closed: the dialog draws it (the section that asked is another component).</summary>
    public event Action? Changed;

    /// <summary>
    /// A ticket for a question that may read first (review 0.5.0, A8): only the click asked last opens its question, and never
    /// over one that is open – a late answer replaced the open question in place, and the next click confirmed what the user
    /// had not read. Negative while a question is open.
    /// </summary>
    public int Asking() => Open is null ? ++_asked : -1;

    /// <summary>Shows <paramref name="question"/> if <paramref name="ticket"/> is still the last one asked and none is open.</summary>
    public void Show(int ticket, RepoQuestion question)
    {
        if (ticket >= 0 && ticket == _asked && Open is null)
        {
            Open = question;
            Changed?.Invoke();
        }
    }

    /// <summary>The user confirmed: the question closes and is returned, for its action to run.</summary>
    public RepoQuestion? Answer()
    {
        var question = Open;
        Close();
        return question;
    }

    /// <summary>
    /// The view went behind a page (the detail view, the settings): a question still reading never shows, an open one
    /// closes. Shown late, it lay over the page and could not be used – the board behind is inert (code review WP-29, K5).
    /// </summary>
    public void Cancel()
    {
        _asked++;
        Close();
    }

    /// <summary>The user cancelled.</summary>
    public void Close()
    {
        if (Open is not null)
        {
            Open = null;
            Changed?.Invoke();
        }
    }
}
