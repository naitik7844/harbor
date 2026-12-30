using Harbor.Core;

namespace Harbor.Core.Tests;

public class DockBounceTests
{
    [Fact]
    public void Offset_is_zero_outside_the_animation_and_for_bad_amplitude()
    {
        Assert.Equal(0.0, DockBounce.Offset(0, 28));
        Assert.Equal(0.0, DockBounce.Offset(1, 28));
        Assert.Equal(0.0, DockBounce.Offset(-0.2, 28));
        Assert.Equal(0.0, DockBounce.Offset(1.4, 28));
        Assert.Equal(0.0, DockBounce.Offset(0.25, 0));
        Assert.Equal(0.0, DockBounce.Offset(0.25, -10));
    }

    [Fact]
    public void Offset_lifts_the_icon_upwards_mid_hop()
    {
        Assert.True(DockBounce.Offset(0.25, 28) < 0);
        Assert.True(DockBounce.Offset(0.75, 28) < 0);
    }

    [Fact]
    public void Second_hop_is_lower_than_the_first_and_returns_to_zero_at_landings()
    {
        var firstPeak = DockBounce.Offset(0.25, 28);
        var secondPeak = DockBounce.Offset(0.75, 28);
        Assert.True(Math.Abs(firstPeak) > Math.Abs(secondPeak));

        // Halfway between the two hops (progress 0.5) the icon is momentarily on the ground.
        Assert.Equal(0.0, DockBounce.Offset(0.5, 28), 10);
    }

    [Fact]
    public void Offset_scales_linearly_with_amplitude()
    {
        Assert.Equal(2 * DockBounce.Offset(0.2, 20), DockBounce.Offset(0.2, 40), 10);
    }
}
