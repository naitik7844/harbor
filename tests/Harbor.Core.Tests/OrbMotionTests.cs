using Harbor.Core;

namespace Harbor.Core.Tests;

public class OrbMotionTests
{
    [Fact]
    public void Breath_StaysInUnitRange()
    {
        for (var i = 0; i < 200; i++)
        {
            var v = OrbMotion.Breath(i * 0.13);
            Assert.InRange(v, 0.0, 1.0);
        }
    }

    [Fact]
    public void Scale_HoverGrows_PressShrinks_PulseLifts()
    {
        Assert.Equal(1.0, OrbMotion.Scale(0, 0, 0), 6);
        Assert.True(OrbMotion.Scale(1, 0, 0) > 1.0);
        Assert.True(OrbMotion.Scale(0, 1, 0) < 1.0);
        Assert.True(OrbMotion.Scale(0, 0, 1) > 1.0);
        Assert.True(OrbMotion.Scale(1, 0, 0.5) > OrbMotion.Scale(0.5, 0, 0));
        Assert.Equal(OrbMotion.Scale(5, -5, 5), OrbMotion.Scale(1, 0, 1), 6);
    }

    [Fact]
    public void Glow_HoverBrightens_InactiveDims_AndStaysBounded()
    {
        var time = 2.1;
        var idle = OrbMotion.Glow(time, 0, 1, 0);
        var hover = OrbMotion.Glow(time, 1, 1, 0);
        var inactive = OrbMotion.Glow(time, 0, 0, 0);
        var pulse = OrbMotion.Glow(time, 0, 1, 1);

        Assert.InRange(idle, 0.3, 0.7);
        Assert.True(hover > idle);
        Assert.True(inactive < idle * 0.4);
        Assert.True(pulse > idle);
        Assert.InRange(hover, 0.0, 0.86);
        Assert.InRange(pulse, 0.0, 0.86);
    }

    [Fact]
    public void Flow_HoverMakesLiquidNoticeable()
    {
        Assert.True(OrbMotion.FlowAmplitude(1) > OrbMotion.FlowAmplitude(0));
        Assert.True(OrbMotion.FlowSpeed(1) > OrbMotion.FlowSpeed(0));
        Assert.True(OrbMotion.BandOpacity(1, 1) > OrbMotion.BandOpacity(0, 1));
        Assert.True(OrbMotion.BandOpacity(0, 1) > OrbMotion.BandOpacity(0, 0));
        Assert.InRange(OrbMotion.BandOpacity(5, 5), 0.0, 0.7);
    }

    [Fact]
    public void Inactive_DimsSphereAndBrightness()
    {
        Assert.Equal(0.0, OrbMotion.Dim(1));
        Assert.True(OrbMotion.Dim(0) > 0.3);
        Assert.True(OrbMotion.Dim(0) <= 0.44);
        Assert.True(OrbMotion.Brightness(1) > OrbMotion.Brightness(0));
        Assert.Equal(1.0, OrbMotion.Brightness(1), 6);
    }
}
