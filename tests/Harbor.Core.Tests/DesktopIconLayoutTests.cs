using Harbor.Core;

namespace Harbor.Core.Tests;

public class DesktopIconLayoutTests
{
    private static readonly GridRect WorkArea = new(0, 38, 1920, 1080);
    private static readonly GridRect DockReserve = new(577, 904, 1342, 1096);

    [Fact]
    public void ResolveAnchor_uses_existing_icon_grid_phase_at_125_percent()
    {
        Assert.Equal((27, 40), DesktopIconLayout.ResolveAnchor(WorkArea, 95, 102, 1832, 754));
        Assert.Equal((27, 40), DesktopIconLayout.ResolveAnchor(WorkArea, 95, 102, 1547, 448));
    }

    [Fact]
    public void ResolveAnchor_falls_back_to_work_area_inset_without_samples()
    {
        Assert.Equal((27, 40), DesktopIconLayout.ResolveAnchor(WorkArea, 95, 102));
    }

    [Fact]
    public void ResolveAnchor_handles_negative_coordinates_and_offset_work_areas()
    {
        var monitor = new GridRect(1920, 38, 3840, 1080);
        Assert.Equal((1947, 40), DesktopIconLayout.ResolveAnchor(monitor, 95, 102, 3752, 754));
        Assert.Equal((27, 40), DesktopIconLayout.ResolveAnchor(WorkArea, 95, 102, -258, -266));
    }

    [Fact]
    public void Plan_packs_column_major_from_the_top_left_and_skips_the_dock()
    {
        var cells = DesktopIconLayout.Plan(41, WorkArea, 27, 40, 95, 102, [DockReserve]);

        Assert.Equal(41, cells.Count);
        Assert.Equal(new IconCell(27, 40), cells[0]);
        Assert.Equal(new IconCell(27, 958), cells[9]);
        Assert.Equal(new IconCell(122, 40), cells[10]);
        Assert.Equal(new IconCell(312, 958), cells[39]);
        Assert.Equal(new IconCell(407, 40), cells[40]);
        Assert.DoesNotContain(cells, c => c.X == 502);
    }

    [Fact]
    public void Plan_never_places_cells_over_reserved_rectangles()
    {
        var cells = DesktopIconLayout.Plan(300, WorkArea, 27, 40, 95, 102, [DockReserve]);

        Assert.NotEmpty(cells);
        Assert.All(cells, cell =>
        {
            var rect = new GridRect(cell.X, cell.Y, cell.X + 95, cell.Y + 102);
            Assert.False(rect.Intersects(DockReserve));
        });

        // Columns 5..13 are above/below the Dock, so their last two rows are skipped.
        Assert.DoesNotContain(cells, c => c.X == 502 && c.Y >= 856);
        Assert.DoesNotContain(cells, c => c.X == 1262 && c.Y >= 856);
        Assert.Contains(cells, c => c.X == 1357 && c.Y == 958);
        Assert.Contains(cells, c => c.X == 502 && c.Y == 754);
    }

    [Fact]
    public void Plan_keeps_every_cell_inside_the_work_area()
    {
        var cells = DesktopIconLayout.Plan(1000, WorkArea, 27, 40, 95, 102, [DockReserve]);

        Assert.NotEmpty(cells);
        Assert.All(cells, cell =>
        {
            Assert.True(cell.X >= WorkArea.Left);
            Assert.True(cell.X + 95 / 2 <= WorkArea.Right);
            Assert.True(cell.Y >= WorkArea.Top);
            Assert.True(cell.Y + 102 <= WorkArea.Bottom);
        });

        Assert.Contains(cells, c => c.X == 1832);
        Assert.DoesNotContain(cells, c => c.X > 1832);
        Assert.Contains(cells, c => c.Y == 958);
        Assert.DoesNotContain(cells, c => c.Y > 958);
    }

    [Fact]
    public void Plan_scales_with_resolution_and_cell_spacing()
    {
        var work = new GridRect(0, 0, 1366, 728);
        var dock = new GridRect(420, 640, 946, 760);
        var (anchorX, anchorY) = DesktopIconLayout.ResolveAnchor(work, 76, 82);
        var cells = DesktopIconLayout.Plan(60, work, anchorX, anchorY, 76, 82, [dock]);

        Assert.Equal(60, cells.Count);
        Assert.Equal((22, 2), (anchorX, anchorY));
        Assert.All(cells, cell =>
        {
            Assert.True(cell.X + 38 <= work.Right);
            Assert.True(cell.Y + 82 <= work.Bottom);
            var rect = new GridRect(cell.X, cell.Y, cell.X + 76, cell.Y + 82);
            Assert.False(rect.Intersects(dock));
        });
    }

    [Fact]
    public void Plan_returns_empty_for_no_items_or_invalid_spacing()
    {
        Assert.Empty(DesktopIconLayout.Plan(0, WorkArea, 27, 40, 95, 102));
        Assert.Empty(DesktopIconLayout.Plan(5, WorkArea, 27, 40, 0, 102));
        Assert.Empty(DesktopIconLayout.Plan(5, WorkArea, 27, 40, 95, -1));
        Assert.Equal((WorkArea.Left, WorkArea.Top), DesktopIconLayout.ResolveAnchor(WorkArea, 0, 0));
    }

    [Fact]
    public void SnapToCell_snaps_to_the_nearest_grid_cell_inside_the_work_area()
    {
        Assert.Equal(new IconCell(217, 142), DesktopIconLayout.SnapToCell(WorkArea, 27, 40, 95, 102, 170, 185));
        // A drop in the empty area under the Dock-free work area clamps to the nearest valid row.
        Assert.Equal(new IconCell(27, 40), DesktopIconLayout.SnapToCell(WorkArea, 27, 40, 95, 102, -500, -500));
        Assert.Equal(new IconCell(1832, 958), DesktopIconLayout.SnapToCell(WorkArea, 27, 40, 95, 102, 9999, 9999));
    }

    [Fact]
    public void Plan_returns_only_the_cells_that_fit()
    {
        var tiny = new GridRect(0, 0, 190, 212);
        var cells = DesktopIconLayout.Plan(10, tiny, 5, 2, 95, 102);

        Assert.Equal(4, cells.Count);
        Assert.Equal(new IconCell(5, 2), cells[0]);
        Assert.Equal(new IconCell(5, 104), cells[1]);
        Assert.Equal(new IconCell(100, 2), cells[2]);
        Assert.Equal(new IconCell(100, 104), cells[3]);
    }
}
