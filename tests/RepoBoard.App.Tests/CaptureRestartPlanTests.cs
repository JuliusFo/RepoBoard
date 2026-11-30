using RepoBoard.App.Services;

namespace RepoBoard.App.Tests;

/// <summary>
/// When the WebView's capture restarts (ADR 0019): each restart shows the window black until the first new frame, so a
/// show from the notification area restarts only when a cause was left out while hidden (code review, #3/#5).
/// </summary>
public sealed class CaptureRestartPlanTests
{
    [Fact]
    public void A_cause_while_visible_restarts_now_and_a_later_show_restarts_nothing()
    {
        var plan = new CaptureRestartPlan();

        Assert.True(plan.Now("after sleep", visible: true));

        Assert.Null(plan.Shown());
    }

    /// <summary>
    /// The front buffer back, then the session event 3 s later: one restart at the show with the last reason, not two
    /// (review #5). Any restart covers what was left out – also "back from minimized" when the window was hidden minimized.
    /// </summary>
    [Fact]
    public void Causes_while_hidden_give_one_restart_at_the_show()
    {
        var plan = new CaptureRestartPlan();

        Assert.False(plan.Now("front buffer available again", visible: false));
        Assert.False(plan.Now("session RemoteConnect", visible: false));

        Assert.Equal("session RemoteConnect, left out while hidden", plan.Shown());
        plan.Restarting();
        Assert.Null(plan.Shown());
    }
}
