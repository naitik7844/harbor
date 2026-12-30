namespace Harbor.Core;

/// <summary>
/// Pure vertical hop curve for the Dock's launch bounce: the clicked icon hops twice with a
/// quickly decaying height, like a macOS Dock icon announcing that its app is starting.
/// Offsets are negative (upwards) in device-independent pixels.
/// </summary>
public static class DockBounce
{
    public const double DurationSeconds = 1.05;

    public static double Offset(double progress, double amplitude)
    {
        if (progress <= 0 || progress >= 1 || amplitude <= 0)
        {
            return 0;
        }

        const double hops = 2.0;
        var phase = progress * hops;
        var hop = phase - Math.Floor(phase);
        var arc = 4.0 * hop * (1.0 - hop);
        var decay = Math.Pow(1.0 - progress, 1.6);
        return -amplitude * arc * decay;
    }
}
