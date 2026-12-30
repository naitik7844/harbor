using System.Windows;
using System.Windows.Controls;
using Harbor.Core;

namespace Harbor.App.Controls;

/// <summary>Lays out dock icons with magnification and keeps the strip centred.</summary>
internal sealed class DockStrip : Panel
{
    /// <summary>Width of the hairline divider between the apps and the Trash.</summary>
    public const double SeparatorWidth = 1.0;

    private IReadOnlyList<double> _scales = [];
    private int _bounceIndex = -1;
    private double _bounceOffset;

    public double IconSize { get; set; } = 32;
    public double Spacing { get; set; } = 6;
    public double BottomPadding { get; set; } = 2;

    /// <summary>Extra height below each icon reserved for the running indicator.</summary>
    public double ItemBottomOffset { get; set; } = 5;

    /// <summary>Index (in <see cref="Panel.Children"/>) of the icon currently hopping up.</summary>
    public int BounceIndex
    {
        get => _bounceIndex;
        set
        {
            if (_bounceIndex == value)
            {
                return;
            }

            _bounceIndex = value;
            InvalidateArrange();
        }
    }

    /// <summary>Current upward lift of the bouncing icon, in DIPs (positive = up).</summary>
    public double BounceOffset
    {
        get => _bounceOffset;
        set
        {
            if (Math.Abs(_bounceOffset - value) < 0.01)
            {
                return;
            }

            _bounceOffset = value;
            InvalidateArrange();
        }
    }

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

    public static bool IsSeparator(UIElement child) => child is DockSeparatorElement;

    public int IndexOf(UIElement child) => InternalChildren.IndexOf(child);

    public double[] BaseWidths()
    {
        var widths = new double[InternalChildren.Count];
        for (var i = 0; i < widths.Length; i++)
        {
            widths[i] = IsSeparator(InternalChildren[i]) ? SeparatorWidth : IconSize;
        }

        return widths;
    }

    public double RequiredWidth()
    {
        var scales = NormalizedScales(InternalChildren.Count);
        return DockLayout.TotalWidth(BaseWidths(), scales, Spacing);
    }

    /// <summary>
    /// Arranged centre X (in strip coordinates) of the child at <paramref name="childIndex"/>,
    /// calculated from the layout rather than the child's transform. Used while dragging so a
    /// lifted icon's own render transform cannot feed back into the drop-slot calculation.
    /// </summary>
    public double SlotCenterX(int childIndex)
    {
        if (childIndex < 0 || childIndex >= InternalChildren.Count)
        {
            return 0;
        }

        var bases = BaseWidths();
        var scales = NormalizedScales(InternalChildren.Count);
        var layouts = DockLayout.Arrange(bases, scales, Spacing);
        return ActualWidth / 2.0 + layouts[childIndex].X + layouts[childIndex].Width / 2.0;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = InternalChildren.Count;
        foreach (UIElement child in InternalChildren)
        {
            if (IsSeparator(child))
            {
                child.Measure(new Size(SeparatorWidth, IconSize));
            }
            else
            {
                child.Measure(new Size(IconSize * 2.5, IconSize * 2.5 + ItemBottomOffset));
            }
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
            var child = InternalChildren[i];
            var x = finalSize.Width / 2.0 + layouts[i].X;
            if (IsSeparator(child))
            {
                // The divider spans the unmagnified icon band, bottom-aligned with the icons.
                var separatorY = finalSize.Height - BottomPadding - ItemBottomOffset - IconSize;
                child.Arrange(new Rect(x, separatorY, SeparatorWidth, IconSize));
                continue;
            }

            var itemWidth = layouts[i].Width;
            var itemHeight = itemWidth + ItemBottomOffset;
            var y = finalSize.Height - BottomPadding - itemHeight;
            if (i == _bounceIndex)
            {
                y -= _bounceOffset;
            }

            child.Arrange(new Rect(x, y, itemWidth, itemHeight));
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
