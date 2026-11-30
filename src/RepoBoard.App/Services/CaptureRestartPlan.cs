namespace RepoBoard.App.Services;

/// <summary>
/// Whether <see cref="WebViewCapture"/> restarts the capture now or at the next show of the window (ADR 0019, code review).
/// A restart drops the shown picture: the window stays black until the first new frame (60–90 ms measured). RepoBoard is
/// mostly hidden in the notification area, so a cause that comes while hidden – waking up, a session switch, the front
/// buffer back – is only noted and done once the window is shown again; a show without such a cause restarts nothing
/// (the user's decision, 2026-11-30). Kept free of WPF so the decisions can be tested; on the UI thread only.
/// </summary>
internal sealed class CaptureRestartPlan
{
    /// <summary>The cause left out while hidden (the last one, several give one restart); null without one.</summary>
    public string? Pending { get; private set; }

    /// <summary>A cause for a restart came: true to restart now; false while hidden, then noted for <see cref="Shown"/>.</summary>
    public bool Now(string reason, bool visible)
    {
        if (visible)
        {
            return true;
        }

        Pending = reason;
        return false;
    }

    /// <summary>The window was shown, not minimized: the reason to restart with, or null when nothing was left out.</summary>
    public string? Shown() => Pending is { } reason ? $"{reason}, left out while hidden" : null;

    /// <summary>A restart starts (any cause, also back from minimized): it covers what was left out.</summary>
    public void Restarting() => Pending = null;
}
