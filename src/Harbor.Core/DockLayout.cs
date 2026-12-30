namespace Harbor.Core;

/// <summary>Position and size of one dock item, centred around x = 0.</summary>
public readonly record struct DockItemLayout(double X, double Width, double Scale);

/// <summary>
/// Pure geometry for the macOS-style dock: icons grow with a smooth cosine falloff around the
/// pointer and the strip stays centred. All coordinates are device-independent pixels.
/// </summary>
public static class DockLayout
{
    public const double MinScale = 1.0;

    /// <summary>
    /// Smooth 1 → 0 falloff for t in [0, 1]. Symmetric, zero slope at both ends.
    /// </summary>
    public static double Falloff(double t)
    {
        if (t <= 0)
        {
            return 1.0;
        }

        if (t >= 1)
        {
            return 0.0;
        }

        return 0.5 * (1.0 + Math.Cos(Math.PI * t));
    }

    /// <summary>
    /// Compute the scale for each item given the unscaled layout centred around 0 and the pointer
    /// position measured from that same centre. A non-finite pointer returns all 1.0.
    /// </summary>
    public static double[] ComputeScales(
        IReadOnlyList<double> baseWidths,
        double spacing,
        double pointerOffsetX,
        double maxScale,
        double influenceRadius)
    {
        ArgumentNullException.ThrowIfNull(baseWidths);

        var scales = new double[baseWidths.Count];
        var clampedMax = Math.Max(MinScale, maxScale);
        for (var i = 0; i < scales.Length; i++)
        {
            scales[i] = MinScale;
        }

        if (scales.Length == 0 || double.IsNaN(pointerOffsetX) || double.IsInfinity(pointerOffsetX))
        {
            return scales;
        }

        if (influenceRadius <= 0)
        {
            return scales;
        }

        var totalBase = TotalWidth(baseWidths, null, spacing);
        var cursor = -totalBase / 2.0;
        for (var i = 0; i < baseWidths.Count; i++)
        {
            var width = Math.Max(0, baseWidths[i]);
            var center = cursor + width / 2.0;
            var distance = Math.Abs(pointerOffsetX - center);
            scales[i] = MinScale + (clampedMax - MinScale) * Falloff(distance / influenceRadius);
            cursor += width + spacing;
        }

        return scales;
    }

    /// <summary>
    /// Arrange items with the given scales, centred around x = 0. Items are laid out left-to-right
    /// with <paramref name="spacing"/> between them.
    /// </summary>
    public static DockItemLayout[] Arrange(
        IReadOnlyList<double> baseWidths,
        IReadOnlyList<double>? scales,
        double spacing)
    {
        ArgumentNullException.ThrowIfNull(baseWidths);
        if (scales is not null && scales.Count != baseWidths.Count)
        {
            throw new ArgumentException("Scales must match base widths.", nameof(scales));
        }

        var result = new DockItemLayout[baseWidths.Count];
        var total = TotalWidth(baseWidths, scales, spacing);
        var cursor = -total / 2.0;
        for (var i = 0; i < baseWidths.Count; i++)
        {
            var scale = scales is null ? MinScale : Math.Max(MinScale, scales[i]);
            var width = Math.Max(0, baseWidths[i]) * scale;
            result[i] = new DockItemLayout(cursor, width, scale);
            cursor += width + spacing;
        }

        return result;
    }

    public static double TotalWidth(
        IReadOnlyList<double> baseWidths,
        IReadOnlyList<double>? scales,
        double spacing)
    {
        ArgumentNullException.ThrowIfNull(baseWidths);
        if (baseWidths.Count == 0)
        {
            return 0;
        }

        var total = 0.0;
        for (var i = 0; i < baseWidths.Count; i++)
        {
            var scale = scales is null ? MinScale : Math.Max(MinScale, scales[i]);
            total += Math.Max(0, baseWidths[i]) * scale;
        }

        return total + spacing * (baseWidths.Count - 1);
    }

    /// <summary>Convert a pointer X measured from the strip's left edge into the centred offset.</summary>
    public static double PointerOffset(double pointerX, double stripWidth) => pointerX - stripWidth / 2.0;

    /// <summary>
    /// Upper bound on the strip width while magnifying, so the host window can stay a fixed size
    /// and only the pill inside it resizes. Sampled across the strip; deterministic and cheap.
    /// </summary>
    public static double MaxScaledWidth(
        IReadOnlyList<double> baseWidths,
        double spacing,
        double maxScale,
        double influenceRadius)
    {
        ArgumentNullException.ThrowIfNull(baseWidths);
        if (baseWidths.Count == 0)
        {
            return 0;
        }

        var totalBase = TotalWidth(baseWidths, null, spacing);
        var best = totalBase;
        if (maxScale <= MinScale || influenceRadius <= 0)
        {
            return best;
        }

        // The widest magnification happens with the pointer on an icon centre (or between two
        // adjacent centres), so evaluate those critical points plus a coarse uniform sweep.
        var candidates = new List<double>
        {
            -totalBase / 2.0 - influenceRadius,
            totalBase / 2.0 + influenceRadius,
        };

        var cursor = -totalBase / 2.0;
        var previousCenter = double.NaN;
        for (var i = 0; i < baseWidths.Count; i++)
        {
            var width = Math.Max(0, baseWidths[i]);
            var center = cursor + width / 2.0;
            candidates.Add(center);
            if (!double.IsNaN(previousCenter))
            {
                candidates.Add((previousCenter + center) / 2.0);
            }

            previousCenter = center;
            cursor += width + spacing;
        }

        const int samples = 64;
        for (var i = 1; i < samples; i++)
        {
            candidates.Add(-totalBase / 2.0 + totalBase * i / samples);
        }

        foreach (var pointer in candidates)
        {
            var scales = ComputeScales(baseWidths, spacing, pointer, maxScale, influenceRadius);
            best = Math.Max(best, TotalWidth(baseWidths, scales, spacing));
        }

        return best;
    }
}
