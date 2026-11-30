using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Git;

/// <summary>
/// The name of a merge, rebase, cherry-pick or revert in the user's language, and the sentence that one runs – for every
/// rule that keeps out while one is unfinished. Was <c>PullCheck.Name</c>, an auto-pull helper the whole app used, with the
/// sentence built at eight places (review 0.5.0, B5).
/// </summary>
public static class OperationText
{
    public static string Name(GitOperation operation) => operation switch
    {
        GitOperation.Merge => SyncText.Operation_Merge,
        GitOperation.Rebase => SyncText.Operation_Rebase,
        GitOperation.CherryPick => SyncText.Operation_CherryPick,
        _ => SyncText.Operation_Revert,
    };

    /// <summary>"A merge is still in progress" – the reason an action keeps out.</summary>
    public static string Running(GitOperation operation) => TextFormat.Format(SyncText.Pick_Operation, Name(operation));
}
