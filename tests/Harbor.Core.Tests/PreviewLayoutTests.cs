using Harbor.Core;

namespace Harbor.Core.Tests;

public sealed class PreviewLayoutTests
{
    [Fact]
    public void Fit_WideSourceLetterboxesVertically()
    {
        var fit = PreviewLayout.Fit(1920, 1080, 240, 140);

        Assert.Equal(0, fit.X, 6);
        Assert.Equal(240, fit.Width, 6);
        Assert.Equal(135, fit.Height, 6);
        Assert.Equal(2.5, fit.Y, 6);
    }

    [Fact]
    public void Fit_TallSourceLetterboxesHorizontally()
    {
        var fit = PreviewLayout.Fit(1080, 1920, 240, 140);

        Assert.Equal(0, fit.Y, 6);
        Assert.Equal(140, fit.Height, 6);
        Assert.Equal(78.75, fit.Width, 6);
        Assert.Equal(80.625, fit.X, 6);
    }

    [Fact]
    public void Fit_SquareBoxSourceFillsBox()
    {
        var fit = PreviewLayout.Fit(800, 600, 200, 150);

        Assert.Equal(0, fit.X, 6);
        Assert.Equal(0, fit.Y, 6);
        Assert.Equal(200, fit.Width, 6);
        Assert.Equal(150, fit.Height, 6);
    }

    [Theory]
    [InlineData(0, 1080)]
    [InlineData(1920, 0)]
    [InlineData(-10, -10)]
    public void Fit_InvalidSourceFillsBox(int width, int height)
    {
        var fit = PreviewLayout.Fit(width, height, 240, 140);

        Assert.Equal(new PreviewFitRect(0, 0, 240, 140), fit);
    }
}
