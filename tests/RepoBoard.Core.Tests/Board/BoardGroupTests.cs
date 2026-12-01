using Microsoft.Extensions.Time.Testing;
using RepoBoard.Core.Board;
using RepoBoard.Core.Repos;
using RepoBoard.Core.Resources;

namespace RepoBoard.Core.Tests.Board;

/// <summary>Groups the user makes by hand (WP-11, ADR 0018): one group per repository at most, kept in the configuration.</summary>
public sealed class BoardGroupTests : IDisposable
{
    private readonly TestFolder _folder = new();
    private readonly FakeTimeProvider _time = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Dispose();

    /// <summary>A board with repositories a, b, c – folders only: nothing here runs git.</summary>
    private async Task<BoardService> BoardAsync()
    {
        var config = new BoardConfig { Repos = [new RepoEntry(_folder.Combine("a")), new RepoEntry(_folder.Combine("b")), new RepoEntry(_folder.Combine("c"))] };
        await new ConfigStore(_folder.Combine("config.json"), _time).SaveAsync(config, Ct);
        var board = Boards.New(_folder.Path, _time);
        await board.LoadAsync(Ct);
        return board;
    }

    private async Task<BoardService> ReloadAsync()
    {
        var board = Boards.New(_folder.Path, _time);
        await board.LoadAsync(Ct);
        return board;
    }

    private static RepoState Repo(BoardService board, string name) => board.Repos.Single(r => r.Name == name);

    [Fact]
    public async Task Groups_their_order_state_and_members_are_kept()
    {
        var board = await BoardAsync();
        Assert.Null(await board.AddGroupAsync(" Work ", Ct));
        Assert.Null(await board.AddGroupAsync("Private", Ct));
        Assert.Null(await board.AddGroupAsync("Tools", Ct));
        await board.SetGroupAsync(Repo(board, "a"), "work", Ct); // the group's own spelling is kept
        await board.SetGroupAsync(Repo(board, "b"), "Private", Ct);
        await board.SetGroupAsync(Repo(board, "b"), "Tools", Ct); // one group at most: out of Private
        await board.MoveGroupAsync("Tools", 0, Ct);
        await board.SetGroupCollapsedAsync("Private", true, Ct);

        var reloaded = await ReloadAsync();

        Assert.Equal([new RepoGroup("Tools"), new RepoGroup("Work"), new RepoGroup("Private", Collapsed: true)], reloaded.Groups);
        Assert.Equal(["Work", "Tools", null], reloaded.Repos.Select(r => r.Entry.Group));
        Assert.Equal(["c"], reloaded.InGroup(null).Select(r => r.Name));
        Assert.Empty(reloaded.InGroup("Private"));
    }

    [Fact]
    public async Task Renaming_moves_the_members_and_removing_leaves_them_on_the_board()
    {
        var board = await BoardAsync();
        await board.AddGroupAsync("Work", Ct);
        await board.AddGroupAsync("Private", Ct);
        await board.SetGroupAsync(Repo(board, "a"), "Work", Ct);
        await board.SetGroupAsync(Repo(board, "b"), "Private", Ct);

        Assert.Null(await board.RenameGroupAsync("Work", "work", mayMerge: false, Ct)); // only the case: still the same group
        Assert.Null(await board.RenameGroupAsync("work", "Job", mayMerge: false, Ct));
        await board.RemoveGroupAsync("Private", Ct);

        var reloaded = await ReloadAsync();
        Assert.Equal([new RepoGroup("Job")], reloaded.Groups);
        Assert.Equal(["Job", null, null], reloaded.Repos.Select(r => r.Entry.Group));
        Assert.Equal(3, reloaded.Repos.Count);
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("\t\n")]
    [InlineData("taken")]
    [InlineData("toolong")]
    public async Task A_name_that_is_empty_too_long_or_taken_is_refused(string name)
    {
        var board = await BoardAsync();
        await board.AddGroupAsync("Taken", Ct);
        await board.AddGroupAsync("Other", Ct);
        name = name == "toolong" ? new string('x', RepoGroup.MaxNameLength + 1) : name;

        var added = await board.AddGroupAsync(name, Ct);
        var renamed = await board.RenameGroupAsync("Other", name, mayMerge: false, Ct);

        var expected = name == "taken"
            ? TextFormat.Format(SyncText.Group_NameTaken, "Taken") // as the board shows it
            : TextFormat.Format(SyncText.Group_NameInvalid, RepoGroup.MaxNameLength);
        Assert.Equal(expected, added);
        Assert.Equal(expected, renamed);
        Assert.Equal(["Taken", "Other"], (await ReloadAsync()).Groups.Select(g => g.Name));
    }

    /// <summary>
    /// A name another group has merges both (WP-27, as FerretSharp): the dialog shows the plan, the click allows it, and the
    /// group merged into keeps its spelling, place and state. Without the dialog's yes the name is refused.
    /// </summary>
    [Fact]
    public async Task Renaming_onto_another_groups_name_merges_them_only_when_allowed()
    {
        var board = await BoardAsync();
        await board.AddGroupAsync("Work", Ct);
        await board.AddGroupAsync("Private", Ct);
        await board.AddGroupAsync("Tools", Ct);
        await board.SetGroupAsync(Repo(board, "a"), "Work", Ct);
        await board.SetGroupAsync(Repo(board, "b"), "Private", Ct);
        await board.SetGroupCollapsedAsync("Private", true, Ct);

        Assert.Equal((new GroupRename("Work", "Private", Merges: true, Repos: 1), null), board.PlanRename("Work", " private "));
        Assert.True(board.PlanRename("Work", "Work").Plan!.IsUnchanged);
        Assert.Equal((null, null), board.PlanRename("Gone", "Private"));
        Assert.Equal(TextFormat.Format(SyncText.Group_NameTaken, "Private"), await board.RenameGroupAsync("Work", "private", mayMerge: false, Ct));

        Assert.Null(await board.RenameGroupAsync("Work", "private", mayMerge: true, Ct));

        var reloaded = await ReloadAsync();
        Assert.Equal([new RepoGroup("Private", Collapsed: true), new RepoGroup("Tools")], reloaded.Groups);
        Assert.Equal(["Private", "Private", null], reloaded.Repos.Select(r => r.Entry.Group));
    }

    /// <summary>A group's color (decision of the user, 2026-12-01): kept, taken away with null, and a merge keeps the target's.</summary>
    [Fact]
    public async Task A_groups_color_is_kept_and_can_be_taken_away()
    {
        var board = await BoardAsync();
        await board.AddGroupAsync("Work", Ct);
        await board.AddGroupAsync("Private", Ct);
        await board.AddGroupAsync("Tools", Ct);
        await board.SetGroupColorAsync("work", GroupColor.Teal, Ct); // any case finds the group
        await board.SetGroupColorAsync("Private", GroupColor.Pink, Ct);
        await board.SetGroupColorAsync("Tools", GroupColor.Red, Ct);
        await board.SetGroupColorAsync("Tools", null, Ct);
        await board.SetGroupColorAsync("Gone", GroupColor.Blue, Ct); // nothing to color

        Assert.Equal(
            [new RepoGroup("Work", Color: GroupColor.Teal), new RepoGroup("Private", Color: GroupColor.Pink), new RepoGroup("Tools")],
            (await ReloadAsync()).Groups);

        Assert.Null(await board.RenameGroupAsync("Work", "Private", mayMerge: true, Ct));
        Assert.Equal([new RepoGroup("Private", Color: GroupColor.Pink), new RepoGroup("Tools")], (await ReloadAsync()).Groups);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => board.SetGroupColorAsync("Tools", (GroupColor)42, Ct));
    }

    /// <summary>"Up" and "down" of a group's menu (WP-27): two quick clicks both count, the ends stay ends.</summary>
    [Fact]
    public async Task Up_and_down_move_a_group_one_place_and_quick_clicks_add_up()
    {
        var board = await BoardAsync();
        foreach (var name in new[] { "A", "B", "C" })
        {
            await board.AddGroupAsync(name, Ct);
        }

        await Task.WhenAll(board.MoveGroupByAsync("C", -1, Ct), board.MoveGroupByAsync("C", -1, Ct));
        await board.MoveGroupByAsync("C", -1, Ct); // first already
        await board.MoveGroupByAsync("A", 1, Ct);

        Assert.Equal(["C", "B", "A"], (await ReloadAsync()).Groups.Select(g => g.Name));
        await board.MoveGroupByAsync("A", 1, Ct); // last already
        Assert.Equal(["C", "B", "A"], board.Groups.Select(g => g.Name));
    }

    /// <summary>"New group …" of a repository's menu (WP-27): a new name starts a group at the end, a known one takes it in.</summary>
    [Fact]
    public async Task A_new_group_for_a_repository_is_made_or_found_by_its_name()
    {
        var board = await BoardAsync();
        await board.AddGroupAsync("Tools", Ct);

        Assert.Null(await board.SetNewGroupAsync(Repo(board, "a"), " Work ", Ct));
        Assert.Null(await board.SetNewGroupAsync(Repo(board, "b"), "work", Ct));
        Assert.Equal(TextFormat.Format(SyncText.Group_NameInvalid, RepoGroup.MaxNameLength), await board.SetNewGroupAsync(Repo(board, "c"), " ", Ct));

        var reloaded = await ReloadAsync();
        Assert.Equal(["Tools", "Work"], reloaded.Groups.Select(g => g.Name));
        Assert.Equal(["Work", "Work", null], reloaded.Repos.Select(r => r.Entry.Group));
    }

    /// <summary>A group removed while the row's menu was open takes nothing: the repository stays where it was.</summary>
    [Fact]
    public async Task A_repository_goes_only_into_a_group_that_exists()
    {
        var board = await BoardAsync();
        await board.AddGroupAsync("Work", Ct);
        await board.SetGroupAsync(Repo(board, "a"), "Work", Ct);

        await board.SetGroupAsync(Repo(board, "a"), "Gone", Ct);

        Assert.Equal("Work", Repo(board, "a").Entry.Group);
    }

    /// <summary>The switches of a group's header set each member's, with the pair rule of ADR 0003 (auto-pull implies auto-fetch).</summary>
    [Fact]
    public async Task The_switches_of_a_group_set_each_member()
    {
        var board = await BoardAsync();
        await board.SetAutoFetchAsync(Repo(board, "c"), true, Ct);
        await board.AddGroupAsync("Work", Ct);
        await board.SetGroupAsync(Repo(board, "a"), "Work", Ct);
        await board.SetGroupAsync(Repo(board, "b"), "Work", Ct);

        await board.SetAutoPullAsync(board.InGroup("Work"), true, Ct);
        Assert.All(board.InGroup("Work"), r => Assert.True(r.Entry is { AutoFetch: true, AutoPull: true }));

        await board.SetAutoFetchAsync(board.InGroup("Work"), false, Ct);

        var reloaded = await ReloadAsync();
        Assert.All(reloaded.InGroup("Work"), r => Assert.True(r.Entry is { AutoFetch: false, AutoPull: false }));
        Assert.True(Repo(reloaded, "c").Entry.AutoFetch); // not in the group: left alone
    }
}
