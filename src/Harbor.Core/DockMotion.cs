namespace Harbor.Core;

/// <summary>
/// Frame-rate independent smoothing for the Dock's hover magnification. The old per-frame lerp
/// moved faster on high-refresh displays; an exponential step gives the same calm settle at any
/// frame rate.
/// </summary>
public static class DockMotion
{
    public const double ScaleRate = 20.0;
    public const double SettleEpsilon = 0.0015;

    public static double Step(double current, double target, double deltaSeconds, double rate = ScaleRate)
    {
        if (double.IsNaN(current) || double.IsNaN(target) || double.IsNaN(deltaSeconds))
        {
            return target;
        }

        if (deltaSeconds <= 0)
        {
            return current;
        }

        if (rate <= 0)
        {
            return target;
        }

        var factor = Math.Exp(-rate * deltaSeconds);
        return target + (current - target) * factor;
    }

    public static bool IsSettled(double current, double target, double epsilon = SettleEpsilon)
        => Math.Abs(target - current) <= epsilon;
}
