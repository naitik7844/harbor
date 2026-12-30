using Harbor.Core;

namespace Harbor.Core.Tests;

public class LaunchpadGridTests
{
    // 3 columns x 2 rows = 6 items per page.
    private static LaunchpadGrid Grid() => new(3, 2);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(6, 1)]
    [InlineData(7, 2)]
    [InlineData(13, 3)]
    [InlineData(14, 3)]
    public void PageCount_rounds_up(int itemCount, int expected)
    {
        Assert.Equal(expected, Grid().PageCount(itemCount));
    }

    [Theory]
    [InlineData(-5, 0, 14)]
    [InlineData(0, 0, 14)]
    [InlineData(2, 2, 14)]
    [InlineData(99, 2, 14)]
    [InlineData(1, 0, 0)]
    public void ClampPage_keeps_the_page_in_range(int page, int expected, int itemCount)
    {
        Assert.Equal(expected, Grid().ClampPage(page, itemCount));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, 0)]
    [InlineData(6, 1)]
    [InlineData(13, 2)]
    public void PageOf_maps_an_index_to_its_page(int index, int expected)
    {
        Assert.Equal(expected, Grid().PageOf(index));
    }

    [Fact]
    public void Horizontal_movement_wraps_across_pages()
    {
        var grid = Grid();

        Assert.Equal(1, grid.Move(0, LaunchpadKey.Right, 14));
        Assert.Equal(0, grid.Move(0, LaunchpadKey.Left, 14));
        Assert.Equal(5, grid.Move(6, LaunchpadKey.Left, 14));
        Assert.Equal(6, grid.Move(5, LaunchpadKey.Right, 14));
        Assert.Equal(13, grid.Move(13, LaunchpadKey.Right, 14));
        Assert.Equal(12, grid.Move(12, LaunchpadKey.Right, 13));
    }

    [Fact]
    public void Vertical_movement_crosses_page_boundaries_in_the_same_column()
    {
        var grid = Grid();

        Assert.Equal(3, grid.Move(0, LaunchpadKey.Down, 14));
        Assert.Equal(0, grid.Move(0, LaunchpadKey.Up, 14));
        Assert.Equal(6, grid.Move(3, LaunchpadKey.Down, 14));
        // From the top row of page 1, Up lands on the bottom row of page 0 in the same column.
        Assert.Equal(3, grid.Move(6, LaunchpadKey.Up, 14));
        Assert.Equal(5, grid.Move(8, LaunchpadKey.Up, 14));
        Assert.Equal(10, grid.Move(7, LaunchpadKey.Down, 14));
        Assert.Equal(13, grid.Move(10, LaunchpadKey.Down, 14));
    }

    [Fact]
    public void Vertical_movement_clamps_to_a_partial_last_row()
    {
        var grid = Grid();

        // 10 items: page 1 holds 6..9, so column 2 has no second row.
        Assert.Equal(5, grid.Move(2, LaunchpadKey.Down, 10)); // page 0 row 1 col 2
        Assert.Equal(8, grid.Move(5, LaunchpadKey.Down, 10)); // page 1 row 0 col 2
        Assert.Equal(8, grid.Move(8, LaunchpadKey.Down, 10)); // nothing below

        // 7 items: page 1 only holds index 6, so dropping into column 1 clamps to 6.
        Assert.Equal(6, grid.Move(4, LaunchpadKey.Down, 7));
        Assert.Equal(6, grid.Move(5, LaunchpadKey.Down, 7));
        Assert.Equal(4, grid.Move(1, LaunchpadKey.Down, 5));
    }

    [Fact]
    public void Home_end_and_page_keys_jump_predictably()
    {
        var grid = Grid();

        Assert.Equal(0, grid.Move(9, LaunchpadKey.Home, 14));
        Assert.Equal(13, grid.Move(2, LaunchpadKey.End, 14));
        Assert.Equal(7, grid.Move(1, LaunchpadKey.PageDown, 14));
        Assert.Equal(1, grid.Move(7, LaunchpadKey.PageUp, 14));
        Assert.Equal(13, grid.Move(8, LaunchpadKey.PageDown, 14));
        Assert.Equal(2, grid.Move(2, LaunchpadKey.PageUp, 14));
    }

    [Fact]
    public void Moving_in_an_empty_grid_returns_minus_one()
    {
        Assert.Equal(-1, Grid().Move(0, LaunchpadKey.Right, 0));
    }

    [Fact]
    public void An_out_of_range_selection_starts_at_the_first_item()
    {
        Assert.Equal(0, Grid().Move(-1, LaunchpadKey.Right, 10));
        Assert.Equal(0, Grid().Move(99, LaunchpadKey.Right, 10));
    }

    [Theory]
    [InlineData(1536, 832, 72, 7, 7, 5)]
    [InlineData(1920, 1000, 72, 7, 7, 6)]
    [InlineData(800, 600, 72, 7, 5, 3)]
    [InlineData(1280, 720, 72, 4, 4, 4)]
    [InlineData(1536, 832, 72, 12, 12, 5)]
    [InlineData(400, 600, 72, 7, 2, 3)]
    [InlineData(200, 600, 72, 7, 1, 3)]
    [InlineData(1536, 150, 72, 7, 7, 1)]
    [InlineData(1536, 832, 72, 1, 1, 5)]
    public void ForViewport_fits_the_grid_to_the_overlay(
        double width, double height, double iconSize, int preferredColumns, int expectedColumns, int expectedRows)
    {
        var grid = LaunchpadGrid.ForViewport(width, height, iconSize, preferredColumns);

        Assert.Equal(expectedColumns, grid.Columns);
        Assert.Equal(expectedRows, grid.Rows);
    }
}
