using Harbor.Core;

namespace Harbor.Core.Tests;

public class FullscreenDetectorTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);

    [Fact]
    public void Exact_monitor_bounds_cover_the_monitor()
    {
        Assert.True(FullscreenDetector.CoversMonitor(Monitor, Monitor));
    }

    [Fact]
    public void Slight_overshoot_or_undershoot_within_tolerance_is_fullscreen()
    {
        Assert.True(FullscreenDetector.CoversMonitor(new PixelRect(-1, 0, 1921, 1080), Monitor));
        Assert.True(FullscreenDetector.CoversMonitor(new PixelRect(0, 0, 1919, 1079), Monitor, tolerance: 2));
    }

    [Fact]
    public void Maximized_window_with_taskbar_visible_is_not_fullscreen()
    {
        Assert.False(FullscreenDetector.CoversMonitor(new PixelRect(0, 0, 1920, 1032), Monitor));
    }

    [Fact]
    public void Window_on_secondary_monitor_does_not_cover_primary()
    {
        Assert.False(FullscreenDetector.CoversMonitor(new PixelRect(1920, 0, 1920, 1080), Monitor));
    }

    [Fact]
    public void Minimized_or_invalid_monitor_is_never_fullscreen()
    {
        Assert.False(FullscreenDetector.CoversMonitor(Monitor, Monitor, isMinimized: true));
        Assert.False(FullscreenDetector.CoversMonitor(Monitor, new PixelRect(0, 0, 0, 0)));
    }

    [Fact]
    public void MonitorFor_picks_the_monitor_with_largest_intersection()
    {
        var monitors = new[]
        {
            new PixelRect(0, 0, 1920, 1080),
            new PixelRect(1920, 0, 2560, 1440),
        };

        Assert.Equal(monitors[1], FullscreenDetector.MonitorFor(new PixelRect(2000, 100, 1200, 800), monitors));
        Assert.Equal(monitors[0], FullscreenDetector.MonitorFor(new PixelRect(100, 100, 800, 600), monitors));
        Assert.Null(FullscreenDetector.MonitorFor(new PixelRect(-500, -500, 100, 100), monitors));
    }
}
