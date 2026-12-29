using Harbor.Core;

namespace Harbor.Core.Tests;

public class DockLayoutTests
{
    [Fact]
    public void Falloff_is_one_at_zero_and_zero_at_or_beyond_radius()
    {
        Assert.Equal(1.0, DockLayout.Falloff(0), 10);
        Assert.Equal(0.5, DockLayout.Falloff(0.5), 10);
        Assert.Equal(0.0, DockLayout.Falloff(1.0), 10);
        Assert.Equal(0.0, DockLayout.Falloff(2.0), 10);
        Assert.Equal(1.0, DockLayout.Falloff(-1.0), 10);
    }

    [Fact]
    public void Falloff_is_monotonic_and_symmetric_around_the_midpoint_value()
    {
        Assert.True(DockLayout.Falloff(0.1) > DockLayout.Falloff(0.3));
        Assert.True(DockLayout.Falloff(0.3) > DockLayout.Falloff(0.5));
        Assert.True(DockLayout.Falloff(0.5) > DockLayout.Falloff(0.9));
        Assert.Equal(1.0, DockLayout.Falloff(0.1) + DockLayout.Falloff(0.9), 10);
    }

    [Fact]
    public void ComputeScales_returns_min_scale_for_empty_or_non_finite_pointer()
    {
        Assert.Empty(DockLayout.ComputeScales([], 10, 0, 1.6, 100));
        Assert.Equal([1.0, 1.0, 1.0], DockLayout.ComputeScales([52, 52, 52], 10, double.NaN, 1.6, 100));
        Assert.Equal([1.0, 1.0], DockLayout.ComputeScales([52, 52], 10, double.PositiveInfinity, 1.6, 100));
    }

    [Fact]
    public void ComputeScales_peaks_at_pointer_and_decays_with_distance()
    {
        var widths = Enumerable.Repeat(52.0, 7).ToArray();
        var scales = DockLayout.ComputeScales(widths, 10, 0, 1.6, 110);
        var middle = widths.Length / 2;

        Assert.Equal(1.6, scales[middle], 6);
        Assert.True(scales[middle] > scales[middle - 1]);
        Assert.True(scales[middle - 1] > scales[middle - 2]);
        Assert.Equal(scales[middle - 1], scales[middle + 1], 6);
        Assert.Equal(scales[0], scales[^1], 6);
        Assert.InRange(scales[0], 1.0, 1.05);
        Assert.All(scales, s => Assert.InRange(s, 1.0, 1.6));
    }

    [Fact]
    public void ComputeScales_pointer_at_outer_item_magnifies_that_item_most()
    {
        var widths = Enumerable.Repeat(52.0, 5).ToArray();
        var total = DockLayout.TotalWidth(widths, null, 10);
        var leftCenter = -total / 2 + 26;

        var scales = DockLayout.ComputeScales(widths, 10, leftCenter, 1.5, 100);

        Assert.Equal(1.5, scales[0], 6);
        Assert.True(scales[0] > scales[1]);
        Assert.Equal([1.0, 1.0, 1.0, 1.0, 1.0], DockLayout.ComputeScales(widths, 10, -5000, 1.5, 100));
    }

    [Fact]
    public void ComputeScales_single_item_and_clamps_max_scale()
    {
        Assert.Equal([1.0], DockLayout.ComputeScales([52], 10, 0, 0.5, 100));
        Assert.Equal([2.0], DockLayout.ComputeScales([52], 10, 0, 2.0, 100));
    }

    [Fact]
    public void Arrange_is_centred_around_zero_with_spacing()
    {
        var widths = new[] { 52.0, 52.0, 52.0 };
        var layout = DockLayout.Arrange(widths, null, 10);

        Assert.Equal(3, layout.Length);
        Assert.Equal(-88, layout[0].X, 6);
        Assert.Equal(52, layout[0].Width, 6);
        Assert.Equal(-26, layout[1].X, 6);
        Assert.Equal(36, layout[2].X, 6);
        Assert.Equal(0, layout.Sum(i => i.X + i.Width / 2), 6);
        var total = DockLayout.TotalWidth(widths, null, 10);
        Assert.Equal(52 * 3 + 20, total, 6);
        Assert.Equal(-total / 2, layout[0].X, 6);
        Assert.Equal(total / 2, layout[^1].X + layout[^1].Width, 6);
    }

    [Fact]
    public void Arrange_applies_scales_and_keeps_center()
    {
        var widths = new[] { 52.0, 52.0, 52.0 };
        var scales = new[] { 1.0, 1.6, 1.0 };
        var layout = DockLayout.Arrange(widths, scales, 10);

        Assert.Equal(52, layout[0].Width, 6);
        Assert.Equal(52 * 1.6, layout[1].Width, 6);
        Assert.Equal(1.6, layout[1].Scale, 6);
        Assert.Equal(0, layout.Sum(i => i.X + i.Width / 2), 6);
        Assert.Equal(10, layout[1].X - (layout[0].X + layout[0].Width), 6);
    }

    [Fact]
    public void Arrange_handles_empty_and_single_items()
    {
        Assert.Empty(DockLayout.Arrange([], null, 10));
        var single = DockLayout.Arrange([40], [1.2], 8);
        Assert.Single(single);
        Assert.Equal(48, single[0].Width, 6);
        Assert.Equal(-24, single[0].X, 6);
    }

    [Fact]
    public void Arrange_rejects_mismatched_scale_count()
    {
        Assert.Throws<ArgumentException>(() => DockLayout.Arrange([52, 52], [1.0], 10));
    }

    [Fact]
    public void MaxScaledWidth_is_at_least_base_and_bounds_magnified_strip()
    {
        var widths = Enumerable.Repeat(52.0, 7).ToArray();
        var baseTotal = DockLayout.TotalWidth(widths, null, 10);
        var max = DockLayout.MaxScaledWidth(widths, 10, 1.6, 114.4);

        Assert.True(max > baseTotal);
        Assert.True(max <= baseTotal * 1.6 + 1e-9);

        // Hovering exactly over any sampled pointer must fit in the reserved width.
        for (var x = -baseTotal / 2; x <= baseTotal / 2; x += 5)
        {
            var scales = DockLayout.ComputeScales(widths, 10, x, 1.6, 114.4);
            Assert.True(DockLayout.TotalWidth(widths, scales, 10) <= max + 1e-9);
        }

        Assert.Equal(52.0, DockLayout.MaxScaledWidth([52], 10, 1.0, 100));
        Assert.Equal(0, DockLayout.MaxScaledWidth([], 10, 1.6, 100));
        Assert.Equal(52 * 1.6, DockLayout.MaxScaledWidth([52], 10, 1.6, 100), 6);
    }

    [Theory]
    [InlineData(1, 52.0, 10.0, 1.6, 114.4)]
    [InlineData(2, 52.0, 10.0, 1.6, 114.4)]
    [InlineData(5, 48.0, 8.0, 1.8, 96.0)]
    [InlineData(7, 52.0, 10.0, 1.6, 114.4)]
    [InlineData(12, 64.0, 12.0, 2.0, 140.8)]
    [InlineData(16, 40.0, 6.0, 1.4, 80.0)]
    public void MaxScaledWidth_covers_every_hover_position_for_various_dock_sizes(
        int count,
        double iconSize,
        double spacing,
        double maxScale,
        double influence)
    {
        var widths = Enumerable.Repeat(iconSize, count).ToArray();
        var baseTotal = DockLayout.TotalWidth(widths, null, spacing);
        var reserved = DockLayout.MaxScaledWidth(widths, spacing, maxScale, influence);

        for (var x = -baseTotal / 2 - 30; x <= baseTotal / 2 + 30; x += 1.5)
        {
            var scales = DockLayout.ComputeScales(widths, spacing, x, maxScale, influence);
            var total = DockLayout.TotalWidth(widths, scales, spacing);
            Assert.True(total <= reserved + 1e-6, $"count={count} x={x:F1}: {total:F2} > {reserved:F2}");
        }
    }

    [Fact]
    public void PointerOffset_is_relative_to_strip_center()
    {
        Assert.Equal(0, DockLayout.PointerOffset(200, 400), 6);
        Assert.Equal(-150, DockLayout.PointerOffset(50, 400), 6);
    }
}
