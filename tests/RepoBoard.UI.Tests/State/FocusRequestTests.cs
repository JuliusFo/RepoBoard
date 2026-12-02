using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

public sealed class FocusRequestTests
{
    /// <summary>
    /// Back from the detail view, the row took the focus; drawn anew later (search typed and removed) it took it again, out
    /// of the search field – the request stayed out (code review WP-29, M1).
    /// </summary>
    [Fact]
    public void A_request_goes_out_with_one_render_only()
    {
        var focus = new FocusRequest<string>();
        focus.Ask("a");

        Assert.Equal(1, focus.For("a"));
        Assert.Equal(0, focus.For("b"));

        focus.Delivered();
        Assert.Equal(0, focus.For("a")); // a row drawn anew starts at 0: nothing to take up

        focus.Ask("a");
        Assert.Equal(2, focus.For("a")); // the row still on the page saw 1: a new number focuses it again
    }
}
