namespace Harbor.Core;

/// <summary>
/// Motion curves for the Harbor Living Orb. All values are bounded and time-based so the orb's
/// breathing, liquid flow, glow and hover/press/inactive response stay calm and frame-rate
/// independent, and so reduced-motion hosts can render a single static frame.
/// </summary>
public static class OrbMotion
{
    /// <summary>Phase used for the single still frame when animation is reduced.</summary>
    public const double StaticTime = 1.35;

    public const double HoverScale = 0.065;
    public const double PressScale = 0.055;
    public const double PulseScale = 0.018;

    public static double Breath(double time) => 0.5 + 0.5 * Math.Sin(time * 1.35);

    public static double Scale(double hover, double press, double pulse)
        => 1.0
            + HoverScale * Clamp01(hover)
            - PressScale * Clamp01(press)
            + PulseScale * Clamp01(pulse);

    /// <summary>Outer glow intensity (0..~0.86): soft idle breathing, brighter on hover, dimmer when inactive.</summary>
    public static double Glow(double time, double hover, double active, double pulse)
    {
        var idle = 0.44 + 0.07 * Breath(time);
        var requested = idle + 0.34 * Clamp01(hover) + 0.18 * Math.Max(0.0, pulse);
        return Math.Clamp(requested * (0.28 + 0.72 * Clamp01(active)), 0.0, 0.86);
    }

    /// <summary>How far the internal liquid blobs drift from the centre of the sphere.</summary>
    public static double FlowAmplitude(double hover) => 0.30 + 0.14 * Clamp01(hover);

    /// <summary>Gentle speed-up of the internal flow when hovered.</summary>
    public static double FlowSpeed(double hover) => 1.0 + 0.28 * Clamp01(hover);

    /// <summary>Opacity of the luminous flowing stream inside the orb.</summary>
    public static double BandOpacity(double hover, double active)
        => Math.Clamp((0.42 + 0.16 * Clamp01(hover)) * (0.38 + 0.62 * Clamp01(active)), 0.0, 0.7);

    /// <summary>Overall internal brightness of the orb (before the inactive dim overlay).</summary>
    public static double Brightness(double active) => 0.58 + 0.42 * Clamp01(active);

    /// <summary>Dark overlay opacity applied inside the sphere when Harbor is inactive.</summary>
    public static double Dim(double active) => (1.0 - Clamp01(active)) * 0.44;

    private static double Clamp01(double value)
        => double.IsNaN(value) ? 0.0 : Math.Clamp(value, 0.0, 1.0);
}
