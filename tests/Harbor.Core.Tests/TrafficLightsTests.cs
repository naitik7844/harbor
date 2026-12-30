using Harbor.Core;

namespace Harbor.Core.Tests;

public class TrafficLightsTests
{
    private const long StandardStyle = TrafficLightPolicy.WsCaption | 0x00080000L | TrafficLightPolicy.WsMinimizeBox | TrafficLightPolicy.WsMaximizeBox | 0x00040000L;
    private const long DialogStyle = TrafficLightPolicy.WsCaption | 0x00080000L;

    [Fact]
    public void Standard_window_with_native_caption_is_eligible()
    {
        Assert.True(TrafficLightPolicy.HasNativeCaption(StandardStyle, exStyle: 0, captionHeightDip: 32));
        Assert.True(TrafficLightPolicy.HasNativeCaption(StandardStyle, exStyle: 0x00040000L, captionHeightDip: 23));
        Assert.True(TrafficLightPolicy.HasNativeCaption(StandardStyle, exStyle: 0, captionHeightDip: TrafficLightPolicy.MinimumCaptionDip));
    }

    [Fact]
    public void Windows_without_a_native_caption_or_with_tool_window_chrome_are_skipped()
    {
        // Custom title bar: WS_CAPTION is set but the client area reaches the top of the window.
        Assert.False(TrafficLightPolicy.HasNativeCaption(StandardStyle, exStyle: 0, captionHeightDip: 0));
        Assert.False(TrafficLightPolicy.HasNativeCaption(StandardStyle, exStyle: 0, captionHeightDip: 15.9));

        // No caption style at all (popups, borderless windows).
        Assert.False(TrafficLightPolicy.HasNativeCaption(TrafficLightPolicy.WsMinimizeBox | TrafficLightPolicy.WsMaximizeBox, exStyle: 0, captionHeightDip: 32));
        Assert.False(TrafficLightPolicy.HasNativeCaption(0x80000000L, exStyle: 0, captionHeightDip: 32));

        // Floating tool windows never get traffic lights.
        Assert.False(TrafficLightPolicy.HasNativeCaption(StandardStyle, TrafficLightPolicy.WsExToolWindow, captionHeightDip: 32));
    }

    [Fact]
    public void Minimize_and_zoom_buttons_follow_the_window_style()
    {
        Assert.True(TrafficLightPolicy.CanMinimize(StandardStyle));
        Assert.True(TrafficLightPolicy.CanZoom(StandardStyle));

        // A plain dialog only has a close button.
        Assert.False(TrafficLightPolicy.CanMinimize(DialogStyle));
        Assert.False(TrafficLightPolicy.CanZoom(DialogStyle));

        // A fixed-size tool window can be minimized but not maximized.
        var fixedSize = TrafficLightPolicy.WsCaption | TrafficLightPolicy.WsMinimizeBox;
        Assert.True(TrafficLightPolicy.CanMinimize(fixedSize));
        Assert.False(TrafficLightPolicy.CanZoom(fixedSize));
    }

    [Fact]
    public void Caption_must_start_below_the_menu_bar()
    {
        Assert.False(TrafficLightPolicy.IsBelowBar(frameTopPx: 40, barBottomPx: 78));
        Assert.False(TrafficLightPolicy.IsBelowBar(frameTopPx: 77, barBottomPx: 78));
        Assert.True(TrafficLightPolicy.IsBelowBar(frameTopPx: 78, barBottomPx: 78));
        Assert.True(TrafficLightPolicy.IsBelowBar(frameTopPx: 150, barBottomPx: 78));
    }
}
