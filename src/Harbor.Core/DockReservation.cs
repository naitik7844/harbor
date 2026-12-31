namespace Harbor.Core;

/// <summary>
/// Pure geometry behind the Dock's AppBar band. Like upstream Harbor, the Dock reserves a thin
/// strip of the work area along its screen edge so maximized windows stop above (or beside) it
/// instead of sliding underneath the glass pill.
/// </summary>
public static class DockReservation
{
    /// <summary>Breathing room between the work area and the Dock pill, in DIPs (upstream uses 3 * scale).</summary>
    public const double Gap = 3.0;

    /// <summary>
    /// Physical-pixel thickness of the reserved strip: the whole visible pill, its edge margin and
    /// a small gap. Only the pill is reserved, never the transparent hover/tooltip room.
    /// </summary>
    public static int ThicknessPixels(double pillThickness, double margin, double scale, double gap = Gap)
    {
        var factor = double.IsFinite(scale) && scale > 0 ? scale : 1.0;
        var dip = Math.Max(0, pillThickness) + Math.Max(0, margin) + Math.Max(0, gap);
        return Math.Max(1, (int)Math.Ceiling(dip * factor));
    }

    /// <summary>The strip proposed to the shell as an AppBar for the requested edge.</summary>
    public static PixelRect Band(DockPlacement placement, PixelRect monitor, int thicknessPixels)
    {
        if (monitor.Width <= 0 || monitor.Height <= 0)
        {
            return new PixelRect(monitor.Left, monitor.Top, 0, 0);
        }

        var thickness = Math.Max(0, thicknessPixels);
        switch (placement)
        {
            case DockPlacement.Left:
            {
                var width = Math.Min(thickness, monitor.Width);
                return new PixelRect(monitor.Left, monitor.Top, width, monitor.Height);
            }
            case DockPlacement.Right:
            {
                var width = Math.Min(thickness, monitor.Width);
                return new PixelRect(monitor.Right - width, monitor.Top, width, monitor.Height);
            }
            default:
            {
                var height = Math.Min(thickness, monitor.Height);
                return new PixelRect(monitor.Left, monitor.Bottom - height, monitor.Width, height);
            }
        }
    }

    /// <summary>
    /// True when the shell's work area has actually been trimmed by the Dock's granted strip.
    /// Accepts physical pixels or DIPs as long as both rectangles use the same units.
    /// </summary>
    public static bool ReservesWorkArea(DockPlacement placement, PixelRect band, PixelRect workArea, double tolerance = 1.5)
    {
        if (band.Width <= 0 || band.Height <= 0)
        {
            return false;
        }

        return placement switch
        {
            DockPlacement.Left => Math.Abs(workArea.Left - band.Right) <= tolerance,
            DockPlacement.Right => Math.Abs(workArea.Right - band.Left) <= tolerance,
            _ => Math.Abs(workArea.Bottom - band.Top) <= tolerance,
        };
    }
}
