using Harbor.Core;

namespace Harbor.Core.Tests;

public class DockReservationTests
{
    [Theory]
    [InlineData(41, 2, 1.0, 46)]
    [InlineData(41, 2, 1.25, 58)]
    [InlineData(41, 2, 1.5, 69)]
    [InlineData(41, 0, 1.0, 44)]
    [InlineData(41, 2, 0, 46)]
    public void Thickness_covers_pill_margin_gap_and_dpi_scale(double pill, double margin, double scale, int expected)
    {
        Assert.Equal(expected, DockReservation.ThicknessPixels(pill, margin, scale));
    }

    [Fact]
    public void Band_reserves_the_requested_edge_of_the_monitor()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);

        var bottom = DockReservation.Band(DockPlacement.Bottom, monitor, 46);
        Assert.Equal(new PixelRect(0, 1034, 1920, 46), bottom);

        var left = DockReservation.Band(DockPlacement.Left, monitor, 46);
        Assert.Equal(new PixelRect(0, 0, 46, 1080), left);

        var right = DockReservation.Band(DockPlacement.Right, monitor, 46);
        Assert.Equal(new PixelRect(1874, 0, 46, 1080), right);
    }

    [Fact]
    public void Band_handles_offset_monitors_and_clamps_to_the_monitor_size()
    {
        var monitor = new PixelRect(-1920, 0, 1920, 1080);

        Assert.Equal(new PixelRect(-1920, 1000, 1920, 80), DockReservation.Band(DockPlacement.Bottom, monitor, 80));
        Assert.Equal(new PixelRect(-1920, 0, 46, 1080), DockReservation.Band(DockPlacement.Left, monitor, 46));
        Assert.Equal(new PixelRect(-46, 0, 46, 1080), DockReservation.Band(DockPlacement.Right, monitor, 46));
        Assert.Equal(new PixelRect(-1920, 0, 1920, 1080), DockReservation.Band(DockPlacement.Bottom, monitor, 5000));
        Assert.Equal(new PixelRect(0, 0, 0, 0), DockReservation.Band(DockPlacement.Bottom, new PixelRect(0, 0, 0, 0), 46));
    }

    [Fact]
    public void Reserves_work_area_only_when_the_shell_trimmed_the_matching_edge()
    {
        var workArea = new PixelRect(0, 38, 1920, 1042);

        Assert.True(DockReservation.ReservesWorkArea(DockPlacement.Bottom, new PixelRect(0, 1034, 1920, 46), new PixelRect(0, 38, 1920, 996)));
        Assert.False(DockReservation.ReservesWorkArea(DockPlacement.Bottom, new PixelRect(0, 1034, 1920, 46), workArea));

        Assert.True(DockReservation.ReservesWorkArea(DockPlacement.Left, new PixelRect(0, 0, 46, 1080), new PixelRect(46, 38, 1874, 1042)));
        Assert.False(DockReservation.ReservesWorkArea(DockPlacement.Left, new PixelRect(0, 0, 46, 1080), workArea));

        Assert.True(DockReservation.ReservesWorkArea(DockPlacement.Right, new PixelRect(1874, 0, 46, 1080), new PixelRect(0, 38, 1874, 1042)));
        Assert.False(DockReservation.ReservesWorkArea(DockPlacement.Right, new PixelRect(1874, 0, 46, 1080), workArea));

        Assert.False(DockReservation.ReservesWorkArea(DockPlacement.Bottom, new PixelRect(0, 0, 0, 0), new PixelRect(0, 38, 1920, 1042)));
    }
}
