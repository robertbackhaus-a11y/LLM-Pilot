using System;

namespace LLM_Pilot.Core.Metrics;

/// <summary>
/// ST02: the one place that decides how fast the background work runs. A hidden or minimized window
/// (tray-only session) must issue fewer queries per minute than a visible one, so the cadence is a
/// pure function of the window state and the configured intervals - no timers, no side effects, and
/// therefore unit-testable without a UI thread.
/// </summary>
public static class PollingCadence
{
    /// <summary>UI repaint cadence while the window is visible.</summary>
    public const int DefaultUiIntervalMs = 500;

    /// <summary>UI repaint cadence while the window is hidden or minimized.</summary>
    public const int DefaultUiIntervalMsHidden = 4000;

    /// <summary>True when the window is on screen and not minimized.</summary>
    public static bool IsActive(bool visible, bool minimized) => visible && !minimized;

    /// <summary>UI timer interval in milliseconds for the current window state.</summary>
    public static int UiIntervalMs(bool visible, bool minimized,
        int visibleMs = DefaultUiIntervalMs, int hiddenMs = DefaultUiIntervalMsHidden)
        => IsActive(visible, minimized) ? Math.Max(50, visibleMs) : Math.Max(50, hiddenMs);

    /// <summary>
    /// Background polling interval in milliseconds. Hidden/minimized never polls faster than visible;
    /// a background value below the foreground value is clamped up to it.
    /// </summary>
    public static int BackgroundIntervalMs(bool visible, bool minimized, int foregroundMs, int backgroundMs)
    {
        var foreground = Math.Max(250, foregroundMs);
        var background = Math.Max(250, backgroundMs);
        return IsActive(visible, minimized) ? foreground : Math.Max(foreground, background);
    }
}
