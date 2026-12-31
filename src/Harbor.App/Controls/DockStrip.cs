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

    /// <summary>Screen edge the Dock hugs; left/right arrange icons vertically.</summary>
    public DockPlacement Placement { get; set; } = DockPlacement.Bottom;

    /// <summary>For a side Dock: the pill's left edge in strip/window coordinates.</summary>
    public double PillLeft { get; set; }

    /// <summary>For a side Dock: the pill's cross-axis thickness.</summary>
    public double PillThickness { get; set; }

    public bool IsVertical => DockPlacementInfo.IsVertical(Placement);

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
    /// Arranged centre of the child along the Dock's main axis (X for a bottom Dock, Y for a side
    /// Dock), calculated from the layout rather than the child's transform. Used while dragging.
    /// </summary>
    public double SlotCenter(int childIndex)
    {
        if (childIndex < 0 || childIndex >= InternalChildren.Count)
        {
            return 0;
        }

        var bases = BaseWidths();
        var scales = NormalizedScales(InternalChildren.Count);
        var layouts = DockLayout.Arrange(bases, scales, Spacing);
        var center = IsVertical ? ActualHeight / 2.0 : ActualWidth / 2.0;
        return center + layouts[childIndex].X + layouts[childIndex].Width / 2.0;
    }

    public double SlotCenterX(int childIndex) => SlotCenter(childIndex);

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = InternalChildren.Count;
        foreach (UIElement child in InternalChildren)
        {
            if (IsSeparator(child))
            {
                child.Measure(new Size(SeparatorWidth, IconSize));
            }
            else if (IsVertical)
            {
                child.Measure(new Size(IconSize * 2.5 + ItemBottomOffset, IconSize * 2.5));
            }
            else
            {
                child.Measure(new Size(IconSize * 2.5, IconSize * 2.5 + ItemBottomOffset));
            }
        }

        var scales = NormalizedScales(count);
        var main = DockLayout.TotalWidth(BaseWidths(), scales, Spacing);
        var maxScale = scales.Length == 0 ? 1.0 : scales.Max();
        if (IsVertical)
        {
            return new Size(IconSize * maxScale + ItemBottomOffset, main);
        }

        var height = IconSize * maxScale + ItemBottomOffset + BottomPadding;
        return new Size(main, height);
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
        if (IsVertical)
        {
            ArrangeVertical(finalSize, layouts);
            return finalSize;
        }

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

    private void ArrangeVertical(Size finalSize, DockItemLayout[] layouts)
    {
        var count = InternalChildren.Count;
        var centerY = finalSize.Height / 2.0;
        for (var i = 0; i < count; i++)
        {
            var child = InternalChildren[i];
            var slotY = centerY + layouts[i].X;
            if (IsSeparator(child))
            {
                // A horizontal hairline spanning the unmagnified icon band, centred in the pill.
                var separatorX = PillLeft + ((PillThickness - IconSize) / 2.0);
                child.Arrange(new Rect(separatorX, slotY, IconSize, SeparatorWidth));
                continue;
            }

            var size = layouts[i].Width;
            var itemWidth = size + ItemBottomOffset;
            var itemHeight = size;
            var x = Placement == DockPlacement.Left
                ? PillLeft + BottomPadding
                : PillLeft + PillThickness - BottomPadding - itemWidth;
            var y = slotY;
            if (i == _bounceIndex)
            {
                y -= _bounceOffset;
            }

            child.Arrange(new Rect(x, y, itemWidth, itemHeight));
        }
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
