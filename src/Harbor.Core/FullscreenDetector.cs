namespace Harbor.Core;

public static class FullscreenDetector
{
    /// <summary>
    /// True when a window covers its monitor (within a small tolerance), which is how the dock
    /// decides to step out of the way for games, videos and presentations.
    /// </summary>
    public static bool CoversMonitor(PixelRect windowBounds, PixelRect monitorBounds, bool isMinimized = false, double tolerance = 2.0)
    {
        if (isMinimized || monitorBounds.Width <= 0 || monitorBounds.Height <= 0)
        {
            return false;
        }

        return windowBounds.Left <= monitorBounds.Left + tolerance
            && windowBounds.Top <= monitorBounds.Top + tolerance
            && windowBounds.Right >= monitorBounds.Right - tolerance
            && windowBounds.Bottom >= monitorBounds.Bottom - tolerance;
    }

    /// <summary>Pick the monitor whose intersection with the window is largest.</summary>
    public static PixelRect? MonitorFor(PixelRect windowBounds, IReadOnlyList<PixelRect> monitors)
    {
        ArgumentNullException.ThrowIfNull(monitors);

        PixelRect? best = null;
        var bestArea = 0.0;
        foreach (var monitor in monitors)
        {
            var width = Math.Max(0, Math.Min(windowBounds.Right, monitor.Right) - Math.Max(windowBounds.Left, monitor.Left));
            var height = Math.Max(0, Math.Min(windowBounds.Bottom, monitor.Bottom) - Math.Max(windowBounds.Top, monitor.Top));
            var area = width * height;
            if (area > bestArea)
            {
                bestArea = area;
                best = monitor;
            }
        }

        return best;
    }
}
