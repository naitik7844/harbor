namespace Harbor.Core;

/// <summary>Placement of a scaled preview image inside its thumbnail box, relative to the box's top-left.</summary>
public readonly record struct PreviewFitRect(double X, double Y, double Width, double Height);

/// <summary>Pure geometry for fitting window previews into the Dock's hover cards.</summary>
public static class PreviewLayout
{
    /// <summary>
    /// Aspect-fits a source of <paramref name="sourceWidth"/> x <paramref name="sourceHeight"/> into
    /// a box, centring it with letterboxing. Invalid source dimensions fall back to filling the box.
    /// </summary>
    public static PreviewFitRect Fit(int sourceWidth, int sourceHeight, double boxWidth, double boxHeight)
    {
        var boxW = Math.Max(0, boxWidth);
        var boxH = Math.Max(0, boxHeight);
        if (sourceWidth <= 0 || sourceHeight <= 0 || boxW <= 0 || boxH <= 0)
        {
            return new PreviewFitRect(0, 0, boxW, boxH);
        }

        var scale = Math.Min(boxW / sourceWidth, boxH / sourceHeight);
        var width = sourceWidth * scale;
        var height = sourceHeight * scale;
        return new PreviewFitRect((boxW - width) / 2.0, (boxH - height) / 2.0, width, height);
    }
}
