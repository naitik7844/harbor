using System.Windows;
using System.Windows.Controls;
using Harbor.Core;

namespace Harbor.App.Controls;

/// <summary>Lays out dock icons with magnification and keeps the strip centred.</summary>
internal sealed class DockStrip : Panel
{
    public double IconSize { get; set; } = 52;
    public double Spacing { get; set; } = 10;
    public double BottomPadding { get; set; } = 6;

    /// <summary>Extra height below each icon reserved for the running indicator.</summary>
    public double ItemBottomOffset { get; set; } = 12;

    private IReadOnlyList<double> _scales = [];

    public IReadOnlyList<double> Scales
    {
        get => _scales;
        set
        {
            _scales = value ?? [];
            InvalidateMeasure();
            InvalidateArrange();
        }
    }

    public double[] BaseWidths()
    {
        var widths = new double[InternalChildren.Count];
        Array.Fill(widths, IconSize);
        return widths;
    }

    public double RequiredWidth()
    {
        var scales = NormalizedScales(InternalChildren.Count);
        return DockLayout.TotalWidth(BaseWidths(), scales, Spacing);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = InternalChildren.Count;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(IconSize * 2.5, IconSize * 2.5 + ItemBottomOffset));
        }

        var scales = NormalizedScales(count);
        var width = DockLayout.TotalWidth(BaseWidths(), scales, Spacing);
        var maxScale = scales.Length == 0 ? 1.0 : scales.Max();
        var height = IconSize * maxScale + ItemBottomOffset + BottomPadding;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var count = InternalChildren.Count;
        if (count == 0)
        {
            return finalSize;
        }

        var scales = NormalizedScales(count);
        var layouts = DockLayout.Arrange(BaseWidths(), scales, Spacing);
        for (var i = 0; i < count; i++)
        {
            var itemWidth = layouts[i].Width;
            var itemHeight = itemWidth + ItemBottomOffset;
            var x = finalSize.Width / 2.0 + layouts[i].X;
            var y = finalSize.Height - BottomPadding - itemHeight;
            InternalChildren[i].Arrange(new Rect(x, y, itemWidth, itemHeight));
        }

        return finalSize;
    }

    private double[] NormalizedScales(int count)
    {
        var scales = new double[count];
        for (var i = 0; i < count; i++)
        {
            scales[i] = i < _scales.Count ? Math.Max(DockLayout.MinScale, _scales[i]) : DockLayout.MinScale;
        }

        return scales;
    }
}
