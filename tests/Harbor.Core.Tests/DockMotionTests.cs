using Harbor.Core;

namespace Harbor.Core.Tests;

public class DockMotionTests
{
    [Fact]
    public void Step_eases_toward_the_target_without_overshooting()
    {
        var value = DockMotion.Step(1.0, 1.5, 1.0 / 60.0);
        Assert.InRange(value, 1.0, 1.5);
        Assert.True(value > 1.0);

        value = DockMotion.Step(value, 1.5, 1.0 / 60.0);
        Assert.InRange(value, 1.0, 1.5);
    }

    [Fact]
    public void Step_is_frame_rate_independent()
    {
        var once = DockMotion.Step(1.0, 1.5, 0.02);
        var twice = DockMotion.Step(DockMotion.Step(1.0, 1.5, 0.01), 1.5, 0.01);
        Assert.Equal(once, twice, 10);
    }

    [Fact]
    public void Step_handles_bad_inputs_and_settles()
    {
        Assert.Equal(1.0, DockMotion.Step(1.0, 1.5, 0));
        Assert.Equal(1.0, DockMotion.Step(1.0, 1.5, -0.1));
        Assert.Equal(1.5, DockMotion.Step(1.0, 1.5, 0.02, rate: 0));
        Assert.Equal(1.5, DockMotion.Step(double.NaN, 1.5, 0.02));

        var settled = DockMotion.Step(1.5, 1.5, 0.02);
        Assert.Equal(1.5, settled);
        Assert.True(DockMotion.IsSettled(1.5005, 1.5));
        Assert.False(DockMotion.IsSettled(1.0, 1.5));
    }
}
