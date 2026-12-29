namespace Harbor.Core;

public enum LaunchpadKey
{
    Left,
    Right,
    Up,
    Down,
    Home,
    End,
    PageUp,
    PageDown,
}

/// <summary>Paging and keyboard navigation for the Launchpad app grid.</summary>
public sealed class LaunchpadGrid
{
    public LaunchpadGrid(int columns, int rows)
    {
        Columns = Math.Max(1, columns);
        Rows = Math.Max(1, rows);
    }

    public int Columns { get; }
    public int Rows { get; }
    public int PageSize => Columns * Rows;

    public int PageCount(int itemCount)
        => itemCount <= 0 ? 1 : (itemCount + PageSize - 1) / PageSize;

    public int ClampPage(int page, int itemCount)
        => Math.Clamp(page, 0, PageCount(itemCount) - 1);

    public int PageOf(int index)
        => index <= 0 ? 0 : index / PageSize;

    public int FirstIndexOnPage(int page)
        => Math.Max(0, page) * PageSize;

    /// <summary>
    /// Move the selection with a key, wrapping across page boundaries for Left/Right/Up/Down
    /// and clamping to the last item so rows that are not full behave naturally.
    /// </summary>
    public int Move(int selected, LaunchpadKey key, int itemCount)
    {
        if (itemCount <= 0)
        {
            return -1;
        }

        if (selected < 0 || selected >= itemCount)
        {
            return 0;
        }

        var page = selected / PageSize;
        var slot = selected % PageSize;
        var row = slot / Columns;
        var col = slot % Columns;
        var pageCount = PageCount(itemCount);
        var next = selected;

        switch (key)
        {
            case LaunchpadKey.Left:
                if (slot > 0)
                {
                    next = selected - 1;
                }
                else if (page > 0)
                {
                    next = page * PageSize - 1;
                }

                break;

            case LaunchpadKey.Right:
                if (selected + 1 < itemCount)
                {
                    next = selected + 1;
                }

                break;

            case LaunchpadKey.Up:
                if (row > 0)
                {
                    next = selected - Columns;
                }
                else if (page > 0)
                {
                    next = (page - 1) * PageSize + (Rows - 1) * Columns + col;
                }

                break;

            case LaunchpadKey.Down:
                if (selected + Columns < (page + 1) * PageSize && selected + Columns < itemCount)
                {
                    next = selected + Columns;
                }
                else if (page + 1 < pageCount)
                {
                    var target = (page + 1) * PageSize + col;
                    next = Math.Min(target, itemCount - 1);
                }

                break;

            case LaunchpadKey.Home:
                next = 0;
                break;

            case LaunchpadKey.End:
                next = itemCount - 1;
                break;

            case LaunchpadKey.PageUp:
                if (page > 0)
                {
                    next = Math.Min((page - 1) * PageSize + slot, itemCount - 1);
                }

                break;

            case LaunchpadKey.PageDown:
                if (page + 1 < pageCount)
                {
                    next = Math.Min((page + 1) * PageSize + slot, itemCount - 1);
                }

                break;
        }

        return Math.Clamp(next, 0, itemCount - 1);
    }

    public const double SideMargin = 88;
    public const double HeaderHeight = 136;
    public const double FooterHeight = 64;
    public const double CellWidthExtra = 40;
    public const double CellHeightExtra = 54;

    /// <summary>Fit the icon grid to the available overlay area, never exceeding the preferred columns.</summary>
    public static LaunchpadGrid ForViewport(double width, double height, double iconSize, int preferredColumns)
    {
        var usableWidth = Math.Max(0, width - 2 * SideMargin);
        var cellWidth = Math.Max(1, iconSize + CellWidthExtra);
        var fitColumns = (int)Math.Floor(usableWidth / cellWidth);

        var usableHeight = Math.Max(0, height - HeaderHeight - FooterHeight);
        var cellHeight = Math.Max(1, iconSize + CellHeightExtra);
        var fitRows = (int)Math.Floor(usableHeight / cellHeight);

        var columns = Math.Clamp(Math.Min(preferredColumns, fitColumns), 1, 12);
        var rows = Math.Clamp(fitRows, 1, 8);
        return new LaunchpadGrid(columns, rows);
    }
}
