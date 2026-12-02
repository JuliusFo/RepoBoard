using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

public sealed class DetailsDemandTests
{
    /// <summary>
    /// Row and detail view of the same repository: the board reads its details from the first one opened to the last one
    /// closed – closing the row left the detail view without branches and history (WP-29).
    /// </summary>
    [Fact]
    public void The_details_are_read_while_the_row_or_the_page_shows_them()
    {
        var demand = new DetailsDemand<string>();

        Assert.Equal([("a", true)], demand.ToggleRow("a"));
        Assert.Empty(demand.ShowPage("a"));
        Assert.Empty(demand.ToggleRow("a"));
        Assert.True(demand.Wants("a"));
        Assert.False(demand.IsRowOpen("a"));
        Assert.Equal([("a", false)], demand.ShowPage(null));
    }

    [Fact]
    public void Another_page_lets_the_first_go_and_keeps_an_open_row()
    {
        var demand = new DetailsDemand<string>();
        demand.OpenRow("b");
        demand.ShowPage("a");

        Assert.Equal([("a", false)], demand.ShowPage("b"));
        Assert.Equal("b", demand.Page);
        Assert.Empty(demand.ShowPage("b")); // the same page again
        Assert.Empty(demand.ShowPage(null));
        Assert.True(demand.Wants("b"));
    }
}
