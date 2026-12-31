namespace Harbor.Core;

/// <summary>Pure decisions behind the Dock's optional auto-hide / Smart Hide behaviour.</summary>
public static class DockAutoHide
{
    /// <summary>True when any visible window rectangle covers part of the Dock rectangle.</summary>
    public static bool AnyOverlap(PixelRect dock, IEnumerable<PixelRect> windows)
    {
        foreach (var window in windows)
        {
            if (window.Width <= 0 || window.Height <= 0)
            {
                continue;
            }

            if (window.Left < dock.Right
                && window.Right > dock.Left
                && window.Top < dock.Bottom
                && window.Bottom > dock.Top)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when the pointer is inside the reveal strip along the Dock's screen edge.</summary>
    public static bool IsCursorAtEdge(
        double x,
        double y,
        PixelRect edgeSpan,
        DockPlacement placement,
        double tolerance = 3)
    {
        var pad = Math.Max(0.5, tolerance);
        return placement switch
        {
            DockPlacement.Left => x >= edgeSpan.Left - pad && x <= edgeSpan.Left + pad && y >= edgeSpan.Top && y <= edgeSpan.Bottom,
            DockPlacement.Right => x >= edgeSpan.Right - pad && x <= edgeSpan.Right + pad && y >= edgeSpan.Top && y <= edgeSpan.Bottom,
            _ => y >= edgeSpan.Bottom - pad && y <= edgeSpan.Bottom + pad && x >= edgeSpan.Left && x <= edgeSpan.Right,
        };
    }

    /// <summary>
    /// With auto-hide enabled the Dock stays up while hovered, dragged, behind an open menu or
    /// preview, or while the pointer touches the screen edge. Smart Hide additionally keeps it
    /// visible whenever no app window actually covers it (and when the desktop is in front).
    /// </summary>
    public static bool ShouldKeepVisible(
        bool hovering,
        bool dragging,
        bool menuOpen,
        bool previewOpen,
        bool cursorAtEdge,
        bool smartHide,
        bool overlapped,
        bool foregroundIsDesktop)
    {
        if (hovering || dragging || menuOpen || previewOpen || cursorAtEdge)
        {
            return true;
        }

        return smartHide && (foregroundIsDesktop || !overlapped);
    }
}
