using System.Collections.Immutable;
using RepoBoard.Core.Git;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.Core.Sync;
using RepoBoard.Core.IO;
using Microsoft.Extensions.Logging;

namespace RepoBoard.Core.Board;

public sealed partial class BoardService
{
    // ---------- operations (clicks) ----------

    /// <summary>
    /// "Fetch all" – the button on the page and the tray's menu. No more at once than the network takes: one waiting in line
    /// would hold its repository's gate meanwhile (review 0.4.0, A3); a missing one has nothing to fetch (A17).
    /// </summary>
    public Task FetchAllAsync(CancellationToken ct) => EachAsync(_repos.Where(r => !r.Missing), MaxParallelNetwork, FetchAsync, ct);

    /// <summary>
    /// <paramref name="work"/> for each repository, <paramref name="parallel"/> at once. Each runs to its end with the caller's
    /// token: <c>Parallel.ForEachAsync</c> cancels its own token at the first failure, and that killed git in every other
    /// repository – a fast-forward mid-checkout, leaving <c>index.lock</c> behind (second review pass R1). A failure stays in
    /// its repository's row and goes to the log with its stack trace – nobody else sees it now (code review R1).
    /// </summary>
    /// <param name="readOnly">The work only reads for a dialog (branch clean-up, WP-08): a failure goes to the log only, the
    /// row's status stays as it is.</param>
    private Task EachAsync<T>(IEnumerable<RepoState> repos, int parallel, Func<RepoState, CancellationToken, Task<T>> work, CancellationToken ct,
        bool readOnly = false) =>
        Parallel.ForEachAsync(repos, new ParallelOptions { MaxDegreeOfParallelism = parallel, CancellationToken = ct }, async (repo, _) =>
        {
            try
            {
                await work(repo, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogError(ex, "Operation failed in {Repo}", repo.Path);
                if (readOnly)
                {
                    return;
                }

                repo.Error = TextFormat.Format(SyncText.OperationFailed, SyncText.Op_Status, ex.Message);
                repo.StatusFailed = true;
                Notify();
            }
        });

    public Task<bool> FetchAsync(RepoState repo, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_Fetch, network: true, c => git.FetchAsync(repo.Path, GitCallMode.Interactive, c),
            () => Info(repo.Status is { HasUpstream: true, Behind: > 0 } s
                ? TextFormat.Format(SyncText.Fetched_Behind, Commits(s.Behind), s.Upstream)
                : SyncText.Fetched_UpToDate),
            ct);

    public async Task<bool> PullAsync(RepoState repo, CancellationToken ct)
    {
        ActivityNote? pulled = null;
        return await RunAsync(repo, SyncText.Op_Pull, network: true, async c =>
        {
            // Fetch, then the same checked fast-forward as auto-pull and "Update all" (PullPlanAsync): git pull would
            // overwrite an ignored file the upstream brings without a word (review 0.5.0, A4) – the user's decision: refuse
            // and name it –, and the click fast-forwarded under a stopped revert (review 1.3.0, A5).
            if (await git.UpstreamRemoteAsync(repo.Path, c) is not { } remote)
            {
                var (now, _) = await git.StatusAsync(repo.Path, c);
                return GitResult.Failed(now is { IsDetached: true } ? SyncText.Blocker_Detached : SyncText.Blocker_NoUpstream);
            }

            var fetched = await git.FetchRemoteAsync(repo.Path, remote, GitCallMode.Interactive, c);
            if (!fetched.Success)
            {
                return fetched;
            }

            var (plan, failed) = await PullPlanAsync(repo, c);
            if (plan is null)
            {
                return failed!;
            }

            if (plan.Blocker is { } blocker)
            {
                return GitResult.Failed(blocker);
            }

            if (plan.UpToDate)
            {
                pulled = Info(SyncText.AlreadyUpToDate);
                return Ok;
            }

            // HEAD read inside the gate: a click that waited for an auto-pull counted its commits a second time (review
            // 1.3.0, A5). Once started, only git's own time limit ends it (review 0.5.0, A5).
            var result = await git.FastForwardAsync(repo.Path, plan.Upstream!, GitCallMode.Interactive, CancellationToken.None);
            pulled = result.Success ? await PulledTextAsync(repo.Path, plan.Status.Head, CancellationToken.None) : null;
            return result;
        }, () => pulled, ct);
    }

    public Task<bool> PushAsync(RepoState repo, CancellationToken ct)
    {
        var setUpstream = repo.Status is { HasUpstream: false, IsDetached: false };
        return RunAsync(repo, SyncText.Op_Push, network: true, c => git.PushAsync(repo.Path, setUpstream, c),
            () => Info(setUpstream
                ? TextFormat.Format(SyncText.PushedWithUpstream, repo.Status?.Upstream)
                : TextFormat.Format(SyncText.Pushed, repo.Status?.Branch)),
            ct);
    }

    /// <summary>Stages <paramref name="paths"/>; all changes when empty.</summary>
    public Task<bool> StageAsync(RepoState repo, IReadOnlyList<string> paths, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_Stage, network: false,
            c => paths.Count == 0 ? git.StageAllAsync(repo.Path, c) : git.StageAsync(repo.Path, paths, c), null, ct);

    /// <summary>
    /// Unstages <paramref name="paths"/>; all when empty. A staged rename is unstaged with its original path, or the index
    /// would keep the old path's deletion and lose the new file (review WP-25).
    /// </summary>
    public Task<bool> UnstageAsync(RepoState repo, IReadOnlyList<string> paths, CancellationToken ct)
    {
        var originals = repo.Status?.Changes
            .Where(c => c.IsStaged && c.OriginalPath is not null && paths.Contains(c.Path))
            .Select(c => c.OriginalPath!) ?? [];
        IReadOnlyList<string> all = paths.Count == 0 ? ["."] : [.. paths, .. originals];
        return RunAsync(repo, SyncText.Op_Unstage, network: false,
            c => git.UnstageAsync(repo.Path, all, repo.Status?.IsInitial == true, c), null, ct);
    }

    /// <summary>
    /// Stages (or, from the staged side, unstages) one hunk of <paramref name="diff"/> or the selected lines in it (WP-25,
    /// ADR 0012). Writes only to the index. Inside the repository's gate the diff is read again: if it is not the one the
    /// user sees (the file changed since), nothing is staged and the new status brings the current diff; a patch is built
    /// only from the file's own text (<c>--no-textconv</c>) – a diff driver's text in the index would replace the file, a
    /// git-crypt secret with its plain text (review WP-25).
    /// </summary>
    /// <param name="lines">Indexes of the selected lines in the hunk; null for the whole hunk.</param>
    public Task<bool> StageHunkAsync(RepoState repo, FileChange change, FileDiff diff, bool staged, int hunk,
        IReadOnlySet<int>? lines, CancellationToken ct)
    {
        var label = (staged, lines is null) switch
        {
            (false, true) => SyncText.Op_StageHunk,
            (false, false) => SyncText.Op_StageLines,
            (true, true) => SyncText.Op_UnstageHunk,
            (true, false) => SyncText.Op_UnstageLines,
        };
        // On the thread pool: the click comes from the renderer's context, and reading, parsing and comparing a large diff
        // twice would stall the window (as in DiffAsync; second review pass WP-25).
        return RunAsync(repo, label, network: false, c => Task.Run(() => StageHunkCoreAsync(repo, change, diff, staged, hunk, lines, c), c),
            null, ct);
    }

    private async Task<GitResult> StageHunkCoreAsync(RepoState repo, FileChange change, FileDiff diff, bool staged, int hunk,
        IReadOnlySet<int>? lines, CancellationToken c)
    {
        // Unstaging a rename as a whole would take the rename back too: the patch keeps it and takes out the hunk.
        var patch = HunkPatch.Build(change.Path, diff, hunk, lines, reverse: staged, wholeFile: !(staged && change.OriginalPath is not null));
        var (current, read) = await git.DiffAsync(repo.Path, change, staged, c);
        if (current is null)
        {
            return read;
        }

        if (!current.SameAs(diff))
        {
            return GitResult.Failed(SyncText.Hunk_Changed);
        }

        if (patch.Kind == HunkPatchKind.Patch)
        {
            var (own, readOwn) = await git.DiffAsync(repo.Path, change, staged, c, textconv: false);
            if (own is null)
            {
                return readOwn;
            }

            if (!own.SameAs(diff))
            {
                return GitResult.Failed(SyncText.Hunk_DiffDriver);
            }
        }

        return patch.Kind switch
        {
            HunkPatchKind.Patch => await git.ApplyToIndexAsync(repo.Path, patch, reverse: staged, c),
            HunkPatchKind.WholeFile => staged
                ? await git.UnstageAsync(repo.Path, [change.Path], repo.Status?.IsInitial == true, c)
                : await git.StageAsync(repo.Path, [change.Path], c),
            HunkPatchKind.Nothing => new GitResult(0, "", ""),
            HunkPatchKind.Incomplete => GitResult.Failed(SyncText.Hunk_Incomplete),
            HunkPatchKind.NotUtf8 => GitResult.Failed(SyncText.Hunk_NotUtf8),
            HunkPatchKind.SpecialFile => GitResult.Failed(SyncText.Hunk_SpecialFile),
            HunkPatchKind.TwoFiles => GitResult.Failed(SyncText.Hunk_TwoFiles),
            _ => GitResult.Failed(SyncText.Hunk_SplitsLastLine),
        };
    }

    /// <summary>
    /// Commits what is staged; with nothing staged, everything (like "commit all" elsewhere). With <paramref name="amend"/>
    /// (WP-09) the staged changes and the message replace the last commit instead – nothing is staged on top. Checked inside
    /// the gate right before: no remote branch has that commit (it would need a force push), no merge or rebase is under
    /// way (a stopped rebase would take the next commit's changes into it), and HEAD is still
    /// <paramref name="expectedHead"/>, the commit whose message the user started from – another session may have committed
    /// meanwhile (review WP-09).
    /// </summary>
    public Task<bool> CommitAsync(RepoState repo, string message, bool push, CancellationToken ct, bool amend = false,
        string? expectedHead = null)
    {
        var stageAll = !amend && repo.Status is { Staged: 0 };
        var setUpstream = repo.Status is { HasUpstream: false, IsDetached: false };
        var label = (amend, push) switch
        {
            (false, false) => SyncText.Op_Commit,
            (false, true) => SyncText.Op_CommitPush,
            (true, false) => SyncText.Op_Amend,
            (true, true) => SyncText.Op_AmendPush,
        };
        var note = (amend, push) switch
        {
            (false, false) => SyncText.Committed,
            (false, true) => SyncText.CommittedAndPushed,
            (true, false) => SyncText.Amended,
            (true, true) => SyncText.AmendedAndPushed,
        };
        return RunAsync(repo, label, network: push, async c =>
        {
            if (stageAll && await git.StageAllAsync(repo.Path, c) is { Success: false } staged)
            {
                return staged;
            }

            GitResult committed;
            if (amend)
            {
                if (await AmendBlockerAsync(repo, expectedHead, c) is { } blocked)
                {
                    return blocked;
                }

                committed = await git.AmendAsync(repo.Path, message, c);
            }
            else
            {
                committed = await git.CommitAsync(repo.Path, message, c);
            }

            return !committed.Success || !push ? committed : await git.PushAsync(repo.Path, setUpstream, c);
        }, () => Info(TextFormat.Format(note, CommitMessage.Subject(message))), ct);
    }

    /// <summary>Why the last commit must not be amended right now (inside the gate); null if it may.</summary>
    private async Task<GitResult?> AmendBlockerAsync(RepoState repo, string? expectedHead, CancellationToken c)
    {
        var gitDir = await git.GitDirAsync(repo.Path, c);
        if (gitDir is null)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        if (GitClient.OperationIn(gitDir) is { } running)
        {
            return GitResult.Failed(OperationText.Running(running));
        }

        if (expectedHead is not null && await git.CommitOfAsync(repo.Path, "HEAD", c) != expectedHead)
        {
            return GitResult.Failed(SyncText.Amend_HeadMoved);
        }

        return PickCheck.OnRemote(await git.IsOnRemoteAsync(repo.Path, "HEAD", c)) is { } pushed ? GitResult.Failed(pushed) : null;
    }

    /// <summary>A new commit that undoes <paramref name="commit"/> (WP-09); see <see cref="PickAsync"/>.</summary>
    public Task<bool> RevertAsync(RepoState repo, CommitDetails commit, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_Revert, network: false, c => PickAsync(repo, commit, revert: true, c),
            () => Info(TextFormat.Format(SyncText.Reverted, commit.ShortId, commit.Subject)), ct);

    /// <summary>Applies <paramref name="commit"/> onto HEAD as a new commit (WP-09); see <see cref="PickAsync"/>.</summary>
    public Task<bool> CherryPickAsync(RepoState repo, CommitDetails commit, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_CherryPick, network: false, c => PickAsync(repo, commit, revert: false, c),
            () => Info(TextFormat.Format(SyncText.CherryPicked, commit.ShortId, commit.Subject, repo.Status?.Branch ?? "HEAD")), ct);

    /// <summary>
    /// Revert or cherry-pick (WP-09, ADR 0013), checked inside the gate right before git runs: no unfinished operation, no
    /// staged, changed or conflicted file (so that a later abort of a stopped one loses nothing of the user's; new files
    /// may stay – git refuses to overwrite one), no ignored file at a path of the commit (git overwrites those without a
    /// word; review WP-09), not a merge commit, a revert only of a commit HEAD contains and a cherry-pick only of one it
    /// does not, nor its change (<see cref="GitClient.IsAppliedAsync"/>). If git stops – at a conflict, or with a
    /// cherry-pick that came out empty – the operation stays unfinished, never aborted or skipped on its own (decision of
    /// the user, 2026-11-22); the row offers to continue, skip or abort it (WP-07).
    /// </summary>
    private async Task<GitResult> PickAsync(RepoState repo, CommitDetails commit, bool revert, CancellationToken c)
    {
        if (commit.IsMerge)
        {
            return GitResult.Failed(SyncText.Pick_Merge);
        }

        var (status, read) = await git.StatusAsync(repo.Path, c);
        if (status is null)
        {
            return read;
        }

        var gitDir = await git.GitDirAsync(repo.Path, c);
        if (gitDir is null)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        if (PickCheck.Before(status, GitClient.OperationIn(gitDir)) is { } before)
        {
            return GitResult.Failed(before);
        }

        var inHead = await git.IsAncestorAsync(repo.Path, commit.Id, "HEAD", c);
        if (inHead is null)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        // An empty revert fails without leaving anything behind; an empty cherry-pick would stay unfinished (E2E WP-09).
        var applied = !revert && !inHead.Value && await git.IsAppliedAsync(repo.Path, commit, c) == true;
        if (PickCheck.Side(revert, inHead.Value, applied) is { } side)
        {
            return GitResult.Failed(side);
        }

        string[] paths = [.. commit.Files.SelectMany(f => f.OriginalPath is { } from ? [from, f.Path] : new[] { f.Path }).Distinct()];
        if (await IgnoredInTheWayAsync(repo, paths, c) is { } blocked)
        {
            return blocked;
        }

        var result = revert ? await git.RevertAsync(repo.Path, commit.Id, c) : await git.CherryPickAsync(repo.Path, commit.Id, c);
        if (result.Success || GitClient.OperationIn(gitDir) is null)
        {
            return result;
        }

        // Stopped without a conflict and with nothing to commit (the worktree was clean before): the change is already in
        // HEAD in another form, as after a squash merge – "git cherry" only knows 1:1 copies (review WP-09).
        var (after, _) = await git.StatusAsync(repo.Path, c);
        return GitResult.Failed(!revert && after is { Conflicts: 0 } && after.Changes.All(f => f.Untracked)
            ? SyncText.CherryPick_Empty
            : TextFormat.Format(SyncText.Operation_Stopped, result.Message));
    }

    /// <summary>
    /// The upstream's commit a fast-forward may go to – or why not: no upstream, or an ignored file on the way there, which
    /// git would overwrite and, once the upstream drops it again, delete (review 0.5.0, A4, reproduced). Pull and auto-pull
    /// check the same; the merge then gets this commit, not <c>@{u}</c>, which a fetch elsewhere may have moved meanwhile.
    /// </summary>
    private async Task<(string? Upstream, GitResult? Blocked)> CheckFastForwardAsync(RepoState repo, CancellationToken c,
        GitCallMode mode = GitCallMode.Interactive)
    {
        if (await git.CommitOfAsync(repo.Path, "@{u}", c) is not { } upstream)
        {
            return (null, GitResult.Failed(SyncText.Blocker_NoUpstream));
        }

        // No fast-forward possible (commits of its own): git refuses with its own reason. The paths from HEAD would also be
        // those of the own commits – an untracked, now ignored file named "in the way" instead (code review R2).
        if (await git.CommitOfAsync(repo.Path, "HEAD", c) is { } head && await git.IsAncestorAsync(repo.Path, head, upstream, c) == false)
        {
            return (upstream, null);
        }

        return await IgnoredOnTheWayToAsync(repo, upstream, c, mode) is { } blocked ? (null, blocked) : (upstream, null);
    }

    /// <summary>An ignored file a checkout of <paramref name="commit"/> would overwrite (fast-forward, branch switch; review 0.5.0, A4).</summary>
    private async Task<GitResult?> IgnoredOnTheWayToAsync(RepoState repo, string commit, CancellationToken c,
        GitCallMode mode = GitCallMode.Interactive) =>
        await git.PathsToAsync(repo.Path, commit, c, mode) is { } paths
            ? await IgnoredInTheWayAsync(repo, paths, c)
            : GitResult.Failed(SyncText.Pick_Unknown);

    /// <summary>
    /// An ignored file git would overwrite without a word (review WP-09): at one of <paramref name="paths"/> – a commit's, or
    /// those a merge or rebase changes (WP-07) –, also inside an ignored folder where a file is needed (the path as pathspec
    /// finds the folder's files), or where a folder is needed (<c>foo</c> for <c>foo/bar</c>; second review pass). For a
    /// folder only a file of exactly that name counts: an ignored folder above a path (<c>node_modules</c>) is no obstacle.
    /// Null if nothing is in the way.
    /// </summary>
    private async Task<GitResult?> IgnoredInTheWayAsync(RepoState repo, IReadOnlyList<string> paths, CancellationToken c)
    {
        // Only folders where a file lies in the worktree: mostly none, so git is asked for few of them.
        string[] files = [.. paths.SelectMany(Folders).Distinct().Where(f => File.Exists(Path.Combine(repo.Path, f)))];
        if (paths.Count == 0)
        {
            return null; // without a pathspec git would list every ignored file
        }

        var ignored = await git.IgnoredAmongAsync(repo.Path, [.. paths, .. files], c);
        if (ignored is null)
        {
            return GitResult.Failed(SyncText.Pick_Unknown);
        }

        // Compared as the file system does: Config.json is in the way of config.json on Windows (review 1.3.0, A3).
        var hit = ignored.FirstOrDefault(i => files.Contains(i, Paths.Comparer)
            || paths.Any(p => string.Equals(i, p, Paths.Comparison) || i.StartsWith(p + "/", Paths.Comparison)));
        return hit is null ? null : GitResult.Failed(TextFormat.Format(SyncText.Pick_Ignored, hit));

        // "a/b/c" → "a", "a/b" (git writes paths with "/" on every platform).
        static IEnumerable<string> Folders(string path)
        {
            for (var i = path.IndexOf('/'); i > 0; i = path.IndexOf('/', i + 1))
            {
                yield return path[..i];
            }
        }
    }

    /// <summary>
    /// A local branch by name; a remote one ("upstream/main") as a new local branch that tracks exactly it. git's guess from
    /// the bare name took the local "main" of origin, a local branch of the same name, or failed on two remotes (review
    /// 0.4.0, A5); now git refuses clearly when the local name is taken.
    /// </summary>
    public Task<bool> SwitchAsync(RepoState repo, BranchInfo branch, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_Switch, network: false, async c =>
        {
            // git overwrites an ignored file the other branch tracks, and deletes it when switching back (review 0.5.0, A4).
            if (await git.CommitOfAsync(repo.Path, GitClient.RefOf(branch), c) is not { } target)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.Merge_BranchGone, branch.Name));
            }

            if (await IgnoredOnTheWayToAsync(repo, target, c) is { } blocked)
            {
                return blocked;
            }

            if (!branch.IsRemote)
            {
                return await CheckedAsync(repo, branch.Name, git.SwitchAsync, c);
            }

            if (GitClient.LocalNameOf(branch.Name, await git.RemotesAsync(repo.Path, c)) is not { } local)
            {
                return GitResult.Failed(TextFormat.Format(SyncText.InvalidBranchName, branch.Name));
            }

            return await git.IsBranchNameAsync(repo.Path, branch.Name, c)
                ? await CheckedAsync(repo, local, (path, name, token) => git.SwitchTrackingAsync(path, name, branch.Name, token), c)
                : GitResult.Failed(TextFormat.Format(SyncText.InvalidBranchName, branch.Name));
        }, () => Info(TextFormat.Format(SyncText.Switched, repo.Status?.Branch ?? branch.Name)), ct);

    public Task<bool> CreateBranchAsync(RepoState repo, string name, CancellationToken ct) =>
        RunAsync(repo, SyncText.Op_CreateBranch, network: false, c => CheckedAsync(repo, name, git.CreateBranchAsync, c),
            () => Info(TextFormat.Format(SyncText.BranchCreated, name)), ct);

    /// <summary>A branch name typed by the user or read from a ref goes to git only once git accepts it as one.</summary>
    private async Task<GitResult> CheckedAsync(RepoState repo, string name, Func<string, string, CancellationToken, Task<GitResult>> run, CancellationToken ct) =>
        await git.IsBranchNameAsync(repo.Path, name, ct)
            ? await run(repo.Path, name, ct)
            : GitResult.Failed(TextFormat.Format(SyncText.InvalidBranchName, name));

    public void ClearError(RepoState repo)
    {
        repo.Error = null;
        Notify();
    }

    /// <summary>A failure outside git: a program that does not start, a dialog that fails.</summary>
    public void ReportError(string source, string text)
    {
        Log(source, text, ActivityKind.Error);
        Notify();
    }
}
