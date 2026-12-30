namespace Harbor.Core;

/// <summary>Axis-aligned rectangle in physical screen pixels.</summary>
public readonly record struct GridRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;

    public int Height => Bottom - Top;

    /// <summary>True when the two rectangles share any positive area (touching edges do not count).</summary>
    public bool Intersects(GridRect other)
        => Left < other.Right && Right > other.Left && Top < other.Bottom && Bottom > other.Top;

    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

/// <summary>Top-left position of one desktop icon cell, in physical screen pixels.</summary>
public readonly record struct IconCell(int X, int Y);

/// <summary>
/// Pure geometry for tidying the Windows desktop icons. The shell's own icon layout is a
/// column-major grid (top to bottom, then the next column) whose cell size comes from the desktop
/// view and scales with DPI. Harbor keeps that exact grid, but packs the icons from the top-left
/// of the primary work area and leaves the cells occupied by the Dock empty.
/// </summary>
public static class DesktopIconLayout
{
    // With the default desktop grid the shell places the first cell 27 px from the left edge and
    // 2 px below the top of the work area at 125% scaling (95 x 102 px cells). The horizontal
    // offset scales with the cell width, the vertical offset stays a small 2 px gap.
    private const double HorizontalInsetRatio = 27.0 / 95.0;
    private const int VerticalInset = 2;

    /// <summary>
    /// Resolve the grid origin (top-left of the first cell). The desktop view uses a fixed grid
    /// that repeats every spacing value; an existing icon (sampleX/sampleY) reveals its phase
    /// modulo the spacing, so the tidy grid lines up with the cells Explorer itself snaps to.
    /// Without a sample, a sensible inset from the work area is used instead.
    /// </summary>
    public static (int X, int Y) ResolveAnchor(
        GridRect workArea,
        int spacingX,
        int spacingY,
        int? sampleX = null,
        int? sampleY = null)
    {
        if (spacingX <= 0 || spacingY <= 0)
        {
            return (workArea.Left, workArea.Top);
        }

        var x = sampleX is int sx
            ? workArea.Left + PositiveMod(sx - workArea.Left, spacingX)
            : workArea.Left + (int)Math.Round(spacingX * HorizontalInsetRatio);
        var y = sampleY is int sy
            ? workArea.Top + PositiveMod(sy - workArea.Top, spacingY)
            : workArea.Top + VerticalInset;
        return (x, y);
    }

    /// <summary>
    /// Plan up to <paramref name="count"/> icon cells on the grid in column-major order. A cell is
    /// skipped when it intersects one of the reserved rectangles (the Dock and its margin) or
    /// when its icon/label would not fit inside the work area. The returned list can be shorter
    /// than <paramref name="count"/> when the screen cannot hold every icon.
    /// </summary>
    public static IReadOnlyList<IconCell> Plan(
        int count,
        GridRect workArea,
        int anchorX,
        int anchorY,
        int spacingX,
        int spacingY,
        IReadOnlyList<GridRect>? reserved = null)
    {
        if (count <= 0 || spacingX <= 0 || spacingY <= 0)
        {
            return [];
        }

        var cells = new List<IconCell>(Math.Min(count, 64));
        for (var column = 0; ; column++)
        {
            var x = anchorX + column * spacingX;

            // The icon is centred inside its spacing-wide cell; keep that centre on screen so
            // wrapped labels are not clipped at the right edge. Windows itself allows the last
            // column to start slightly before the right edge in the same way.
            if (x + spacingX / 2 > workArea.Right)
            {
                break;
            }

            for (var row = 0; ; row++)
            {
                var y = anchorY + row * spacingY;

                // A full cell height (icon plus wrapped label) must fit above the bottom edge.
                if (y + spacingY > workArea.Bottom)
                {
                    break;
                }

                var cell = new GridRect(x, y, x + spacingX, y + spacingY);
                if (IntersectsAny(cell, reserved))
                {
                    continue;
                }

                cells.Add(new IconCell(x, y));
                if (cells.Count == count)
                {
                    return cells;
                }
            }
        }

        return cells;
    }

    private static bool IntersectsAny(GridRect cell, IReadOnlyList<GridRect>? reserved)
    {
        if (reserved is null)
        {
            return false;
        }

        for (var i = 0; i < reserved.Count; i++)
        {
            if (cell.Intersects(reserved[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static int PositiveMod(int value, int modulus)
    {
        var result = value % modulus;
        return result < 0 ? result + modulus : result;
    }
}
