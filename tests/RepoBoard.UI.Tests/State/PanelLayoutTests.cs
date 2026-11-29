using RepoBoard.UI.State;

namespace RepoBoard.UI.Tests.State;

public sealed class PanelLayoutTests
{
    /// <summary>Two opened rows draw the stash section the same way: the other one hears of a change (E2E WP-06).</summary>
    [Fact]
    public void Opening_the_stash_tells_the_other_rows_once()
    {
        var layout = new PanelLayout();
        var raised = 0;
        layout.Changed += () => raised++;

        Assert.False(layout.StashOpen);
        layout.StashOpen = true;
        layout.StashOpen = true;

        Assert.Equal(1, raised);
    }
}
