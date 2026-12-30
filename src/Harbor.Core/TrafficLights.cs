namespace Harbor.Core;

/// <summary>
/// Pure rules for Harbor's traffic-light overlay: which foreground windows get the three
/// macOS-style buttons, and which of those buttons apply. Kept free of Win32 calls so the
/// decisions can be unit tested.
/// </summary>
public static class TrafficLightPolicy
{
    // Window style bits (winuser.h).
    public const long WsCaption = 0x00C00000L;
    public const long WsMinimizeBox = 0x00020000L;
    public const long WsMaximizeBox = 0x00010000L;
    public const long WsExToolWindow = 0x00000080L;

    /// <summary>
    /// A genuine native caption is at least this tall (in DIPs). Standard Windows title bars are
    /// 23-32 DIP; apps that draw their own title bar keep their client area at the very top of the
    /// window, so their measured caption height is about zero and they are skipped.
    /// </summary>
    public const double MinimumCaptionDip = 16;

    /// <summary>True when the window has native caption chrome the overlay can sit on.</summary>
    public static bool HasNativeCaption(long style, long exStyle, double captionHeightDip)
        => (style & WsCaption) == WsCaption
            && (exStyle & WsExToolWindow) == 0
            && captionHeightDip >= MinimumCaptionDip;

    /// <summary>True when the window offers a minimize button (dialogs usually do not).</summary>
    public static bool CanMinimize(long style) => (style & WsCaption) == WsCaption && (style & WsMinimizeBox) != 0;

    /// <summary>True when the window offers a maximize/zoom button.</summary>
    public static bool CanZoom(long style) => (style & WsCaption) == WsCaption && (style & WsMaximizeBox) != 0;

    /// <summary>
    /// True when the caption starts below the menu bar. Maximized windows and windows pushed up
    /// under the bar fail this test, so the overlay never covers Harbor's own bar.
    /// </summary>
    public static bool IsBelowBar(int frameTopPx, int barBottomPx) => frameTopPx >= barBottomPx;
}
