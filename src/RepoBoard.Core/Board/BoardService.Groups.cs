using System.Collections.Concurrent;
using System.Collections.Immutable;
using RepoBoard.Core.Git;
using RepoBoard.Core.IO;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;
using RepoBoard.Core.Sync;

namespace RepoBoard.Core.Board;

/// <summary>What "Update all" did with one repository (WP-11).</summary>
public enum UpdateOutcome
{
    /// <summary>Fast-forwarded to its upstream.</summary>
    Updated,

    /// <summary>Fetched; nothing new on the upstream.</summary>
    UpToDate,

    /// <summary>Left alone for a reason <see cref="PullCheck"/> gives, an ignored file or a local change in the way.</summary>
    Skipped,

    /// <summary>git failed: the fetch (offline, a sign-in), or the fast-forward for another reason.</summary>
    Failed,
}

/// <param name="Text">What happened, for the list: commits pulled, the reason it was skipped, git's message.</param>
public sealed record UpdateResult(RepoState Repo, UpdateOutcome Outcome, string Text);

/// <summary>What renaming a group does (WP-27, <see cref="BoardService.PlanRename"/>).</summary>
/// <param name="From">The group as the board shows it.</param>
/// <param name="To">Its new name – with <paramref name="Merges"/>, the other group's own spelling.</param>
/// <param name="Merges">Another group has the name: the repositories go into it, and this group is gone.</param>
/// <param name="Repos">How many repositories go with it.</param>
public sealed record GroupRename(string From, string To, bool Merges, int Repos)
{
    /// <summary>The name it has already, spelled the same: nothing to save.</summary>
    public bool IsUnchanged => !Merges && string.Equals(From, To, StringComparison.Ordinal);
}

public sealed partial class BoardService
{
    // ---------- groups (WP-11, ADR 0018) ----------

    private readonly Lock _groupsLock = new();

    /// <summary>The groups in the order the board shows them.</summary>
    public IReadOnlyList<RepoGroup> Groups => _groups;

    /// <summary>The repositories in <paramref name="group"/>, in the board's order; with null, those in none.</summary>
    public IReadOnlyList<RepoState> InGroup(string? group) => [.. _repos.Where(r => IsIn(r, group))];

    /// <summary>A new group at the end; null if made, else why not (for the user).</summary>
    public async Task<string?> AddGroupAsync(string name, CancellationToken ct)
    {
        string? problem;
        lock (_groupsLock)
        {
            problem = NameProblem(name, out var cleaned);
            if (problem is null)
            {
                _groups = _groups.Add(new RepoGroup(cleaned!));
            }
        }

        return await SavedAsync(problem, ct);
    }

    /// <summary>
    /// What renaming <paramref name="group"/> to <paramref name="name"/> would do (WP-27, as FerretSharp's group rename): the
    /// dialog shows it before the click. Null with the reason for a name that is no group name; null without one for a group
    /// that is gone.
    /// </summary>
    public (GroupRename? Plan, string? Problem) PlanRename(string group, string name)
    {
        if (RepoGroup.Clean(name) is not { } cleaned)
        {
            return (null, TextFormat.Format(SyncText.Group_NameInvalid, RepoGroup.MaxNameLength));
        }

        var groups = _groups;
        if (groups.FirstOrDefault(g => RepoGroup.Names.Equals(g.Name, group)) is not { } from)
        {
            return (null, null);
        }

        // Another group of that name: merged into it, under its own spelling and at its place.
        var other = groups.FirstOrDefault(g => RepoGroup.Names.Equals(g.Name, cleaned) && !RepoGroup.Names.Equals(g.Name, group));
        return (new GroupRename(from.Name, other?.Name ?? cleaned, other is not null, InGroup(from.Name).Count), null);
    }

    /// <summary>
    /// Renames <paramref name="group"/> and moves its repositories with it; null if renamed, else why not. A name another group
    /// has merges both – the repositories into that group, which keeps its place and state – only with
    /// <paramref name="mayMerge"/>, the answer to the dialog that said so (WP-27): a group of that name that appeared after the
    /// dialog showed the plan refuses the name instead.
    /// </summary>
    public async Task<string?> RenameGroupAsync(string group, string name, bool mayMerge, CancellationToken ct)
    {
        string? problem;
        lock (_groupsLock)
        {
            (var plan, problem) = PlanRename(group, name);
            if (plan is { Merges: true } && !mayMerge)
            {
                problem = TextFormat.Format(SyncText.Group_NameTaken, plan.To);
            }
            else if (plan is not null)
            {
                var members = InGroup(plan.From);
                foreach (var repo in members)
                {
                    repo.Entry = repo.Entry with { Group = plan.To };
                }

                // Merged: behind the repositories the other group had, in their own order – not mixed in by the list's.
                if (plan.Merges)
                {
                    ToEnd(members);
                }

                var index = IndexOf(plan.From);
                _groups = plan.Merges ? _groups.RemoveAt(index) : _groups.SetItem(index, _groups[index] with { Name = plan.To });
            }
        }

        return await SavedAsync(problem, ct);
    }

    /// <summary>
    /// Puts <paramref name="repo"/> into the group named <paramref name="name"/> – "New group …" of its menu (WP-27): a name
    /// a group has takes it in, as FerretSharp does; another starts a new group at the end. Null if done, else why not.
    /// </summary>
    public async Task<string?> SetNewGroupAsync(RepoState repo, string name, CancellationToken ct)
    {
        string? problem = null;
        lock (_groupsLock)
        {
            if (RepoGroup.Clean(name) is not { } cleaned)
            {
                problem = TextFormat.Format(SyncText.Group_NameInvalid, RepoGroup.MaxNameLength);
            }
            else if (!repo.IsWorktree)
            {
                var existing = _groups.FirstOrDefault(g => RepoGroup.Names.Equals(g.Name, cleaned));
                if (existing is null)
                {
                    _groups = _groups.Add(new RepoGroup(cleaned));
                }

                var group = existing?.Name ?? cleaned;
                if (!RepoGroup.Names.Equals(repo.Entry.Group, group))
                {
                    repo.Entry = repo.Entry with { Group = group };
                    ToEnd([repo]);
                }
            }
        }

        return await SavedAsync(problem, ct);
    }

    /// <summary>
    /// Removes <paramref name="group"/>; its repositories stay on the board, in no group – last there, in their order
    /// (suggestion, not confirmed).
    /// </summary>
    public async Task RemoveGroupAsync(string group, CancellationToken ct)
    {
        lock (_groupsLock)
        {
            if (IndexOf(group) is var index and >= 0)
            {
                var members = InGroup(group);
                foreach (var repo in members)
                {
                    repo.Entry = repo.Entry with { Group = null };
                }

                ToEnd(members);
                _groups = _groups.RemoveAt(index);
            }
        }

        await SavedAsync(null, ct);
    }

    /// <summary>Puts <paramref name="group"/> at <paramref name="index"/> in the list (dragged; clamped to the list).</summary>
    public async Task MoveGroupAsync(string group, int index, CancellationToken ct)
    {
        lock (_groupsLock)
        {
            if (IndexOf(group) is var from and >= 0)
            {
                var moved = _groups[from];
                var rest = _groups.RemoveAt(from);
                _groups = rest.Insert(Math.Clamp(index, 0, rest.Count), moved);
            }
        }

        await SavedAsync(null, ct);
    }

    /// <summary>
    /// "Up" (-1) or "down" (+1) in a group's menu (WP-27): worked out on the list as it is when it is its turn, so quick
    /// clicks add up (FerretSharp, review of WP-66).
    /// </summary>
    public async Task MoveGroupByAsync(string group, int step, CancellationToken ct)
    {
        lock (_groupsLock)
        {
            if (IndexOf(group) is var from and >= 0)
            {
                var moved = _groups[from];
                _groups = _groups.RemoveAt(from).Insert(Math.Clamp(from + step, 0, _groups.Count - 1), moved);
            }
        }

        await SavedAsync(null, ct);
    }

    /// <summary>Opens or collapses <paramref name="group"/>; kept in the configuration.</summary>
    public async Task SetGroupCollapsedAsync(string group, bool collapsed, CancellationToken ct)
    {
        lock (_groupsLock)
        {
            if (IndexOf(group) is var index and >= 0)
            {
                _groups = _groups.SetItem(index, _groups[index] with { Collapsed = collapsed });
            }
        }

        await SavedAsync(null, ct);
    }

    /// <summary>Gives <paramref name="group"/> a color of the palette, or none with null; kept in the configuration.</summary>
    public async Task SetGroupColorAsync(string group, GroupColor? color, CancellationToken ct)
    {
        if (color is { } value && !Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(nameof(color), color, null);
        }

        lock (_groupsLock)
        {
            if (IndexOf(group) is var index and >= 0)
            {
                _groups = _groups.SetItem(index, _groups[index] with { Color = color });
            }
        }

        await SavedAsync(null, ct);
    }

    /// <summary>Puts <paramref name="repo"/> into <paramref name="group"/> (out of any other: one at most); null takes it out.</summary>
    public Task SetGroupAsync(RepoState repo, string? group, CancellationToken ct) => SetGroupAsync([repo], group, ct);

    /// <summary>
    /// Puts each of <paramref name="repos"/> into <paramref name="group"/> (the dialog of a group's header), saved once: last
    /// there, in the board's order – a repository put into a group from its menu goes last there (decision of the user,
    /// 2026-12-01), from the dialog too (suggestion, not confirmed); one already in it keeps its place. A group removed
    /// meanwhile takes nothing; a worktree goes with its repository, never on its own.
    /// </summary>
    public Task SetGroupAsync(IEnumerable<RepoState> repos, string? group, CancellationToken ct) => PutIntoAsync(repos, group, last: false, ct);

    /// <summary>
    /// A repository dragged onto a group's header (null: the one of the repositories in none): last in that group – also when
    /// it is in it already (decision of the user, 2026-12-01: else the header lit up and nothing happened).
    /// </summary>
    public Task MoveToEndOfGroupAsync(RepoState repo, string? group, CancellationToken ct) => PutIntoAsync([repo], group, last: true, ct);

    /// <param name="last">Also the ones in <paramref name="group"/> already go last; else they keep their place.</param>
    private async Task PutIntoAsync(IEnumerable<RepoState> repos, string? group, bool last, CancellationToken ct)
    {
        lock (_groupsLock)
        {
            var name = group is null ? null : _groups.FirstOrDefault(g => RepoGroup.Names.Equals(g.Name, group))?.Name;
            if (group is not null && name is null)
            {
                return;
            }

            List<RepoState> moved = [.. repos.Where(r => !r.IsWorktree && (last || !IsIn(r, name)))];
            foreach (var repo in moved)
            {
                repo.Entry = repo.Entry with { Group = name };
            }

            ToEnd(moved);
        }

        await SavedAsync(null, ct);
    }

    /// <summary>
    /// A repository dragged onto another's row (decision of the user, 2026-12-01): right before or, with
    /// <paramref name="after"/>, right after <paramref name="target"/>, in its group – also from another group. Nothing for a
    /// worktree, a repository no longer on the board, or the repository itself.
    /// </summary>
    public async Task MoveRepoAsync(RepoState repo, RepoState target, bool after, CancellationToken ct)
    {
        lock (_groupsLock)
        {
            if (repo == target || repo.IsWorktree || target.IsWorktree || !_repos.Contains(repo) || !_repos.Contains(target))
            {
                return;
            }

            repo.Entry = repo.Entry with { Group = target.Entry.Group };
            ImmutableInterlocked.Update(ref _repos, list => Place(list, repo, target, after));
        }

        await SavedAsync(null, ct);
    }

    /// <summary>
    /// "Up" (-1) or "down" (+1) in a repository's menu: one place within its group, the ends stay ends. Worked out on the list
    /// as it is when it is its turn, so quick clicks add up (as <see cref="MoveGroupByAsync"/>).
    /// </summary>
    public async Task MoveRepoByAsync(RepoState repo, int step, CancellationToken ct)
    {
        lock (_groupsLock)
        {
            ImmutableInterlocked.Update(ref _repos, list =>
            {
                List<RepoState> members = [.. list.Where(r => IsIn(r, repo.Entry.Group))];
                var from = members.IndexOf(repo);
                if (from < 0)
                {
                    // No longer on the board (its group may have no one left: Clamp would throw; code review feat/repo-order).
                    return list;
                }

                var to = Math.Clamp(from + step, 0, members.Count - 1);
                return to == from ? list : Place(list, repo, members[to], after: to > from);
            });
        }

        await SavedAsync(null, ct);
    }

    /// <summary>
    /// "Sort by name" of a group's menu: its repositories in the order of their names, on the places they had in the list –
    /// nothing else moves. Null: the repositories in none.
    /// </summary>
    public async Task SortByNameAsync(string? group, CancellationToken ct)
    {
        lock (_groupsLock)
        {
            ImmutableInterlocked.Update(ref _repos, list =>
            {
                // Who is in the group, read once: a switch saved meanwhile replaces an Entry (code review feat/repo-order).
                var inGroup = list.Select(r => IsIn(r, group)).ToArray();
                var sorted = new Queue<RepoState>(list.Where((_, i) => inGroup[i]).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase));
                return [.. list.Select((r, i) => inGroup[i] ? sorted.Dequeue() : r)];
            });
        }

        await SavedAsync(null, ct);
    }

    /// <summary>The switch in a group's header: auto-fetch of each of <paramref name="repos"/>, saved once.</summary>
    public Task SetAutoFetchAsync(IEnumerable<RepoState> repos, bool on, CancellationToken ct) =>
        UpdateEntriesAsync(repos, e => e with { AutoFetch = on, AutoPull = on && e.AutoPull }, ct);

    /// <inheritdoc cref="SetAutoFetchAsync(IEnumerable{RepoState}, bool, CancellationToken)"/>
    public Task SetAutoPullAsync(IEnumerable<RepoState> repos, bool on, CancellationToken ct) =>
        UpdateEntriesAsync(repos, e => e with { AutoPull = on, AutoFetch = on || e.AutoFetch }, ct);

    private async Task UpdateEntriesAsync(IEnumerable<RepoState> repos, Func<RepoEntry, RepoEntry> change, CancellationToken ct)
    {
        foreach (var repo in repos.Where(r => !r.IsWorktree && _repos.Contains(r)))
        {
            SetEntry(repo, change(repo.Entry));
        }

        await SaveAsync(ct);
        Notify();
    }

    private int IndexOf(string group) => _groups.FindIndex(g => RepoGroup.Names.Equals(g.Name, group));

    private static bool IsIn(RepoState repo, string? group) =>
        group is null ? repo.Entry.Group is null : RepoGroup.Names.Equals(repo.Entry.Group, group);

    /// <summary>
    /// <paramref name="moved"/> to the end of the list, in the board's order: last in the group they are in now (decision of
    /// the user, 2026-12-01) – else a repository put into a group would show where the list happened to have it.
    /// </summary>
    private void ToEnd(IReadOnlyCollection<RepoState> moved)
    {
        if (moved.Count > 0)
        {
            ImmutableInterlocked.Update(ref _repos, list => [.. list.Where(r => !moved.Contains(r)), .. list.Where(moved.Contains)]);
        }
    }

    /// <summary><paramref name="repo"/> right before or after <paramref name="target"/>; the list as it was if either is gone.</summary>
    private static ImmutableList<RepoState> Place(ImmutableList<RepoState> list, RepoState repo, RepoState target, bool after)
    {
        var rest = list.Remove(repo);
        var at = rest.IndexOf(target);
        return at < 0 || rest.Count == list.Count ? list : rest.Insert(at + (after ? 1 : 0), repo);
    }

    private string? NameProblem(string name, out string? cleaned)
    {
        cleaned = RepoGroup.Clean(name);
        if (cleaned is null)
        {
            return TextFormat.Format(SyncText.Group_NameInvalid, RepoGroup.MaxNameLength);
        }

        var taken = cleaned;
        // The group's own spelling: "work" typed is refused as "Work", the name the board shows.
        return _groups.FirstOrDefault(g => RepoGroup.Names.Equals(g.Name, taken)) is { } other
            ? TextFormat.Format(SyncText.Group_NameTaken, other.Name)
            : null;
    }

    private async Task<string?> SavedAsync(string? problem, CancellationToken ct)
    {
        if (problem is null)
        {
            await SaveAsync(ct);
            Notify();
        }

        return problem;
    }

    // ---------- fetch and update many (WP-11) ----------

    /// <summary>"Fetch" of a group: like "Fetch all" (<see cref="FetchAllAsync"/>), for these repositories.</summary>
    public Task FetchManyAsync(IEnumerable<RepoState> repos, CancellationToken ct) =>
        EachAsync(repos.Where(r => !r.Missing && !r.IsWorktree), MaxParallelNetwork, FetchAsync, ct);

    /// <summary>
    /// "Update all" – of the board or of a group: each repository fetched and fast-forwarded by the rules of a pull
    /// (<see cref="PullCheck"/>, nothing ignored in the way; ADR 0003) and only where no local change is in the way, the
    /// others left alone with the reason. No more at once
    /// than the network takes (as <see cref="FetchAllAsync"/>). The results in the order of <paramref name="repos"/>.
    /// </summary>
    public async Task<IReadOnlyList<UpdateResult>> UpdateManyAsync(IEnumerable<RepoState> repos, CancellationToken ct)
    {
        List<RepoState> list = [.. repos.Where(r => !r.IsWorktree)];
        var results = new ConcurrentDictionary<RepoState, UpdateResult>();
        await EachAsync(list, MaxParallelNetwork, async (repo, c) => results[repo] = await UpdateAsync(repo, c), ct);
        // A surprise EachAsync caught has no result: its row shows the failure.
        return [.. list.Select(r => results.TryGetValue(r, out var result)
            ? result
            : new UpdateResult(r, UpdateOutcome.Failed, r.Error ?? SyncText.Pick_Unknown))];
    }

    private async Task<UpdateResult> UpdateAsync(RepoState repo, CancellationToken ct)
    {
        if (repo.Missing)
        {
            return new(repo, UpdateOutcome.Skipped, SyncText.Update_Missing);
        }

        UpdateResult? outcome = null;
        bool succeeded;
        await repo.Gate.WaitAsync(ct);
        try
        {
            // Decided before a network slot is taken (code review WP-11, K3): RepoBoard ending starts nothing more – the exit
            // waits only for what runs (review 0.5.0, A5; code review WP-11, M2) –, and without a branch or upstream there is
            // nothing to fetch for. A folder that lost its .git since the last status gets no git call: git would read the
            // repository around it (review 0.4.0, A6; code review WP-11, K-a).
            var missing = !_closing && !IsRepository(repo.Path);
            var (first, _) = _closing || missing ? (null, null!) : await git.StatusAsync(repo.Path, ct);
            var early = _closing ? SyncText.Update_Closing
                : missing ? SyncText.Update_Missing
                : first is { IsDetached: true } ? SyncText.Blocker_Detached
                : first is { HasUpstream: false } ? SyncText.Blocker_NoUpstream
                : null;
            if (early is not null)
            {
                if (missing)
                {
                    // The row says so too, not only the list: no git call for a folder without .git (code review WP-11, K-d).
                    await RefreshCoreAsync(repo, ct);
                }

                Log(repo.Name, TextFormat.Format(SyncText.Update_Skipped, early), ActivityKind.Skipped, path: repo.Path);
                return new(repo, UpdateOutcome.Skipped, early);
            }

            succeeded = await RunLockedAsync(repo, SyncText.Op_Update, network: true, async c =>
            {
                // The wait for a network slot can outlast the start of the exit: no fetch then – it may ask for credentials,
                // and the exit waits for it (code review WP-11, K-b).
                if (_closing)
                {
                    outcome = new(repo, UpdateOutcome.Skipped, SyncText.Update_Closing);
                    return Ok;
                }

                if (await git.UpstreamRemoteAsync(repo.Path, c) is not { } remote)
                {
                    outcome = new(repo, UpdateOutcome.Skipped, SyncText.Blocker_NoUpstream);
                    return Ok;
                }

                var fetched = await git.FetchRemoteAsync(repo.Path, remote, GitCallMode.Interactive, c);
                if (!fetched.Success)
                {
                    return fetched;
                }

                // As the board reads it: a clone of an empty repository counts what the first push brought (review 0.4.0, A18).
                var (status, read) = await ReadStatusAsync(repo.Path, c);
                if (status is null)
                {
                    return read;
                }

                // Deleted on the remote after its pull request: nothing to update from – not "up to date" (code review WP-11, M1).
                if (status.UpstreamGone)
                {
                    outcome = new(repo, UpdateOutcome.Skipped, TextFormat.Format(SyncText.Update_UpstreamGone, status.Upstream));
                    return Ok;
                }

                if (status.Behind == 0)
                {
                    outcome = new(repo, UpdateOutcome.UpToDate, SyncText.AlreadyUpToDate);
                    return Ok;
                }

                // The operation as it is now, not as the last status read it: another session may have started a rebase.
                var running = repo.GitDir is { } dir ? OperationInfo.Read(dir)?.Kind : repo.Operation;
                var blocker = _closing ? SyncText.Update_Closing : PullCheck.Blocker(status, running);
                string? upstream = null;
                if (blocker is null)
                {
                    (upstream, var blocked) = await CheckFastForwardAsync(repo, c);
                    blocker = blocked?.Message;
                }

                // A local change in the way: git would refuse anyway, and the change stays – said as a reason, not as a
                // failure (decision of the user, 2026-11-30). A change elsewhere does not keep the update out.
                if (blocker is null && await git.PathsToAsync(repo.Path, upstream!, c) is { } incoming
                    && PullCheck.LocalChangeInTheWay(status, incoming, Paths.Comparison) is { } changed)
                {
                    blocker = TextFormat.Format(SyncText.Update_LocalChange, changed);
                }

                // Once more right before: the exit may have begun during the checks above (code review WP-11, K-c).
                blocker ??= _closing ? SyncText.Update_Closing : null;
                if (blocker is not null)
                {
                    outcome = new(repo, UpdateOutcome.Skipped, blocker);
                    return Ok;
                }

                // HEAD as it was right before, read inside the gate: an auto-pull in between is not counted (code review WP-11, K1).
                var before = status.Head;
                // Once started, only git's own time limit ends it (review 0.5.0, A5).
                var result = await git.FastForwardAsync(repo.Path, upstream!, GitCallMode.Interactive, CancellationToken.None);
                if (result.Success)
                {
                    var pulled = await PulledTextAsync(repo.Path, before, CancellationToken.None);
                    outcome = new(repo, pulled.Kind == ActivityKind.Pulled ? UpdateOutcome.Updated : UpdateOutcome.UpToDate, pulled.Text);
                }

                return result;
            }, () => outcome switch
            {
                { Outcome: UpdateOutcome.Skipped } skipped => new ActivityNote(TextFormat.Format(SyncText.Update_Skipped, skipped.Text), ActivityKind.Skipped),
                { Outcome: UpdateOutcome.Updated } updated => new ActivityNote(updated.Text, ActivityKind.Pulled),
                { } other => Info(other.Text),
                null => null,
            }, auto: false, ct);
        }
        finally
        {
            repo.Gate.Release();
            Notify();
        }

        // As after any click with the network: the worktrees share the refs (RunAsync).
        await RefreshWorktreesAsync(repo, ct);
        return succeeded && outcome is not null
            ? outcome
            : new(repo, UpdateOutcome.Failed, repo.Error ?? SyncText.Pick_Unknown);
    }

    private static readonly GitResult Ok = new(0, "", "");
}
